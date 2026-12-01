namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Seam between a provider adapter and the trusted, approval-backed runner that owns the isolated clone,
/// the Job Object and the pinned executable launch. Without an implementation the adapter stays
/// fail-closed (<c>approved_worktree_runner_not_configured</c>).
/// </summary>
public interface ICodingTaskRunner
{
    Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken);
}
