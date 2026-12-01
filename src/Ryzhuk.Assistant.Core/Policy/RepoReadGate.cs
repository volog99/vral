using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1C (spec permessi-reali §4.2 row repo_read): the one question every repository-reading site asks, so the capability, the risk
/// class (G0, observation) and the scope (a registered repository, hence always in scope) are defined once. The caller never passes an
/// "already approved" flag: the answer comes from <see cref="IPermissionCheck"/> alone, which audits every denial.
/// </summary>
public static class RepoReadGate
{
    public const string Capability = "repo_read";

    /// <summary>Owner-facing text (plain Italian) for a mission paused because the permission is off.</summary>
    public const string MissionPausedReason = "Il permesso di lettura dei repository e' spento: la missione e' in pausa. Riaccendilo nelle impostazioni e poi riprendi la missione.";

    /// <summary>Engine reason of a permission that is simply switched off (the only case where "turn it back on" is the right instruction).</summary>
    internal const string OffEngineReason = "permesso disattivato per questa capability";

    /// <summary>Fixed owner text for a denied verdict: "off" says to switch it on, any other engine reason (mode, pause, emergency stop, owner rule) says so instead. Never caller text.</summary>
    public static string MissionPauseText(PermissionVerdict verdict) =>
        verdict.Reason == OffEngineReason
            ? MissionPausedReason
            : $"La lettura dei repository e' negata ({PolicyReasonText.Italian(verdict.Reason)}): la missione e' in pausa. Riaccendere il permesso non basta: rimuovi la causa e poi riprendi la missione.";

    /// <summary>Same distinction for the 403 of GET /self-inspection.</summary>
    public static string InspectionForbiddenText(PermissionVerdict verdict) =>
        verdict.Reason == OffEngineReason
            ? "Il permesso di lettura dei repository e' spento: riaccendilo nelle impostazioni per usare l'auto-ispezione."
            : $"La lettura dei repository e' negata ({PolicyReasonText.Italian(verdict.Reason)}): riaccendere il permesso non basta, rimuovi la causa.";

    public static PermissionVerdict Check(IPermissionCheck check, ActionOrigin origin, string action, string correlationId)
    {
        try
        {
            return check.Check(origin, Capability, RiskClass.G0Observation, action, correlationId, inScope: true);
        }
        catch (Exception)
        {
            // Fail closed even if a check implementation throws (PermissionCheck itself never does); the exception text is not copied.
            return new PermissionVerdict(false, "controllo del permesso non riuscito: negato");
        }
    }

    /// <summary>Check for the assistant's own initiative (missions, coding tasks, measurements, internal sinks).</summary>
    public static PermissionVerdict CheckSelfInitiative(IPermissionCheck check, string action, string correlationId) =>
        Check(check, new ActionOrigin { Type = ActionOriginType.SelfInitiative }, action, correlationId);
}
