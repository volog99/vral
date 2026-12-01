using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>
/// Opportunity experiments (TASK-047a3): hypothesis, metric, budget, deadline, stop conditions and an explicit plan, proposed then approved or rejected by the
/// owner. Threat model: an experiment moves nothing by itself; every action on the owner's behalf (spend, contact, publish, sign-up, commitment) is a
/// separate <see cref="ExperimentAction"/> that must be approved by the owner one by one, unless an ACTIVE owner rule allows it (the rule id is stored and
/// audited). Fail closed: no mode but supervised/mission lets a rule auto-approve (manual asks, emergency stop/locked/safe/sandbox refuse), a deny rule
/// denies, an uncovered or unconfirmed rule asks, the approved total can never exceed the budget (re-checked in the writing transaction), nothing runs after
/// the deadline, and a closed experiment denies its pending actions. Only the owner approves, rejects, decides an action or records results; the assistant
/// proposes and requests. Audit records carry ids, kinds, numbers and rule ids, never free text, and are written inside the store transaction.
/// Deadline: <c>actual / target</c> &gt;= 2 scales, &gt;= 1 keeps, otherwise (or no data) kills; the lesson goes to the working memory and, on a kill, the failure memory.
/// </summary>
public sealed class OpportunityExperimentService
{
    public const int MaxTextLength = 500;
    public const int MaxStopConditions = 10;
    public const int MaxSteps = 20;
    public const int MaxStepText = 300;
    public const double MaxAmount = 1_000_000_000;
    public const int MaxHorizonDays = 365;

    private readonly OpportunityExperimentStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly OwnerRuleEvaluator _rules;
    private readonly IExperimentModeSource _mode;
    private readonly IExperimentGoals _goals;
    private readonly IExperimentOpportunities _opportunities;
    private readonly IExperimentLessonSink _lessons;

    public OpportunityExperimentService(
        OpportunityExperimentStore store,
        AuditLedger audit,
        TimeProvider time,
        OwnerRuleEvaluator rules,
        IExperimentModeSource mode,
        IExperimentGoals goals,
        IExperimentOpportunities opportunities,
        IExperimentLessonSink lessons)
    {
        _store = store;
        _audit = audit;
        _time = time;
        _rules = rules;
        _mode = mode;
        _goals = goals;
        _opportunities = opportunities;
        _lessons = lessons;
    }

    public OpportunityExperiment Propose(ExperimentInput input, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (actor is not (ExperimentActors.Owner or ExperimentActors.Assistant))
        {
            throw new ExperimentException(ExperimentCodes.Forbidden, "Only the owner or the assistant can propose an experiment.");
        }

        var now = _time.GetUtcNow();
        Validate(input, now);
        if (!_goals.Exists(input.GoalId))
        {
            throw new ExperimentException(ExperimentCodes.UnknownGoal, "Unknown goal.");
        }

        var status = _opportunities.StatusOf(input.OpportunityId) ?? throw new ExperimentException(ExperimentCodes.UnknownOpportunity, "Unknown opportunity.");
        if (status is not ("candidate" or "shortlisted"))
        {
            throw new ExperimentException(ExperimentCodes.OpportunityNotEligible, "Only a candidate or shortlisted opportunity can be tried.");
        }

        var verdict = _rules.Evaluate(OwnerRuleScopes.Experiment);
        if (verdict.Outcome == OwnerRuleOutcome.Deny)
        {
            Refused("experiment.refused", actor, $"opportunity={input.OpportunityId} rule={verdict.RuleId}");
            throw new ExperimentException(ExperimentCodes.OwnerRuleDenied, "An owner rule forbids this experiment.");
        }

        return _store.Insert(input, actor, now, saved => Audit("experiment.proposed", saved, actor, $"opportunity={saved.OpportunityId} goal={saved.GoalId} budget={Num(saved.BudgetEur)}", ct));
    }

