using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Voice;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Voice;

/// <summary>TASK-024 slice a: the owner's voice.microphone switch over the real file approval store (mirrors ResearchWebSwitchTests).</summary>
public sealed class VoiceMicrophoneSwitchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-voice-switch-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly CapabilityEmergencyStop _emergencyStop = new();
    private readonly AuditLedger _audit;
    private readonly VoiceMicrophoneSwitch _switch;

    public VoiceMicrophoneSwitchTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
        _audit = new AuditLedger(_paths);
        _switch = new VoiceMicrophoneSwitch(_approvals, _emergencyStop, _audit);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private string ApprovalsFile => Path.Combine(_root, "capability-approvals.json");

    private byte[]? ApprovalsBytes() => File.Exists(ApprovalsFile) ? File.ReadAllBytes(ApprovalsFile) : null;

    private AuditRecord[] SwitchAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("capability.voice_microphone.", StringComparison.Ordinal)).ToArray();

    [Fact]
    public void CapabilityCatalog_ListsVoiceMicrophoneAsSensitiveAndApprovalGated()
    {
        var descriptor = Assert.Single(CapabilityCatalog.CreateDefaults(), d => d.Id == "voice.microphone");

        Assert.Equal("voice.microphone", CapabilityIds.VoiceMicrophone);
        Assert.Equal(CapabilityRisk.Sensitive, descriptor.Risk);
        Assert.True(descriptor.RequiresExplicitApproval);
        Assert.Equal(CapabilityDecisionKind.RequiresApproval,
            new DefaultCapabilityPolicy().Evaluate(VoiceMicrophoneSwitch.OwnerRequest, descriptor).Kind);
    }

    [Fact]
    public void FreshStoreIsOff()
    {
        var state = _switch.GetState();

        Assert.False(state.Enabled);
        Assert.False(state.EmergencyStop);
        Assert.Null(state.EnabledAt);
        Assert.Null(ApprovalsBytes());
    }

    [Fact]
    public void EnableTwiceCreatesOneApprovalAndOneAuditEntry()
    {
        var first = _switch.Set(enabled: true);
        var bytes = ApprovalsBytes();

        var again = _switch.Set(enabled: true);

        Assert.Equal(VoiceMicrophoneOutcome.Enabled, first.Outcome);
        Assert.NotNull(first.State.EnabledAt);
        Assert.Equal(VoiceMicrophoneOutcome.Unchanged, again.Outcome);
        Assert.True(again.State.Enabled);
        Assert.Equal(bytes, ApprovalsBytes());
        var entry = Assert.Single(SwitchAudit());
        Assert.Equal("capability.voice_microphone.enabled", entry.Action);
        Assert.Equal("owner", entry.Actor);
        Assert.Equal(CapabilityIds.VoiceMicrophone, entry.Capability);
        Assert.Matches("^approval=[0-9a-f]{32}$", entry.Detail);
    }

    [Fact]
    public void DisableRevokesAndAuditsOnce_ThenIsANoOp()
    {
        _switch.Set(enabled: true);

        var change = _switch.Set(enabled: false);
        var bytes = ApprovalsBytes();
        var entries = SwitchAudit().Length;
        var again = _switch.Set(enabled: false);

        Assert.Equal(VoiceMicrophoneOutcome.Disabled, change.Outcome);
        Assert.False(change.State.Enabled);
        Assert.False(_approvals.IsApproved(VoiceMicrophoneSwitch.OwnerRequest));
        var disabled = SwitchAudit().Last();
        Assert.Equal("capability.voice_microphone.disabled", disabled.Action);
        Assert.Equal("revoked=1", disabled.Detail);
        Assert.Equal(VoiceMicrophoneOutcome.Unchanged, again.Outcome);
        Assert.Equal(bytes, ApprovalsBytes());
        Assert.Equal(entries, SwitchAudit().Length);
    }

    [Fact]
    public void Changed_IsRaisedOncePerRealChangeAndNeverForANoOp()
    {
        var seen = new List<bool>();
        _switch.Changed += seen.Add;

        _switch.Set(enabled: false); // already off
        _switch.Set(enabled: true);
        _switch.Set(enabled: true); // already on
        _switch.Set(enabled: false);
        _switch.Set(enabled: false); // already off
        _emergencyStop.Engage();
        _switch.Set(enabled: true); // blocked

        Assert.Equal([true, false], seen);
    }

    [Fact]
    public void Changed_ThrowingHandlerNeverBreaksTheSwitch()
    {
        _switch.Set(enabled: true);
        _switch.Changed += _ => throw new InvalidOperationException("subscriber bug");

        var change = _switch.Set(enabled: false);

        Assert.Equal(VoiceMicrophoneOutcome.Disabled, change.Outcome);
        Assert.False(_switch.GetState().Enabled);
    }

    [Fact]
    public void ConcurrentEnablesCreateOneApproval()
    {
        Parallel.For(0, 16, _ => _switch.Set(enabled: true));

        Assert.Single(SwitchAudit());
        Assert.Single(System.Text.Json.JsonDocument.Parse(ApprovalsBytes()!).RootElement.EnumerateArray());
    }

    [Fact]
    public void EnableIsRefusedUnderTheEmergencyStopAndCreatesNothing()
    {
        _emergencyStop.Engage();

        var change = _switch.Set(enabled: true);

        Assert.Equal(VoiceMicrophoneOutcome.BlockedByEmergencyStop, change.Outcome);
        Assert.False(change.State.Enabled);
        Assert.True(change.State.EmergencyStop);
        Assert.Null(ApprovalsBytes());
        Assert.Empty(SwitchAudit());
    }

    [Fact]
    public void DisableStillWorksUnderTheEmergencyStop()
    {
        _switch.Set(enabled: true);
        _emergencyStop.Engage();

        var change = _switch.Set(enabled: false);

        Assert.Equal(VoiceMicrophoneOutcome.Disabled, change.Outcome);
        _emergencyStop.Reset();
        Assert.False(_switch.GetState().Enabled);
    }

    [Fact]
    public void EnableFailsClosedWhenTheAuditWriteFails()
    {
        // A directory where the ledger file must be makes the audit write throw: nothing may have been approved before it succeeded.
        Directory.CreateDirectory(_paths.AuditLogPath);

        Assert.ThrowsAny<Exception>(() => _switch.Set(enabled: true));

        Assert.False(_approvals.IsApproved(VoiceMicrophoneSwitch.OwnerRequest));
        Assert.False(_switch.GetState().Enabled);
    }
}
