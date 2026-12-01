using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// Lifecycle of a self-improvement experiment (TASK-017, AS-8): a coding task that targets the assistant's OWN repository is measured
/// before and after. The allowed edges live in <see cref="ExperimentTransitions"/>. Serialized as snake_case strings.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExperimentStatus>))]
public enum ExperimentStatus
{
    [JsonStringEnumMemberName("sandbox")]
    Sandbox,

    [JsonStringEnumMemberName("measured")]
    Measured,

    [JsonStringEnumMemberName("promoted")]
    Promoted,

    [JsonStringEnumMemberName("rolled_back")]
    RolledBack,
}

/// <summary>
/// The state machine of an experiment: sandbox, measured, promoted, rolled back, one way only. Self-loops and backward moves are
/// rejected. <c>Promoted</c> and <c>RolledBack</c> are reached only by the owner-approved actions of TASK-018 (a local merge
/// commit on the target branch, and a NEW revert commit on top of it); <c>RolledBack</c> is final.
/// </summary>
public static class ExperimentTransitions
{
    public static bool IsAllowed(ExperimentStatus from, ExperimentStatus to) => (from, to) switch
    {
        (ExperimentStatus.Sandbox, ExperimentStatus.Measured) => true,
        (ExperimentStatus.Measured, ExperimentStatus.Promoted) => true,
        (ExperimentStatus.Promoted, ExperimentStatus.RolledBack) => true,
        _ => false,
    };
}

/// <summary>The wire form of <see cref="ExperimentStatus"/> (the column value and the API value).</summary>
public static class ExperimentStatuses
{
    public static string ToWire(ExperimentStatus status) => status switch
    {
        ExperimentStatus.Sandbox => "sandbox",
        ExperimentStatus.Measured => "measured",
        ExperimentStatus.Promoted => "promoted",
        ExperimentStatus.RolledBack => "rolled_back",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static bool TryParse(string? wire, out ExperimentStatus status)
    {
        switch (wire)
        {
            case "sandbox":
                status = ExperimentStatus.Sandbox;
                return true;
            case "measured":
                status = ExperimentStatus.Measured;
                return true;
            case "promoted":
                status = ExperimentStatus.Promoted;
                return true;
            case "rolled_back":
                status = ExperimentStatus.RolledBack;
                return true;
            default:
                status = default;
                return false;
        }
    }
}

/// <summary>
/// Fixed, value-free codes of the experiment service (API errors and the stored <c>error_code</c>). None of them ever carries
/// a prompt, an output text, a path or a commit-message.
/// </summary>
public static class ExperimentErrors
{
    public const string TaskNotFound = "experiment_task_not_found";
    public const string NotOwnRepository = "experiment_not_own_repository";
    public const string TaskNotReady = "experiment_task_not_ready";
    public const string Exists = "experiment_exists";
    public const string NotFound = "experiment_not_found";
    public const string TransitionInvalid = "experiment_transition_invalid";
    public const string Busy = "experiment_busy";

    /// <summary>Stored while a measurement is running (the durable single-flight marker); replaced when it ends.</summary>
    public const string Measuring = "experiment_measuring";

    public const string MeasureFailed = "experiment_measure_failed";
    public const string Interrupted = "experiment_interrupted";

    // TASK-018: promotion and rollback. The merge refusals reuse the codes of the coding-task merge (merge_target_invalid,
    // merge_target_checked_out, merge_source_moved, merge_conflict, merge_driver_configured, merge_failed, hash_changed, ...).

    /// <summary>The verdict does not say the experiment is promotion-eligible (security is non-compensable: there is no override).</summary>
    public const string NotEligible = "experiment_not_eligible";

    /// <summary>The revert of the promoted merge conflicts with a later change of the target branch.</summary>
    public const string RollbackConflict = "rollback_conflict";

    /// <summary>PERMREAL1F: the <c>git_commit</c> permission denied the forward merge of the promotion (the rollback never asks it, D5).</summary>
    public const string GitCommitDenied = Core.Policy.GitCommitGate.DeniedCode;

    public const string PromoteFailed = "promote_failed";
    public const string RollbackFailed = "rollback_failed";

    /// <summary>
    /// The approved action moved the ref but the store could not record it (or a restart could not tell). The new commit is kept and
    /// further promotion / rollback requests are refused with this code until the owner has looked at the repository.
    /// </summary>
    public const string PromoteUnrecorded = "promote_unrecorded";

