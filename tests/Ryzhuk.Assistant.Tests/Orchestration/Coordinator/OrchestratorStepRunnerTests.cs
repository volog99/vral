using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD4: the step runner maps what the real Orchestrator did to one closed outcome. Real orchestrator over the executor rig, fake executors only.</summary>
public sealed class OrchestratorStepRunnerTests : IDisposable
{
    private const string Run = "run-0123456789ab";
    private const string Node = "node-0123456789ab";

    private readonly ExecutorRig _rig = new();
    private readonly GoalService _goals;
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly Orchestrator _orchestrator;
    private readonly OrchestratorStepRunner _runner;

    public OrchestratorStepRunnerTests()
    {
        _rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        _rig.AllowSpend();
        _goals = new GoalService(new GoalStore(_rig.Paths), _rig.Audit, _rig.Time);
        _orchestrator = new Orchestrator(_goals, _rig.Service, _stop, _rig.Audit);
        _runner = new OrchestratorStepRunner(_orchestrator, _rig.Service);
    }

    public void Dispose() => _rig.Dispose();

    private (Goal Goal, Activity Activity) NewActivity(string title = "Ricerca fonti sul mercato", string next = "Elenca tre fonti")
    {
        var goal = _goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        return (goal, _goals.AddActivity(new NewActivity(goal.Id, title, NextAction: next)));
    }

    /// <summary>Only claude-code stays allowed, so a code activity is submitted to the coding queue (a deferred run) instead of completing.</summary>
    private (Goal Goal, Activity Activity) NewSubmittedActivity()
    {
        foreach (var id in new[] { "ryzhuk-os", "anthropic-api", "openai-api", "codex-cli" })
        {
            _rig.Policy.DenyExecutorIds.Add(id);
        }

        return NewActivity("Correggi il bug nel codice", "Applica la correzione");
    }

    private static CoordinatorStepRequest Request(Goal goal, Activity activity) =>
        new(Run, Node, goal.Id, activity.Id, "idem-0123456789ab", 1, OriginChannel.LocalCli);

    [Fact]
    public async Task A_completed_run_maps_to_step_succeeded_with_reported_cents()
    {
        _rig.StrongClient.CostEur = 0.04m;
        var (goal, activity) = NewActivity();

        var o = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);

