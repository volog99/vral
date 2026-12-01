using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1E2 (spec permessi-reali 4.2 row memory_delete): the one question every "forget" of the working memory asks. Forgetting is archiving
/// (DEC-042 D6: nothing is ever deleted), so the check covers the archive and the snapshot that comes with it. Risk class G2 (a removal from the
/// active memory), scope always in scope (D7: no "locked" record concept exists yet). Same shape as <see cref="MemoryWriteGate"/>: the answer comes
/// from <see cref="IPermissionCheck"/> alone, which audits every denial with ids and the action name, never memory text.
/// </summary>
public static class MemoryDeleteGate
{
    public const string Capability = "memory_delete";

    /// <summary>Owner-facing text (plain Italian) when the permission is simply switched off.</summary>
    public const string OffText = "Il permesso di cancellare dalla memoria è spento: riaccendilo in Permessi per dimenticare un ricordo.";

    /// <summary>Fixed owner text for a denied verdict: "off" says to switch it on, any other engine reason (mode, pause, emergency stop) says so instead. Never caller text.</summary>
    public static string DeniedText(PermissionVerdict verdict) =>
        verdict.Reason == RepoReadGate.OffEngineReason
            ? OffText
            : $"Dimenticare un ricordo è negato ({PolicyReasonText.Italian(verdict.Reason)}): riaccendere il permesso non basta, rimuovi la causa.";

    public static PermissionVerdict Check(IPermissionCheck check, ActionOrigin origin, string action, string correlationId)
    {
        try
        {
            return check.Check(origin, Capability, RiskClass.G2ReversibleExperiment, action, correlationId, inScope: true);
        }
        catch (Exception)
        {
            // Fail closed even if a check implementation throws (PermissionCheck itself never does); the exception text is not copied.
            return new PermissionVerdict(false, "controllo del permesso non riuscito: negato");
        }
    }
}
