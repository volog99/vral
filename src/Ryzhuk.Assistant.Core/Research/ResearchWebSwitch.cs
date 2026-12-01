using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>What the owner's switch shows: the owner approval of <c>research.web</c> and the emergency stop that overrides it.</summary>
/// <param name="Enabled">The owner's approval is active (the fetcher still refuses while <paramref name="EmergencyStop"/> is on).</param>
public sealed record ResearchWebState(bool Enabled, bool EmergencyStop, DateTimeOffset? EnabledAt);

public enum ResearchWebOutcome
{
    /// <summary>Nothing to do: already in the requested state.</summary>
    Unchanged,
    Enabled,
    Disabled,

    /// <summary>Turning on is refused while the emergency stop is engaged; nothing was created.</summary>
    BlockedByEmergencyStop,
}

public sealed record ResearchWebChange(ResearchWebOutcome Outcome, ResearchWebState State);

/// <summary>
/// The owner's on/off switch of the <c>research.web</c> capability (TASK-045c slice 1; RFC-025 §6: born off, turned on from the panel).
/// "On" is one owner approval for exactly the request <see cref="SafeWebFetcher"/> evaluates (<see cref="RequestFor"/> is the single
/// source of that request), so the switch and the fetcher cannot diverge; "off" revokes every approval of the capability, whatever its
/// actor. The caller must have verified the owner origin. Each real change is audited once (ids and counts only); a no-op writes nothing.
/// Turning on is refused under the emergency stop, turning off never is.
/// </summary>
public sealed class ResearchWebSwitch(ICapabilityApprovalStore approvals, CapabilityEmergencyStop emergencyStop, AuditLedger audit)
{
    /// <summary>Actor label of an owner command (<c>AssistantService.ActorLabelFor</c>): the only actor the switch approves.</summary>
    public const string OwnerActor = "owner";

    public const string EnabledAction = "capability.research_web.enabled";
    public const string DisabledAction = "capability.research_web.disabled";

    /// <summary>The research.web request of <paramref name="actor"/>, exactly as the fetcher builds it.</summary>
    public static CapabilityRequest RequestFor(string actor) => new(CapabilityIds.ResearchWeb, actor, SafeWebFetcher.ApprovalReason);

    /// <summary>The request of an owner run: the one the switch approves.</summary>
    public static CapabilityRequest OwnerRequest { get; } = RequestFor(OwnerActor);

    private readonly Lock _gate = new();

    public ResearchWebState GetState()
    {
        lock (_gate) return ReadState();
    }

    public ResearchWebChange Set(bool enabled)
    {
        lock (_gate)
        {
            return enabled ? Enable() : Disable();
        }
    }

    private ResearchWebChange Enable()
    {
        if (emergencyStop.IsActive)
            return new ResearchWebChange(ResearchWebOutcome.BlockedByEmergencyStop, ReadState());

        if (approvals.IsApproved(OwnerRequest))
            return new ResearchWebChange(ResearchWebOutcome.Unchanged, ReadState());

        // Fail closed by ordering: the approval is created pending (inert), audited, and only then approved. An audit failure
        // leaves research off without needing a compensating write; a failed Approve leaves only an inert pending row.
        var approval = approvals.Create(OwnerRequest);
        Audit(EnabledAction, $"approval={approval.ApprovalId}");
        if (!approvals.Approve(approval.ApprovalId, OwnerActor))
            throw new InvalidOperationException("The research.web approval could not be recorded.");

        return new ResearchWebChange(ResearchWebOutcome.Enabled, ReadState());
    }

    private ResearchWebChange Disable()
    {
        var revoked = approvals.RevokeAll(CapabilityIds.ResearchWeb, OwnerActor);
        if (revoked == 0)
            return new ResearchWebChange(ResearchWebOutcome.Unchanged, ReadState());

        Audit(DisabledAction, $"revoked={revoked}");
        return new ResearchWebChange(ResearchWebOutcome.Disabled, ReadState());
    }

    private ResearchWebState ReadState()
    {
        var approval = approvals.FindApproved(OwnerRequest);
        return new ResearchWebState(approval is not null, emergencyStop.IsActive, approval?.CreatedAt);
    }

    private void Audit(string action, string detail) =>
        audit.Write(actor: OwnerActor, action: action, outcome: "ok", capability: CapabilityIds.ResearchWeb, detail: detail);
}
