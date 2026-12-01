using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.OwnerRules;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>One step as the owner reviews it after the run: ids and status only, never arguments, command text or snapshot data.</summary>
public sealed record PlanSummaryStep(string StepId, StepStatus Status, bool Undoable);

/// <summary>The after-the-fact view of one plan run (Broker/UIA plan S1).</summary>
public sealed record PlanSummaryView(string PlanId, IReadOnlyList<PlanSummaryStep> Steps, bool Completed);

public enum UndoResult
{
    Undone,
    InvalidId,
    NotFound,
    NotUndoable,
    AlreadyUndone,
    NotDone,
    Stopped,
    AuditFailed,
    RollbackFailed,
}

/// <summary><paramref name="ProposedRuleId"/> is the 'ask' rule proposed after a successful undo (null when none was stored).</summary>
public sealed record UndoOutcome(UndoResult Result, string? ProposedRuleId);

/// <summary>
/// Broker/UIA plan S1: keeps, in memory and for at most <see cref="MaxPlans"/> plans, the <see cref="PlanRunReport"/> of each run and the
/// snapshots its executor took, so the owner can review the run and undo one done step. An undo is refused while the emergency stop is on
/// (the prudent reading: the stop halts every action, an undo included), for an invalid id, an unknown step, a step that is not done, has no
/// snapshot or shares its id with another step; the claim is atomic, so two concurrent undos roll back once. The undo is audited as
/// <c>autonomy.undo_started</c> before the rollback (no audit, no rollback) and <c>autonomy.undo</c> with its outcome for every call. After a
/// successful undo the assistant proposes an 'ask' rule on the step scope through <see cref="OwnerRuleService.Propose"/>: it stays
/// <c>proposed</c>, so it is not in force until the owner activates it. Its text is a constant: plan content never reaches the register.
/// </summary>
public sealed class PlanSummary
{
    public const int MaxPlans = 100;
    public const string UndoAction = "autonomy.undo";
    public const string UndoStartedAction = "autonomy.undo_started";
    public const string UndoRuleAction = "autonomy.undo_rule";
    public const string RuleText = "Un passo eseguito in autonomia è stato annullato dal proprietario: chiedi conferma prima di ripetere questa azione.";

