using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046d: the owner's verdict on a delegated run closes the activity (accepted: doing -> done) or reopens it (rejected: doing -> todo).</summary>
public sealed class OrchestratorVerdictTests : IDisposable
{
    private readonly ExecutorRig _rig = new();
    private readonly GoalService _goals;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly Orchestrator _orchestrator;

    public OrchestratorVerdictTests()
    {
        _rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        _rig.AllowSpend();
        _goals = new GoalService(new GoalStore(_rig.Paths), _rig.Audit, _rig.Time);
        _orchestrator = new Orchestrator(_goals, _rig.Service, _stop, _rig.Audit);
    }

    public void Dispose() => _rig.Dispose();

    private Goal NewGoal(string title = "Ottenere il primo cliente") =>
        _goals.CreateGoal(new NewGoal(title, 100, 10, "clienti", "pezzi", ["contratto firmato"]));

    private Activity NewActivity(Goal goal, string title = "Ricerca fonti sul mercato") =>
        _goals.AddActivity(new NewActivity(goal.Id, title, NextAction: "Elenca tre fonti"));

    private string Status(Activity activity) => _goals.ListActivities(activity.GoalId).Single(a => a.Id == activity.Id).Status;

    private async Task<(Goal Goal, Activity Activity, string RunId)> DelegatedAsync()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        var delegated = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        return (goal, activity, delegated.Run!.RunId);
    }

    private Task<ActivityVerdictResult> VerdictAsync(string goalId, string activityId, string? runId, string? verdict, ActionOrigin? origin = null, Orchestrator? orchestrator = null) =>
        (orchestrator ?? _orchestrator).RecordActivityVerdictAsync(goalId, activityId, runId, verdict, origin ?? ExecutorRig.Owner, CancellationToken.None);

    private IReadOnlyList<AuditRecord> VerdictAudit() => _rig.AuditOf("orchestrator.verdict");

    private int StatusChanges(Activity activity, string change) =>
        _rig.Audit.ReadAll().Count(r => r.Action.StartsWith("goal.activity.update", StringComparison.Ordinal)
            && r.Detail.Contains("id=" + activity.Id, StringComparison.Ordinal) && r.Detail.Contains(change, StringComparison.Ordinal));

    [Fact]
    public async Task Accepted_OnACompletedRunWithArtifact_MarksDone()
    {
        var (goal, activity, runId) = await DelegatedAsync();

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Recorded, result.Outcome);
        Assert.Equal(ActivityStatuses.Done, Status(activity));
        Assert.Equal(ExecutionVerdict.Accepted, _rig.Service.GetResult(runId)!.Verdict);
        Assert.Equal("allow", VerdictAudit()[^1].Outcome);
    }

    [Fact]
    public async Task Rejected_ReopensTheActivity_AndANewDelegationRuns()
    {
        var (goal, activity, runId) = await DelegatedAsync();

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "rejected");
        var again = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Recorded, result.Outcome);
        Assert.Equal(ExecutionVerdict.Rejected, _rig.Service.GetResult(runId)!.Verdict);
        Assert.Equal(DelegationOutcomes.Ran, again.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
    }

    [Theory]
    [InlineData(PolicyOutcome.RequireApproval)] // waiting for approval: no artifact yet, the activity is doing
    [InlineData(PolicyOutcome.Deny)] // refused run: not completed
    public async Task Accepted_WithoutEvidence_Is409_AndTheActivityStaysDoing(PolicyOutcome policy)
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _rig.Policy.Outcome = policy;
        var run = (await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None)).Run!;
        if (Status(activity) != ActivityStatuses.Doing)
        {
            _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));
        }

        var result = await VerdictAsync(goal.Id, activity.Id, run.RunId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.NotEqual(ExecutionVerdict.Accepted, _rig.Service.GetResult(run.RunId)?.Verdict);
        Assert.Equal("deny", VerdictAudit()[^1].Outcome);
    }

    [Fact]
    public async Task Accepted_OnAStoredFailedRun_Is409_AndTheActivityStaysDoing()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _rig.StrongClient.Fail = new HttpRequestException("down");
        _rig.Http.Responder = _ => throw new HttpRequestException("down");
        await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        var failed = _rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goal.Id, ActivityId: activity.Id, Limit: 200))
            .Select(m => _rig.Service.GetResult(m.RunId))
            .First(r => r is { Status: ExecutionStatus.Failed })!;
        _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));

        var result = await VerdictAsync(goal.Id, activity.Id, failed.RunId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(failed.RunId)!.Verdict);
    }

    [Fact]
    public async Task RunOfAnotherActivity_Is404_AndNothingChanges()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        var sibling = NewActivity(goal, "Scrivere la proposta");
        _goals.UpdateActivity(sibling.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));

        var result = await VerdictAsync(goal.Id, sibling.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.NotFound, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(sibling));
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(runId)!.Verdict);
    }

    [Fact]
    public async Task RunOfAnotherGoal_Is404_AndNothingChanges()
    {
        var (_, activity, runId) = await DelegatedAsync();
        var other = NewGoal("Altro obiettivo");

        var result = await VerdictAsync(other.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.NotFound, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(runId)!.Verdict);
    }

    [Fact]
    public async Task UnknownRun_Is404_AndNothingChanges()
    {
        var (goal, activity, runId) = await DelegatedAsync();

        var result = await VerdictAsync(goal.Id, activity.Id, "run-ffffffffffff", "accepted");

        Assert.Equal(DelegationOutcomes.NotFound, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(runId)!.Verdict);
        Assert.Equal("deny", VerdictAudit()[^1].Outcome);
    }

    [Theory]
    [InlineData("non_owner", DelegationOutcomes.NotOwner)]
    [InlineData("emergency_stop", DelegationOutcomes.EmergencyStop)]
    [InlineData("not_doing", DelegationOutcomes.Conflict)]
    [InlineData("bad_verdict", DelegationOutcomes.InvalidVerdict)]
    [InlineData("bad_run_id", DelegationOutcomes.InvalidId)]
    [InlineData("nul_run_id", DelegationOutcomes.InvalidId)]
    public async Task Refusals_ChangeNothing(string scenario, string expected)
    {
        var (goal, activity, runId) = await DelegatedAsync();
        var origin = ExecutorRig.Owner;
        var verdict = "accepted";
        switch (scenario)
        {
            case "non_owner":
                origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
                break;
            case "emergency_stop":
                _stop.Engage();
                break;
            case "not_doing":
                _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Blocked));
                break;
            case "bad_verdict":
                verdict = "Accepted ";
                break;
            case "bad_run_id":
                runId = "../" + runId;
                break;
            case "nul_run_id":
                runId += "\0";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        var before = Status(activity);
        var result = await VerdictAsync(goal.Id, activity.Id, runId, verdict, origin);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal(before, Status(activity));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(runId.TrimEnd('\0').Replace("../", "", StringComparison.Ordinal))!.Verdict);
        Assert.Equal("deny", VerdictAudit()[^1].Outcome);
    }

    [Fact]
    public async Task UpdateActivityThrows_VerdictStays_Is409_AndAudited()
    {
        var goal = NewGoal();
        var dependency = NewActivity(goal, "Prima questa");
        _goals.UpdateActivity(dependency.Id, new ActivityUpdate(Status: ActivityStatuses.Done));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", DependsOn: [dependency.Id], NextAction: "Elenca tre fonti"));
        var runId = (await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None)).Run!.RunId;
        // The dependency is reopened after the start: closing the activity is now refused by the goal service.
        _goals.UpdateActivity(dependency.Id, new ActivityUpdate(Status: ActivityStatuses.Todo));

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Accepted, _rig.Service.GetResult(runId)!.Verdict);
        Assert.Equal(("deny", "state_not_updated"), (VerdictAudit()[^1].Outcome, VerdictAudit()[^1].Reason));

        // The claim was released: once the dependency is done again the same verdict closes the activity.
        _goals.UpdateActivity(dependency.Id, new ActivityUpdate(Status: ActivityStatuses.Done));
        Assert.Equal(DelegationOutcomes.Recorded, (await VerdictAsync(goal.Id, activity.Id, runId, "accepted")).Outcome);
        Assert.Equal(ActivityStatuses.Done, Status(activity));
    }

    [Fact]
    public async Task FailingAuditWrite_DoesNotChangeTheOutcome()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        var orchestrator = new Orchestrator(_goals, _rig.Service, _stop, new ThrowingAudit(_rig.Paths));

        var denied = await VerdictAsync(goal.Id, activity.Id, runId, "accepted", new ActionOrigin { Type = ActionOriginType.SelfInitiative }, orchestrator);
        var recorded = await VerdictAsync(goal.Id, activity.Id, runId, "accepted", orchestrator: orchestrator);

        Assert.Equal(DelegationOutcomes.NotOwner, denied.Outcome);
        Assert.Equal(DelegationOutcomes.Recorded, recorded.Outcome);
        Assert.Equal(ActivityStatuses.Done, Status(activity));
    }

    [Fact]
    public async Task BrokenSharedLedger_IsAConflict_NeverAThrow_AndTheActivityStaysDoing()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        // The ledger the executor service writes "executor.verdict" to is broken too (not only the orchestrator's own copy).
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("rejected")]
    public async Task StaleRun_OfAnEarlierDelegation_Is409_AndTheCurrentOneIsUntouched(string verdict)
    {
        var (goal, activity, oldRun) = await DelegatedAsync();
        Assert.Equal(DelegationOutcomes.Recorded, (await VerdictAsync(goal.Id, activity.Id, oldRun, "rejected")).Outcome);
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval; // the new attempt waits for the owner: the activity is doing
        var current = (await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None)).Run!;
        Assert.Equal(ActivityStatuses.Doing, Status(activity));

        var result = await VerdictAsync(goal.Id, activity.Id, oldRun, verdict);

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Rejected, _rig.Service.GetResult(oldRun)!.Verdict);
        Assert.NotEqual(oldRun, current.RunId);
        Assert.Equal(("deny", "stale run"), (VerdictAudit()[^1].Outcome, VerdictAudit()[^1].Reason));
    }

    [Fact]
    public async Task AGivenVerdict_IsNeverTurnedAround()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        await VerdictAsync(goal.Id, activity.Id, runId, "rejected");
        _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Status(activity));
        Assert.Equal(ExecutionVerdict.Rejected, _rig.Service.GetResult(runId)!.Verdict);
    }

    [Fact]
    public async Task BrokenGoalStore_IsAConflict_NeverAThrow()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        using (var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE goal_activities RENAME TO goal_activities_broken";
            command.ExecuteNonQuery();
        }

        var result = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Conflict, result.Outcome);
        Assert.Equal(("deny", "store_error"), (VerdictAudit()[^1].Outcome, VerdictAudit()[^1].Reason));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Service.GetResult(runId)!.Verdict);
    }

    [Fact]
    public async Task DoubleAccepted_MovesTheActivityOnce()
    {
        var (goal, activity, runId) = await DelegatedAsync();

        var first = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");
        var second = await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.Equal(DelegationOutcomes.Recorded, first.Outcome);
        Assert.Equal(DelegationOutcomes.Conflict, second.Outcome);
        Assert.Equal(1, StatusChanges(activity, "status=doing->done"));
    }

    [Fact]
    public async Task SixteenConcurrentAccepted_MoveTheActivityOnce()
    {
        var (goal, activity, runId) = await DelegatedAsync();
        using var start = new ManualResetEventSlim(false);

        var callers = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            return await VerdictAsync(goal.Id, activity.Id, runId, "accepted");
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(callers);

        Assert.Single(results, r => r.Outcome == DelegationOutcomes.Recorded);
        Assert.All(results.Where(r => r.Outcome != DelegationOutcomes.Recorded), r => Assert.Equal(DelegationOutcomes.Conflict, r.Outcome));
        Assert.Equal(ActivityStatuses.Done, Status(activity));
        Assert.Equal(1, StatusChanges(activity, "status=doing->done"));
    }

    [Fact]
    public async Task Verdict_NeverLeaksTheKey()
    {
        var (goal, activity, runId) = await DelegatedAsync();

        await VerdictAsync(goal.Id, activity.Id, runId, "accepted");

        Assert.DoesNotContain(ExecutorRig.Key, string.Concat(VerdictAudit().Select(r => r.Reason + r.Detail)), StringComparison.Ordinal);
    }

    private sealed class ThrowingAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit disk full");
    }
}
