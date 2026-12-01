using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// The one place experiments write to the audit ledger and the event bus (TASK-017). Audit records and events carry ids, the
/// status, the eligibility flag and fixed codes ONLY: never a check output, a benchmark text, a path or a commit message.
/// </summary>
public sealed class ExperimentNotifier
{
    public const string EventType = "rz.assistant.experiment_changed";

    private const string Actor = "experiment";

    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _events;

    public ExperimentNotifier(AuditLedger audit, AssistantEventBus events)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(events);
        _audit = audit;
        _events = events;
    }

    /// <summary>
    /// Appends <c>experiment.&lt;action&gt;</c>. <paramref name="extra"/> (TASK-018) adds ids only: the approval id, the target
    /// branch name and commit ids. Returns false (never throws) when the ledger is unavailable.
    /// </summary>
    public bool Audit(string action, string outcome, string reason, string? experimentId, string? codingTaskId, IReadOnlyDictionary<string, string?>? extra = null)
    {
        try
        {
            var detail = new Dictionary<string, object?>
            {
                ["experimentId"] = experimentId,
                ["codingTaskId"] = codingTaskId,
            };
            if (extra is not null)
            {
                foreach (var pair in extra)
                {
                    detail[pair.Key] = pair.Value;
                }
            }

            _audit.Write(actor: Actor, action: "experiment." + action, outcome: outcome, reason: reason, detail: JsonSerializer.Serialize(detail));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Publishes <c>rz.assistant.experiment_changed</c> with <c>{id, coding_task_id, status, promotion_eligible, error_code,
    /// promotion_state, promotion_error_code, approval_id}</c>; best effort.
    /// </summary>
    public void Changed(ExperimentRecord experiment)
    {
        ArgumentNullException.ThrowIfNull(experiment);
        try
        {
            var envelope = _events.BuildEnvelope(
                type: EventType,
                subject: $"ryzhuk-assistant/experiments/{experiment.Id}",
                data: new
                {
                    id = experiment.Id,
                    coding_task_id = experiment.CodingTaskId,
                    status = ExperimentStatuses.ToWire(experiment.Status),
                    promotion_eligible = experiment.Verdict?.PromotionEligible,
                    error_code = experiment.ErrorCode,
                    promotion_state = experiment.Promotion.State,
                    promotion_error_code = experiment.Promotion.ErrorCode,
                    approval_id = ExperimentPromotionStates.IsPending(experiment.Promotion.State) ? experiment.Promotion.ApprovalId : null,
                },
                actorType: ActorType.System,
                actorId: Actor,
                visibility: EventVisibility.Owner,
                risk: EventRisk.Medium,
                correlationId: experiment.Id);
            _events.Publish(envelope);
        }
        catch (Exception)
        {
            // A broken subscriber must never change the outcome of an experiment.
        }
    }
}