    // Mirrors the operation table of AutonomyGuard (private there) to name the capability scope of a step; an operation not listed proposes no rule.
    private static readonly IReadOnlyDictionary<string, string> VisionOperations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["screenshot"] = CapabilityIds.UiVision,
        ["describe_screen"] = CapabilityIds.UiVision,
    };

    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly OwnerRuleService _rules;
    private readonly object _gate = new();
    private readonly Dictionary<string, PlanEntry> _plans = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();

    public PlanSummary(AuditLedger audit, CapabilityEmergencyStop stop, OwnerRuleService rules)
    {
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    }

    /// <summary>Runs the plan through <paramref name="runner"/> unchanged, keeping the snapshots the executor takes, and records the result.</summary>
    public async Task<PlanRunReport> RunAsync(ActionPlanRunner runner, ActionPlan plan, IStepExecutor executor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(executor);

        var recording = new RecordingExecutor(executor);
        var report = await runner.RunAsync(plan, recording, ct).ConfigureAwait(false);
        Record(plan, report, recording.Snapshots, executor);
        return report;
    }

    internal void Record(ActionPlan plan, PlanRunReport report, IReadOnlyDictionary<string, StepSnapshot> snapshots, IStepExecutor executor)
    {
        if (!IsValidId(plan.Id))
            return;

        var steps = plan.Steps.ToLookup(s => s.Id, StringComparer.Ordinal);
        var entries = report.Steps.Select(r =>
        {
            var unique = steps[r.StepId].Count() == 1;
            var step = unique ? steps[r.StepId].First() : null;
            var snapshot = unique && snapshots.TryGetValue(r.StepId, out var s) ? s : null;
            return new StepEntry(r.StepId, r.Status, r.Undoable && step is not null && snapshot is not null, step, snapshot);
        }).ToList();

        lock (_gate)
        {
            if (_plans.Remove(plan.Id))
                _order.Remove(plan.Id);
            _plans[plan.Id] = new PlanEntry(plan, entries, report.Completed, executor);
            _order.AddLast(plan.Id);
            while (_order.Count > MaxPlans)
            {
                _plans.Remove(_order.First!.Value);
                _order.RemoveFirst();
            }
        }
    }

    public PlanSummaryView? Get(string planId)
    {
        lock (_gate)
        {
            return planId is not null && _plans.TryGetValue(planId, out var entry)
                ? new PlanSummaryView(entry.Plan.Id, entry.Steps.Select(s => new PlanSummaryStep(s.StepId, s.Status, s.Undoable && s.Status == StepStatus.Done)).ToList(), entry.Completed)
                : null;
        }
    }

    public async Task<UndoOutcome> UndoAsync(string planId, string stepId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            TryAudit(UndoAction, "cancelled", IsValidId(planId) && IsValidId(stepId) ? planId + "/" + stepId : AutonomyGuard.InvalidNodeId, null);
            ct.ThrowIfCancellationRequested();
        }

        if (!IsValidId(planId) || !IsValidId(stepId))
            return Refuse(UndoResult.InvalidId, AutonomyGuard.InvalidNodeId);

        var nodeId = planId + "/" + stepId;
        StepEntry? step;
        PlanEntry? plan;
        lock (_gate)
        {
            plan = _plans.GetValueOrDefault(planId);
            step = plan?.Steps.FirstOrDefault(s => s.StepId == stepId);
            if (plan is null || step is null)
                return Refuse(UndoResult.NotFound, nodeId);
            if (_stop.IsActive)
                return Refuse(UndoResult.Stopped, nodeId);
            if (step.Status == StepStatus.RolledBack || step.Undoing)
                return Refuse(UndoResult.AlreadyUndone, nodeId);
            if (step.Status != StepStatus.Done)
                return Refuse(UndoResult.NotDone, nodeId);
            if (!step.Undoable || step.Step is null || step.Snapshot is null)
                return Refuse(UndoResult.NotUndoable, nodeId);

            // Claim before the side effect: a concurrent undo sees Undoing and is refused.
            step.Undoing = true;
        }

        // Fail closed: an undo whose start cannot be audited does not run.
        if (!TryAudit(UndoStartedAction, "started", nodeId, step.Step))
        {
            Release(step);
            return Refuse(UndoResult.AuditFailed, nodeId);
        }

        // The stop may have engaged between the check and the claim.
        if (_stop.IsActive)
        {
            Release(step);
            return Refuse(UndoResult.Stopped, nodeId);
        }

        try
        {
            // Like the runner's own rollback, it is not cancelled half way: a partial restore is worse than none.
            await plan.Executor.RollbackAsync(step.Step, step.Snapshot, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The machine may be left half restored: never retried silently, never shown as undoable again.
            lock (_gate)
            {
                step.Status = StepStatus.Failed;
                step.Undoing = false;
            }

            return Refuse(UndoResult.RollbackFailed, nodeId);
        }

        lock (_gate)
        {
            step.Status = StepStatus.RolledBack;
            step.Undoing = false;
        }

        TryAudit(UndoAction, Code(UndoResult.Undone), nodeId, step.Step);
        return new UndoOutcome(UndoResult.Undone, ProposeRule(plan.Plan, step.Step, nodeId));
    }

    private string? ProposeRule(ActionPlan plan, ActionStep step, string nodeId)
    {
        var capability = plan.Subsystem switch
        {
            "broker" => CapabilityIds.Broker,
            "ui" => VisionOperations.GetValueOrDefault(step.Operation, CapabilityIds.UiAutomation),
            _ => null,
        };
        var scope = capability is null ? null : OwnerRuleScopes.Action(capability);
        if (scope is null || !OwnerRuleScopes.IsValid(scope))
        {
            TryAudit(UndoRuleAction, "no_scope", nodeId, step);
            return null;
        }

        try
        {
            var rule = _rules.Propose(new OwnerRuleInput(RuleText, scope, OwnerRuleEffects.Ask, null), OwnerRuleActors.Assistant);
            TryAudit(UndoRuleAction, "proposed", nodeId, step);
            return rule.Id;
        }
        catch (Exception)
        {
            TryAudit(UndoRuleAction, "failed", nodeId, step);
            return null;
        }
    }

    private void Release(StepEntry step)
    {
        lock (_gate)
            step.Undoing = false;
    }

    private UndoOutcome Refuse(UndoResult result, string nodeId)
    {
        TryAudit(UndoAction, Code(result), nodeId, null);
        return new UndoOutcome(result, null);
    }

    /// <summary>Writes ids, outcome and risk only, never arguments or snapshot data.</summary>
    private bool TryAudit(string action, string outcome, string nodeId, ActionStep? step)
    {
        try
        {
            _audit.Write(AutonomyGuard.Actor, action, outcome, "autonomy: undo of a done step", string.Empty, step?.Risk.ToString() ?? string.Empty, string.Empty, nodeId);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Code(UndoResult result) => result switch
    {
        UndoResult.Undone => "undone",
        UndoResult.InvalidId => "invalid_id",
        UndoResult.NotFound => "not_found",
        UndoResult.NotUndoable => "not_undoable",
        UndoResult.AlreadyUndone => "already_undone",
        UndoResult.NotDone => "not_done",
        UndoResult.Stopped => "stopped",
        UndoResult.AuditFailed => "audit_failed",
        _ => "rollback_failed",
    };

    /// <summary>The guard's id grammar, minus "..": an id never looks like a path segment walk.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= AutonomyGuard.MaxIdLength && !id.Contains("..", StringComparison.Ordinal)
        && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-' or ':');

    private sealed record PlanEntry(ActionPlan Plan, IReadOnlyList<StepEntry> Steps, bool Completed, IStepExecutor Executor);

    private sealed class StepEntry(string stepId, StepStatus status, bool undoable, ActionStep? step, StepSnapshot? snapshot)
    {
        public string StepId { get; } = stepId;
        public StepStatus Status { get; set; } = status;
        public bool Undoable { get; } = undoable;
        public bool Undoing { get; set; }
        public ActionStep? Step { get; } = step;
        public StepSnapshot? Snapshot { get; } = snapshot;
    }

    /// <summary>Passes every call through and keeps the snapshot of each step (the runner calls it one step at a time).</summary>
    private sealed class RecordingExecutor(IStepExecutor inner) : IStepExecutor
    {
        private readonly Dictionary<string, StepSnapshot> _snapshots = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, StepSnapshot> Snapshots => _snapshots;

        public async Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct)
        {
            var snapshot = await inner.SnapshotAsync(step, ct).ConfigureAwait(false);
            if (snapshot is not null)
                _snapshots[step.Id] = snapshot;
            return snapshot;
        }

        public Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct) => inner.ExecuteAsync(step, ct);

        public Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct) => inner.VerifyAsync(step, outcome, ct);

        public Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct) => inner.RollbackAsync(step, snapshot, ct);
    }
}
