using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;

namespace Ryzhuk.Assistant.Core.Orchestration;

/// <summary>What happened to a delegation request; <see cref="Ran"/> is the only outcome in which an executor was asked.</summary>
public static class DelegationOutcomes
{
    public const string Ran = "ran";
    public const string NotOwner = "not_owner";
    public const string InvalidId = "invalid_id";
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";
    public const string EmergencyStop = "emergency_stop";

    /// <summary>TASK-046d: the owner's verdict was stored and the activity moved.</summary>
    public const string Recorded = "recorded";

    /// <summary>TASK-046d: the verdict is not "accepted" or "rejected".</summary>
    public const string InvalidVerdict = "invalid_verdict";
}

/// <summary>The answer to a delegation: the run (null when nothing ran), the outcome code and the certainty of the run (see <see cref="AgentCertainty"/>).</summary>
public sealed record DelegationResult(ExecutionResult? Run, string Outcome, string? Certainty);

/// <summary>TASK-046d: the answer to the owner's verdict on a delegated run; <see cref="ActivityStatus"/> is the new status only when <see cref="Outcome"/> is <see cref="DelegationOutcomes.Recorded"/>.</summary>
public sealed record ActivityVerdictResult(string Outcome, string? ActivityStatus);

/// <summary>
/// TASK-046b (vision V7): the owner hands ONE goal activity to the best executor. The orchestrator builds a minimal task package
/// (the activity text, the goal title/metric/criteria; never other goals, memory or ids in the prompt), runs it through
/// <see cref="ExecutionService.RunBestAsync"/> (so every gate, budget and approval still applies) and moves the activity to "doing"
/// only when the run was accepted (completed, submitted or waiting for the owner's approval). Owner origin only; a malformed id, an
/// unknown or foreign activity, an activity that is not open, a goal that is not active and an active emergency stop are refused before any executor is asked.
/// A second delegation of the same activity while the first is in flight is a conflict (claimed before the paid call).
/// </summary>
public sealed class Orchestrator
{
    internal const string ResultSchema = "Rispondi in italiano: esito (fatto/non fatto), cosa hai fatto, prossima azione suggerita.";
    internal const string DefaultCriteria = "Completare l'attività indicata";
    private const string AuditAction = "orchestrator.delegate";
    private const string VerdictAuditAction = "orchestrator.verdict";

    private readonly GoalService _goals;
    private readonly ExecutionService _executions;
    private readonly CapabilityEmergencyStop _stop;
    private readonly AuditLedger _audit;
    private readonly Lock _claimGate = new();
    private readonly HashSet<string> _inFlight = new(StringComparer.Ordinal);

    public Orchestrator(GoalService goals, ExecutionService executions, CapabilityEmergencyStop stop, AuditLedger audit)
    {
        _goals = goals;
        _executions = executions;
        _stop = stop;
        _audit = audit;
    }

