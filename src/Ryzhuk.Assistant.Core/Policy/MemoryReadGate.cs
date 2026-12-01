using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1D (spec permessi-reali §4.2 row memory_read): the one question every site that returns memory text or lists asks, so the
/// capability, the risk class (G0, observation) and the scope (the working memory, always in scope) are defined once. The caller never
/// passes an "already approved" flag: the answer comes from <see cref="IPermissionCheck"/> alone, which audits every denial (ids and
/// the action name only, never memory text).
/// </summary>
public static class MemoryReadGate
{
    public const string Capability = "memory_read";

    /// <summary>Owner-facing text (plain Italian) when the permission is simply switched off.</summary>
    public const string OffText = "Il permesso di lettura della memoria è spento: riaccendilo nelle impostazioni per consultare la memoria.";

    /// <summary>Fixed owner text for a denied verdict: "off" says to switch it on, any other engine reason (mode, pause, emergency stop, owner rule) says so instead. Never caller text.</summary>
    public static string DeniedText(PermissionVerdict verdict) =>
        verdict.Reason == RepoReadGate.OffEngineReason
            ? OffText
            : $"La lettura della memoria è negata ({PolicyReasonText.Italian(verdict.Reason)}): riaccendere il permesso non basta, rimuovi la causa.";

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

    /// <summary>Check for the assistant's own initiative (the chat building a prompt, internal explanations).</summary>
    public static PermissionVerdict CheckSelfInitiative(IPermissionCheck check, string action, string correlationId) =>
        Check(check, new ActionOrigin { Type = ActionOriginType.SelfInitiative }, action, correlationId);
}
