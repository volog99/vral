using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Budget;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// TASK-044b1: enforces the level 4 limits of a mission before a step runs. <see cref="Enforce"/> is called by
/// <see cref="MissionRunner"/> before every turn and between the tool calls of a turn; it either returns null (nothing is hit,
/// carry on) or pauses the mission fail closed and returns the paused record, after persisting it, writing the
/// <c>mission.limit_hit</c> audit line and asking the owner. Missing, unreadable or non-positive caps, an uninterpretable stored
/// value or any exception while evaluating all count as "level 4 limits unavailable": the mission is paused, never run unbounded.
/// Everything written (pause reason, step, audit detail, approval) is a closed-set code or a mission id, never mission text.
/// The owner's approval of the item only acknowledges: it raises no limit (limits change only through the owner-only endpoint of
/// 044b2), so a mission resumed while a limit is still hit pauses again.
/// </summary>
public sealed class MissionLimitEnforcer
{
    private const string AuditReason = "mission limit hit";
    private const string ApprovalReasonPrefix = "Limite di missione raggiunto: ";

    private readonly MissionStore _store;
    private readonly MissionLimitsStore _limits;
    private readonly AuditLedger _audit;
    private readonly ApprovalsService _approvals;
    private readonly TimeProvider _time;
    private readonly UsageGuard? _usage;
    private readonly BudgetService? _budget;
    private readonly Chat.ModelRoutingSettings? _routing;

    /// <param name="usage">OBS1b: the owner's mission/day usage caps; a mission over one is paused here, like any other limit.</param>
    /// <param name="budget">OBS1 follow-up: the owner budget ledger. A paid mission turn is booked there, so the owner's per-day limit and the day_eur alert see it; null = usage only.</param>
    public MissionLimitEnforcer(MissionStore store, MissionLimitsStore limits, AuditLedger audit, ApprovalsService approvals, TimeProvider time, UsageGuard? usage = null, BudgetService? budget = null, Chat.ChatSettings? chat = null)
    {
        _usage = usage;
        _budget = budget;
        _routing = chat?.Routing;
        _store = store;
        _limits = limits;
        _audit = audit;
        _approvals = approvals;
        _time = time;
    }

