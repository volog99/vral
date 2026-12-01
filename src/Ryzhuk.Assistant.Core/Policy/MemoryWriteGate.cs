using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1E (spec permessi-reali 4.2 row memory_write): the one question every write of the working memory asks, so the capability,
/// the risk class (G1, a change of the assistant's own state) and the scope (the working memory, always in scope) are defined once.
/// Same shape as <see cref="MemoryReadGate"/>: the answer comes from <see cref="IPermissionCheck"/> alone (no "already approved" flag
/// from the caller), which audits every denial with ids and the action name, never memory text.
/// </summary>
public static class MemoryWriteGate
{
    public const string Capability = "memory_write";

    /// <summary>Owner-facing text (plain Italian) when the permission is simply switched off.</summary>
    public const string OffText = "Il permesso di scrittura in memoria è spento: riaccendilo in Permessi per modificare la memoria.";

    /// <summary>D6 (owner decision 2026-11-27): the exact sentence of the once-per-conversation chat notice when learning stops because the permission is off.</summary>
    public const string LearningOffNotice = "Non sto imparando da questa conversazione perché il permesso “Scrivere in memoria” è spento. Puoi riaccenderlo in Permessi.";

    /// <summary>Fixed owner text for a denied verdict: "off" says to switch it on, any other engine reason (mode, pause, emergency stop) says so instead. Never caller text.</summary>
    public static string DeniedText(PermissionVerdict verdict) =>
        verdict.Reason == RepoReadGate.OffEngineReason
            ? OffText
            : $"La scrittura in memoria è negata ({PolicyReasonText.Italian(verdict.Reason)}): riaccendere il permesso non basta, rimuovi la causa.";

    /// <summary>The chat notice when learning stops: the exact D6 sentence for "off", a fixed sentence naming the reason for a mode or pause.</summary>
    public static string LearningNotice(PermissionVerdict verdict) =>
        verdict.Reason == RepoReadGate.OffEngineReason
            ? LearningOffNotice
            : $"Non sto imparando da questa conversazione perché la scrittura in memoria è negata ({PolicyReasonText.Italian(verdict.Reason)}).";

    public static PermissionVerdict Check(IPermissionCheck check, ActionOrigin origin, string action, string correlationId)
    {
        try
        {
            return check.Check(origin, Capability, RiskClass.G1SafeOptimization, action, correlationId, inScope: true);
        }
        catch (Exception)
        {
            // Fail closed even if a check implementation throws (PermissionCheck itself never does); the exception text is not copied.
            return new PermissionVerdict(false, "controllo del permesso non riuscito: negato");
        }
    }

    /// <summary>Check for a write the assistant makes on its own initiative (a request or experiment lesson recorded by a sink).</summary>
    public static PermissionVerdict CheckSelfInitiative(IPermissionCheck check, string action, string correlationId) =>
        Check(check, new ActionOrigin { Type = ActionOriginType.SelfInitiative }, action, correlationId);
}