    public const string RollbackUnrecorded = "rollback_unrecorded";
    public const string PromoteDenied = "promote_denied";
    public const string PromoteExpired = "promote_expired";
    public const string RollbackDenied = "rollback_denied";
    public const string RollbackExpired = "rollback_expired";

    /// <summary>The state the approval was bound to is no longer there (the experiment moved, or the verdict is not the approved one).</summary>
    public const string StateChanged = "experiment_state_changed";

    /// <summary>The only reasons a closed coding-task gate can be reported with (they are returned to the caller as they are).</summary>
    public static IReadOnlySet<string> GateCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "emergency_stop_active",
        "assistant_paused",
        "safe_mode_active",
        "assistant_not_running",
        "platform_unsupported",
    };

    /// <summary>
    /// A closed gate's reason as a fixed code. A reason outside <see cref="GateCodes"/> is still a refusal (the gate IS closed), but
    /// its text is never passed on: it becomes <c>assistant_not_running</c>.
    /// </summary>
    public static string FromGate(string reason) => GateCodes.Contains(reason) ? reason : "assistant_not_running";
}

/// <summary>The two sides of a before/after measurement.</summary>
public enum ExperimentSide
{
    /// <summary>The task's approved base commit, in <c>main</c>'s history.</summary>
    Base,

    /// <summary>The commit the promotion of the task created on its own branch.</summary>
    Candidate,
}

/// <summary>Outcome of one gate check (a required check of the task) on one side.</summary>
public sealed record ExperimentGateCheck(string CheckId, string Status, int? ExitCode, long DurationMs);

/// <summary>The wire values of <see cref="ExperimentBenchmark.Status"/> (the self-assessment statuses, snake_case).</summary>
public static class ExperimentBenchmarkStatuses
{
    public const string Pass = "pass";
    public const string Fail = "fail";
    public const string Blocked = "blocked";
    public const string NotTested = "not_tested";
    public const string Inconclusive = "inconclusive";
    public const string Regression = "regression";

    /// <summary>Maps a self-assessment status name in any casing or separator style; null for an unknown name (never "pass").</summary>
    public static string? Normalize(string? name) =>
        name?.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant() switch
        {
            "pass" => Pass,
            "fail" => Fail,
            "blocked" => Blocked,
            "nottested" => NotTested,
            "inconclusive" => Inconclusive,
            "regression" => Regression,
            _ => null,
        };
}

/// <summary>One self-assessment benchmark on one side. <c>Category</c> is null when the benchmark definition carries none.</summary>
public sealed record ExperimentBenchmark(string Id, string? Category, string Status, string? MetricName, double? MetricValue, string? Unit);

/// <summary>
/// What one side produced: the gate (the task's required checks) and the benchmarks. Never an output text. <c>Harness</c> (one of
/// <see cref="ExperimentHarnessStates"/>) says whether the commit changes the measuring harness (see <see cref="ExperimentHarnessPaths"/>);
/// only the candidate side is assessed, so it is null on the base side. Null or unknown is never read as "unchanged".
/// </summary>
public sealed record ExperimentMeasurement(IReadOnlyList<ExperimentGateCheck> Gate, IReadOnlyList<ExperimentBenchmark> Benchmarks, string? Harness = null);

/// <summary>The wire values of <see cref="ExperimentMeasurement.Harness"/>.</summary>
public static class ExperimentHarnessStates
{
    /// <summary>The diff of the candidate against its base touches no harness path.</summary>
    public const string Unchanged = "unchanged";

    /// <summary>The diff touches at least one harness path (the candidate could be grading itself).</summary>
    public const string Modified = "modified";

    /// <summary>The diff could not be computed (fail closed: treated like a modification).</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>The stored before/after measurement of an experiment (written once, with the verdict).</summary>
public sealed record ExperimentMeasurementPair(ExperimentMeasurement Before, ExperimentMeasurement After);

/// <summary>
/// One experiment. <c>CodingTaskId</c> is unique (one experiment per task). <c>BaseCommit</c> is the task's approved base,
/// <c>CandidateCommit</c> the commit its promotion created. <c>Measurement</c> and <c>Verdict</c> are written once, by the
/// <c>Sandbox -&gt; Measured</c> move, together with <c>MeasuredAt</c>.
/// </summary>
public sealed record ExperimentRecord(
    string Id,
    string CodingTaskId,
    string RepositoryId,
    string BaseCommit,
    string CandidateCommit,
    ExperimentStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? MeasuredAt = null,
    ExperimentMeasurementPair? Measurement = null,
    ExperimentVerdict? Verdict = null,
    string? ErrorCode = null)
{
    /// <summary>The state of the owner-approved promotion and rollback (TASK-018); <see cref="ExperimentPromotion.None"/> until one is requested.</summary>
    public ExperimentPromotion Promotion { get; init; } = ExperimentPromotion.None;
}

/// <summary>The wire values of <see cref="ExperimentPromotion.State"/>.</summary>
public static class ExperimentPromotionStates
{
    /// <summary>Nothing is pending. <see cref="ExperimentPromotion.ErrorCode"/> may say why the last request was denied or expired.</summary>
    public const string None = "none";

