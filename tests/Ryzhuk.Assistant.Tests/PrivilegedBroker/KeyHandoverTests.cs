using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
using Ryzhuk.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

/// <summary>
/// BROKERSVC1A: custody and one-time handover of the Broker HMAC key, bound to the client instance (spec 2026-10-27 §4,
/// "Custodia della chiave HMAC" and "Vincolo all'istanza"). Portable: the client process is a recording fake.
/// </summary>
public sealed class KeyHandoverTests
{
    private const string Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
    private const int PinnedPort = 8802;
    private static readonly string InstallDir = Path.Combine(Path.GetTempPath(), "RyzhukApp");
    private static readonly string DataRoot = Path.Combine(Path.GetTempPath(), "RyzhukData");

    private static PinnedClientConfig Pinned(string? dataRoot = null) => new(dataRoot ?? DataRoot, PinnedPort, InstallDir, Thumbprint);

    private static FakeClientProcess ValidClient() => new()
    {
        Image = Path.Combine(InstallDir, "Ryzhuk.Assistant.Host.exe"),
        Signed = true,
        Signer = Thumbprint,
        Environment =
        {
            ["RYZHUK_ASSISTANT_DATA"] = DataRoot,
            ["RYZHUK_ASSISTANT_PORT"] = "8802",
        },
    };

    private const int SpawnedPid = 4242;

    private static (KeyHandover Handover, FakeInspector Inspector, FakeAudit Audit) Create(FakeClientProcess? client, PinnedClientConfig? pinned = null, bool noConfig = false, ISpawnedChildRegistry? spawned = null)
    {
        var inspector = new FakeInspector { Next = client };
        var audit = new FakeAudit();
        var store = new FakeStore(noConfig ? null : pinned ?? Pinned());
        return (new KeyHandover(inspector, store, audit, PinnedPort, spawned ?? new FakeSpawned(SpawnedPid)), inspector, audit);
    }

    private static SafePipeHandle NewPipe() => new(IntPtr.Zero, ownsHandle: false);

    [Fact]
    public void ValidClient_ReceivesA32ByteKey_AndHandoverIsAudited()
    {
        var (handover, _, audit) = Create(ValidClient());

        var result = handover.TryHandOver(NewPipe());

        Assert.True(result.Succeeded);
        Assert.Null(result.RefusalCode);
        Assert.NotNull(result.Key);
        Assert.Equal(32, result.Key!.Length);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.handover");
        AssertNoSecretsInAudit(audit, result.Key);
    }

    [Fact]
    public void EachBrokerInstance_GeneratesItsOwnKey()
    {
        var first = Create(ValidClient()).Handover.TryHandOver(NewPipe());
        var second = Create(ValidClient()).Handover.TryHandOver(NewPipe());

        Assert.NotEqual(Convert.ToHexString(first.Key!), Convert.ToHexString(second.Key!));
    }

    [Fact]
    public void ClientWithoutPortVariable_UsesTheDefaultPort()
    {
        var client = ValidClient();
        client.Environment.Remove("RYZHUK_ASSISTANT_PORT");

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Fact]
    public void ClientWithoutDataVariable_IsRefused_TheServiceProfileIsNeverADefault()
    {
        // BROKERSVC1A MEDIUM (b): the Broker runs as LocalSystem, so no default data root can be computed for the client.
        var client = ValidClient();
        client.Environment.Remove("RYZHUK_ASSISTANT_DATA");
        var (handover, _, audit) = Create(client);

        var result = handover.TryHandOver(NewPipe());

        Assert.Equal("data_root_mismatch", result.RefusalCode);
        Assert.Null(result.Key);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.data_root_mismatch");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
    }

