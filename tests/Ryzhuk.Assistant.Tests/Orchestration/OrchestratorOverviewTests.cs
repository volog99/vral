using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046c: the read-only overview of goals and their delegated steps, built from the real goal, agent-message and execution stores.</summary>
public sealed class OrchestratorOverviewTests : IDisposable
{
    private readonly ExecutorRig _rig = new();
    private readonly GoalService _goals;

    public OrchestratorOverviewTests()
    {
        _rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        _rig.AllowSpend();
        _goals = new GoalService(new GoalStore(_rig.Paths), _rig.Audit, _rig.Time);
    }

    public void Dispose() => _rig.Dispose();

    private OrchestratorOverview Overview() => new(_goals, _rig.AgentMessages, _rig.Store);

    private Goal NewGoal(string title = "Ottenere il primo cliente") => _goals.CreateGoal(new NewGoal(title, 10));

    private void Delegated(Goal goal, Activity activity, string runId, string executor, ExecutionStatus status, decimal cost, string? certainty, int minute = 0)
    {
        _rig.AgentMessages.Append(new AgentMessage(AgentMessageStore.NewId(), _rig.Time.GetUtcNow().AddMinutes(minute), AgentIds.Assistant, executor, AgentMessageKinds.Request, goal.Id, activity.Id, "act:x", runId, null, "richiesta", "obiettivo 3 car."));
        _rig.AgentMessages.Append(new AgentMessage(AgentMessageStore.NewId(), _rig.Time.GetUtcNow().AddMinutes(minute).AddSeconds(1), executor, AgentIds.Assistant, AgentMessageKinds.Result, goal.Id, activity.Id, "act:x", runId, certainty, "risultato", "risposta 9 car."));
        _rig.Store.Insert(new ExecutionResult(runId, executor, status, "ok", cost, null, null, null, ExecutionVerdict.Unverified, _rig.Time.GetUtcNow()));
    }

    [Fact]
    public async Task A_real_delegation_shows_executor_status_cost_and_certainty_from_the_stores()
    {
        var goal = NewGoal();
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato"));
        var orchestrator = new Orchestrator(_goals, _rig.Service, new CapabilityEmergencyStop(), _rig.Audit);
        var delegation = await orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        var run = _rig.Store.Get(delegation.Run!.RunId)!;

        var step = Assert.Single(Assert.Single(Overview().Build().Goals).Steps);

        Assert.Equal((activity.Id, ActivityStatuses.Doing, run.ExecutorId, run.RunId, run.Status.ToString(), (decimal?)run.CostEur, delegation.Certainty),
            (step.ActivityId, step.ActivityStatus, step.ExecutorId, step.RunId, step.RunStatus, step.CostEur, step.Certainty));
        Assert.NotNull(step.Certainty);
    }

    [Fact]
    public void The_latest_request_wins_and_cost_comes_from_the_execution_store()
    {
        var goal = NewGoal();
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Scrivi la proposta"));
        Delegated(goal, activity, "run-00000000000a", "anthropic-api", ExecutionStatus.Failed, 0.01m, AgentCertainty.Bassa);
        Delegated(goal, activity, "run-00000000000b", "openai-api", ExecutionStatus.Completed, 0.0375m, AgentCertainty.Media, minute: 1);

        var step = Assert.Single(Assert.Single(Overview().Build().Goals).Steps);

        Assert.Equal(("openai-api", "run-00000000000b", "Completed", (decimal?)0.0375m, AgentCertainty.Media), (step.ExecutorId, step.RunId, step.RunStatus, step.CostEur, step.Certainty));
    }

    [Theory]
    [InlineData(GoalStatuses.Paused)]
    [InlineData(GoalStatuses.Done)]
    [InlineData(GoalStatuses.Cancelled)]
    public void A_goal_that_is_not_active_is_listed_with_its_status_and_no_steps(string status)
    {
        var goal = NewGoal("Obiettivo fermo");
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Passo"));
        Delegated(goal, activity, "run-00000000000c", "anthropic-api", ExecutionStatus.Completed, 0.02m, AgentCertainty.Alta);
        _goals.UpdateGoal(goal.Id, new GoalUpdate(Status: status));

        var listed = Assert.Single(Overview().Build().Goals);

        Assert.Equal((goal.Id, "Obiettivo fermo", status), (listed.Id, listed.Title, listed.Status));
        Assert.Empty(listed.Steps);
    }

