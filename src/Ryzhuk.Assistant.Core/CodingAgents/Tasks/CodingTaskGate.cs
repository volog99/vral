using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Stable error codes of the coding-task service, runner and worker (the task's <c>ErrorCode</c> and API errors).</summary>
internal static class CodingTaskErrors
{
    public const string EmergencyStopActive = "emergency_stop_active";
    public const string AssistantNotRunning = "assistant_not_running";
    public const string AssistantStop = "assistant_stop";
    public const string AssistantPaused = "assistant_paused";
    public const string SafeModeActive = "safe_mode_active";
    public const string CancelledByOwner = "cancelled_by_owner";
    public const string HostShutdown = "host_shutdown";
    public const string Cancelled = "cancelled";
    public const string HostRestarted = "host_restarted";
    public const string HostTamperSuspected = "host_tamper_suspected";
    public const string HashChanged = "hash_changed";
    public const string PlatformUnsupported = "platform_unsupported";
    public const string QueueFull = "queue_full";
    public const string TaskRootUnsafe = "task_root_unsafe";
    public const string AuditUnavailable = "audit_unavailable";
    public const string ApprovalExpired = "approval_expired";
    public const string Timeout = "timeout";
    public const string ProcessStartFailed = "process_start_failed";
    public const string AgentOutputUnparseable = "agent_output_unparseable";
    public const string AgentReportedError = "agent_reported_error";
    public const string PatchEmpty = "patch_empty";
    public const string PathsInvalid = "paths_invalid";
    public const string PatchPathsViolation = "patch_paths_violation";
    public const string RequiredChecksInvalid = "required_checks_invalid";
    public const string WorkOrderIdInvalid = "work_order_id_invalid";
    public const string CheckUnknown = "check_unknown";
    public const string CheckNotSandboxed = "check_not_sandboxed";
    public const string CheckNotLiteral = "check_not_literal";
    public const string CheckNotPassed = "check_not_passed";
    public const string PatchTampered = "patch_tampered";
    public const string PatchMissing = "patch_missing";
    public const string PromotionBlocked = "promotion_blocked";
    public const string TaskNotFound = "task_not_found";
    public const string NotQuarantined = "not_quarantined";
    public const string RunnerFailed = "runner_failed";
    public const string OperationAborted = "operation_aborted";
    public const string RepositoryNotSelf = "repository_not_self";
    public const string SourceRepositoryInvalid = "source_repository_invalid";
    public const string DirectRunUnsupported = "approved_task_required";

    // TASK-011a: the branch commit made after a promotion is approved.
    public const string BranchExists = "branch_exists";
    public const string BaseMissing = "base_missing";
    public const string RepositoryUnavailable = "repository_unavailable";
    public const string CommitTreeMismatch = "commit_tree_mismatch";
    public const string CommitFailed = "commit_failed";

    // TASK-011b: the local merge of rz/<id> into an owner-chosen branch.
    public const string MergeTargetInvalid = "merge_target_invalid";
    public const string MergeTargetCheckedOut = "merge_target_checked_out";
    public const string MergeSourceMoved = "merge_source_moved";
    public const string MergeDriverConfigured = "merge_driver_configured";
    public const string MergeTargetMoved = "merge_target_moved";
    public const string MergeConflict = "merge_conflict";
    public const string MergeTreeChanged = "merge_tree_changed";
    public const string MergeFailed = "merge_failed";
    public const string NotAdopted = "not_adopted";
    public const string MergeNotAllowed = "merge_not_allowed";
    public const string MergeDenied = "merge_denied";

    // PERMREAL1F: the git_commit permission is off (or cannot be read) at a site that moves a ref.
    public const string GitCommitDenied = Policy.GitCommitGate.DeniedCode;
}

/// <summary>
/// The single "may a coding task move forward right now?" decision. The runner asks it before EVERY advancing transition
/// and the service asks it at submit and at approval, so a stop that lands between two phases is honoured at the next edge.
/// </summary>
public interface ICodingTaskGate
{
    /// <summary>Null when open; otherwise the error code that explains why nothing may advance.</summary>
    string? ClosedReason();
}

/// <summary>
/// Closed while the capability emergency stop is engaged, the autonomy mode is <c>emergency_stop</c> (both
/// <c>emergency_stop_active</c>, checked first), the autonomy mode is <c>safe_mode</c> or <c>locked</c> (<c>safe_mode_active</c>),
/// the assistant is paused (<c>assistant_paused</c>), or it is offline or in error
/// (<c>assistant_not_running</c>). Any failure to read the status closes the gate (fail closed).
/// </summary>
public sealed class CodingTaskGate : ICodingTaskGate
{
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly Func<AssistantStatusDto> _readStatus;

    public CodingTaskGate(CapabilityEmergencyStop emergencyStop, Func<AssistantStatusDto> readStatus)
    {
        ArgumentNullException.ThrowIfNull(emergencyStop);
        ArgumentNullException.ThrowIfNull(readStatus);
        _emergencyStop = emergencyStop;
        _readStatus = readStatus;
    }

    public string? ClosedReason()
    {
        if (_emergencyStop.IsActive)
        {
            return CodingTaskErrors.EmergencyStopActive;
        }

        AssistantStatusDto status;
        try
        {
            status = _readStatus();
        }
        catch (Exception)
        {
            // Unknown state is never "running".
            return CodingTaskErrors.AssistantNotRunning;
        }

        if (status.AutonomyMode == AutonomyMode.EmergencyStop)
        {
            return CodingTaskErrors.EmergencyStopActive;
        }

        // TASK-032b: recovery safe mode (and a locked assistant) is read/diagnose only: no coding task may run, merge or promote.
        if (status.AutonomyMode is AutonomyMode.SafeMode or AutonomyMode.Locked)
        {
            return CodingTaskErrors.SafeModeActive;
        }

        // A pause is reversible and keeps approved tasks waiting (the worker holds them back); offline and error are not.
        return status.State switch
        {
            AssistantState.Paused => CodingTaskErrors.AssistantPaused,
            AssistantState.Offline or AssistantState.Error => CodingTaskErrors.AssistantNotRunning,
            _ => null,
        };
    }
}
