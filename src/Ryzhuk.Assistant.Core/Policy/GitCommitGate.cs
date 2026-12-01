using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// PERMREAL1F (spec permessi-reali 4.2 row git_commit): the one question every site that moves a branch ref asks (the approved patch commit of a coding task, its
/// recheck right before the ref moves, the forward merge of a coding task or an experiment promotion, the mission delivery), so the capability, the risk class (G2,
/// a reversible change of a repository) and the scope are defined once. The scope is always declared in scope (D7: no protected-branch concept exists in code, the
/// catalog scope "unprotected_branches" is not evaluated here). The answer comes from <see cref="IPermissionCheck"/> alone (no "already approved" flag from the
/// caller), which audits every denial. The rollback of an approved merge does NOT ask (D5).
/// </summary>
public static class GitCommitGate
{
    public const string Capability = "git_commit";

    /// <summary>The fixed code a site records when the permission denied the ref move (never caller text).</summary>
    public const string DeniedCode = "git_commit_denied";

    /// <summary>Owner-facing text (plain Italian) when the permission is simply switched off.</summary>
    public const string OffText = "Il permesso di commit in git è spento: riaccendilo in Permessi per far salvare modifiche ai repository.";

    /// <summary>Fixed owner text for a denied verdict: "off" says to switch it on, any other engine reason (mode, pause, emergency stop) says so instead. Never caller text.</summary>
    public static string DeniedText(PermissionVerdict verdict) =>
        verdict.Reason == RepoReadGate.OffEngineReason
            ? OffText
            : $"Il commit in git è negato ({PolicyReasonText.Italian(verdict.Reason)}): riaccendere il permesso non basta, rimuovi la causa.";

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

    /// <summary>Check for the assistant's own initiative (coding tasks, experiments, missions).</summary>
    public static PermissionVerdict CheckSelfInitiative(IPermissionCheck check, string action, string correlationId) =>
        Check(check, new ActionOrigin { Type = ActionOriginType.SelfInitiative }, action, correlationId);

    /// <summary>The fixed denial code when the permission denies, else null: the shape of the closed-reason functions the merger and the committer take.</summary>
    public static string? DeniedCodeOrNull(IPermissionCheck check, string action, string correlationId) =>
        CheckSelfInitiative(check, action, correlationId).Allowed ? null : DeniedCode;
}