    /// <summary>Null when no limit is hit; otherwise the persisted, paused mission (the caller publishes the paused event).</summary>
    public MissionRecord? Enforce(MissionRecord mission)
    {
        ArgumentNullException.ThrowIfNull(mission);
        MissionLimitKind? hit;
        try
        {
            if (!_limits.TryRead(out var caps) || !MissionLimitsEvaluator.TryEffective(mission, caps, out var effective))
            {
                return Pause(mission, MissionLimitCodes.Level4LimitsUnavailable, MissionLimitCodes.Level4LimitsUnavailable, kind: null);
            }

            hit = MissionLimitsEvaluator.FirstHit(mission, effective, _time.GetUtcNow());
            if (hit is null && _usage?.OverCap(mission.Id) is { } metric)
            {
                return Pause(mission, "usage_cap_" + metric, "tetto di utilizzo raggiunto: " + metric, MissionLimitKind.Budget);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Pause(mission, MissionLimitCodes.Level4LimitsUnavailable, MissionLimitCodes.Level4LimitsUnavailable, kind: null);
        }

        return hit is { } kind
            ? Pause(mission, MissionLimitsEvaluator.KindLabel(kind), MissionLimitsEvaluator.PauseReason(kind), kind)
            : null;
    }

    /// <summary>
    /// OBS1 review fix: the pre-check of a paid mission turn. The estimate (about a quarter of the prompt characters) is added to what the
    /// mission and the day already used; a cap that would be passed pauses the mission BEFORE the paid call and asks the owner, like
    /// <see cref="Enforce"/>. Null when nothing is hit (or no usage guard is wired). An unreadable cap store pauses fail closed.
    /// </summary>
    public MissionRecord? PreCheckTurn(MissionRecord mission, long estimateTokens)
    {
        ArgumentNullException.ThrowIfNull(mission);
        if (_usage is null)
        {
            return null;
        }

        try
        {
            var day = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
            var hit = _usage.Check(0, Math.Max(0, estimateTokens), day, mission.Id, askWhenUnset: false);
            if (hit is null)
            {
                return null;
            }

            var metric = hit.Limit is { } limit && limit.StartsWith("usage_", StringComparison.Ordinal) ? limit["usage_".Length..] : "usage";
            return Pause(mission, "usage_cap_" + metric, "tetto di utilizzo raggiunto: " + metric, MissionLimitKind.Budget);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Pause(mission, MissionLimitCodes.Level4LimitsUnavailable, MissionLimitCodes.Level4LimitsUnavailable, kind: null);
        }
    }

    /// <summary>
    /// OBS1 review fix: books the tokens and the cost of one finished mission model turn against the mission and the day, so the
    /// owner's usage caps (checked before the next turn and between tool calls) and the 80% alert see the main spend. Never throws: the
    /// money is already spent, a booking failure is audited, and the next <see cref="Enforce"/> fails closed on an unreadable store.
    /// </summary>
    public void RecordTurn(MissionRecord mission, long inputTokens, long outputTokens, decimal costEur)
    {
        ArgumentNullException.ThrowIfNull(mission);
        if (_usage is null)
        {
            return;
        }

        try
        {
            // A paid turn goes into the owner's budget ledger (which also books the usage), so the per-day limit and day_eur count it.
            if (costEur > 0 && _budget is not null)
            {
                _budget.RecordModelSpend(
                    "mission_turn", costEur, _routing?.BudgetProject ?? Chat.ModelRoutingSettings.DefaultBudgetName, _routing?.BudgetCategory ?? Chat.ModelRoutingSettings.DefaultBudgetName,
                    $"mission:{mission.Id}", mission.Id, inputTokens, outputTokens);
                return;
            }

            var cents = costEur > 0 ? (long)Math.Min(BudgetMoney.MaxCents, Math.Max(1m, Math.Ceiling(costEur * 100m))) : 0L;
            _usage.Record("mission_turn", inputTokens, outputTokens, cents, DateOnly.FromDateTime(_time.GetLocalNow().DateTime), mission.Id, 0, 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "budget.usage_unknown", outcome: "error", detail: $"source=mission_turn cause={ex.GetType().Name}");
        }
    }

    /// <summary>
    /// The budget the chat call may spend: the clamped effective budget (never above the owner's cap) minus what the mission has
    /// spent. False when the limits cannot be interpreted; the caller then sends no budget room at all (fail closed).
    /// </summary>
    public bool TryRemainingBudget(MissionRecord mission, out decimal remainingEur)
    {
        ArgumentNullException.ThrowIfNull(mission);
        remainingEur = 0m;
        try
        {
            if (!_limits.TryRead(out var caps) || !MissionLimitsEvaluator.TryEffective(mission, caps, out var effective))
            {
                return false;
            }

            remainingEur = effective.BudgetEur - mission.SpentEur;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private MissionRecord Pause(MissionRecord mission, string label, string pauseReason, MissionLimitKind? kind)
    {
        var paused = mission with { Status = MissionStatus.Paused, PauseReason = pauseReason, UpdatedAt = _time.GetUtcNow().ToString("O") };
        // Same order as the rest of the engine: the step is recorded before the state that explains it becomes visible.
        _store.AppendStep(paused.Id, paused.StepCount, "limit_hit", JsonSerializer.Serialize(new { kind = label }, RyzhukJson.Options));
        _store.Save(paused);
        _audit.Write(actor: $"assistant:mission:{paused.Id}", action: MissionLimitCodes.LimitHitAuditAction, outcome: "deny", reason: AuditReason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{paused.Id}", detail: $"kind={label} mission={paused.Id}");
        if (kind is { } limitKind)
        {
            AskOwner(paused, label, limitKind);
        }

        return paused;
    }

    /// <summary>Queues one owner approval per hit (not one per resume attempt while the same item is still pending). Never throws: the mission is already paused.</summary>
    private void AskOwner(MissionRecord paused, string label, MissionLimitKind kind)
    {
        var resourceRef = $"mission:{paused.Id}";
        var reason = ApprovalReasonPrefix + label;
        try
        {
            if (_approvals.ListPending().Any(a => a.ActionKind == MissionLimitCodes.ApprovalActionKind && a.ResourceRef == resourceRef && a.Reason == reason))
            {
                return;
            }

            _approvals.Enqueue(
                kind == MissionLimitKind.Budget ? ApprovalKind.Cost : ApprovalKind.Approval,
                resourceRef,
                resourceHash: "",
                requestedBy: $"assistant:mission:{paused.Id}",
                reason,
                MissionLimitCodes.ApprovalActionKind,
                JsonSerializer.Serialize(new { mission_id = paused.Id, kind = label }, RyzhukJson.Options),
                snapshotRequired: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The mission stays paused (fail closed); only the notification failed, and that is itself audited.
            _audit.Write(actor: $"assistant:mission:{paused.Id}", action: "mission.limit_approval_failed", outcome: "error", reason: "owner approval could not be queued", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{paused.Id}", detail: $"kind={label} mission={paused.Id}");
        }
    }
}
