using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Perception;

/// <summary>What the owner's switch shows for one perception kind.</summary>
public sealed record PerceptionSwitchState(bool Enabled, bool EmergencyStop);

public enum PerceptionSwitchOutcome
{
    /// <summary>Nothing to do: already in the requested state.</summary>
    Unchanged,
    Enabled,
    Disabled,

    /// <summary>Turning on is refused while the emergency stop is engaged; nothing was created.</summary>
    BlockedByEmergencyStop,
}

public sealed record PerceptionSwitchChange(PerceptionSwitchOutcome Outcome, PerceptionSwitchState State);

/// <summary>
/// The owner's on/off switch of <c>perception.processes</c> and <c>perception.windows</c> (TASK-025). Same contract as
/// <see cref="Voice.VoiceMicrophoneSwitch"/>: both capabilities are born off, "on" is one owner approval for exactly
/// <see cref="OwnerRequest"/>, "off" revokes every approval of the capability, each real change is audited once (ids and counts
/// only), and turning on is refused under the emergency stop. The caller must have verified the owner origin.
/// </summary>
public sealed class PerceptionSwitch(ICapabilityApprovalStore approvals, CapabilityEmergencyStop emergencyStop, AuditLedger audit)
{
    public const string OwnerActor = "owner";

    public static string EnabledAction(PerceptionKind kind) => $"capability.perception_{PerceptionKinds.Slug(kind)}.enabled";

    public static string DisabledAction(PerceptionKind kind) => $"capability.perception_{PerceptionKinds.Slug(kind)}.disabled";

    /// <summary>The request of an owner perception call: the one the switch approves.</summary>
    public static CapabilityRequest OwnerRequest(PerceptionKind kind) =>
        new(PerceptionKinds.CapabilityId(kind), OwnerActor, $"Owner enabled {PerceptionKinds.Slug(kind)} perception");

    private readonly Lock _gate = new();

    public PerceptionSwitchState GetState(PerceptionKind kind)
    {
        lock (_gate) return ReadState(kind);
    }

    /// <summary>True only when the owner approved this kind and no emergency stop is engaged.</summary>
    public bool IsEnabled(PerceptionKind kind)
    {
        var state = GetState(kind);
        return state.Enabled && !state.EmergencyStop;
    }

    public PerceptionSwitchChange Set(PerceptionKind kind, bool enabled)
    {
        lock (_gate) return enabled ? Enable(kind) : Disable(kind);
    }

    private PerceptionSwitchChange Enable(PerceptionKind kind)
    {
        if (emergencyStop.IsActive)
            return new PerceptionSwitchChange(PerceptionSwitchOutcome.BlockedByEmergencyStop, ReadState(kind));

        var request = OwnerRequest(kind);
        if (approvals.IsApproved(request))
            return new PerceptionSwitchChange(PerceptionSwitchOutcome.Unchanged, ReadState(kind));

        // Fail closed by ordering: pending (inert) approval, audit, then approve. An audit failure leaves the capability off.
        var approval = approvals.Create(request);
        Audit(kind, EnabledAction(kind), $"approval={approval.ApprovalId}");
        if (!approvals.Approve(approval.ApprovalId, OwnerActor))
            throw new InvalidOperationException("The perception approval could not be recorded.");

        return new PerceptionSwitchChange(PerceptionSwitchOutcome.Enabled, ReadState(kind));
    }

    private PerceptionSwitchChange Disable(PerceptionKind kind)
    {
        var revoked = approvals.RevokeAll(PerceptionKinds.CapabilityId(kind), OwnerActor);
        if (revoked == 0)
            return new PerceptionSwitchChange(PerceptionSwitchOutcome.Unchanged, ReadState(kind));

        Audit(kind, DisabledAction(kind), $"revoked={revoked}");
        return new PerceptionSwitchChange(PerceptionSwitchOutcome.Disabled, ReadState(kind));
    }

    private PerceptionSwitchState ReadState(PerceptionKind kind) =>
        new(approvals.FindApproved(OwnerRequest(kind)) is not null, emergencyStop.IsActive);

    private void Audit(PerceptionKind kind, string action, string detail) =>
        audit.Write(actor: OwnerActor, action: action, outcome: "ok", capability: PerceptionKinds.CapabilityId(kind), detail: detail);
}
