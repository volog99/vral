using System.Text.Json;
using Ryzhuk.PrivilegedBroker;
using Ryzhuk.PrivilegedBroker.Recovery;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>BROKERRECOV1: an invalid config, repeated failed starts or an unreadable state store start the Broker in safe mode (fail closed).</summary>
public sealed class RecoveryControllerTests
{
    private static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "RyzhukData");
    private static readonly string InstallDir = Path.Combine(Path.GetTempPath(), "RyzhukApp");

    private static string Config(int port) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["dataRoot"] = DataRoot,
        ["installDir"] = InstallDir,
        ["signerThumbprint"] = "0123456789ABCDEF0123456789ABCDEF01234567",
        ["port"] = port,
    });

    private static readonly string GoodConfig = Config(8802);
    private static readonly string NewConfig = Config(8803);

    [Fact]
    public void InvalidConfig_WithLastGood_StartsSafeWithLastGood()
    {
        var store = new FakeStateStore { LastGood = GoodConfig };
        var audit = new FakeAudit();
        var controller = new RecoveryController(store, audit);

        var decision = controller.Decide("{ not json");

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.Equal(PinnedClientConfig.Parse(GoodConfig), decision.Config);
        Assert.True(decision.CanHandOverKey);
        Assert.Contains(audit.Records, r => r.Action.StartsWith("broker.recovery.", StringComparison.Ordinal) && r.Outcome == "safe");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"port\":8802}")]
    public void InvalidConfig_WithoutLastGood_StartsSafeWithoutConfig(string? config)
    {
        var store = new FakeStateStore();
        var controller = new RecoveryController(store, new FakeAudit());

        var decision = controller.Decide(config);

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.Null(decision.Config);
        Assert.False(decision.CanHandOverKey);
    }

    [Fact]
    public void CorruptLastGood_IsTreatedAsMissing()
    {
        var store = new FakeStateStore { LastGood = "{\"port\":\"x\"}" };
        var audit = new FakeAudit();

        var decision = new RecoveryController(store, audit).Decide(null);

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.Null(decision.Config);
        Assert.False(decision.CanHandOverKey);
        Assert.Contains(audit.Records, r => r.Action == "broker.recovery.last_good" && r.Outcome == "corrupt");
    }

    // BROKERRECOV1FIX1: a lone surrogate, escaped (GetString throws) or raw (JsonDocument.Parse(string) throws), in each string field.
    // The text is built in the test: xUnit would not carry a raw lone surrogate through a theory argument unchanged.
    public static TheoryData<string, bool> LoneSurrogateConfigs()
    {
        var data = new TheoryData<string, bool>();
        foreach (var field in new[] { "dataRoot", "installDir", "signerThumbprint" })
        {
            data.Add(field, false);
            data.Add(field, true);
        }

        return data;
    }

    private static string LoneSurrogateConfig(string field, bool raw) => ConfigWith(field, raw ? "\ud800" : "\\ud800");

    private static string ConfigWith(string field, string rawValue)
    {
        string Value(string name, string normal) => name == field ? "\"" + rawValue + "\"" : JsonSerializer.Serialize(normal);
        return "{\"dataRoot\":" + Value("dataRoot", DataRoot) + ",\"installDir\":" + Value("installDir", InstallDir)
            + ",\"signerThumbprint\":" + Value("signerThumbprint", "0123456789ABCDEF0123456789ABCDEF01234567") + ",\"port\":8802}";
    }

    [Theory]
    [MemberData(nameof(LoneSurrogateConfigs))]
    public void LoneSurrogateConfig_ParsesAsInvalid(string field, bool raw)
    {
        var config = LoneSurrogateConfig(field, raw);
        Assert.Null(PinnedClientConfig.Parse(config));
    }

    [Theory]
    [MemberData(nameof(LoneSurrogateConfigs))]
    public void LoneSurrogateConfig_WithoutLastGood_StartsSafe(string field, bool raw)
    {
        var config = LoneSurrogateConfig(field, raw);
        var store = new FakeStateStore();
        var audit = new FakeAudit();
        var controller = new RecoveryController(store, audit);

        var decision = controller.Decide(config);

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.Null(decision.Config);
        Assert.False(decision.CanHandOverKey);
        Assert.False(controller.IsOperationAllowed("service.stop"));
        Assert.Contains(audit.Records, r => r.Action == "broker.recovery.mode" && r.Outcome == "safe");
    }

    [Theory]
    [MemberData(nameof(LoneSurrogateConfigs))]
    public void LoneSurrogateLastGood_IsCorrupt_ValidCurrentStartsNormal(string field, bool raw)
    {
        var lastGood = LoneSurrogateConfig(field, raw);
        var store = new FakeStateStore { LastGood = lastGood, FailedStarts = 1 };
        var audit = new FakeAudit();
        var controller = new RecoveryController(store, audit);

        var decision = controller.Decide(GoodConfig);

        Assert.Equal(BrokerMode.Normal, decision.Mode);
        Assert.Equal(PinnedClientConfig.Parse(GoodConfig), decision.Config);
        Assert.Contains(audit.Records, r => r.Action == "broker.recovery.last_good" && r.Outcome == "corrupt");
        Assert.Equal(2, store.FailedStarts);
        Assert.True(controller.MarkStartSucceeded());
        Assert.Equal(0, store.FailedStarts);
        Assert.Equal(GoodConfig, store.LastGood);
    }

    [Theory]
    [MemberData(nameof(LoneSurrogateConfigs))]
    public void LoneSurrogateConfig_CrashLoop_StartsSafe(string field, bool raw)
    {
        var config = LoneSurrogateConfig(field, raw);
        foreach (var failedStarts in new[] { 0, 2, 3 })
        {
            var store = new FakeStateStore { FailedStarts = failedStarts };
            var controller = new RecoveryController(store, new FakeAudit());

            var decision = controller.Decide(config);

            Assert.Equal(BrokerMode.Safe, decision.Mode);
            Assert.False(decision.CanHandOverKey);
            Assert.False(controller.IsOperationAllowed("service.stop"));
            Assert.Equal(failedStarts + 1, store.FailedStarts);
        }
    }

    [Theory]
    [InlineData(0, BrokerMode.Normal)]
    [InlineData(2, BrokerMode.Normal)]
    [InlineData(3, BrokerMode.Safe)]
    [InlineData(int.MaxValue, BrokerMode.Safe)]
    public void FailedStarts_AtThreshold_StartSafe(int failedStarts, BrokerMode expected)
    {
        var store = new FakeStateStore { FailedStarts = failedStarts, LastGood = GoodConfig };

        var decision = new RecoveryController(store, new FakeAudit()).Decide(NewConfig);

        Assert.Equal(expected, decision.Mode);
        Assert.Equal(3, RecoveryController.MaxFailedStarts);
        Assert.Equal(PinnedClientConfig.Parse(expected == BrokerMode.Normal ? NewConfig : GoodConfig), decision.Config);
    }

    [Fact]
    public void Decide_CountsTheStartBeforeItRuns_AndSuccessResetsTheCounter()
    {
        var store = new FakeStateStore { FailedStarts = 2 };
        var controller = new RecoveryController(store, new FakeAudit());

        controller.Decide(GoodConfig);
        Assert.Equal(3, store.FailedStarts);

        Assert.True(controller.MarkStartSucceeded());
        Assert.Equal(0, store.FailedStarts);
        Assert.Equal(BrokerMode.Normal, new RecoveryController(store, new FakeAudit()).Decide(GoodConfig).Mode);
    }

    [Fact]
    public void ThreeCrashedStarts_ThenSafe()
    {
        var store = new FakeStateStore();
        for (var i = 0; i < RecoveryController.MaxFailedStarts; i++)
        {
            Assert.Equal(BrokerMode.Normal, new RecoveryController(store, new FakeAudit()).Decide(GoodConfig).Mode);
        }

        Assert.Equal(BrokerMode.Safe, new RecoveryController(store, new FakeAudit()).Decide(GoodConfig).Mode);
    }

    [Theory]
    [InlineData("restore_point.create")]
    [InlineData("restore_point.list")]
    [InlineData("repair.config")]
    public void SafeMode_AllowsRestoreAndRepair(string name)
    {
        var controller = SafeController();

        Assert.True(controller.IsOperationAllowed(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("service.stop")]
    [InlineData("key.handover")]
    [InlineData("restore_point.")]
    [InlineData("repair.")]
    [InlineData("restore_point")]
    [InlineData("repair")]
    [InlineData("Repair.config")]
    [InlineData("REPAIR.CONFIG")]
    [InlineData("Restore_Point.create")]
    [InlineData(" repair.config")]
    [InlineData("repair.config ")]
    [InlineData("repair. config")]
    [InlineData("repair.config\0")]
    [InlineData("repair.\0config")]
    [InlineData("\0repair.config")]
    [InlineData("repair.config\n")]
    [InlineData("repair.config​")]
    [InlineData("repaır.config")]
    [InlineData("xrepair.config")]
    [InlineData("restore_pointxcreate")]
    [InlineData("repair.config/../service.stop")]
    [InlineData("repair..")]
    [InlineData("repair..config")]
    [InlineData("restore_point.x.")]
    [InlineData("repair.1config")]
    [InlineData("repair._config")]
    public void SafeMode_RejectsEveryOtherName(string? name)
    {
        var controller = SafeController();

        Assert.False(controller.IsOperationAllowed(name));
    }

    [Fact]
    public void SafeMode_RejectsOversizeName()
    {
        Assert.False(SafeController().IsOperationAllowed("repair." + new string('a', 200)));
    }

    [Fact]
    public void NormalMode_AllowsOtherOperations()
    {
        var controller = new RecoveryController(new FakeStateStore(), new FakeAudit());
        Assert.Equal(BrokerMode.Normal, controller.Decide(GoodConfig).Mode);

        Assert.True(controller.IsOperationAllowed("service.stop"));
        Assert.False(controller.IsOperationAllowed("service.stop\0"));
        Assert.False(controller.IsOperationAllowed(null));
    }

    [Fact]
    public void BeforeDecide_OnlySafeOperations()
    {
        var controller = new RecoveryController(new FakeStateStore(), new FakeAudit());

        Assert.False(controller.IsOperationAllowed("service.stop"));
        Assert.False(controller.MarkStartSucceeded());
    }

    public static TheoryData<string> StoreFaults() => new() { "read_count", "write_count", "read_last_good", "negative_count" };

    [Theory]
    [MemberData(nameof(StoreFaults))]
    public void StateStoreFault_StartsSafe_AndAudits(string fault)
    {
        var store = new FakeStateStore { LastGood = GoodConfig, Fault = fault };
        var audit = new FakeAudit();
        var controller = new RecoveryController(store, audit);

        var decision = controller.Decide(GoodConfig);

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.False(controller.IsOperationAllowed("service.stop"));
        Assert.Contains(audit.Records, r => r.Action == "broker.recovery.state" && r.Outcome == "unreadable");
    }

    [Fact]
    public void AuditFailure_OnNormalDecision_StartsSafe()
    {
        var store = new FakeStateStore();
        var controller = new RecoveryController(store, new FakeAudit { Throw = true });

        var decision = controller.Decide(GoodConfig);

        Assert.Equal(BrokerMode.Safe, decision.Mode);
        Assert.Null(decision.Config);
        Assert.False(controller.IsOperationAllowed("service.stop"));
    }

    [Fact]
    public void NewConfig_BecomesLastGood_OnlyAfterSuccessfulStart()
    {
        var store = new FakeStateStore { LastGood = GoodConfig };
        var controller = new RecoveryController(store, new FakeAudit());

        var decision = controller.Decide(NewConfig);

        Assert.Equal(BrokerMode.Normal, decision.Mode);
        Assert.Equal(GoodConfig, store.LastGood);

        Assert.True(controller.MarkStartSucceeded());
        Assert.Equal(NewConfig, store.LastGood);
    }

    [Fact]
    public void SafeStart_NeverPromotesTheRejectedConfig()
    {
        var store = new FakeStateStore { FailedStarts = 3, LastGood = GoodConfig };
        var controller = new RecoveryController(store, new FakeAudit());

        Assert.Equal(BrokerMode.Safe, controller.Decide(NewConfig).Mode);
        Assert.True(controller.MarkStartSucceeded());

        Assert.Equal(GoodConfig, store.LastGood);
        Assert.Equal(3, store.FailedStarts);
    }

    [Fact]
    public void CrashLoop_StaysSafe_AfterASuccessfulSafeStart()
    {
        var store = new FakeStateStore { LastGood = GoodConfig };
        for (var i = 0; i < RecoveryController.MaxFailedStarts; i++)
        {
            new RecoveryController(store, new FakeAudit()).Decide(NewConfig);
        }

        var safe = new RecoveryController(store, new FakeAudit());
        Assert.Equal(BrokerMode.Safe, safe.Decide(NewConfig).Mode);
        Assert.True(safe.MarkStartSucceeded());

        Assert.Equal(BrokerMode.Safe, new RecoveryController(store, new FakeAudit()).Decide(NewConfig).Mode);
    }

    [Fact]
    public void InvalidConfigSafeStart_DoesNotCountAsAFailedStart()
    {
        var store = new FakeStateStore { FailedStarts = 1 };
        var controller = new RecoveryController(store, new FakeAudit());

        Assert.Equal(BrokerMode.Safe, controller.Decide(null).Mode);
        Assert.True(controller.MarkStartSucceeded());

        Assert.Equal(1, store.FailedStarts);
    }

    [Fact]
    public void StateUnreadableSafeStart_WritesNoState()
    {
        var store = new FakeStateStore { FailedStarts = 5, Fault = "negative_count" };
        var controller = new RecoveryController(store, new FakeAudit());
        controller.Decide(GoodConfig);
        store.Fault = null;

        Assert.True(controller.MarkStartSucceeded());

        Assert.Equal(5, store.FailedStarts);
    }

    [Fact]
    public void AuditFailure_OnSafeDecision_StaysSafe()
    {
        var controller = new RecoveryController(new FakeStateStore(), new FakeAudit { Throw = true });

        Assert.Equal(BrokerMode.Safe, controller.Decide(null).Mode);
        Assert.False(controller.IsOperationAllowed("service.stop"));
    }

    [Fact]
    public void PromotionFailure_IsAuditedAndReported()
    {
        var store = new FakeStateStore();
        var audit = new FakeAudit();
        var controller = new RecoveryController(store, audit);
        controller.Decide(GoodConfig);
        store.Fault = "write_last_good";

        Assert.False(controller.MarkStartSucceeded());
        Assert.Null(store.LastGood);
        Assert.Contains(audit.Records, r => r.Action == "broker.recovery.start" && r.Outcome == "state_write_failed");
    }

    private static RecoveryController SafeController()
    {
        var controller = new RecoveryController(new FakeStateStore(), new FakeAudit());
        Assert.Equal(BrokerMode.Safe, controller.Decide(null).Mode);
        return controller;
    }

    private sealed class FakeStateStore : IBrokerStateStore
    {
        public int FailedStarts { get; set; }

        public string? LastGood { get; set; }

        public string? Fault { get; set; }

        public int ReadFailedStarts() => Fault switch
        {
            "read_count" => throw new IOException("state unreadable"),
            "negative_count" => -1,
            _ => FailedStarts,
        };

        public void WriteFailedStarts(int count)
        {
            if (Fault == "write_count")
            {
                throw new IOException("state not writable");
            }

            FailedStarts = count;
        }

        public string? ReadLastGoodConfig() => Fault == "read_last_good" ? throw new IOException("state unreadable") : LastGood;

        public void WriteLastGoodConfig(string configText)
        {
            if (Fault == "write_last_good")
            {
                throw new IOException("state not writable");
            }

            LastGood = configText;
        }
    }

    private sealed record AuditEntry(string Action, string Outcome, string Detail);

    private sealed class FakeAudit : IAuditSink
    {
        public List<AuditEntry> Records { get; } = [];

        public bool Throw { get; set; }

        public void Write(string action, string outcome, string detail)
        {
            if (Throw)
            {
                throw new IOException("audit down");
            }

            Records.Add(new AuditEntry(action, outcome, detail));
        }
    }
}