    /// <summary>Expected list written out on purpose (not read from production): dropping one variable there turns its case red.</summary>
    public static TheoryData<string> InjectionVariables() => new()
    {
        "DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_SHARED_STORE", "DOTNET_ROOT", "DOTNET_ROOT(x86)",
        "DOTNET_ROOT_X86", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER",
        "CORECLR_PROFILER_PATH", "CORECLR_PROFILER_PATH_32", "CORECLR_PROFILER_PATH_64", "CORECLR_PROFILER_PATH_ARM64",
        "CORECLR_ENABLE_NOTIFICATION_PROFILERS", "CORECLR_NOTIFICATION_PROFILERS", "CORECLR_NOTIFICATION_PROFILERS_64",
        "DOTNET_GCName", "COMPlus_GCName", "DOTNET_GCPath", "DOTNET_DiagnosticPorts", "COMPlus_DiagnosticPorts",
        "COMPlus_EnableProfiling", "COREHOST_TRACEFILE",
    };

    [Theory]
    [InlineData("DOTNET_NOLOGO")]
    [InlineData("dotnet_cli_telemetry_optout")]
    [InlineData("DOTNET_CLI_UI_LANGUAGE")]
    public void CliOnlyDotnetSwitches_AreAccepted(string name)
    {
        var client = ValidClient();
        client.Environment[name] = "1";

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Theory]
    [MemberData(nameof(InjectionVariables))]
    public void EachInjectionVariable_InAnyCase_IsRefused(string name)
    {
        foreach (var spelling in new[] { name, name.ToLowerInvariant() })
        {
            var client = ValidClient();
            client.Environment[spelling] = "C:\\evil\\x";
            var (handover, _, audit) = Create(client);

            var result = handover.TryHandOver(NewPipe());

            Assert.Equal("startup_hooks_set", result.RefusalCode);
            Assert.Null(result.Key);
            Assert.Contains(audit.Records, r => r.Action == "broker.key.startup_hooks_set");
            Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
        }
    }

    [Theory]
    [InlineData("RYZHUK_ASSISTANT_DATA", "data_root_mismatch")]
    [InlineData("ryzhuk_assistant_data", "data_root_mismatch")]
    [InlineData("RYZHUK_ASSISTANT_PORT", "port_mismatch")]
    [InlineData("Ryzhuk_Assistant_Port", "port_mismatch")]
    [InlineData("DOTNET_STARTUP_HOOKS", "startup_hooks_set")]
    public void DuplicateVariable_EvenWithTheSameValue_IsRefused(string duplicateName, string expectedCode)
    {
        var client = ValidClient();
        var original = client.Environment.FirstOrDefault(e => string.Equals(e.Key, duplicateName, StringComparison.OrdinalIgnoreCase));
        if (original.Key is null)
        {
            client.Environment[duplicateName] = "";
        }

        client.DuplicateEntries.Add(new(duplicateName, original.Value ?? ""));
        var (handover, _, audit) = Create(client);

        var result = handover.TryHandOver(NewPipe());

        Assert.Equal(expectedCode, result.RefusalCode);
        Assert.Null(result.Key);
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
    }

    [Theory]
    [InlineData("ryzhuk_assistant_data")]
    [InlineData("Ryzhuk_Assistant_Data")]
    public void DataVariable_NameIsMatchedWithoutCase(string spelling)
    {
        var client = ValidClient();
        client.Environment.Remove("RYZHUK_ASSISTANT_DATA");
        client.Environment[spelling] = DataRoot;

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 8802")]
    [InlineData("8802 ")]
    [InlineData("+8802")]
    [InlineData("08802 ")]
    public void PortWithSpacesSignOrEmpty_IsRefused(string port)
    {
        var client = ValidClient();
        client.Environment["RYZHUK_ASSISTANT_PORT"] = port;
        var (handover, _, audit) = Create(client);

        var result = handover.TryHandOver(NewPipe());

        Assert.Equal("port_mismatch", result.RefusalCode);
        Assert.Null(result.Key);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.port_mismatch");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
    }

    [Fact]
    public void Delivery_WritesTheKeyToTheConnection()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var peer = new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle);

