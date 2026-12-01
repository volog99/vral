using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The one place coding tasks write to the audit ledger and the event bus. Audit records and events carry ids, hashes,
/// lengths, sizes and error codes ONLY: never the prompt, the agent's result text, file names or patch content (those are
/// owner data and untrusted agent output).
/// <para>
/// It is also the one place a coding task that reached <c>Failed</c> or <c>TimedOut</c> is remembered in the failure memory
/// (TASK-016): every settle path publishes <see cref="Changed"/> exactly once for that transition, so no path can be missed.
/// </para>
/// </summary>
public sealed class CodingTaskNotifier
{
    public const string EventType = "rz.assistant.coding_task_changed";

    public const string AgentStartedEventType = "coding_agent.started";
    public const string AgentCompletedEventType = "coding_agent.completed";

    /// <summary>Outcomes of <c>coding_agent.completed</c>.</summary>
    public static class AgentOutcome
    {
        public const string Succeeded = "succeeded";
        public const string Failed = "failed";
        public const string TimedOut = "timed_out";
        public const string Cancelled = "cancelled";
        public const string ParseFailed = "parse_failed";
    }

    private const string Actor = "coding_task";
    private const string AgentSender = "ryzhuk.assistant";

    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _events;
    private readonly IFailureMemoryStore? _failureMemory;

    /// <param name="failureMemory">Where failed tasks are remembered; null disables the recording (a notifier without a memory).</param>
    public CodingTaskNotifier(AuditLedger audit, AssistantEventBus events, IFailureMemoryStore? failureMemory = null)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(events);
        _audit = audit;
        _events = events;
        _failureMemory = failureMemory;
    }

    /// <summary>
    /// Appends <c>coding_task.&lt;action&gt;</c>. Returns false (never throws) when the ledger is unavailable, so a caller
    /// that must not act without an audit trail (the run start) can fail closed.
    /// </summary>
    public bool Audit(string action, string outcome, string taskId, string reason, object detail)
    {
        try
        {
            _audit.Write(
                actor: Actor,
                action: "coding_task." + action,
                outcome: outcome,
                reason: reason,
                detail: JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["taskId"] = taskId,
                    ["detail"] = detail,
                }));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Publishes <c>rz.assistant.coding_task_changed</c> with <c>{id, status, error_code}</c>; best effort. A task that has just
    /// failed or timed out is also remembered in the failure memory, with the same best-effort rule.
    /// </summary>
    public void Changed(CodingTaskRecord task)
    {
        Publish(task);
        RecordFailure(task);
    }

    private void Publish(CodingTaskRecord task)
    {
        try
        {
            var envelope = _events.BuildEnvelope(
                type: EventType,
                subject: $"ryzhuk-assistant/coding-tasks/{task.Id}",
                data: new
                {
                    id = task.Id,
                    status = JsonNamingPolicy.SnakeCaseLower.ConvertName(task.Status.ToString()),
                    error_code = task.ErrorCode,
                },
                actorType: ActorType.System,
                actorId: Actor,
                visibility: EventVisibility.Owner,
                risk: EventRisk.Medium,
                correlationId: task.Id);
            _events.Publish(envelope);
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of a task.
        }
    }

    /// <summary>
    /// The structured failure is the one <see cref="CodingTaskResultBuilder"/> already derives from the record (code, constant
    /// message, retryable), so the mapping is not duplicated and no prompt, patch or agent output can reach the memory.
    /// Recording failure never changes the outcome of a task: it is swallowed here.
    /// </summary>
    private void RecordFailure(CodingTaskRecord task)
    {
        if (_failureMemory is null || task.Status is not (CodingTaskStatus.Failed or CodingTaskStatus.TimedOut))
        {
            return;
        }

        try
        {
            if (CodingTaskResultBuilder.Build(task)?.Failure is not { } failure)
            {
                return;
            }

            _failureMemory.Record(new FailureMemoryInput(
                FailureMemorySources.CodingTask,
                task.Id,
                task.RepositoryId,
                CodingTaskHashing.ProviderName(task.Provider),
                failure.Code,
                failure.Message,
                failure.Retryable));
        }
        catch (Exception ex)
        {
            // A broken failure memory must never change the outcome of a task. Only the exception TYPE is audited: its message
            // could carry a path or a value.
            Audit("failure_memory_error", "error", task.Id, "record_failed", new { exceptionType = ex.GetType().Name });
        }
    }

    /// <summary>
    /// Publishes <c>coding_agent.started</c> right before the agent process is launched; best effort. The data is the
    /// allow-listed <c>{task_id, agent, sender, recipient}</c>: never the prompt, a path or the command line.
    /// </summary>
    public void AgentStarted(CodingTaskRecord task) =>
        PublishAgent(AgentStartedEventType, task, agent => new
        {
            task_id = task.Id,
            agent,
            sender = AgentSender,
            recipient = agent,
        });

    /// <summary>
    /// Publishes <c>coding_agent.completed</c> once the agent run is over; best effort. Allow-listed data only:
    /// <c>{task_id, agent, sender, recipient, outcome, exit_code, input_tokens, output_tokens, num_turns, cost_usd, duration_ms,
    /// denied_tools}</c>. <c>denied_tools</c> is the (sanitized, deduplicated, bounded) list of <c>{tool, count}</c> the agent's
    /// own final result reports as refused by the permission layer; there is no separate per-tool event. The agent's result
    /// text, stderr, file names and patch content never enter the event.
    /// </summary>
    internal void AgentCompleted(CodingTaskRecord task, string outcome, int? exitCode, TimeSpan? duration, ClaudeRunSummary? summary) =>
        PublishAgent(AgentCompletedEventType, task, agent => new
        {
            task_id = task.Id,
            agent,
            sender = AgentSender,
            recipient = agent,
            outcome,
            exit_code = exitCode,
            input_tokens = summary?.InputTokens,
            output_tokens = summary?.OutputTokens,
            num_turns = summary?.NumTurns,
            cost_usd = summary?.CostUsd,
            duration_ms = duration is { } d ? (long?)Math.Max(0L, (long)d.TotalMilliseconds) : null,
            denied_tools = (summary?.DeniedTools ?? []).Select(t => new { tool = t.Name, count = t.Count }).ToArray(),
        });

    private void PublishAgent(string type, CodingTaskRecord task, Func<string, object> buildData)
    {
        try
        {
            var agent = CodingTaskHashing.ProviderName(task.Provider);
            // The coding task carries no separate correlation id: its own id is the one the task-changed events use too.
            var envelope = _events.BuildEnvelope(
                type: type,
                subject: task.Id,
                data: buildData(agent),
                actorType: ActorType.Tool,
                actorId: agent,
                visibility: EventVisibility.Owner,
                risk: EventRisk.Low,
                correlationId: task.Id);
            _events.Publish(envelope);
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of a task.
        }
    }
}

/// <summary>Outcome of <see cref="CodingTaskService.Submit"/>: either the new task with its pending run approval, or an error code.</summary>
public sealed record SubmitResult(CodingTaskRecord? Task, ApprovalItemDto? Approval, string? ErrorCode);

/// <summary>Outcome of <see cref="CodingTaskService.RequestPromotion"/>: the task now awaiting the promotion approval, or an error code.</summary>
public sealed record PromotionRequestResult(CodingTaskRecord? Task, string? ErrorCode);
