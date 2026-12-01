using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Goals;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class RunOutcomes
{
    public const string Ok = "ok";
    public const string NotOwner = "not_owner";
    public const string InvalidId = "invalid_id";
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";
    public const string EmergencyStop = "emergency_stop";
    public const string PlanInvalid = "plan_invalid";
    public const string StalePlan = "stale_plan";
}

public sealed record RunCommandResult(string Outcome, CoordinatorRun? Run, string? Code);

public sealed record JournalPage(IReadOnlyList<JournalEntry> Entries, bool ChainOk);

/// <summary>
/// COORD6A: creates a run from a goal and executes the owner's commands on it (plan decision, pause, resume, cancel). Every command needs an
/// owner origin; ids are validated before any use and never echoed; every deny writes an audit row <c>coordinator.*</c>. The plan approval is
/// bound to the plan version. Cards are resolved only after an owner decision (decide, cancel), never by the coordinator on its own.
/// </summary>
public sealed class CoordinatorRunService(CoordinatorStore store, CoordinatorJournal journal, GoalService goals, ICoordinatorCards cards, CapabilityEmergencyStop stop, AuditLedger audit, TimeProvider time, CoordinatorEscrow escrow)
{
    private const string AuditPrefix = "coordinator.";
    private const int MaxJournalPage = 200;
    private const int CancelAttempts = 3;