    public async Task<DelegationResult> DelegateActivityAsync(string goalId, string activityId, ActionOrigin origin, CancellationToken ct)
    {
        // Ids are untrusted until they match the pattern: a refusal before that never echoes them.
        if (!ChatTurnOrigin.IsOwner(origin))
        {
            return Deny(DelegationOutcomes.NotOwner, "origin is not owner_command");
        }

        if (!TaskPackageValidator.IsGoalId(goalId) || !TaskPackageValidator.IsActivityId(activityId))
        {
            return Deny(DelegationOutcomes.InvalidId, "malformed id");
        }

        var ids = $"goal={goalId} activity={activityId}";
        if (_stop.IsActive)
        {
            return Deny(DelegationOutcomes.EmergencyStop, "emergency stop active", ids);
        }

        // Claimed before anything is read or paid: a second caller (or a double click) cannot start the same activity twice.
        lock (_claimGate)
        {
            if (!_inFlight.Add(activityId))
            {
                return Deny(DelegationOutcomes.Conflict, "delegation already in progress", ids);
            }
        }

        var keepClaim = false;
        try
        {
            if (_goals.GetGoal(goalId) is not { } view)
            {
                return Deny(DelegationOutcomes.NotFound, "goal not found", ids);
            }

            // TASK-046c: a paused, done or cancelled goal hands out no work; the owner resumes it first.
            if (view.Goal.Status != GoalStatuses.Active)
            {
                return Deny(DelegationOutcomes.Conflict, "goal is " + view.Goal.Status, ids);
            }

            var activities = _goals.ListActivities(goalId);
            var activity = activities.FirstOrDefault(a => string.Equals(a.Id, activityId, StringComparison.Ordinal));
            if (activity is null)
            {
                return Deny(DelegationOutcomes.NotFound, "activity not found in this goal", ids);
            }

            if (activity.Status is not (ActivityStatuses.Todo or ActivityStatuses.Blocked))
            {
                return Deny(DelegationOutcomes.Conflict, "activity is " + activity.Status, ids);
            }

            // Starting needs every dependency done: refuse now rather than pay for a run whose result cannot be recorded.
            if (activity.DependsOn.Any(dep => activities.FirstOrDefault(a => a.Id == dep)?.Status != ActivityStatuses.Done))
            {
                return Deny(DelegationOutcomes.Conflict, "dependencies open", ids);
            }

            // Re-checked at the commit point: the stop may have engaged while the goal was read.
            if (_stop.IsActive)
            {
                return Deny(DelegationOutcomes.EmergencyStop, "emergency stop active", ids);
            }

            var package = BuildPackage(view.Goal, activity);
            var correlation = "act:" + activityId + ":" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
            ExecutionResult run;
            try
            {
                run = await _executions.RunBestAsync(package, origin, correlation, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The activity stays as it was; whatever the executor service booked for the cancelled call stays in its own ledger.
                SafeAudit("deny", "cancelled", ids);
                throw;
            }

            // An owner request (no executor could take the work) is not a run that started: the activity stays todo.
            var accepted = run.Status is ExecutionStatus.Completed or ExecutionStatus.Submitted
                || (run.Status == ExecutionStatus.ApprovalRequired && run.ReasonCode != "owner_request");
            var reason = run.ReasonCode;
            if (accepted)
            {
                try
                {
                    _goals.UpdateActivity(activityId, new ActivityUpdate(Status: ActivityStatuses.Doing));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The run happened (and may have been paid): report it, but say the activity did not move. The state is now unknown,
                    // so the claim is NOT released (see finally): a second Delega of this activity is a 409 until the host restarts,
                    // never a second payment. Whatever the store threw must not become a 500 that invites the owner to pay again.
                    reason = "state_not_updated";
                    keepClaim = true;
                }
            }

            SafeAudit(accepted ? "allow" : "deny", reason, $"{ids} executor={run.ExecutorId} status={run.Status} run={run.RunId}");
            // COORD4: the caller must see that the run happened but the activity did not move (in memory only; the stored run keeps its own reason).
            if (keepClaim)
            {
                run = run with { ReasonCode = reason };
            }

            return new DelegationResult(run, DelegationOutcomes.Ran, AgentCertainty.For(run.Status, run.Verdict));
        }
        finally
        {
            if (!keepClaim)
            {
                lock (_claimGate)
                {
                    _inFlight.Remove(activityId);
                }
            }
        }
    }

    /// <summary>
    /// TASK-046d: the owner's verdict on a run that was delegated for this activity. "accepted" stores the verdict through
    /// <see cref="ExecutionService.RecordVerdict"/> (which refuses a run that is not completed with an artifact) and only then moves the
    /// activity doing -> done; "rejected" stores the verdict and moves it doing -> todo, so it can be delegated again. A run whose request
    /// message names another goal or activity is a 404. Owner origin only; the same claim as <see cref="DelegateActivityAsync"/> serializes
    /// verdicts and delegations of one activity, so a double "accepted" moves the activity once. Audited as <c>orchestrator.verdict</c>.
    /// </summary>
    public Task<ActivityVerdictResult> RecordActivityVerdictAsync(string goalId, string activityId, string? runId, string? verdict, ActionOrigin origin, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ChatTurnOrigin.IsOwner(origin))
        {
            return Task.FromResult(DenyVerdict(DelegationOutcomes.NotOwner, "origin is not owner_command"));
        }

        if (!TaskPackageValidator.IsGoalId(goalId) || !TaskPackageValidator.IsActivityId(activityId) || !TaskPackageValidator.IsRunId(runId))
        {
            return Task.FromResult(DenyVerdict(DelegationOutcomes.InvalidId, "malformed id"));
        }

        ExecutionVerdict parsed;
        switch (verdict)
        {
            case "accepted":
                parsed = ExecutionVerdict.Accepted;
                break;
            case "rejected":
                parsed = ExecutionVerdict.Rejected;
                break;
            default:
                return Task.FromResult(DenyVerdict(DelegationOutcomes.InvalidVerdict, "invalid verdict"));
        }

        var ids = $"goal={goalId} activity={activityId} run={runId} verdict={verdict}";
        if (_stop.IsActive)
        {
            return Task.FromResult(DenyVerdict(DelegationOutcomes.EmergencyStop, "emergency stop active", ids));
        }

        lock (_claimGate)
        {
            if (!_inFlight.Add(activityId))
            {
                return Task.FromResult(DenyVerdict(DelegationOutcomes.Conflict, "activity busy", ids));
            }
        }

        try
        {
            return Task.FromResult(RecordVerdictClaimed(goalId, activityId, runId!, parsed, origin, ids));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A goal or registry store that throws while reading is a refusal with an audit record, never a 500.
            return Task.FromResult(DenyVerdict(DelegationOutcomes.Conflict, "store_error", ids));
        }
        finally
        {
            lock (_claimGate)
            {
                _inFlight.Remove(activityId);
            }
        }
    }

