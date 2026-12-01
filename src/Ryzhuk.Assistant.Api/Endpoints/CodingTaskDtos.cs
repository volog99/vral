using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;

namespace Ryzhuk.Assistant.Api.Endpoints;

/// <summary>
/// Owner-facing views of a coding task. NEITHER view ever carries the prompt (it can hold anything the owner typed): only its
/// length and the first characters of the approved resource hash, enough to correlate with the approval. Property names are
/// snake_case through the host JSON options; <see cref="Status"/> is a snake_case string through the enum converter.
/// <c>ContractStatus</c> (TASK-010) is the <c>ryzhuk.development.result</c> status of the task (<c>awaiting_approval</c> is the alias of
/// <c>quarantined</c> and <c>promotion_pending</c>), null while the task has no result yet; <see cref="Status"/> keeps its values.
/// </summary>
internal sealed record CodingTaskSummaryDto(
    string Id,
    CodingTaskStatus Status,
    string? ErrorCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    long? DurationMs,
    decimal? EstimatedCostUsd,
    int? FilesChanged,
    int PromptLength,
    string ResourceHashPrefix,
    string? RunApprovalId,
    string? PromotionApprovalId,
    IReadOnlyList<string> SensitiveFlags,
    bool PromotionBlocked,
    DevelopmentResultStatus? ContractStatus,
    string? CommitBranch,
    string? CommitSha,
    string MergeState,
    string? MergeTarget,
    string? MergeCommitSha,
    IReadOnlyList<string> MergeConflictPaths,
    string? MergeApprovalId,
    string? MergeError,
    IReadOnlyList<PriorFailure> PriorFailures);

internal sealed record CodingTaskLimitsDto(
    double TimeoutSeconds,
    int MaxTurns,
    decimal? MaxBudgetUsd,
    long MaxPatchBytes,
    int MaxFilesChanged,
    bool AllowBuildTest);

/// <summary>
/// The summary plus what the detail page needs. <see cref="ResultExcerpt"/> is untrusted agent text (redacted by the runner).
/// <see cref="Result"/> is the <c>ryzhuk.development.result</c> 1.1 document (null until the task has a result); its evidence hashes
/// are recomputable from <see cref="Checks"/>, <see cref="TripwireFindings"/> and the patch served by <c>/coding-tasks/{id}/patch</c>
/// (see <see cref="CodingTaskResultBuilder"/>). <c>CommitBranch</c>/<c>CommitSha</c> (TASK-011a) name the branch <c>rz/&lt;id&gt;</c> and its
/// commit that the adoption created in the source repository (null otherwise); both views carry them. <c>WorkOrderId</c> (TASK-012) is the
/// WorkOrder the task was submitted for (null when not linked); the detail view carries it. <c>Merge*</c> (TASK-011b) describe the local merge of
/// the adopted branch: <c>MergeState</c> is none, pending_approval, merged, merge_conflict or failed; the conflict paths are relative file names
/// only; both views carry the state, the target branch name, the merge commit and the conflict paths, the detail view also the merge approval
/// id and the error code of a failed merge. <c>PriorFailures</c> (TASK-016) are the failures remembered for the task's repository when it was
/// created (newest first, at most 5; code, redacted message, attempts, status, last seen), empty when there were none; both views carry them.
/// </summary>
internal sealed record CodingTaskDetailDto(
    string Id,
    CodingTaskStatus Status,
    string? ErrorCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    long? DurationMs,
    decimal? EstimatedCostUsd,
    int? FilesChanged,
    int PromptLength,
    string ResourceHashPrefix,
    string? RunApprovalId,
    string? PromotionApprovalId,
    IReadOnlyList<string> SensitiveFlags,
    bool PromotionBlocked,
    DevelopmentResultStatus? ContractStatus,
    string RepositoryId,
    string BaseSha,
    string Provider,
    CodingTaskLimitsDto Limits,
    string? PatchSha256,
    long? PatchBytes,
    int? ExitCode,
    long? InputTokens,
    long? OutputTokens,
    int? NumTurns,
    string? ResultExcerpt,
    string? TripwireFindings,
    IReadOnlyList<string>? AllowedPaths,
    IReadOnlyList<string>? ForbiddenPaths,
    IReadOnlyList<string>? RequiredChecks,
    IReadOnlyList<CodingTaskCheckResult>? Checks,
    DevelopmentResult? Result,
    string? CommitBranch,
    string? CommitSha,
    string? WorkOrderId,
    string MergeState,
    string? MergeTarget,
    string? MergeCommitSha,
    IReadOnlyList<string> MergeConflictPaths,
    string? MergeApprovalId,
    string? MergeError,
    IReadOnlyList<PriorFailure> PriorFailures);