    /// <summary>One tap: proposed -> approved (owner only). The opportunity moves to experimenting after the commit.</summary>
    public OpportunityExperiment Approve(string id, string actor, CancellationToken ct = default, string? expectedContentSha256 = null)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var now = _time.GetUtcNow();
        // TRUST10B3: with a hash the approve only applies to the content the zone check authorized (compared inside the store transaction, and the UPDATE is conditional on the stamp read here).
        var expectedUpdatedAt = expectedContentSha256 is null ? (DateTimeOffset?)null : _store.Get(id)?.UpdatedAt;
        var approved = Mutate(id, "approved", string.Empty, actor, now, ct, "experiment.approved", e =>
        {
            if (expectedContentSha256 is not null && !string.Equals(ExperimentApprovalContent.ExperimentSha256(e), expectedContentSha256, StringComparison.Ordinal))
            {
                throw new ExperimentContentChangedException();
            }

            if (e.Status != ExperimentStatuses.Proposed)
            {
                throw new ExperimentException(ExperimentCodes.InvalidState, "Only a proposed experiment can be approved.");
            }

            if (e.Deadline <= now)
            {
                throw new ExperimentException(ExperimentCodes.DeadlinePassed, "The deadline has passed.");
            }

            return e with { Status = ExperimentStatuses.Approved };
        }, expectedUpdatedAt);
        try
        {
            _opportunities.MarkExperimenting(approved.OpportunityId);
        }
        catch (Exception ex) when (IsStoreFailure(ex) || ex is ArgumentException)
        {
            Refused("experiment.opportunity_sync_failed", ExperimentActors.System, $"id={approved.Id}");
        }

