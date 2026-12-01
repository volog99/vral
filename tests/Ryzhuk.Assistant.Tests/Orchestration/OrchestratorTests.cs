using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046b: the owner hands one goal activity to the best executor; the orchestrator builds a minimal package and moves the activity only on an accepted run.</summary>
public sealed class OrchestratorTests : IDisposable
{
    private const string Sentinel = "SEGRETO-ESTRANEO-4417";

    private readonly ExecutorRig _rig = new();
    private readonly GoalService _goals;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly Orchestrator _orchestrator;

    public OrchestratorTests()
    {
        _rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        _rig.AllowSpend();
        _goals = new GoalService(new GoalStore(_rig.Paths), _rig.Audit, _rig.Time);
        _orchestrator = new Orchestrator(_goals, _rig.Service, _stop, _rig.Audit);
    }

    public void Dispose() => _rig.Dispose();

    private Goal NewGoal(string title = "Ottenere il primo cliente") =>
        _goals.CreateGoal(new NewGoal(title, 100, 10, "clienti", "pezzi", ["contratto firmato", "fattura pagata"]));

    private Activity NewActivity(Goal goal, string title = "Ricerca fonti sul mercato", string next = "Elenca tre fonti") =>
        _goals.AddActivity(new NewActivity(goal.Id, title, NextAction: next));

    private Activity Reload(Activity activity) => _goals.ListActivities(activity.GoalId).Single(a => a.Id == activity.Id);

