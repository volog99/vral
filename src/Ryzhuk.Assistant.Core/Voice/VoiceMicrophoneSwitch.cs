using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Voice;

/// <summary>What the owner's switch shows: the owner approval of <c>voice.microphone</c> and the emergency stop that overrides it.</summary>
/// <param name="Enabled">The owner's approval is active (a voice session still refuses while <paramref name="EmergencyStop"/> is on).</param>
public sealed record VoiceMicrophoneState(bool Enabled, bool EmergencyStop, DateTimeOffset? EnabledAt);

public enum VoiceMicrophoneOutcome
{
    /// <summary>Nothing to do: already in the requested state.</summary>
    Unchanged,
    Enabled,
    Disabled,

    /// <summary>Turning on is refused while the emergency stop is engaged; nothing was created.</summary>
    BlockedByEmergencyStop,
}

public sealed record VoiceMicrophoneChange(VoiceMicrophoneOutcome Outcome, VoiceMicrophoneState State);

/// <summary>
/// The owner's on/off switch of the <c>voice.microphone</c> capability (TASK-024; RFC-021 §3: the microphone is born off and is
/// turned on by the owner). Same contract as <see cref="Research.ResearchWebSwitch"/>: "on" is one owner approval for exactly
/// <see cref="OwnerRequest"/> (the request <see cref="VoiceSession"/> reads), "off" revokes every approval of the capability,
/// whatever its actor. The caller must have verified the owner origin. Each real change is audited once (ids and counts only); a
/// no-op writes nothing. Turning on is refused under the emergency stop, turning off never is.
/// </summary>
public sealed class VoiceMicrophoneSwitch(ICapabilityApprovalStore approvals, CapabilityEmergencyStop emergencyStop, AuditLedger audit)
{
    /// <summary>Actor label of an owner command (<c>AssistantService.ActorLabelFor</c>): the only actor the switch approves.</summary>
    public const string OwnerActor = "owner";

    public const string ApprovalReason = "Owner enabled the push-to-talk microphone";

    public const string EnabledAction = "capability.voice_microphone.enabled";
    public const string DisabledAction = "capability.voice_microphone.disabled";

    /// <summary>The voice.microphone request of <paramref name="actor"/>.</summary>
    public static CapabilityRequest RequestFor(string actor) => new(CapabilityIds.VoiceMicrophone, actor, ApprovalReason);

    /// <summary>The request of an owner voice session: the one the switch approves.</summary>
    public static CapabilityRequest OwnerRequest { get; } = RequestFor(OwnerActor);

    private readonly Lock _gate = new();

    /// <summary>
    /// Raised after a real change only (<c>true</c> = enabled, <c>false</c> = disabled); a no-op or a refused enable is silent.
    /// Handlers run synchronously on the caller's thread with no lock held, and one that throws never affects the switch: a
    /// voice session subscribes to stop a capture that is running when the owner turns the microphone off.
    /// </summary>
    public event Action<bool>? Changed;

    public VoiceMicrophoneState GetState()
    {
        lock (_gate) return ReadState();
    }

    public VoiceMicrophoneChange Set(bool enabled)
    {
        VoiceMicrophoneChange change;
        lock (_gate)
        {
            change = enabled ? Enable() : Disable();
        }

        if (change.Outcome is VoiceMicrophoneOutcome.Enabled or VoiceMicrophoneOutcome.Disabled)
            RaiseChanged(change.Outcome == VoiceMicrophoneOutcome.Enabled);
        return change;
    }

    private void RaiseChanged(bool enabled)
    {
        var handlers = Changed;
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action<bool>>())
        {
            try
            {
                handler(enabled);
            }
            catch (Exception)
            {
                // Best-effort fan-out: the change has already taken effect and one faulty subscriber must not stop the others.
            }
        }
    }

    private VoiceMicrophoneChange Enable()
    {
        if (emergencyStop.IsActive)
            return new VoiceMicrophoneChange(VoiceMicrophoneOutcome.BlockedByEmergencyStop, ReadState());

        if (approvals.IsApproved(OwnerRequest))
            return new VoiceMicrophoneChange(VoiceMicrophoneOutcome.Unchanged, ReadState());

        // Fail closed by ordering: the approval is created pending (inert), audited, and only then approved. An audit failure
        // leaves the microphone off without needing a compensating write; a failed Approve leaves only an inert pending row.
        var approval = approvals.Create(OwnerRequest);
        Audit(EnabledAction, $"approval={approval.ApprovalId}");
        if (!approvals.Approve(approval.ApprovalId, OwnerActor))
            throw new InvalidOperationException("The voice.microphone approval could not be recorded.");

        return new VoiceMicrophoneChange(VoiceMicrophoneOutcome.Enabled, ReadState());
    }

    private VoiceMicrophoneChange Disable()
    {
        var revoked = approvals.RevokeAll(CapabilityIds.VoiceMicrophone, OwnerActor);
        if (revoked == 0)
            return new VoiceMicrophoneChange(VoiceMicrophoneOutcome.Unchanged, ReadState());

        Audit(DisabledAction, $"revoked={revoked}");
        return new VoiceMicrophoneChange(VoiceMicrophoneOutcome.Disabled, ReadState());
    }

    private VoiceMicrophoneState ReadState()
    {
        var approval = approvals.FindApproved(OwnerRequest);
        return new VoiceMicrophoneState(approval is not null, emergencyStop.IsActive, approval?.CreatedAt);
    }

    private void Audit(string action, string detail) =>
        audit.Write(actor: OwnerActor, action: action, outcome: "ok", capability: CapabilityIds.VoiceMicrophone, detail: detail);
}