        return approved;
    }

    public OpportunityExperiment Reject(string id, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        return Mutate(id, "rejected", string.Empty, actor, _time.GetUtcNow(), ct, "experiment.rejected", e =>
            e.Status == ExperimentStatuses.Proposed
                ? e with { Status = ExperimentStatuses.Rejected, ClosedAt = _time.GetUtcNow() }
                : throw new ExperimentException(ExperimentCodes.InvalidState, "Only a proposed experiment can be rejected."));
    }

    /// <summary>
    /// The assistant asks to act on the owner's behalf. Returns the stored action: <c>auto_approved</c> (an active allow rule, cited), <c>pending</c> (the owner
    /// decides) or <c>denied</c> (an active deny rule, cited). Throws when the experiment, step, amount, deadline or mode do not allow even asking.
    /// </summary>
    public ExperimentAction RequestAction(string experimentId, int stepIndex, string actionKind, double amountEur, string reason, string expectedBenefit, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (actor is not (ExperimentActors.Assistant or ExperimentActors.Owner or ExperimentActors.System))
        {
            throw new ExperimentException(ExperimentCodes.Forbidden, "Unknown actor.");
        }

        Text(reason);
        Text(expectedBenefit);
        if (!ExperimentActionKinds.IsKnown(actionKind) || actionKind == ExperimentActionKinds.None || !double.IsFinite(amountEur) || amountEur < 0 || amountEur > MaxAmount
            || (actionKind != ExperimentActionKinds.Spend && amountEur != 0))
        {
            throw new ExperimentException(ExperimentCodes.InvalidStep, "Invalid action (a known kind; an amount only for a spend).");
        }

        var mode = _mode.Current;
        if (!ModeAllowsActing(mode))
        {
            Refused("experiment.action_refused", actor, $"id={experimentId} kind={actionKind} mode={mode}");
            throw new ExperimentException(ExperimentCodes.ModeBlocked, "The current mode does not allow acting on the owner's behalf.");
        }

        var now = _time.GetUtcNow();

        // A repeated ask of the SAME requester for the same pending action returns it instead of piling up duplicates. Another requester's pending action
        // is never returned: the runner only trusts its own asks, so an assistant action planted with the runner's reason must not stand in for it.
        if (_store.ListActions(experimentId, ExperimentActionStatuses.Pending)
            .FirstOrDefault(a => a.RequestedBy == actor && a.StepIndex == stepIndex && a.ActionKind == actionKind && a.AmountEur == amountEur
                && a.Reason == reason && a.ExpectedBenefit == expectedBenefit) is { } existing)
        {
            return existing;
        }

        try
        {
            return AddAction(experimentId, stepIndex, actionKind, amountEur, reason, expectedBenefit, actor, mode, now, ct);
        }
        catch (ExperimentException ex) when (ex.Code is ExperimentCodes.RequesterActionLimit or ExperimentCodes.TooManyActions)
        {
            Refused("experiment.action_refused", actor, $"id={experimentId} kind={actionKind} code={ex.Code}");
            throw;
        }
    }

    private ExperimentAction AddAction(string experimentId, int stepIndex, string actionKind, double amountEur, string reason, string expectedBenefit, string actor, AutonomyMode mode, DateTimeOffset now, CancellationToken ct)
    {
        var result = _store.AddAction(experimentId, now, actor, e =>
        {
            RequireRunning(e, now);
            var step = e.Plan.FirstOrDefault(s => s.Index == stepIndex)
                ?? throw new ExperimentException(ExperimentCodes.InvalidStep, "Unknown step.");
            if (step.ActionKind != actionKind)
            {
                throw new ExperimentException(ExperimentCodes.InvalidStep, "The step does not declare this kind of action.");
            }

            if (actionKind == ExperimentActionKinds.Spend && (amountEur > step.BudgetEur || e.SpentEur + amountEur > e.BudgetEur))
            {
                throw new ExperimentException(ExperimentCodes.BudgetExceeded, "The amount is above the step or experiment budget.");
            }

            // Read inside the insert transaction: a rule revoked or amended just before cannot still auto-approve this action.
            var verdict = _rules.Evaluate(OwnerRuleScopes.Action(actionKind), amountEur);
            var status = verdict.Outcome switch
            {
                OwnerRuleOutcome.Deny => ExperimentActionStatuses.Denied,
                OwnerRuleOutcome.Allow when mode is AutonomyMode.Supervised or AutonomyMode.Mission => ExperimentActionStatuses.AutoApproved,
                _ => ExperimentActionStatuses.Pending,
            };
            return new ExperimentAction(
                OpportunityExperimentStore.NewActionId(), e.Id, stepIndex, actionKind, amountEur, reason, expectedBenefit, status,
                verdict.RuleId, actor,
                status == ExperimentActionStatuses.Pending ? null : "rule", now, now);
        }, (e, a) => Audit("experiment.action_" + a.Status, e, actor, $"action={a.Id} step={a.StepIndex} kind={a.ActionKind} amount={Num(a.AmountEur)} rule={a.RuleId ?? "-"}", ct));

        return (result ?? throw new ExperimentException(ExperimentCodes.NotFound, "Unknown experiment.")).Action;
    }

    /// <summary>The owner's decision on a pending action (first decision wins). An approval is refused when the mode, deadline or budget no longer allow it.</summary>
    public ExperimentAction DecideAction(string actionId, bool approve, string actor, CancellationToken ct = default, string? expectedContentSha256 = null)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var now = _time.GetUtcNow();
        var hashed = approve && expectedContentSha256 is not null;
        var expectedUpdatedAt = hashed ? _store.GetAction(actionId)?.UpdatedAt : null;
        var result = _store.DecideAction(actionId, approve, actor, now, (e, a) =>
        {
            if (hashed && !string.Equals(ExperimentApprovalContent.ActionSha256(a), expectedContentSha256, StringComparison.Ordinal))
            {
                throw new ExperimentContentChangedException();
            }

            if (!ModeAllowsActing(_mode.Current))
            {
                throw new ExperimentException(ExperimentCodes.ModeBlocked, "The current mode does not allow acting on the owner's behalf.");
            }

            RequireRunning(e, now);
            if (a.ActionKind == ExperimentActionKinds.Spend && e.SpentEur + a.AmountEur > e.BudgetEur)
            {
                throw new ExperimentException(ExperimentCodes.BudgetExceeded, "The amount is above the experiment budget.");
            }
        }, (e, a) => Audit("experiment.action_" + a.Status, e, actor, $"action={a.Id} step={a.StepIndex} kind={a.ActionKind} amount={Num(a.AmountEur)}", ct), expectedUpdatedAt);
        return (result ?? throw new ExperimentException(_store.GetAction(actionId) is null ? ExperimentCodes.NotFound : ExperimentCodes.InvalidState, "Unknown action or no longer pending.")).Action;
    }

    /// <summary>
    /// Whether the action may be carried out right now: authorised (approved or auto-approved by a rule that was active when it was granted), its experiment is
    /// still approved and inside the deadline, and the mode still allows acting. Everything else is false: fail closed. An action a RULE approved is only as
    /// good as that rule: it is re-evaluated here, so a rule revoked, amended, capped below the amount or overridden by a deny stops the actions it granted.
    /// </summary>
    public bool IsAuthorised(string actionId)
    {
        var action = _store.GetAction(actionId);
        if (action is null || !ExperimentActionStatuses.IsAuthorised(action.Status) || !ModeAllowsActing(_mode.Current))
        {
            return false;
        }

        if (action.Status == ExperimentActionStatuses.AutoApproved
            && (action.RuleId is null || _rules.Evaluate(OwnerRuleScopes.Action(action.ActionKind), action.AmountEur) is not { Outcome: OwnerRuleOutcome.Allow } verdict || verdict.RuleId != action.RuleId))
        {
            return false;
        }

        var experiment = _store.Get(action.ExperimentId);
        return experiment is { Status: ExperimentStatuses.Approved } && experiment.Deadline > _time.GetUtcNow();
    }

    /// <summary>The numbers the owner reports for the metric (the deadline decision reads them).</summary>
    public OpportunityExperiment RecordResult(string id, double actualValue, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        if (!double.IsFinite(actualValue) || actualValue < 0 || actualValue > MaxAmount)
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "The value is a finite number >= 0.");
        }

        return Mutate(id, "result_recorded", Num(actualValue), actor, _time.GetUtcNow(), ct, "experiment.result_recorded", e =>
            e.Status == ExperimentStatuses.Approved
                ? e with { ActualValue = actualValue }
                : throw new ExperimentException(ExperimentCodes.InvalidState, "Results are recorded on an approved experiment."));
    }

    /// <summary>The owner closes an approved experiment early with an explicit decision.</summary>
    public OpportunityExperiment Close(string id, string decision, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        if (!ExperimentDecisions.IsKnown(decision))
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "The decision is keep, scale or kill.");
        }

        return CloseWith(id, decision, actor, ct);
    }

    /// <summary>Closes every approved experiment past its deadline with the deterministic decision. Returns how many.</summary>
    public int EvaluateDue(CancellationToken ct = default)
    {
        var count = 0;
        foreach (var due in _store.ListDue(_time.GetUtcNow()))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                CloseWith(due.Id, Decide(due), ExperimentActors.System, ct);
                count++;
            }
            catch (ExperimentException ex) when (ex.Code == ExperimentCodes.InvalidState)
            {
                // Closed by someone else between the list and the close: nothing to do.
            }
        }

        return count;
    }

    /// <summary>keep / scale / kill with the numbers: no data or below target kills, at target keeps, at twice the target scales.</summary>
    public static string Decide(OpportunityExperiment e)
    {
        if (e.ActualValue is not { } actual || e.Target <= 0)
        {
            return ExperimentDecisions.Kill;
        }

        var ratio = actual / e.Target;
        return ratio >= 2 ? ExperimentDecisions.Scale : ratio >= 1 ? ExperimentDecisions.Keep : ExperimentDecisions.Kill;
    }

    public OpportunityExperiment? Get(string id)
    {
        SweepQuietly();
        return _store.Get(id);
    }

    public IReadOnlyList<OpportunityExperiment> List(string? status, int limit)
    {
        if (status is not null && !ExperimentStatuses.IsKnown(status))
        {
            throw new ExperimentException(ExperimentCodes.InvalidState, "Unknown status.");
        }

        SweepQuietly();
        return _store.List(status, limit);
    }

    /// <summary>Whether the current mode lets the assistant act on the owner's behalf at all (manual, supervised, mission).</summary>
    public bool CanActNow => ModeAllowsActing(_mode.Current);

    public IReadOnlyList<ExperimentAction> Actions(string id) => _store.ListActions(id);

    public IReadOnlyList<ExperimentAction> PendingActions(int limit) => _store.ListPendingActions(limit);

    public ExperimentAction? GetAction(string actionId) => _store.GetAction(actionId);

    public IReadOnlyList<ExperimentEvent> History(string id) => _store.History(id);

    private OpportunityExperiment CloseWith(string id, string decision, string actor, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var closed = Mutate(id, "closed", decision, actor, now, ct, "experiment.closed", e =>
        {
            if (e.Status != ExperimentStatuses.Approved)
            {
                throw new ExperimentException(ExperimentCodes.InvalidState, "Only an approved experiment can be closed.");
            }

            return e with { Status = ExperimentStatuses.Closed, Decision = decision, DecisionNote = Numbers(e), ClosedAt = now };
        });

        foreach (var pending in _store.ListActions(id, ExperimentActionStatuses.Pending))
        {
            try
            {
                _store.DecideAction(pending.Id, false, ExperimentActors.System, now, (_, _) => { }, (e, a) => Audit("experiment.action_denied", e, ExperimentActors.System, $"action={a.Id} reason=experiment_closed", ct));
            }
            catch (Exception ex) when (IsStoreFailure(ex))
            {
                Refused("experiment.action_deny_failed", ExperimentActors.System, $"action={pending.Id}");
            }
        }

        SaveLesson(closed);
        return closed;
    }

    private void SaveLesson(OpportunityExperiment closed)
    {
        var text = $"Esperimento {closed.Id} chiuso: {closed.Decision}. {closed.DecisionNote} Ipotesi: {closed.Hypothesis}";
        try
        {
            _lessons.RecordDecision(text.Length <= 2000 ? text : text[..2000], "Chiusura di un esperimento", MemoryTrust.Tag("experiment:" + closed.Id));
            // SCORE1: the closed experiment is the executed outcome of its opportunity: it feeds the reliability of the category (before a kill rejects the row).
            try
            {
                _opportunities.RecordOutcome(closed.OpportunityId, closed.Decision != ExperimentDecisions.Kill);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // An unrecorded outcome must not undo the close or the kill below.
                Refused("experiment.outcome_failed", ExperimentActors.System, $"id={closed.Id}");
            }

            if (closed.Decision == ExperimentDecisions.Kill)
            {
                _lessons.RecordFailure(closed.Id, closed.OpportunityId, "experiment_killed", closed.DecisionNote ?? "experiment killed");
                _opportunities.Reject(closed.OpportunityId, "Esperimento chiuso senza risultato: " + closed.Id);
            }
        }
        catch (Exception ex) when (IsStoreFailure(ex) || ex is ArgumentException)
        {
            Refused("experiment.lesson_failed", ExperimentActors.System, $"id={closed.Id}");
        }
    }

    private static string Numbers(OpportunityExperiment e)
    {
        var actual = e.ActualValue is { } a ? Num(a) : "nessun dato";
        var percent = e.ActualValue is { } v && e.Target > 0 ? " (" + Math.Round(v / e.Target * 100).ToString(CultureInfo.InvariantCulture) + "%)" : string.Empty;
        return $"Metrica {e.Metric}: obiettivo {Num(e.Target)}, ottenuto {actual}{percent}; speso {Num(e.SpentEur)} su {Num(e.BudgetEur)} EUR.";
    }

    private OpportunityExperiment Mutate(string id, string eventName, string detail, string actor, DateTimeOffset now, CancellationToken ct, string auditAction, Func<OpportunityExperiment, OpportunityExperiment> change, DateTimeOffset? expectedUpdatedAt = null) =>
        _store.Mutate(id, eventName, detail, actor, now, change, saved => Audit(auditAction, saved, actor, $"status={saved.Status}" + (saved.Decision is null ? string.Empty : $" decision={saved.Decision}"), ct), expectedUpdatedAt)
        ?? throw new ExperimentException(ExperimentCodes.NotFound, "Unknown experiment.");

    private void Audit(string action, OpportunityExperiment e, string actor, string detail, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _audit.Write(actor: actor, action: action, outcome: "ok", detail: $"id={e.Id} {detail}");
    }

    private void Refused(string action, string actor, string detail)
    {
        try
        {
            _audit.Write(actor: actor, action: action, outcome: "deny", detail: detail);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // The refusal itself already happened; nothing more can be recorded.
        }
    }

    private void SweepQuietly()
    {
        try
        {
            EvaluateDue();
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // A read never fails because the sweep could not be audited: the experiment stays approved until the next sweep.
        }
    }

    /// <summary>Only the modes where the assistant works with the owner: manual asks every time, supervised and mission may be eased by an owner rule.</summary>
    private static bool ModeAllowsActing(AutonomyMode mode) => mode is AutonomyMode.Manual or AutonomyMode.Supervised or AutonomyMode.Mission;

    private static void RequireRunning(OpportunityExperiment e, DateTimeOffset now)
    {
        if (e.Status != ExperimentStatuses.Approved)
        {
            throw new ExperimentException(ExperimentCodes.InvalidState, "The experiment is not approved.");
        }

        if (e.Deadline <= now)
        {
            throw new ExperimentException(ExperimentCodes.DeadlinePassed, "The deadline has passed.");
        }
    }

    private static void RequireOwner(string actor)
    {
        if (actor != ExperimentActors.Owner)
        {
            throw new ExperimentException(ExperimentCodes.Forbidden, "Only the owner can do this.");
        }
    }

    private static bool IsStoreFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;

    private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void Text(string? value, int max = MaxTextLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, $"Text fields are 1..{max.ToString(CultureInfo.InvariantCulture)} characters of plain text.");
        }
    }

    private static void Validate(ExperimentInput input, DateTimeOffset now)
    {
        Text(input.Hypothesis);
        Text(input.Metric, 200);
        Id(input.GoalId);
        Id(input.OpportunityId);
        if (!double.IsFinite(input.Target) || input.Target <= 0 || input.Target > MaxAmount || !double.IsFinite(input.BudgetEur) || input.BudgetEur < 0 || input.BudgetEur > MaxAmount)
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "Target > 0 and budget >= 0, finite.");
        }

        if (input.Deadline <= now || input.Deadline > now.AddDays(MaxHorizonDays))
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "The deadline is in the future, within a year.");
        }

        if (input.StopConditions is null || input.StopConditions.Count is 0 or > MaxStopConditions)
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "1..10 stop conditions.");
        }

        foreach (var stop in input.StopConditions)
        {
            Text(stop, MaxStepText);
        }

        if (input.Plan is null || input.Plan.Count is 0 or > MaxSteps)
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "1..20 plan steps.");
        }

        var total = 0.0;
        for (var i = 0; i < input.Plan.Count; i++)
        {
            var step = input.Plan[i];
            Text(step.Description, MaxStepText);
            Text(step.SuccessCheck, MaxStepText);
            if (step.Index != i || !ExperimentExecutorKinds.IsKnown(step.ExecutorKind) || !ExperimentActionKinds.IsKnown(step.ActionKind)
                || !double.IsFinite(step.BudgetEur) || step.BudgetEur < 0)
            {
                throw new ExperimentException(ExperimentCodes.InvalidStep, "A step has a sequential index, a known executor and action kind and a budget >= 0.");
            }

            total += step.BudgetEur;
        }

        if (total > input.BudgetEur)
        {
            throw new ExperimentException(ExperimentCodes.BudgetExceeded, "The steps' budgets exceed the experiment budget.");
        }
    }

    private static void Id(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 100 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "Invalid id.");
        }
    }
}