    private int AgentMessageCount(string goalId) => _rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goalId, Limit: 200)).Count;

    [Fact]
    public async Task Delegate_TodoActivity_RunsAndMarksDoing()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);

        var result = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Ran, result.Outcome);
        Assert.Equal(ExecutionStatus.Completed, result.Run!.Status);
        Assert.Equal(AgentCertainty.Media, result.Certainty);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
        var messages = _rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goal.Id, ActivityId: activity.Id, Limit: 200));
        Assert.Equal([AgentMessageKinds.Request, AgentMessageKinds.Result], messages.Select(m => m.Kind).Order());
        Assert.All(messages, m => Assert.StartsWith("act:" + activity.Id + ":", m.CorrelationId, StringComparison.Ordinal));
        Assert.Single(_rig.AuditOf("orchestrator.delegate"));
        Assert.Equal("allow", _rig.AuditOf("orchestrator.delegate")[0].Outcome);
    }

    [Fact]
    public async Task Delegate_BlockedActivity_IsAccepted()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Blocked));

        var result = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Ran, result.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
    }

    [Theory]
    [InlineData("non_owner", DelegationOutcomes.NotOwner)]
    [InlineData("low_confidence_voice", DelegationOutcomes.NotOwner)]
    [InlineData("wrong_goal", DelegationOutcomes.NotFound)]
    [InlineData("unknown_activity", DelegationOutcomes.NotFound)]
    [InlineData("unknown_goal", DelegationOutcomes.NotFound)]
    [InlineData("doing", DelegationOutcomes.Conflict)]
    [InlineData("done", DelegationOutcomes.Conflict)]
    [InlineData("dependency_open", DelegationOutcomes.Conflict)]
    [InlineData("malformed_goal", DelegationOutcomes.InvalidId)]
    [InlineData("malformed_activity", DelegationOutcomes.InvalidId)]
    [InlineData("trailing_newline", DelegationOutcomes.InvalidId)]
    [InlineData("uppercase_hex", DelegationOutcomes.InvalidId)]
    [InlineData("emergency_stop", DelegationOutcomes.EmergencyStop)]
    public async Task Delegate_Refusals_RunNothing(string scenario, string expectedOutcome)
    {
        var goal = NewGoal();
        var other = NewGoal("Altro obiettivo");
        var activity = NewActivity(goal);
        var goalId = goal.Id;
        var activityId = activity.Id;
        var origin = ExecutorRig.Owner;
        switch (scenario)
        {
            case "non_owner":
                origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
                break;
            case "low_confidence_voice":
                origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.Voice, AsrConfidence = 0.2, BelowConfidenceThreshold = true };
                break;
            case "wrong_goal":
                goalId = other.Id;
                break;
            case "unknown_activity":
                activityId = "act-ffffffffffff";
                break;
            case "unknown_goal":
                goalId = "gol-ffffffffffff";
                break;
            case "doing":
                _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));
                break;
            case "done":
                _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Done));
                break;
            case "dependency_open":
                var blocker = _goals.AddActivity(new NewActivity(goal.Id, "Prima questa"));
                _goals.UpdateActivity(activity.Id, new ActivityUpdate(DependsOn: [blocker.Id]));
                break;
            case "malformed_goal":
                goalId = "gol-xyz";
                break;
            case "malformed_activity":
                activityId = "../act-0123456789ab";
                break;
            case "trailing_newline":
                activityId = activity.Id + "\n";
                break;
            case "uppercase_hex":
                activityId = UppercaseVariant(activity.Id);
                break;
            case "emergency_stop":
                _stop.Engage();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        var before = Reload(activity);

        var result = await _orchestrator.DelegateActivityAsync(goalId, activityId, origin, CancellationToken.None);

        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Null(result.Run);
        Assert.Empty(_rig.Http.Requests);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Equal(0, AgentMessageCount(goal.Id));
        Assert.Equal(0, AgentMessageCount(other.Id));
        var after = Reload(activity);
        Assert.Equal((before.Status, before.UpdatedAt, before.Title, before.NextAction), (after.Status, after.UpdatedAt, after.Title, after.NextAction));
        var audit = Assert.Single(_rig.AuditOf("orchestrator.delegate"));
        Assert.Equal("deny", audit.Outcome);
        Assert.DoesNotContain("../", audit.Detail, StringComparison.Ordinal); // a malformed id is never echoed
        Assert.DoesNotContain("gol-xyz", audit.Detail, StringComparison.Ordinal);
    }

    /// <summary>The "act-" prefix stays lowercase, the 12 hex digits are uppercase: a well-formed id of the wrong case, which the validator must refuse.
    /// The first six digits are fixed letters, so the result differs from the generated id even when that id has digits only (it is then its own uppercase form).</summary>
    internal static string UppercaseVariant(string activityId) =>
        "act-ABCDEF" + activityId[10..].ToUpperInvariant();

    [Fact]
    public async Task Delegate_Refusals_UnderLoad_RunNothing()
    {
        // ORCHLOAD1: the refusal never depended on timing; it depended on the random id. An id made only of digits is its own uppercase form,
        // so the case-variant used by the "uppercase_hex" scenario was then a VALID id and the delegation ran. Sweep many generated ids under CPU load.
        using var stop = new CancellationTokenSource();
        // Dedicated threads, not Task.Run: spinning pool workers would starve the thread pool the code under test runs on.
        var burners = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Thread.SpinWait(1000);
            }
        })
        { IsBackground = true }).ToArray();
        foreach (var burner in burners)
        {
            burner.Start();
        }

        var wall = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var accepted = Enumerable.Range(0, 20000).Select(_ => GoalStore.NewActivityId()).Where(id => TaskPackageValidator.IsActivityId(UppercaseVariant(id))).ToList();
            Assert.Empty(accepted);
            Assert.False(TaskPackageValidator.IsActivityId(UppercaseVariant("act-012345678901"))); // digits only: the worst case, forced

            var goal = NewGoal();
            var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
                _orchestrator.DelegateActivityAsync(goal.Id, UppercaseVariant("act-012345678901"), ExecutorRig.Owner, CancellationToken.None)));
            Assert.All(results, r =>
            {
                Assert.Equal(DelegationOutcomes.InvalidId, r.Outcome);
                Assert.Null(r.Run);
            });
            Assert.Empty(_rig.Http.Requests);
            Assert.Empty(_rig.StrongClient.Calls);
        }
        finally
        {
            await stop.CancelAsync();
            foreach (var burner in burners)
            {
                burner.Join();
            }
        }

        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Delegate_FailedRun_ActivityUnchanged()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        // The fallback chain tries the next executor, so every candidate has to be down for the run to fail.
        _rig.StrongClient.Fail = new HttpRequestException("down");
        _rig.Http.Responder = _ => throw new HttpRequestException("down");

        var result = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Ran, result.Outcome);
        // Every candidate failed: the chain ends with an owner request (EXEC2a), which is not a started run, so the activity stays todo.
        Assert.Equal((ExecutionStatus.ApprovalRequired, "owner_request"), (result.Run!.Status, result.Run.ReasonCode));
        Assert.Equal(ActivityStatuses.Todo, Reload(activity).Status);
        var messages = _rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goal.Id, ActivityId: activity.Id, Limit: 200));
        Assert.Contains(messages, m => m.Kind == AgentMessageKinds.Result && m.Certainty == AgentCertainty.Bassa);
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("orchestrator.delegate")).Outcome);
    }

    [Fact]
    public async Task Delegate_RefusedRun_ActivityUnchanged_AndStillInRegistry()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _rig.Policy.Outcome = PolicyOutcome.Deny;

        var result = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(ExecutionStatus.Refused, result.Run!.Status);
        Assert.Null(result.Certainty);
        Assert.Equal(ActivityStatuses.Todo, Reload(activity).Status);
        Assert.NotEmpty(_rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goal.Id, ActivityId: activity.Id, Limit: 200)));
    }

    [Fact]
    public async Task Delegate_WaitingForApproval_MarksDoing()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;

        var result = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(ExecutionStatus.ApprovalRequired, result.Run!.Status);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
    }

    [Fact]
    public async Task Delegate_TwoConcurrentCallers_PayOnce()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        var release = new TaskCompletionSource();
        _rig.StrongClient.Gate = release.Task;

        var first = _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        await _rig.StrongClient.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        var second = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        release.SetResult();
        var firstResult = await first;

        Assert.Equal(DelegationOutcomes.Conflict, second.Outcome);
        Assert.Null(second.Run);
        Assert.Equal(DelegationOutcomes.Ran, firstResult.Outcome);
        Assert.Single(_rig.StrongClient.Calls);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
    }

    [Fact]
    public async Task Delegate_CancelledMidRun_LeavesActivityAndAuditsIt()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        using var cts = new CancellationTokenSource();
        _rig.StrongClient.OnCall = cts.Cancel;

        var thrown = await Record.ExceptionAsync(() => _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
        Assert.Equal(ActivityStatuses.Todo, Reload(activity).Status);
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("orchestrator.delegate")).Outcome);

        // The claim was released: a later delegation is not stuck on "in progress".
        _rig.StrongClient.OnCall = null;
        var again = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        Assert.Equal(DelegationOutcomes.Ran, again.Outcome);
    }

    [Fact]
    public async Task Delegate_FailingAuditWrite_DoesNotChangeTheOutcome()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        var orchestrator = new Orchestrator(_goals, _rig.Service, _stop, new ThrowingAudit(_rig.Paths));

        var denied = await orchestrator.DelegateActivityAsync(goal.Id, activity.Id, new ActionOrigin { Type = ActionOriginType.SelfInitiative }, CancellationToken.None);
        var ran = await orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.NotOwner, denied.Outcome);
        Assert.Null(denied.Run);
        Assert.Equal(DelegationOutcomes.Ran, ran.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
    }

    [Fact]
    public async Task StoreFailureAfterPaidRun_Returns200_AndDoesNotReleaseForASecondPayment()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        // The goal store breaks while the executor is running: the run is paid, the activity cannot be moved.
        _rig.StrongClient.OnCall = () =>
        {
            using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE goal_activities RENAME TO goal_activities_broken";
            command.ExecuteNonQuery();
        };

        var first = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        var second = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Ran, first.Outcome);
        Assert.Equal(ExecutionStatus.Completed, first.Run!.Status);
        Assert.Equal(DelegationOutcomes.Conflict, second.Outcome); // claim kept: no second payment while the state is unknown
        Assert.Null(second.Run);
        Assert.Single(_rig.StrongClient.Calls);
        var audits = _rig.AuditOf("orchestrator.delegate");
        Assert.Equal(("allow", "state_not_updated"), (audits[0].Outcome, audits[0].Reason));
    }

    [Fact]
    public async Task MalformedIds_AreRefusedBeforeAnyExecutor()
    {
        var package = ExecutorRig.Package();
        foreach (var bad in new[] { "gol-xyz", "gol-0123456789AB", "act-0123456789ab", "gol-0123456789ab\n", "gol-0123456789abc", "", " gol-0123456789ab" })
        {
            Assert.False(TaskPackageValidator.TryValidate(package with { ProjectId = bad }, out _), $"ProjectId '{bad}'");
        }

        foreach (var bad in new[] { "act-xyz", "gol-0123456789ab", "act-0123456789ab\n", "act-0123456789ABC" })
        {
            Assert.False(TaskPackageValidator.TryValidate(package with { ActivityId = bad }, out _), $"ActivityId '{bad}'");
        }

        Assert.True(TaskPackageValidator.TryValidate(package with { ProjectId = "gol-0123456789ab", ActivityId = "act-0123456789ab" }, out _));
        Assert.True(TaskPackageValidator.TryValidate(package, out _));

        var direct = await _rig.Service.RunAsync("ryzhuk-os", package with { ProjectId = "gol-nope" }, ExecutorRig.Owner, "corr-bad-ids", CancellationToken.None);
        var best = await _rig.Service.RunBestAsync(package with { ActivityId = "act-nope" }, ExecutorRig.Owner, "corr-bad-ids", CancellationToken.None);

        Assert.Equal((ExecutionStatus.Refused, "invalid_package"), (direct.Status, direct.ReasonCode));
        Assert.Equal((ExecutionStatus.Refused, "invalid_package"), (best.Status, best.ReasonCode));
        Assert.Empty(_rig.Http.Requests);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Equal(0, _rig.Policy.Calls);
    }

    [Fact]
    public async Task InvalidPackage_WithValidIds_LeavesARequestAndResultPairInTheRegistry()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        var package = ExecutorRig.Package() with { ProjectId = goal.Id, ActivityId = activity.Id, Budget = new TaskBudget(0m, 1, TimeSpan.FromMinutes(1)) };

        var best = await _rig.Service.RunBestAsync(package, ExecutorRig.Owner, "corr-invalid-budget", CancellationToken.None);

        Assert.Equal((ExecutionStatus.Refused, "invalid_package"), (best.Status, best.ReasonCode));
        var messages = _rig.AgentMessages.Query(new AgentMessageFilter(ProjectId: goal.Id, ActivityId: activity.Id, Limit: 200)).Where(m => m.RunId == best.RunId).ToList();
        Assert.Contains(messages, m => m.Kind == AgentMessageKinds.Request && m.CorrelationId == "corr-invalid-budget");
        var result = Assert.Single(messages, m => m.Kind == AgentMessageKinds.Result);
        Assert.Equal("Refused invalid_package", result.Summary);
        Assert.Empty(_rig.Http.Requests);
    }

    [Fact]
    public void Package_IsMinimal_AndIdsNotInPrompt()
    {
        _goals.CreateGoal(new NewGoal("Altro obiettivo " + Sentinel, 9, 1, "altro", "x", ["criterio " + Sentinel]));
        var goal = _goals.CreateGoal(new NewGoal("Aprire il negozio", 50, 5, "ordini", "pz", ["almeno 10 recensioni"]));
        var activity = NewActivity(goal, "Ricerca fornitori", "Contatta due fornitori");

        var package = Orchestrator.BuildPackage(goal, activity);
        var prompt = package.RenderPrompt();

        Assert.Equal((goal.Id, activity.Id), (package.ProjectId, package.ActivityId));
        Assert.Contains("Ricerca fornitori", prompt, StringComparison.Ordinal);
        Assert.Contains("Contatta due fornitori", prompt, StringComparison.Ordinal);
        Assert.Contains("Aprire il negozio", prompt, StringComparison.Ordinal);
        Assert.Contains("almeno 10 recensioni", prompt, StringComparison.Ordinal);
        Assert.Contains("ordini", package.MemoryContext, StringComparison.Ordinal);
        Assert.DoesNotContain(goal.Id, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, string.Concat(package.TextParts()), StringComparison.Ordinal); // only this goal's fields, no other goal or memory
        Assert.DoesNotContain(activity.Id, prompt, StringComparison.Ordinal);
        Assert.Equal(ExecutorCapabilities.Research, package.Capability);
        Assert.Equal(TaskBudget.Default, package.Budget);
        Assert.Equal("Rispondi in italiano: esito (fatto/non fatto), cosa hai fatto, prossima azione suggerita.", package.ResultSchema);
        Assert.True(TaskPackageValidator.TryValidate(package, out _));
    }

    [Fact]
    public void Package_WithoutCriteriaOrNextAction_UsesDefaultsAndWritingFallback()
    {
        var goal = _goals.CreateGoal(new NewGoal("Mettere in ordine casa", 10));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Sistemare la cantina"));

        var package = Orchestrator.BuildPackage(goal, activity);

        Assert.Equal(ExecutorCapabilities.Writing, package.Capability);
        Assert.Equal("Completare l'attività indicata", package.SuccessCriteria);
        Assert.DoesNotContain("Prossima azione", package.Goal, StringComparison.Ordinal);
        Assert.True(TaskPackageValidator.TryValidate(package, out _));
    }

    [Fact]
    public void Package_AtTheCaps_StillValidates()
    {
        var criteria = Enumerable.Range(0, GoalService.MaxCriteria).Select(i => i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + new string('c', GoalService.MaxCriterionLength - 2)).ToList();
        var goal = _goals.CreateGoal(new NewGoal(new string('t', GoalService.MaxTitleLength), 1_000_000_000, 5, new string('m', GoalService.MaxTextLength), new string('u', GoalService.MaxTextLength), criteria));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, new string('a', GoalService.MaxTitleLength), NextAction: new string('n', GoalService.MaxNextActionLength)));

        var package = Orchestrator.BuildPackage(goal, activity);

        Assert.True(package.MemoryContext.Length <= TaskPackageValidator.MaxMemoryChars);
        Assert.True(package.SuccessCriteria.Length <= TaskPackageValidator.MaxCriteriaChars);
        Assert.True(TaskPackageValidator.TryValidate(package, out var error), error);
    }

    [Fact]
    public async Task Delegate_NeverLeaksUnrelatedTextOrKeys()
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);

        await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        var stored = _rig.EverythingStored() + string.Concat(_rig.AgentMessages.Query(new AgentMessageFilter(Limit: 200)).Select(m => m.Summary + m.Visibility));
        Assert.DoesNotContain(ExecutorRig.Key, stored, StringComparison.Ordinal);
        // The audit line holds ids, executor, status and reason only: never the activity text.
        var audit = Assert.Single(_rig.AuditOf("orchestrator.delegate"));
        Assert.DoesNotContain("Ricerca fonti", audit.Detail + audit.Reason, StringComparison.Ordinal);
        Assert.Contains(activity.Id, audit.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GoalStatuses.Paused)]
    [InlineData(GoalStatuses.Done)]
    [InlineData(GoalStatuses.Cancelled)]
    public async Task Delegate_GoalNotActive_IsConflictRunsNothingAndReleasesClaim(string status)
    {
        var goal = NewGoal();
        var activity = NewActivity(goal);
        _goals.UpdateGoal(goal.Id, new GoalUpdate(Status: status));

        var refused = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Conflict, refused.Outcome);
        Assert.Null(refused.Run);
        Assert.Empty(_rig.Http.Requests);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Equal(0, AgentMessageCount(goal.Id));
        Assert.Equal(ActivityStatuses.Todo, Reload(activity).Status);
        var audit = Assert.Single(_rig.AuditOf("orchestrator.delegate"));
        Assert.Equal(("deny", "goal is " + status), (audit.Outcome, audit.Reason));

        // The claim was released: once the goal is active again the same activity is delegated.
        _goals.UpdateGoal(goal.Id, new GoalUpdate(Status: GoalStatuses.Active));
        var resumed = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);

        Assert.Equal(DelegationOutcomes.Ran, resumed.Outcome);
        Assert.Equal(ActivityStatuses.Doing, Reload(activity).Status);
    }

    private sealed class ThrowingAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit disk full");
    }
}