    /// <summary>A promotion approval is waiting for the owner (the experiment is <c>Measured</c>).</summary>
    public const string PendingApproval = "pending_approval";

    /// <summary>The approved promotion was not executed; the experiment stays <c>Measured</c> and no ref changed.</summary>
    public const string PromoteFailed = "promote_failed";

    /// <summary>A rollback approval is waiting for the owner (the experiment is <c>Promoted</c>).</summary>
    public const string RollbackPendingApproval = "rollback_pending_approval";

    /// <summary>The approved rollback was not executed; the experiment stays <c>Promoted</c> and no ref changed.</summary>
    public const string RollbackFailed = "rollback_failed";

    /// <summary>
    /// The approved promotion moved the target ref, but the experiment could not record it (<see cref="ExperimentPromotion.PromotedCommit"/>
    /// is the commit when it is known). The experiment stays <c>Measured</c>; it is never promoted again.
    /// </summary>
    public const string PromoteUnrecorded = "promote_unrecorded";

    /// <summary>The approved rollback moved the target ref, but the experiment could not record it. The experiment stays <c>Promoted</c>.</summary>
    public const string RollbackUnrecorded = "rollback_unrecorded";

    public static bool IsPending(string state) => state is PendingApproval or RollbackPendingApproval;

    /// <summary>The ref may have moved without a record: the experiment accepts no further promotion or rollback request.</summary>
    public static bool IsUnrecorded(string state) => state is PromoteUnrecorded or RollbackUnrecorded;
}

/// <summary>
/// The promotion / rollback bookkeeping of an experiment (TASK-018). <c>Target</c> is the local branch, <c>TargetSha</c> the commit
/// it pointed to when the pending approval was requested (the head for a rollback) and <c>TreeId</c> the tree the action would
/// produce (the merged tree, or the revert tree); the three are bound into the approval hash. <c>PromotedCommit</c> is the merge
/// commit the approved promotion created, <c>RollbackCommit</c> the revert commit the approved rollback created.
/// </summary>
public sealed record ExperimentPromotion(
    string State = ExperimentPromotionStates.None,
    string? ApprovalId = null,
    string? Target = null,
    string? TargetSha = null,
    string? TreeId = null,
    string? PromotedCommit = null,
    string? RollbackCommit = null,
    string? ErrorCode = null)
{
    public static ExperimentPromotion None { get; } = new();
}

/// <summary>Experiment ids: <c>exp-</c> plus 12 lowercase hex characters.</summary>
public static partial class ExperimentIds
{
    private const string Prefix = "exp-";
    private const int HexLength = 12;

    public static string New() => Prefix + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(HexLength / 2));

    public static bool IsValid([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? id) => id is not null && IdPattern().IsMatch(id);

    // '\z', not '$': '$' also matches before a trailing newline.
    [GeneratedRegex(@"^exp-[0-9a-f]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}

/// <summary>Where the experiment is configured (TASK-017).</summary>
public sealed record SelfImprovementOptions
{
    public const string SelfAssessmentCheckIdVariable = "RYZHUK_ASSISTANT_SELF_ASSESSMENT_CHECK";

    /// <summary>
    /// The id of the allowlisted, sandboxed check of the repository whose output tail is a self-assessment report (compact JSON, last
    /// line). The report is produced by running that check on a clone of EACH commit, never in this process (which would measure the
    /// running binary, not the candidate). Null: no benchmarks are measured, so no experiment can become promotion-eligible.
    /// </summary>
    public string? SelfAssessmentCheckId { get; init; }

    public static SelfImprovementOptions FromEnvironment()
    {
        var value = Environment.GetEnvironmentVariable(SelfAssessmentCheckIdVariable);
        return new SelfImprovementOptions
        {
            SelfAssessmentCheckId = ExperimentBenchmarkReport.IsValidId(value) ? value : null,
        };
    }
}