    public RunCommandResult Create(string goalId, ActionOrigin origin)
    {
        if (!IsOwner(origin))
        {
            return Deny("create", RunOutcomes.NotOwner, null, DetailOf("goal", goalId, TaskPackageValidator.IsGoalId));
        }

        if (!TaskPackageValidator.IsGoalId(goalId))
        {
            return Deny("create", RunOutcomes.InvalidId, null, null);
        }

        var detail = "goal=" + goalId;
        GoalView? view;
        IReadOnlyList<Activity> activities;
        try
        {
            view = goals.GetGoal(goalId);
            activities = view is null ? [] : goals.ListActivities(goalId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Deny("create", RunOutcomes.Conflict, "goal_unreadable", detail);
        }

        if (view is null)
        {
            return Deny("create", RunOutcomes.NotFound, null, detail);
        }

        if (view.Goal.Status != GoalStatuses.Active)
        {
            return Deny("create", RunOutcomes.Conflict, "goal_not_active", detail);
        }

        var done = activities.Where(a => a.Status == ActivityStatuses.Done).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var nodes = activities
            .Where(a => a.Status is ActivityStatuses.Todo or ActivityStatuses.Blocked)
            .Select(a => new CoordinatorNodeInput(a.Id, NodeKinds.Research, a.DependsOn.Where(d => !done.Contains(d)).ToList(), a.Id, NodeRisks.Medium))
            .ToList();
        var check = PlanValidator.Validate(nodes);
        if (!check.Ok)
        {
            return Deny("create", RunOutcomes.PlanInvalid, check.Code, detail);
        }

        // The live-run unique index is the only duplicate guard: two parallel creates cannot both insert.
        var run = store.CreateRun(goalId, "internal", nodes, time.GetUtcNow());
        if (run is null)
        {
            return Deny("create", RunOutcomes.Conflict, "run_exists", detail);
        }

        var failure = "journal_unavailable";
        try
        {
            journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
            var plan = CoordinatorTransitions.Run(RunStates.Proposed, RunEvents.PlanRequested, Policy(RunEvents.PlanRequested, run.Id));
            if (plan.Refusal is not null || !store.TrySetRunState(run.Id, RunStates.Proposed, plan.State))
            {
                throw new InvalidOperationException("plan_requested was not applied");
            }

            journal.Append(run.Id, null, JournalEvents.PlanProposed, new JournalData(PlanVersion: run.PlanVersion));
            failure = "card_unavailable";
            cards.Raise(CoordinatorCardCodes.ApprovePlan, run.Id, null, run.PlanVersion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No live run may wait for an approval that is not on the owner's screen: close it and let a new create retry.
            Abort(run.Id);
            return Deny("create", RunOutcomes.Conflict, failure, detail + " run=" + run.Id);
        }

        Allow("create", detail + " run=" + run.Id);
        return new RunCommandResult(RunOutcomes.Ok, store.GetRun(run.Id) ?? run with { State = RunStates.AwaitingPlan }, null);
    }

    public RunCommandResult DecidePlan(string runId, string decision, int planVersion, ActionOrigin origin)
    {
        const string action = "decide_plan";
        if (Precheck(action, runId, origin) is { } refused)
        {
            return refused;
        }

        var detail = "run=" + runId;
        var approve = decision == "approve";
        if (!approve && decision != "reject")
        {
            return Deny(action, RunOutcomes.InvalidId, "invalid_decision", detail);
        }

        if (store.GetRun(runId) is not { } run)
        {
            return Deny(action, RunOutcomes.NotFound, null, detail);
        }

        var evt = approve ? RunEvents.PlanApproved : RunEvents.PlanRejected;
        // One policy snapshot decides the run and every node: a stop engaged later cannot leave an ok approval with nodes stuck proposed
        // (Assign re-checks the stop before any effect).
        var policy = Policy(evt, runId);
        var transition = CoordinatorTransitions.Run(run.State, evt, policy);
        if (transition.Refusal is { } refusal)
        {
            return Refused(action, refusal, detail);
        }

        if (planVersion != run.PlanVersion)
        {
            return Deny(action, RunOutcomes.StalePlan, null, detail);
        }

        if (!store.TrySetRunState(runId, run.State, transition.State))
        {
            return Deny(action, RunOutcomes.Conflict, "state_changed", detail);
        }

        try
        {
            journal.Append(runId, null, approve ? JournalEvents.PlanApproved : JournalEvents.PlanRejected,
                approve ? new JournalData(Code: ChatTurnOrigin.ChannelOf(origin) ?? "unknown", PlanVersion: run.PlanVersion) : new JournalData(PlanVersion: run.PlanVersion));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An approval that is not journaled never delegates: put the run back to waiting. If the run moved meanwhile (a pause landed
            // in the window) the rollback cannot apply: cancel it, so no state of it can ever reach a ready node without an approval row.
            if (!store.TrySetRunState(runId, transition.State, run.State))
            {
                CancelRun(runId, detail);
            }

            return Deny(action, RunOutcomes.Conflict, "journal_unavailable", detail);
        }

        foreach (var node in store.Nodes(runId))
        {
            var next = approve
                ? CoordinatorTransitions.Node(node.State, NodeEvents.PlanApproved, policy)
                : CoordinatorTransitions.Node(node.State, NodeEvents.Cancel, policy);
            if (next.Refusal is null)
            {
                store.TrySetNodeState(node.Id, node.State, next.State);
            }
        }

        // A cancel that landed after the run CAS may have swept the nodes before they became ready: sweep again so none stays live.
        if (approve && store.GetRun(runId) is { State: RunStates.Cancelled })
        {
            SweepNodes(runId);
        }

        Resolve(CoordinatorCardCodes.ApprovePlan, runId, null, decision, detail);
        Allow(action, detail + " decision=" + decision);
        return new RunCommandResult(RunOutcomes.Ok, store.GetRun(runId), null);
    }

    public RunCommandResult Pause(string runId, ActionOrigin origin) => Transit("pause", runId, origin, RunEvents.Pause);

    public RunCommandResult Resume(string runId, ActionOrigin origin) => Transit("resume", runId, origin, RunEvents.Resume);

    public RunCommandResult Cancel(string runId, ActionOrigin origin) => Transit("cancel", runId, origin, RunEvents.Cancel);

    public CoordinatorRun? Get(string runId) => store.GetRun(runId);

    public IReadOnlyList<CoordinatorRun> List(int limit) => store.ListRuns(null, Math.Clamp(limit, 1, MaxJournalPage));

    public IReadOnlyList<CoordinatorNode> Nodes(string runId) => store.Nodes(runId);

    public JournalPage Journal(string runId, long afterSeq, int limit) =>
        CoordinatorIds.IsRunId(runId) ? new JournalPage(journal.Read(runId, afterSeq, Math.Clamp(limit, 1, MaxJournalPage)), VerifyOk(runId)) : new JournalPage([], false);

    private RunCommandResult Transit(string action, string runId, ActionOrigin origin, string evt)
    {
        if (Precheck(action, runId, origin) is { } refused)
        {
            return refused;
        }

        var detail = "run=" + runId;
        for (var attempt = 0; attempt < CancelAttempts; attempt++)
        {
            if (store.GetRun(runId) is not { } run)
            {
                return Deny(action, RunOutcomes.NotFound, null, detail);
            }

            // Pause and cancel are never forward transitions: they pass under the emergency stop. Resume re-reads the chain.
            var transition = CoordinatorTransitions.Run(run.State, evt, Policy(evt, runId));
            if (transition.Refusal is { } refusal)
            {
                return Refused(action, refusal, detail);
            }

            if (transition.State != run.State)
            {
                if (!store.TrySetRunState(runId, run.State, transition.State))
                {
                    continue; // lost a race with another command: decide again on the fresh state
                }

                SafeJournal(runId, new JournalData(Code: transition.State));
                if (evt == RunEvents.Cancel)
                {
                    FinishCancel(runId, detail);
                }
            }

            Allow(action, detail);
            return new RunCommandResult(RunOutcomes.Ok, store.GetRun(runId), null);
        }

        return Deny(action, RunOutcomes.Conflict, "state_changed", detail);
    }

    private void CancelRun(string runId, string detail)
    {
        for (var attempt = 0; attempt < CancelAttempts; attempt++)
        {
            if (store.GetRun(runId) is not { } run || RunStates.IsTerminal(run.State))
            {
                break;
            }

            var transition = CoordinatorTransitions.Run(run.State, RunEvents.Cancel, Policy(RunEvents.Cancel, runId));
            if (transition.Refusal is null && store.TrySetRunState(runId, run.State, transition.State))
            {
                SafeJournal(runId, new JournalData(Code: transition.State));
                break;
            }
        }

        FinishCancel(runId, detail);
    }

    // Cancels every node of the run, re-reading until none is left cancellable: a node that moved forward under a concurrent command is caught.
    private void SweepNodes(string runId)
    {
        for (var attempt = 0; attempt < CancelAttempts; attempt++)
        {
            var pending = false;
            foreach (var node in store.Nodes(runId))
            {
                var next = CoordinatorTransitions.Node(node.State, NodeEvents.Cancel, Policy(NodeEvents.Cancel, runId));
                if (next.Refusal is not null || node.State == next.State)
                {
                    continue;
                }

                if (store.TrySetNodeState(node.Id, node.State, next.State))
                {
                    CloseSlot(runId, node);
                }
                else
                {
                    pending = true;
                }
            }

            if (!pending)
            {
                return;
            }
        }
    }

    /// <summary>
    /// A step that may be paid (running, or waiting on its executor run) has its reservation settled as an unknown spend through the escrow, and the closed slot stays (the step's
    /// late settle reads it; deleting it would make the reservation look like none). Any other node just gives its reservation back. A failed escrow keeps the slot, which only
    /// blocks more spend, and is journaled as a gap.
    /// </summary>
    private void CloseSlot(string runId, CoordinatorNode node)
    {
        try
        {
            if (node.State is NodeStates.Running or NodeStates.AwaitingOwner)
            {
                var cost = new CoordinatorCostRow(runId, node.Id, "unknown", "unknown", "unknown", node.Kind, 0, 0, 0, null, CostSources.Estimated, default, node.Id + ":" + node.Attempt.ToString(CultureInfo.InvariantCulture));
                if (!escrow.CloseForCancel(runId, node.Id, cost))
                {
                    store.ReleaseSlot(node.Id);
                }

                return;
            }

            escrow.Release(runId, node.Id);
            store.ReleaseSlot(node.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            try
            {
                journal.Append(runId, node.Id, JournalEvents.Notice, new JournalData(Code: "escrow_not_settled"));
            }
            catch (Exception inner) when (inner is not OperationCanceledException)
            {
                // The reservation stays and blocks more spend; the next chain check reports the gap.
            }
        }
    }

    private void FinishCancel(string runId, string detail)
    {
        SweepNodes(runId);
        var nodes = store.Nodes(runId);

        // The owner's cancel answers every card still open on the run.
        foreach (var code in new[] { CoordinatorCardCodes.ApprovePlan, CoordinatorCardCodes.JournalBroken, CoordinatorCardCodes.LimitReached })
        {
            Resolve(code, runId, null, "cancel", detail);
        }

        foreach (var node in nodes)
        {
            foreach (var code in new[] { CoordinatorCardCodes.UnknownState, CoordinatorCardCodes.Parked })
            {
                Resolve(code, runId, node.Id, "cancel", detail);
            }
        }
    }

    private void Abort(string runId)
    {
        if (store.TrySetRunState(runId, RunStates.Proposed, RunStates.Cancelled) || store.TrySetRunState(runId, RunStates.AwaitingPlan, RunStates.Cancelled))
        {
            foreach (var node in store.Nodes(runId))
            {
                store.TrySetNodeState(node.Id, node.State, NodeStates.Cancelled);
            }

            SafeJournal(runId, new JournalData(Code: RunStates.Cancelled));
        }
    }

    private RunCommandResult? Precheck(string action, string runId, ActionOrigin origin)
    {
        if (!IsOwner(origin))
        {
            return Deny(action, RunOutcomes.NotOwner, null, DetailOf("run", runId, CoordinatorIds.IsRunId));
        }

        return CoordinatorIds.IsRunId(runId) ? null : Deny(action, RunOutcomes.InvalidId, null, null);
    }

    private RunCommandResult Refused(string action, string refusal, string detail) => refusal switch
    {
        TransitionRefusals.EmergencyStop => Deny(action, RunOutcomes.EmergencyStop, null, detail),
        TransitionRefusals.JournalBroken => Deny(action, RunOutcomes.Conflict, TransitionRefusals.JournalBroken, detail),
        _ => Deny(action, RunOutcomes.Conflict, TransitionRefusals.Invalid, detail),
    };

    private TransitionPolicy Policy(string evt, string runId) => new(stop.IsActive, JournalOk: evt != RunEvents.Resume || VerifyOk(runId));

    private bool VerifyOk(string runId)
    {
        try
        {
            return journal.Verify(runId).Ok;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // an unreadable journal is a broken one
        }
    }

    private void SafeJournal(string runId, JournalData data)
    {
        try
        {
            journal.Append(runId, null, JournalEvents.RunState, data);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The state change is already stored; the next chain check reports a gap instead of this call failing.
        }
    }

    private void Resolve(string code, string runId, string? nodeId, string note, string detail)
    {
        try
        {
            cards.Resolve(code, runId, nodeId, note);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The owner's decision stands; the card stays open for the owner to close.
            WriteAudit("resolve_card", "deny", "card_resolve_failed", detail);
        }
    }

    private static bool IsOwner(ActionOrigin? origin) => origin is not null && ChatTurnOrigin.IsOwner(origin);

    private static string? DetailOf(string name, string? id, Func<string?, bool> isValid) => isValid(id) ? $"{name}={id}" : null;

    private RunCommandResult Deny(string action, string outcome, string? code, string? detail)
    {
        WriteAudit(action, "deny", code ?? outcome, detail);
        return new RunCommandResult(outcome, null, code);
    }

    private void Allow(string action, string detail) => WriteAudit(action, "allow", "ok", detail);

    // A failing audit write never changes an outcome that is already decided; ids and codes only (never goal text, never the raw input).
    private void WriteAudit(string action, string outcome, string reason, string? detail)
    {
        try
        {
            audit.Write(actor: "assistant", action: AuditPrefix + action, outcome: outcome, reason: reason, detail: detail ?? string.Empty);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }
    }
}