    /// <summary>COORD8: the stored record of one run (status, artifact id, recorded owner verdict), read-only; null when unknown.</summary>
    public ExecutionResult? FindRun(string runId) => _executions.GetResult(runId);

    private ActivityVerdictResult RecordVerdictClaimed(string goalId, string activityId, string runId, ExecutionVerdict verdict, ActionOrigin origin, string ids)
    {
        if (_goals.GetGoal(goalId) is null)
        {
            return DenyVerdict(DelegationOutcomes.NotFound, "goal not found", ids);
        }

        var activity = _goals.ListActivities(goalId).FirstOrDefault(a => string.Equals(a.Id, activityId, StringComparison.Ordinal));
        if (activity is null)
        {
            return DenyVerdict(DelegationOutcomes.NotFound, "activity not found in this goal", ids);
        }

        if (activity.Status != ActivityStatuses.Doing)
        {
            return DenyVerdict(DelegationOutcomes.Conflict, "activity is " + activity.Status, ids);
        }

        // The run must be one the registry recorded for THIS goal and activity: a run id of another activity changes nothing.
        var request = _executions.FindRunRequest(runId);
        if (request is null
            || !string.Equals(request.ProjectId, goalId, StringComparison.Ordinal)
            || !string.Equals(request.ActivityId, activityId, StringComparison.Ordinal))
        {
            return DenyVerdict(DelegationOutcomes.NotFound, "run not of this activity", ids);
        }

        // Only the current attempt can be judged: a stale tab or a replay on an older run of this activity (same delegation chain =
        // same correlation) must not close or reopen the delegation that is running now.
        if (_executions.FindLatestActivityRequest(goalId, activityId) is not { } latest
            || !string.Equals(latest.CorrelationId, request.CorrelationId, StringComparison.Ordinal))
        {
            return DenyVerdict(DelegationOutcomes.Conflict, "stale run", ids);
        }

        // A verdict already given is never turned around (rejected -> accepted or the reverse); the same verdict again is a safe retry.
        if (_executions.GetResult(runId) is { Verdict: not ExecutionVerdict.Unverified } judged && judged.Verdict != verdict)
        {
            return DenyVerdict(DelegationOutcomes.Conflict, "verdict already given", ids);
        }

        // Re-checked at the commit point.
        if (_stop.IsActive)
        {
            return DenyVerdict(DelegationOutcomes.EmergencyStop, "emergency stop active", ids);
        }

        // Accepted is refused here for a run without evidence (not completed, no artifact, or never stored because it was refused or is
        // waiting for an approval); a verdict on a run that was never stored is refused too. Either way the activity has not moved yet.
        bool stored;
        try
        {
            stored = _executions.RecordVerdict(runId, verdict, origin);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The executor ledger or its audit write failed: the verdict may or may not be stored, so the activity does not move and the
            // owner gets a 409 (never a 500); repeating the same verdict is safe because the stored value would be the same.
            return DenyVerdict(DelegationOutcomes.Conflict, "verdict_store_failed", ids);
        }

        if (!stored)
        {
            return DenyVerdict(DelegationOutcomes.Conflict, "verdict not recorded", ids);
        }

        var target = verdict == ExecutionVerdict.Accepted ? ActivityStatuses.Done : ActivityStatuses.Todo;
        try
        {
            _goals.UpdateActivity(activityId, new ActivityUpdate(Status: target));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The verdict is stored and stays; the activity did not move (e.g. a dependency was reopened). The owner retries later.
            return DenyVerdict(DelegationOutcomes.Conflict, "state_not_updated", ids);
        }

        SafeAudit("allow", "recorded", ids + " status=" + target, VerdictAuditAction);
        return new ActivityVerdictResult(DelegationOutcomes.Recorded, target);
    }

