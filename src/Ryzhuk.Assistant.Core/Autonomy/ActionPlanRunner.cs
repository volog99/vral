using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>
/// Runs an <see cref="ActionPlan"/> step by step (PrivilegedBroker plan T3). Every step passes <see cref="AutonomyGuard.Decide"/> first, whose
/// mode comes from the caller's live configuration: the runner never chooses or raises it. Only an Allow reaches the executor; the first step
/// that is not done ends the run. A step that fails its verify is rolled back with its own snapshot; an executor exception is caught, the step
/// is rolled back when a snapshot exists and the run ends. The emergency stop and the caller's token are checked before every step and cancel
/// the executor's token. Each step writes <c>autonomy.</c> audit records with ids, status and risk only: never arguments or command text.
/// </summary>
public sealed class ActionPlanRunner
{
    public const string StartedAction = "autonomy.step_started";
    public const string StepAction = "autonomy.step";
    public const string RollbackFailedAction = "autonomy.rollback_failed";
    public const string NotRunOutcome = "not_run";

    private readonly AutonomyGuard _guard;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop;
    private readonly string? _approvedMissionId;

    /// <summary><paramref name="approvedMissionId"/> is passed to <see cref="AutonomyGuard.Decide"/> unchanged (null: no approved mission).</summary>
    public ActionPlanRunner(AutonomyGuard guard, AuditLedger audit, CapabilityEmergencyStop stop, string? approvedMissionId)
    {
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _approvedMissionId = approvedMissionId;
    }

    public async Task<PlanRunReport> RunAsync(ActionPlan plan, IStepExecutor executor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(executor);

        var reports = new List<StepReport>();
        var halted = false;
        foreach (var step in plan.Steps)
        {
            if (halted || ct.IsCancellationRequested || _stop.IsActive)
            {
                halted = true;
                TryAudit(plan, step, StepAction, NotRunOutcome, "autonomy: run halted before this step");
                continue;
            }

            var report = await RunStepAsync(plan, step, executor, ct).ConfigureAwait(false);
            reports.Add(report);
            TryAudit(plan, step, StepAction, Code(report.Status), "autonomy: step finished");
            halted = report.Status != StepStatus.Done;
        }

        return new PlanRunReport(reports, !halted && reports.Count == plan.Steps.Count);
    }

    private async Task<StepReport> RunStepAsync(ActionPlan plan, ActionStep step, IStepExecutor executor, CancellationToken ct)
    {
        PolicyDecision decision;
        try
        {
            decision = _guard.Decide(plan, step, _approvedMissionId);
        }
        catch (Exception)
        {
            TryAudit(plan, step, AutonomyGuard.DeniedAction, "Deny", "autonomy: guard failed, step refused");
            return new StepReport(step.Id, StepStatus.Denied, false);
        }

        if (decision.Decision == PolicyOutcome.RequireApproval)
            return new StepReport(step.Id, StepStatus.AwaitingApproval, false);
        if (decision.Decision != PolicyOutcome.Allow)
            return new StepReport(step.Id, StepStatus.Denied, false);

        // Fail closed: a step whose start cannot be audited does not run.
        if (!TryAudit(plan, step, StartedAction, decision.Decision.ToString(), "autonomy: step allowed"))
            return new StepReport(step.Id, StepStatus.Denied, false);

        using var link = _stop.LinkTo(ct);
        StepSnapshot? snapshot = null;
        try
        {
            snapshot = await executor.SnapshotAsync(step, link.Token).ConfigureAwait(false);

            // The policy asks for a snapshot (G3+, destructive, config change): without one the step could not be undone, so it does not run.
            // The stop is re-read here too: the link cancels on the thread pool, so its token can lag an Engage that raced with the link.
            if ((decision.SnapshotRequired && snapshot is null) || _stop.IsActive || link.Token.IsCancellationRequested)
                return new StepReport(step.Id, StepStatus.Failed, false);

            var outcome = await executor.ExecuteAsync(step, link.Token).ConfigureAwait(false);
            if (outcome.Succeeded && await executor.VerifyAsync(step, outcome, link.Token).ConfigureAwait(false))
                return new StepReport(step.Id, StepStatus.Done, snapshot is not null);

            return new StepReport(step.Id, snapshot is not null && await TryRollbackAsync(plan, step, snapshot, executor).ConfigureAwait(false) ? StepStatus.RolledBack : StepStatus.Failed, false);
        }
        catch (Exception)
        {
            if (snapshot is not null)
                await TryRollbackAsync(plan, step, snapshot, executor).ConfigureAwait(false);
            return new StepReport(step.Id, StepStatus.Failed, false);
        }
    }

    // The rollback restores the state the step changed, so it is not cancelled by the stop or the caller's token that ended the step.
    // A rollback that fails leaves the machine changed: it gets its own audit record so it never looks like a clean undo.
    private async Task<bool> TryRollbackAsync(ActionPlan plan, ActionStep step, StepSnapshot snapshot, IStepExecutor executor)
    {
        try
        {
            await executor.RollbackAsync(step, snapshot, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            TryAudit(plan, step, RollbackFailedAction, "failed", "autonomy: rollback failed, step left changed");
            return false;
        }
    }

    /// <summary>Writes ids, status and risk only; an id that fails the guard's grammar is stored as <see cref="AutonomyGuard.InvalidNodeId"/>.</summary>
    private bool TryAudit(ActionPlan plan, ActionStep step, string action, string outcome, string reason)
    {
        var nodeId = IsValidId(plan.Id) && IsValidId(step.Id) ? plan.Id + "/" + step.Id : AutonomyGuard.InvalidNodeId;
        try
        {
            _audit.Write(AutonomyGuard.Actor, action, outcome, reason, string.Empty, step.Risk.ToString(), string.Empty, nodeId);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Code(StepStatus status) => status switch
    {
        StepStatus.Done => "done",
        StepStatus.RolledBack => "rolled_back",
        StepStatus.Failed => "failed",
        StepStatus.AwaitingApproval => "awaiting_approval",
        _ => "denied",
    };

    // Same grammar as AutonomyGuard (kept private there): raw plan text never reaches the ledger.
    private static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= AutonomyGuard.MaxIdLength
        && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-' or ':');
}