        var result = handover.HandOverTo(pipe);

        Assert.True(result.Succeeded);
        // The identity checked and the pipe written are the same connection: the inspected handle is this pipe's own.
        Assert.Same(pipe.SafePipeHandle, inspector.LastPipe);
        var received = new byte[result.Key!.Length];
        peer.ReadExactly(received);
        Assert.Equal(result.Key, received);
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.delivery_failed");
    }

    [Fact]
    public void Delivery_InspectsAndWritesOnlyThePipeItWasGiven()
    {
        var (handover, inspector, _) = Create(ValidClient());
        using var other = new AnonymousPipeServerStream(PipeDirection.Out);
        using var otherPeer = new AnonymousPipeClientStream(PipeDirection.In, other.ClientSafePipeHandle);
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var peer = new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle);
        inspector.OnOpen = handle => Assert.Same(pipe.SafePipeHandle, handle);

        Assert.True(handover.HandOverTo(pipe).Succeeded);

        other.Dispose();
        Assert.Equal(-1, otherPeer.ReadByte()); // nothing reached the pipe that was not inspected
        Assert.Equal(1, inspector.Calls);
    }

    [Fact]
    public void RemoteClient_IsRefused_BeforeTheProcessIsOpened_AndGetsNoKey()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        inspector.Remote = true;

        var result = handover.TryHandOver(NewPipe());

        Assert.Equal("remote_client", result.RefusalCode);
        Assert.Null(result.Key);
        Assert.Equal(1, inspector.LocalityChecks);
        Assert.Equal(0, inspector.Calls);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.remote_client" && r.Outcome == "denied");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");

        // A refusal does not consume the handover: the local Core still gets the key.
        inspector.Remote = false;
        Assert.True(handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Fact]
    public void LocalityCheckThatThrows_IsTreatedAsRemote()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        inspector.ThrowOnLocality = true;

        Assert.Equal("remote_client", handover.TryHandOver(NewPipe()).RefusalCode);
        Assert.Equal(0, inspector.Calls);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.remote_client");
    }

    [Fact]
    public void Delivery_WhosePipeWriteFails_IsAudited_ConsumesTheHandover_AndReturnsNoKey()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        using var broken = new AnonymousPipeServerStream(PipeDirection.Out);
        // The client closed its end before the key is written: the write fails with a broken pipe.
        new AnonymousPipeClientStream(PipeDirection.In, broken.ClientSafePipeHandle).Dispose();
        broken.DisposeLocalCopyOfClientHandle();

        var result = handover.HandOverTo(broken);

        Assert.False(result.Succeeded);
        Assert.Null(result.Key);
        Assert.Equal("delivery_failed", result.RefusalCode);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.delivery_failed" && r.Outcome == "failed");
        AssertNoSecretsInAudit(audit, key: null);

        // Fail closed: a key that may have left the Broker is never handed out a second time.
        inspector.Next = ValidClient();
        Assert.Equal("already_handed_over", handover.TryHandOver(NewPipe()).RefusalCode);
    }

    [Fact]
    public void Delivery_RefusedClient_WritesNothing()
    {
        var client = ValidClient();
        client.Signed = false;
        var (handover, _, _) = Create(client);
        var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var peer = new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle);

        Assert.Equal("bad_signature", handover.HandOverTo(pipe).RefusalCode);
        pipe.Dispose();
        Assert.Equal(-1, peer.ReadByte());
    }

    public static TheoryData<string, string> RefusalCases() => new()
    {
        { "config_missing", "config_missing" },
        { "client_gone", "inspector_returns_null" },
        { "client_gone", "has_exited" },
        { "client_gone", "inspector_throws" },
        { "client_gone", "read_throws" },
        { "client_gone", "exits_during_check" },
        { "wrong_image_path", "other_folder" },
        { "bad_signature", "unsigned" },
        { "wrong_signer", "other_signer" },
        { "data_root_mismatch", "other_data_root" },
        { "data_root_mismatch", "default_not_pinned" },
        { "data_root_mismatch", "empty_data_root" },
        { "data_root_mismatch", "relative_data_root" },
        { "port_mismatch", "other_port" },
        { "port_mismatch", "non_numeric_port" },
        { "port_mismatch", "padded_port" },
        { "startup_hooks_set", "startup_hooks" },
        { "startup_hooks_set", "additional_deps" },
    };

    [Theory]
    [MemberData(nameof(RefusalCases))]
    public void EachRefusal_ReturnsItsCode_NoKey_AndAnAuditRecord(string expectedCode, string scenario)
    {
        var client = ValidClient();
        var pinned = Pinned();
        var noConfig = false;
        switch (scenario)
        {
            case "config_missing": noConfig = true; break;
            case "inspector_returns_null": client = null; break;
            case "has_exited": client!.Exited = true; break;
            case "inspector_throws": break;
            case "read_throws": client!.ThrowOnRead = true; break;
            case "exits_during_check": client!.ExitAfterReads = 2; break;
            case "other_folder": client!.Image = Path.Combine(Path.GetTempPath(), "Elsewhere", "Ryzhuk.Assistant.Host.exe"); break;
            case "unsigned": client!.Signed = false; break;
            case "other_signer": client!.Signer = "FFFF456789ABCDEF0123456789ABCDEF01234567"; break;
            case "other_data_root": client!.Environment["RYZHUK_ASSISTANT_DATA"] = Path.Combine(Path.GetTempPath(), "AttackerData"); break;
            case "default_not_pinned": client!.Environment.Remove("RYZHUK_ASSISTANT_DATA"); break;
            case "empty_data_root": client!.Environment["RYZHUK_ASSISTANT_DATA"] = ""; break;
            case "relative_data_root": client!.Environment["RYZHUK_ASSISTANT_DATA"] = "RyzhukData"; break;
            case "other_port": client!.Environment["RYZHUK_ASSISTANT_PORT"] = "9999"; break;
            case "non_numeric_port": client!.Environment["RYZHUK_ASSISTANT_PORT"] = "eighty"; break;
            case "padded_port": client!.Environment["RYZHUK_ASSISTANT_PORT"] = " 8802"; break;
            case "startup_hooks": client!.Environment["DOTNET_STARTUP_HOOKS"] = "C:\\evil\\hook.dll"; break;
            case "additional_deps": client!.Environment["DOTNET_ADDITIONAL_DEPS"] = "C:\\evil\\deps"; break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
        }

        var (handover, inspector, audit) = Create(client, pinned, noConfig);
        inspector.Throw = scenario == "inspector_throws";

        var result = handover.TryHandOver(NewPipe());

        Assert.False(result.Succeeded);
        Assert.Equal(expectedCode, result.RefusalCode);
        Assert.Null(result.Key);
        Assert.Contains(audit.Records, r => r.Action == "broker.key." + expectedCode);
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
        AssertNoSecretsInAudit(audit, key: null);
    }

    [Fact]
    public void EmptyStartupHookVariables_AreAccepted()
    {
        var client = ValidClient();
        client.Environment["DOTNET_STARTUP_HOOKS"] = "";
        client.Environment["DOTNET_ADDITIONAL_DEPS"] = "";

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Fact]
    public void ChecksRunInOrder_FirstFailureWins()
    {
        var client = ValidClient();
        client.Image = Path.Combine(Path.GetTempPath(), "Elsewhere", "x.exe");
        client.Signed = false;
        client.Environment["DOTNET_STARTUP_HOOKS"] = "hook.dll";

        Assert.Equal("wrong_image_path", Create(client).Handover.TryHandOver(NewPipe()).RefusalCode);
    }

    [Fact]
    public void SecondRequestAfterASuccessfulHandover_IsRefusedEvenForAValidClient()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        Assert.True(handover.TryHandOver(NewPipe()).Succeeded);

        inspector.Next = ValidClient();
        var second = handover.TryHandOver(NewPipe());

        Assert.Equal("already_handed_over", second.RefusalCode);
        Assert.Null(second.Key);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.already_handed_over");
    }

    public static TheoryData<int?, bool> NotSpawnedClients => new()
    {
        { SpawnedPid + 1, false },  // a valid-looking Core the Broker did not start
        { null, false },            // PID unknown
        { SpawnedPid, true },       // registry unreadable
    };

    [Theory]
    [MemberData(nameof(NotSpawnedClients))]
    public void Client_NotTheSpawnedChild_IsRefused_BeforeTheEnvironmentIsRead(int? pid, bool registryThrows)
    {
        var client = ValidClient();
        client.Pid = pid;
        var (handover, inspector, audit) = Create(client, spawned: new FakeSpawned(SpawnedPid, registryThrows));

        var result = handover.TryHandOver(NewPipe());

        Assert.False(result.Succeeded);
        Assert.Null(result.Key);
        Assert.Equal(KeyHandover.NotSpawnedChild, result.RefusalCode);
        Assert.Contains(audit.Records, r => r.Action == "broker.key.not_spawned_child" && r.Outcome == "denied");
        Assert.DoesNotContain(audit.Records, r => r.Action == "broker.key.handover");
        Assert.DoesNotContain("env", client.Log);

        if (!registryThrows)
        {
            // The refusal did not consume the handover: the spawned child still gets the key.
            inspector.Next = ValidClient();
            Assert.True(handover.TryHandOver(NewPipe()).Succeeded);
        }
    }

    [Fact]
    public async Task ConcurrentValidRequests_ExactlyOneReceivesTheKey()
    {
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var inspector = new FakeInspector { Factory = ValidClient };
            var handover = new KeyHandover(inspector, new FakeStore(Pinned()), new FakeAudit(), PinnedPort, new FakeSpawned(SpawnedPid));
            using var start = new ManualResetEventSlim(false);
            var tasks = Enumerable.Range(0, 16)
                .Select(_ => Task.Run(() => { start.Wait(); return handover.TryHandOver(NewPipe()); }))
                .ToArray();
            start.Set();

            var results = await Task.WhenAll(tasks);
            Assert.Single(results, r => r.Succeeded);
            Assert.All(results.Where(r => !r.Succeeded), r => Assert.Equal("already_handed_over", r.RefusalCode));
        }
    }

    [Fact]
    public void ARefusal_DoesNotConsumeTheHandover()
    {
        var bad = ValidClient();
        bad.Environment["RYZHUK_ASSISTANT_PORT"] = "9999";
        var (handover, inspector, _) = Create(bad);
        Assert.Equal("port_mismatch", handover.TryHandOver(NewPipe()).RefusalCode);

        inspector.Next = ValidClient();

        Assert.True(handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Fact]
    public void AuditFailureOnHandover_DeliversNoKey_AndDoesNotConsume()
    {
        var (handover, inspector, audit) = Create(ValidClient());
        audit.ThrowOn = "broker.key.handover";

        Assert.ThrowsAny<IOException>(() => handover.TryHandOver(NewPipe()));

        audit.ThrowOn = null;
        inspector.Next = ValidClient();
        Assert.True(handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClientProcess_IsOpenedOnceFromThePipeHandle_AndDisposedAfterTheLastRead(bool valid)
    {
        var client = ValidClient();
        if (!valid)
        {
            client.Environment["DOTNET_STARTUP_HOOKS"] = "hook.dll";
        }

        var (handover, inspector, _) = Create(client);
        var pipe = NewPipe();

        handover.TryHandOver(pipe);

        Assert.Equal(1, inspector.Calls);
        Assert.Same(pipe, inspector.LastPipe);
        Assert.Equal(1, client.DisposeCount);
        Assert.Equal("dispose", client.Log[^1]);
        Assert.True(client.Log.Count > 1);
    }

    [Fact]
    public void InspectorThrowing_GivesClientGone_AndNothingLeaks()
    {
        var (handover, inspector, _) = Create(ValidClient());
        inspector.Throw = true;

        Assert.Equal("client_gone", handover.TryHandOver(NewPipe()).RefusalCode);
        Assert.Equal(1, inspector.Calls);
    }

    [Theory]
    [InlineData("Ryzhuk.Assistant.Host.exe", true)]
    [InlineData("bin/Ryzhuk.Assistant.Host.exe", true)]
    [InlineData("../RyzhukAppEvil/Ryzhuk.Assistant.Host.exe", false)]
    [InlineData("bin/../../RyzhukApp2/Ryzhuk.Assistant.Host.exe", false)]
    public void ImagePath_MustNormalizeInsideTheInstallFolder(string relative, bool accepted)
    {
        var client = ValidClient();
        client.Image = InstallDir + Path.DirectorySeparatorChar + relative.Replace('/', Path.DirectorySeparatorChar);

        var result = Create(client).Handover.TryHandOver(NewPipe());

        Assert.Equal(accepted ? null : "wrong_image_path", result.RefusalCode);
    }

    [Fact]
    public void ImagePath_SiblingFolderWithTheSamePrefix_IsRefused()
    {
        var client = ValidClient();
        client.Image = Path.Combine(InstallDir + "Evil", "Ryzhuk.Assistant.Host.exe");

        Assert.Equal("wrong_image_path", Create(client).Handover.TryHandOver(NewPipe()).RefusalCode);
    }

    [Fact]
    public void ImagePath_DifferentCase_IsAccepted()
    {
        var client = ValidClient();
        client.Image = Path.Combine(InstallDir.ToUpperInvariant(), "RYZHUK.ASSISTANT.HOST.EXE");

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ryzhuk.Assistant.Host.exe")]
    [InlineData("bad\0path.exe")]
    public void ImagePath_RelativeEmptyOrInvalid_IsRefused(string image)
    {
        var client = ValidClient();
        client.Image = image;

        Assert.Equal("wrong_image_path", Create(client).Handover.TryHandOver(NewPipe()).RefusalCode);
    }

    [Fact]
    public void ImagePath_EqualToTheInstallFolderItself_IsRefused()
    {
        var client = ValidClient();
        client.Image = InstallDir;

        Assert.Equal("wrong_image_path", Create(client).Handover.TryHandOver(NewPipe()).RefusalCode);
    }

    [Fact]
    public void DataRoot_TrailingSeparatorAndCase_AreNormalized()
    {
        var client = ValidClient();
        client.Environment["RYZHUK_ASSISTANT_DATA"] = DataRoot.ToUpperInvariant() + Path.DirectorySeparatorChar;

        Assert.True(Create(client).Handover.TryHandOver(NewPipe()).Succeeded);
    }

    private static void AssertNoSecretsInAudit(FakeAudit audit, byte[]? key)
    {
        var text = string.Join("\n", audit.Records.Select(r => r.Action + "|" + r.Outcome + "|" + r.Detail));
        Assert.DoesNotContain("evil", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AttackerData", text, StringComparison.Ordinal);
        Assert.DoesNotContain("9999", text, StringComparison.Ordinal);
        Assert.DoesNotContain("eighty", text, StringComparison.Ordinal);
        if (key is not null)
        {
            Assert.DoesNotContain(Convert.ToHexString(key), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Convert.ToBase64String(key), text, StringComparison.Ordinal);
        }
    }

    private sealed class FakeInspector : IClientProcessInspector
    {
        private int _calls;

        public FakeClientProcess? Next { get; set; }

        public Func<FakeClientProcess>? Factory { get; init; }

        public bool Throw { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public SafePipeHandle? LastPipe { get; private set; }

        public Action<SafePipeHandle>? OnOpen { get; set; }

        public bool Remote { get; set; }

        public bool ThrowOnLocality { get; set; }

        public int LocalityChecks { get; private set; }

        public bool IsLocalClient(SafePipeHandle pipe)
        {
            LocalityChecks++;
            return ThrowOnLocality ? throw new IOException("pipe gone") : !Remote;
        }

        public ClientProcess? OpenFromPipe(SafePipeHandle pipe)
        {
            Interlocked.Increment(ref _calls);
            LastPipe = pipe;
            OnOpen?.Invoke(pipe);
            if (Throw)
            {
                throw new InvalidOperationException("process vanished");
            }

            return Factory is not null ? Factory() : Next;
        }
    }

    private sealed class FakeSpawned(int livePid, bool throws = false) : ISpawnedChildRegistry
    {
        public bool IsLiveSpawnedChild(int processId) =>
            throws ? throw new InvalidOperationException("registry gone") : processId == livePid;
    }

    private sealed class FakeStore(PinnedClientConfig? config) : IPinnedConfigStore
    {
        public PinnedClientConfig? Read() => config;
    }

    private sealed record AuditEntry(string Action, string Outcome, string Detail);

    private sealed class FakeAudit : IAuditSink
    {
        private readonly List<AuditEntry> _records = [];

        public string? ThrowOn { get; set; }

        public IReadOnlyList<AuditEntry> Records
        {
            get
            {
                lock (_records)
                {
                    return _records.ToList();
                }
            }
        }

        public void Write(string action, string outcome, string detail)
        {
            if (action == ThrowOn)
            {
                throw new IOException("audit disk full");
            }

            lock (_records)
            {
                _records.Add(new AuditEntry(action, outcome, detail));
            }
        }
    }

    private sealed class FakeClientProcess : ClientProcess
    {
        private int _reads;

        public List<string> Log { get; } = [];

        public Dictionary<string, string> Environment { get; } = new(StringComparer.Ordinal);

        public bool ThrowOnRead { get; set; }

        /// <summary>When set, HasExited turns true once this many reads have happened (process dies mid-check).</summary>
        public int? ExitAfterReads { get; set; }

        public int DisposeCount { get; private set; }

        // Arrange-step values; the overrides below are the recorded reads.
        public string Image { get; set; } = "";

        public bool Signed { get; set; }

        public string? Signer { get; set; }

        public bool Exited { get; set; }

        /// <summary>Not logged: the Log order assertions cover the reads made by <c>Check</c>.</summary>
        public int? Pid { get; set; } = SpawnedPid;

        public override int? ProcessId => Pid;

        public override string ImagePath => Read("image", Image);

        public override bool IsSigned => Read("signed", Signed);

        public override string? SignerThumbprint => Read("signer", Signer);

        public override bool HasExited => Read("exited", Exited || (ExitAfterReads is { } n && _reads > n));

        /// <summary>Extra block entries appended after <see cref="Environment"/> (a raw block can repeat a name).</summary>
        public List<KeyValuePair<string, string>> DuplicateEntries { get; } = [];

        public override IReadOnlyList<KeyValuePair<string, string>> ReadEnvironmentBlock() =>
            Read("env", Environment.Concat(DuplicateEntries).ToList());

        protected override void Dispose(bool disposing)
        {
            DisposeCount++;
            Log.Add("dispose");
            base.Dispose(disposing);
        }

        private T Read<T>(string what, T value)
        {
            if (DisposeCount > 0)
            {
                throw new ObjectDisposedException(nameof(FakeClientProcess), "read after dispose: " + what);
            }

            _reads++;
            Log.Add(what);
            if (ThrowOnRead && what == "env")
            {
                throw new InvalidOperationException("cannot read the environment block");
            }

            return value;
        }
    }
}