        Assert.Equal("step_succeeded", o.Event);
        Assert.Equal("ok", o.ReasonCode);
        Assert.NotNull(o.RunRef);
        var stored = _rig.Service.GetResult(o.RunRef)!;
        Assert.Equal(stored.ExecutorId, o.ExecutorId);
        Assert.True(stored.CostEur > 0m, "the rig must charge something or the cents assertion is vacuous");
        Assert.Equal((long)Math.Round(stored.CostEur * 100m, MidpointRounding.AwayFromZero), o.ReportedCents);
        Assert.Equal(("unknown", "unknown", 0L, 0L), (o.Family, o.ModelId, o.InputTokens, o.OutputTokens));
    }

    [Fact]
    public async Task The_origin_handed_to_the_executors_carries_the_approved_channel_run_and_plan_version()
    {
        var (goal, activity) = NewActivity();
        var request = Request(goal, activity) with { ApprovedChannel = OriginChannel.Telegram, PlanVersion = 7 };

        await _runner.RunAsync(request, CancellationToken.None);

        Assert.NotEmpty(_rig.Policy.Origins);
        Assert.All(_rig.Policy.Origins, o =>
        {
            Assert.Equal(ActionOriginType.OwnerCommand, o.Type);
            Assert.Equal(OriginChannel.Telegram, o.Channel);
            Assert.Equal("plan:" + Run + ":v7", o.InheritedFrom);
        });
    }

    [Fact]
    public async Task Emergency_stop_maps_to_not_started_and_nothing_is_paid()
    {
        var (goal, activity) = NewActivity();
        _stop.Engage();

        var o = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);

        Assert.Equal("not_started", o.Event);
        Assert.Null(o.RunRef);
        Assert.Null(o.ReportedCents);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Empty(_rig.Http.Requests);
    }

    [Fact]
    public async Task A_state_not_updated_run_maps_to_status_unknown()
    {
        var (goal, activity) = NewActivity();
        // The goal store breaks while the executor runs: the run is paid, the activity cannot move (as OrchestratorTests).
        _rig.StrongClient.OnCall = () =>
        {
            using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE goal_activities RENAME TO goal_activities_broken";
            command.ExecuteNonQuery();
        };

        var o = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);

        Assert.Equal("status_unknown", o.Event);
        Assert.Equal("state_not_updated", o.ReasonCode);
        Assert.NotNull(o.RunRef);
    }

    [Theory]
    [InlineData("0.005", "0", false, 1L)]      // half rounds up
    [InlineData("0.0049", "0", false, 0L)]
    [InlineData("0.01", "0.025", false, 3L)]   // the chain cost wins when it is positive
    [InlineData("0.04", "0", true, null)]      // a spend that may exist but is unknown is not zero
    [InlineData("0", "0", false, 0L)]
    public void Spend_unknown_maps_to_null_reported_cents(string cost, string chain, bool unknown, long? expected)
    {
        var run = new ExecutionResult("run-0123456789ab", "x", ExecutionStatus.Failed, "e", decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture), null, null, null, ExecutionVerdict.Unverified, DateTimeOffset.UnixEpoch)
        {
            SpendUnknown = unknown,
            ChainCostEur = decimal.Parse(chain, System.Globalization.CultureInfo.InvariantCulture),
        };
        Assert.Equal(expected, OrchestratorStepRunner.CentsOf(run));
    }

    [Fact]
    public async Task Conflict_maps_to_step_failed_with_reason_conflict_not_to_not_started()
    {
        var (goal, activity) = NewActivity();
        var first = await _orchestrator.DelegateActivityAsync(goal.Id, activity.Id, ExecutorRig.Owner, CancellationToken.None);
        Assert.Equal(DelegationOutcomes.Ran, first.Outcome);   // the activity is now doing: a second delegation is a conflict

        var o = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);

        Assert.Equal("step_failed", o.Event);
        Assert.Equal("conflict", o.ReasonCode);
        Assert.Null(o.RunRef);
    }

    [Fact]
    public async Task Malformed_or_unknown_ids_never_become_a_started_step()
    {
        var (goal, activity) = NewActivity();
        var bad = await _runner.RunAsync(Request(goal, activity) with { ActivityId = "act-xyz\n" }, CancellationToken.None);
        var unknown = await _runner.RunAsync(Request(goal, activity) with { ActivityId = "act-0123456789ab" }, CancellationToken.None);
        Assert.Equal(("step_failed", "step_failed"), (bad.Event, unknown.Event));
        Assert.DoesNotContain("act-xyz", bad.ReasonCode, StringComparison.Ordinal);
        Assert.Empty(_rig.StrongClient.Calls);
    }

    [Fact]
    public async Task A_submitted_run_maps_to_needs_owner_with_its_run_ref()
    {
        var (goal, activity) = NewSubmittedActivity();

        var o = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);

        Assert.Equal("needs_owner", o.Event);
        Assert.NotNull(o.RunRef);
        var stored = _rig.Store.Get(o.RunRef)!;
        Assert.Equal(ExecutionStatus.Submitted, stored.Status);
        Assert.Equal("claude-code", o.ExecutorId);
    }

    [Fact]
    public async Task An_approval_required_run_maps_to_needs_owner_but_an_owner_request_is_a_failure()
    {
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;
        var (goal, activity) = NewActivity();
        var waiting = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);
        Assert.Equal(("needs_owner", true), (waiting.Event, waiting.RunRef is not null));

        _rig.Policy.Outcome = PolicyOutcome.Allow;
        _rig.StrongClient.Fail = new HttpRequestException("down");
        _rig.Http.Responder = _ => throw new HttpRequestException("down");
        var (goal2, activity2) = NewActivity();
        var failed = await _runner.RunAsync(Request(goal2, activity2), CancellationToken.None);
        Assert.Equal(("step_failed", "owner_request"), (failed.Event, failed.ReasonCode));
    }

    [Fact]
    public async Task ResultAsync_is_null_while_pending_and_step_succeeded_once_completed()
    {
        var (goal, activity) = NewSubmittedActivity();
        var started = await _runner.RunAsync(Request(goal, activity), CancellationToken.None);
        Assert.Equal("needs_owner", started.Event);   // a Submitted run waits for its own queue

        Assert.Null(await _runner.ResultAsync(started.RunRef!, CancellationToken.None));

        Settle(started.RunRef!, "Completed", 15000);   // 0.015 EUR = 1.5 cents, rounds half up to 2
        var done = await _runner.ResultAsync(started.RunRef!, CancellationToken.None);
        Assert.Equal("step_succeeded", done!.Event);
        Assert.Equal(2L, done.ReportedCents);

        var other = NewSubmittedActivity();
        var failedStart = await _runner.RunAsync(Request(other.Goal, other.Activity), CancellationToken.None);
        Settle(failedStart.RunRef!, "Failed", 0);
        Assert.Equal("step_failed", (await _runner.ResultAsync(failedStart.RunRef!, CancellationToken.None))!.Event);
    }

    [Theory]
    [InlineData("run-ffffffffffff")]
    [InlineData("")]
    [InlineData("run-0123456789ab\n")]
    public async Task ResultAsync_of_an_unknown_run_ref_is_status_unknown(string runRef)
    {
        var o = await _runner.ResultAsync(runRef, CancellationToken.None);
        Assert.Equal("status_unknown", o!.Event);
        Assert.Null(o.ReportedCents);
    }

    [Fact]
    public void ForPlan_builds_an_owner_origin_carrying_the_plan_command_id()
    {
        var o = CoordinatorOrigin.ForPlan(OriginChannel.LocalCli, Run, 3);
        Assert.True(ChatTurnOrigin.IsOwner(o));
        Assert.Equal("plan:" + Run + ":v3", o.InheritedFrom);
        Assert.Equal(OriginChannel.LocalCli, o.Channel);
    }

    [Fact]
    public async Task QueryAsync_returns_null_in_F1()
    {
        Assert.Null(await _runner.QueryAsync("idem-0123456789ab", CancellationToken.None));
        Assert.Null(await _runner.QueryAsync("", CancellationToken.None));
    }

    private void Settle(string runRef, string status, long costMicro)
    {
        using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE executor_runs SET status = $s, cost_micro = $c WHERE id = $id";
        command.Parameters.AddWithValue("$s", status);
        command.Parameters.AddWithValue("$c", costMicro);
        command.Parameters.AddWithValue("$id", runRef);
        Assert.Equal(1, command.ExecuteNonQuery());
    }
}
