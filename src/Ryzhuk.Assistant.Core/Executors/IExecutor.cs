using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// One place where work can be done outside the local model (EXEC1a): the Ryzhuk OS gateway, a coding CLI, a provider API. An executor
/// only does the work; every gate (policy, spend limits, approval, audit, artifact) belongs to <see cref="ExecutionService"/>, so a new
/// executor cannot skip one by forgetting it.
/// </summary>
public interface IExecutor
{
    /// <summary>Stable lowercase id used in audit, panel and approvals.</summary>
    string Id { get; }

    string DisplayName { get; }

    ExecutorKind Kind { get; }

    ExecutorCapabilities Capabilities { get; }

    ExecutorCostModel CostModel { get; }

    /// <summary>The permission of the D8 matrix the policy engine is asked about before this executor runs.</summary>
    string PolicyCapability { get; }

    RiskClass Risk { get; }

    /// <summary>
    /// True when the executor hands the work to a queue that asks the owner itself (a coding task has its own run approval): a
    /// policy "require approval" is then satisfied by that approval and no second one is queued. A deny is never softened.
    /// </summary>
    bool ApprovesItself { get; }

    /// <summary>The one host this executor sends HTTP to through <see cref="IExecutorHttp"/> (SEC1-S3b grant scope); null for executors that never do.</summary>
    string? EgressHost => null;

    /// <summary>Whether the executor can take work now, and if not why. Never throws for an ordinary "no".</summary>
    Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct);

    /// <summary>What one run of this package is expected to cost (0 for a subscription). Checked against the package and the owner's budget first.</summary>
    decimal EstimateCostEur(TaskPackage package);

    /// <summary>A reason code when the package must not be sent to this executor (for instance it contains this executor's key), else null. Runs before any approval is stored.</summary>
    string? RejectPackage(TaskPackage package);

    /// <summary>Does the work. Called only after every gate said yes; never throws for an ordinary failure (returns a failed output).</summary>
    Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct);
}

/// <summary>The policy question asked before an executor runs: production answers it with <c>AssistantService.EvaluateForGate</c> (pause and emergency stop aware).</summary>
public interface IExecutorPolicyGate
{
    /// <summary><paramref name="facts"/> carries the step taint and the trust labels of the arguments (SEC1 Rule of Two); null means none declared.</summary>
    PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null);
}

/// <summary>One JSON POST to a provider. The headers carry the key and exist only for the duration of the call.</summary>
public sealed record ExecutorHttpRequest(Uri Url, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>A provider answer. <see cref="Body"/> is already cut to the size cap.</summary>
public sealed record ExecutorHttpResponse(int StatusCode, string Body);

/// <summary>The only way an API executor touches the network, so tests never do.</summary>
public interface IExecutorHttp
{
    Task<ExecutorHttpResponse> PostJsonAsync(ExecutorHttpRequest request, CancellationToken ct);

    /// <summary>EXEC2c: one GET (a batch status or its results); <see cref="ExecutorHttpRequest.Body"/> is ignored. An implementation that cannot do it refuses.</summary>
    Task<ExecutorHttpResponse> GetAsync(ExecutorHttpRequest request, CancellationToken ct) => throw new NotSupportedException("GET is not supported by this executor transport.");
}

/// <summary>EXEC2c: where a deferred (batch) run is in the provider's queue.</summary>
public enum BatchState
{
    Pending,
    Ended,
    Failed,
}

/// <summary>The provider's answer to "is the batch done?": <see cref="ReasonCode"/> is a closed code (never provider text).</summary>
public sealed record BatchStatus(BatchState State, string ReasonCode);

/// <summary>What submitting a batch gave: the provider's batch id, or a failure code (<see cref="SpendUnknown"/> when the request may have reached the provider).</summary>
public sealed record BatchSubmission(string? BatchRef, string ReasonCode, bool SpendUnknown = false);

/// <summary>
/// EXEC2c: an executor whose provider has a batch API (cheaper, answer within hours). <see cref="ExecutionService"/> uses it for a package
/// flagged <see cref="TaskPackage.Deferrable"/>; the submit, every status check and the result fetch each run under their own single-use
/// egress grant, like a normal run.
/// </summary>
public interface IBatchExecutor : IExecutor
{
    Task<BatchSubmission> SubmitBatchAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct);

    Task<BatchStatus> GetBatchStatusAsync(string batchRef, CancellationToken ct);

    /// <summary>The finished answer of the request <paramref name="runId"/> in an ended batch, at the batch price.</summary>
    Task<ExecutorOutput> GetBatchResultAsync(string batchRef, string runId, CancellationToken ct);
}

/// <summary>What the coding-task queue answered: the new task and its run approval, or an error code.</summary>
public sealed record CodingTaskSubmission(string? TaskId, string? ApprovalId, string? ErrorCode);

/// <summary>The sanctioned way a coding CLI executor starts work: <c>CodingTaskService.Submit</c> (owner run approval, isolated clone, tripwire).</summary>
public interface ICodingTaskSubmitter
{
    CodingTaskSubmission Submit(string prompt, string requestedBy);
}