internal static class CodingTaskDtos
{
    private const int HashPrefixLength = 12;

    public static CodingTaskSummaryDto Summary(CodingTaskRecord task) => new(
        task.Id,
        task.Status,
        task.ErrorCode,
        task.CreatedAt,
        task.UpdatedAt,
        DurationMs(task),
        task.EstimatedCostUsd,
        task.FilesChanged,
        task.Prompt.Length,
        HashPrefix(task),
        task.RunApprovalId,
        task.PromotionApprovalId,
        task.SensitiveFlags,
        task.PromotionBlocked,
        CodingTaskResultBuilder.ContractStatus(task.Status),
        task.CommitBranch,
        task.CommitSha,
        MergeState(task),
        task.Merge?.Target,
        task.Merge?.CommitSha,
        task.Merge?.ConflictPaths ?? [],
        task.Merge?.ApprovalId,
        task.Merge?.Error,
        task.PriorFailures ?? []);

    public static CodingTaskDetailDto Detail(CodingTaskRecord task)
    {
        var result = CodingTaskResultBuilder.Build(task);
        return Detail(task, result);
    }

    private static CodingTaskDetailDto Detail(CodingTaskRecord task, DevelopmentResult? result) => new(
        task.Id,
        task.Status,
        task.ErrorCode,
        task.CreatedAt,
        task.UpdatedAt,
        DurationMs(task),
        task.EstimatedCostUsd,
        task.FilesChanged,
        task.Prompt.Length,
        HashPrefix(task),
        task.RunApprovalId,
        task.PromotionApprovalId,
        task.SensitiveFlags,
        task.PromotionBlocked,
        result?.Status,
        task.RepositoryId,
        task.BaseSha,
        ProviderName(task.Provider),
        new CodingTaskLimitsDto(
            task.Limits.Timeout.TotalSeconds,
            task.Limits.MaxTurns,
            task.Limits.MaxBudgetUsd,
            task.Limits.MaxPatchBytes,
            task.Limits.MaxFilesChanged,
            task.Limits.AllowBuildTest),
        task.PatchSha256,
        task.PatchBytes,
        task.ExitCode,
        task.InputTokens,
        task.OutputTokens,
        task.NumTurns,
        task.ResultExcerpt,
        task.TripwireFindings,
        task.AllowedPaths,
        task.ForbiddenPaths,
        task.RequiredChecks,
        task.Checks,
        result,
        task.CommitBranch,
        task.CommitSha,
        task.WorkOrderId,
        MergeState(task),
        task.Merge?.Target,
        task.Merge?.CommitSha,
        task.Merge?.ConflictPaths ?? [],
        task.Merge?.ApprovalId,
        task.Merge?.Error,
        task.PriorFailures ?? []);

    private static string MergeState(CodingTaskRecord task) => task.Merge?.State ?? CodingTaskMergeStates.None;

    private static long? DurationMs(CodingTaskRecord task) =>
        task.Duration is { } duration ? (long)duration.TotalMilliseconds : null;

    private static string HashPrefix(CodingTaskRecord task) =>
        task.ResourceHash.Length <= HashPrefixLength ? task.ResourceHash : task.ResourceHash[..HashPrefixLength];

    private static string ProviderName(Ryzhuk.Assistant.Core.CodingAgents.CodingAgentProvider provider) =>
        System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(provider.ToString());
}
