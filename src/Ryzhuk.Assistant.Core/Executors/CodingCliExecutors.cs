using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// A coding CLI as an executor. It never starts a process: it submits the package to the coding-task queue
/// (<see cref="ICodingTaskSubmitter"/>), which owns the owner's run approval, the isolated clone, the sandboxed invocation and the
/// tripwire. Availability is the adapter's honest status (installed on the PATH and signed in), cached for a short time so a panel
/// refresh does not start the binary every time. A CLI without a submitter is never offered.
/// </summary>
public abstract class CodingCliExecutor(
    ICodingAgentProviderAdapter adapter, ICodingTaskSubmitter? submitter, TimeProvider time, ExecutorOptions options) : IExecutor
{
    private readonly Lock _cacheLock = new();
    private ExecutorAvailability? _cached;
    private DateTimeOffset _cachedAt;

    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    protected abstract string CliName { get; }

    public ExecutorKind Kind => ExecutorKind.CodingCli;

    /// <summary>Code only: the coding-task runner writes in an isolated clone; there is no read-only review mode, so a review must not be routed here.</summary>
    public virtual ExecutorCapabilities Capabilities => ExecutorCapabilities.Code;

    public ExecutorCostModel CostModel => ExecutorCostModel.Subscription;

    public string PolicyCapability => "repo_write";

    public RiskClass Risk => RiskClass.G3ControlledChange;

    public bool ApprovesItself => true;

    public async Task<ExecutorAvailability> GetAvailabilityAsync(CancellationToken ct)
    {
        var installed = await ProbeAsync(ct).ConfigureAwait(false);
        return installed.IsAvailable && submitter is null
            ? ExecutorAvailability.No($"runner sandbox per {CliName} non ancora collegato")
            : installed;
    }

    public decimal EstimateCostEur(TaskPackage package) => 0m;

    public string? RejectPackage(TaskPackage package) => null;

    /// <summary>The adapter's status as an availability, reused for <see cref="ExecutorOptions.CliStatusCacheDuration"/>.</summary>
    private async Task<ExecutorAvailability> ProbeAsync(CancellationToken ct)
    {
        lock (_cacheLock)
        {
            if (_cached is not null && time.GetUtcNow() - _cachedAt < options.CliStatusCacheDuration)
            {
                return _cached;
            }
        }

        ExecutorAvailability availability;
        try
        {
            var status = await adapter.GetStatusAsync(ct).ConfigureAwait(false);
            availability = status.Availability switch
            {
                CodingAgentAvailability.Available => ExecutorAvailability.Yes,
                CodingAgentAvailability.Missing => ExecutorAvailability.No($"{CliName} non trovato nel PATH"),
                CodingAgentAvailability.AuthRequired => ExecutorAvailability.No($"{CliName} richiede l'accesso"),
                CodingAgentAvailability.Unsupported => ExecutorAvailability.No($"{CliName} non supportato su questo sistema"),
                _ => ExecutorAvailability.No($"stato di {CliName} non verificabile"),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            availability = ExecutorAvailability.No($"stato di {CliName} non verificabile");
        }

        lock (_cacheLock)
        {
            _cached = availability;
            _cachedAt = time.GetUtcNow();
        }

        return availability;
    }

    public Task<ExecutorOutput> ExecuteAsync(TaskPackage package, ExecutorRunContext context, CancellationToken ct)
    {
        if (submitter is null)
        {
            return Task.FromResult(ExecutorOutput.Fail("runner_missing"));
        }

        ct.ThrowIfCancellationRequested();
        var submission = submitter.Submit(package.RenderPrompt(), $"{context.Actor} (executor {Id})");
        if (submission.TaskId is null)
        {
            return Task.FromResult(ExecutorOutput.Fail(string.IsNullOrWhiteSpace(submission.ErrorCode) ? "submit_failed" : submission.ErrorCode));
        }

        var note = $"Attività di codifica {submission.TaskId} inviata" + (submission.ApprovalId is null ? "." : $"; in attesa di approvazione {submission.ApprovalId}.");
        return Task.FromResult(new ExecutorOutput(ExecutionStatus.Submitted, "submitted", note, 0m, SpendBooked: true, ExternalRef: submission.TaskId, ApprovalId: submission.ApprovalId));
    }
}

/// <summary>Claude Code (the owner's subscription) through the sandboxed coding-task runner: <c>ClaudeCodeInvocation</c> in an isolated clone.</summary>
public sealed class ClaudeCodeExecutor(ICodingAgentProviderAdapter adapter, ICodingTaskSubmitter? submitter, TimeProvider time, ExecutorOptions options)
    : CodingCliExecutor(adapter, submitter, time, options)
{
    public const string ExecutorId = "claude-code";

    public override string Id => ExecutorId;

    public override string DisplayName => "Claude Code (abbonamento)";

    protected override string CliName => "claude";
}

/// <summary>
/// Codex CLI. Offered only when <c>codex</c> is on the PATH AND a sandboxed worktree runner with the same rules as Claude Code is wired;
/// the coding-task runner is Claude-only today, so production passes no submitter and this executor reports itself unavailable.
/// </summary>
public sealed class CodexCliExecutor(ICodingAgentProviderAdapter adapter, ICodingTaskSubmitter? submitter, TimeProvider time, ExecutorOptions options)
    : CodingCliExecutor(adapter, submitter, time, options)
{
    public const string ExecutorId = "codex-cli";

    public override string Id => ExecutorId;

    public override string DisplayName => "Codex CLI (abbonamento)";

    protected override string CliName => "codex";
}