    private ActivityVerdictResult DenyVerdict(string outcome, string reason, string detail = "")
    {
        SafeAudit("deny", reason, detail, VerdictAuditAction);
        return new ActivityVerdictResult(outcome, null);
    }

    /// <summary>
    /// The minimal package for one activity. Only the activity title and next action, the goal title/metric/target/unit and the goal
    /// criteria reach the executor; the goal and activity ids travel in <see cref="TaskPackage.ProjectId"/>/<see cref="TaskPackage.ActivityId"/>
    /// for the registry and are never part of the rendered prompt.
    /// </summary>
    public static TaskPackage BuildPackage(Goal goal, Activity activity)
    {
        var text = new StringBuilder("Attività: ").Append(activity.Title);
        if (!string.IsNullOrWhiteSpace(activity.NextAction))
        {
            text.Append("\nProssima azione: ").Append(activity.NextAction);
        }

        var memory = new StringBuilder("Obiettivo: ").Append(goal.Title);
        if (!string.IsNullOrWhiteSpace(goal.Metric) || goal.Target != 0)
        {
            memory.Append("\nMisura: ").Append(goal.Metric).Append(" (attuale ")
                .Append(goal.Current.ToString("0.##", CultureInfo.InvariantCulture)).Append(" su ")
                .Append(goal.Target.ToString("0.##", CultureInfo.InvariantCulture)).Append(' ').Append(goal.Unit).Append(')');
        }

        if (goal.Criteria.Count > 0)
        {
            memory.Append("\nCriteri di successo dell'obiettivo: ").AppendJoin("; ", goal.Criteria);
        }

        var routed = TaskRouter.Decide(activity.Title + " " + activity.NextAction).Capability;
        var criteria = goal.Criteria.Count > 0 ? string.Join("; ", goal.Criteria) : DefaultCriteria;
        return new TaskPackage(
            routed == ExecutorCapabilities.None ? ExecutorCapabilities.Writing : routed,
            Clip(text.ToString(), TaskPackageValidator.MaxGoalChars),
            Clip(memory.ToString(), TaskPackageValidator.MaxMemoryChars),
            Clip(criteria, TaskPackageValidator.MaxCriteriaChars),
            TaskBudget.Default,
            ResultSchema)
        {
            ProjectId = goal.Id,
            ActivityId = activity.Id,
        };
    }

    /// <summary>Cuts at <paramref name="max"/> characters without splitting a surrogate pair.</summary>
    private static string Clip(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var length = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..length];
    }

    private DelegationResult Deny(string outcome, string reason, string detail = "")
    {
        SafeAudit("deny", reason, detail);
        return new DelegationResult(null, outcome, null);
    }

    /// <summary>The audit line carries ids, executor, status and reason code only (never the activity text). A failing audit write never changes the outcome that was already decided.</summary>
    private void SafeAudit(string outcome, string reason, string detail, string action = AuditAction)
    {
        try
        {
            _audit.Write(actor: "assistant", action: action, outcome: outcome, reason: reason, detail: detail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail-open on the record only: the decision (deny, or an already paid run) stands.
        }
    }
}