    [Fact]
    public void An_activity_without_a_run_is_not_delegated_and_has_no_cost()
    {
        var goal = NewGoal();
        _goals.AddActivity(new NewActivity(goal.Id, "Mai delegata"));

        var step = Assert.Single(Assert.Single(Overview().Build().Goals).Steps);

        Assert.Equal((OrchestratorOverview.NotDelegated, (decimal?)null, (string?)null, (string?)null), (step.RunStatus, step.CostEur, step.ExecutorId, step.Certainty));
    }

    [Fact]
    public void A_run_the_store_does_not_find_is_unknown_and_the_rest_is_returned()
    {
        var goal = NewGoal();
        var lost = _goals.AddActivity(new NewActivity(goal.Id, "Run perso"));
        var fine = _goals.AddActivity(new NewActivity(goal.Id, "Run presente"));
        _rig.AgentMessages.Append(new AgentMessage(AgentMessageStore.NewId(), _rig.Time.GetUtcNow(), AgentIds.Assistant, "anthropic-api", AgentMessageKinds.Request, goal.Id, lost.Id, "act:y", "run-0000000000ff", null, "richiesta", "obiettivo 3 car."));
        Delegated(goal, fine, "run-00000000000d", "anthropic-api", ExecutionStatus.Completed, 0.05m, AgentCertainty.Media);

        var steps = Assert.Single(Overview().Build().Goals).Steps;

        var unknown = steps.Single(s => s.ActivityId == lost.Id);
        Assert.Equal((OrchestratorOverview.Unknown, (decimal?)null, "anthropic-api"), (unknown.RunStatus, unknown.CostEur, unknown.ExecutorId));
        Assert.Equal("Completed", steps.Single(s => s.ActivityId == fine.Id).RunStatus);
    }

    [Fact]
    public void A_throwing_execution_store_gives_unknown_steps_never_an_exception()
    {
        var goal = NewGoal();
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Passo"));
        Delegated(goal, activity, "run-00000000000e", "anthropic-api", ExecutionStatus.Completed, 0.05m, AgentCertainty.Media);
        var overview = new OrchestratorOverview(_goals, _rig.AgentMessages, _ => throw new IOException("database is locked"));

        var step = Assert.Single(Assert.Single(overview.Build().Goals).Steps);

        Assert.Equal((OrchestratorOverview.Unknown, (decimal?)null, "run-00000000000e"), (step.RunStatus, step.CostEur, step.RunId));
    }

    [Theory]
    [InlineData(OrchestratorOverview.MaxGoals, false)]
    [InlineData(OrchestratorOverview.MaxGoals + 1, true)]
    public void Goals_are_capped_at_the_real_limit(int count, bool truncated)
    {
        for (var i = 0; i < count; i++)
        {
            NewGoal("Obiettivo " + i);
        }

        var result = Overview().Build();

        Assert.Equal((OrchestratorOverview.MaxGoals, truncated), (result.Goals.Count, result.Truncated));
    }

    [Theory]
    [InlineData(OrchestratorOverview.MaxStepsPerGoal, false)]
    [InlineData(OrchestratorOverview.MaxStepsPerGoal + 1, true)]
    public void Steps_are_capped_at_the_real_limit(int count, bool truncated)
    {
        var goal = NewGoal();
        for (var i = 0; i < count; i++)
        {
            _goals.AddActivity(new NewActivity(goal.Id, "Passo " + i));
        }

        var result = Overview().Build();

        Assert.Equal((OrchestratorOverview.MaxStepsPerGoal, truncated), (Assert.Single(result.Goals).Steps.Count, result.Truncated));
    }

    [Fact]
    public void Odd_titles_are_returned_as_they_are_stored()
    {
        const string title = "Cliente <script>\"x\"</script> — ü 日本 'q'";
        var goal = NewGoal(title);

        Assert.Equal(title, Assert.Single(Overview().Build().Goals).Title);
    }
}
