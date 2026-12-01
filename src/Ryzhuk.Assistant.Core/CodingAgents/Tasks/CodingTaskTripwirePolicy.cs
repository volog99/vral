namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// What a tripwire finding means for the finished run (TASK-003c spec §8 #17). The tripwire only DETECTS; this policy is the
/// one place that turns a finding into a consequence, and an id it does not know is the strictest tier.
/// </summary>
public static class CodingTaskTripwirePolicy
{
    public enum Tier
    {
        /// <summary>The host's own security configuration changed: the patch is discarded, the clone deleted, the task fails.</summary>
        HardStop,

        /// <summary>The run may have touched state the owner must look at: the patch is kept but can never be promoted.</summary>
        OwnerReview,

        /// <summary>Normal churn (for example <c>.claude.json</c> bookkeeping): recorded in the audit only.</summary>
        LogOnly,
    }

    public static Tier TierOf(string finding) => finding switch
    {
        CodingTaskTripwire.SourceRepoChanged or CodingTaskTripwire.ApprovalsChanged => Tier.OwnerReview,
        CodingTaskTripwire.ClaudeJsonChanged or CodingTaskTripwire.ScheduledTasksUnreadable => Tier.LogOnly,
        // The patch touches paths outside the task's allowed/forbidden scope (TASK-008): the owner inspects it, it never ships.
        _ when CodingTaskPathScope.IsFinding(finding) => Tier.OwnerReview,
        // A required check that did not pass (TASK-009): same tier, the patch is kept but never promoted.
        _ when CodingTaskCheckFindings.IsFinding(finding) => Tier.OwnerReview,
        // Includes owner_token/claude_settings/claude_json_security/startup/scheduled_tasks and any finding added later.
        _ => Tier.HardStop,
    };
}
