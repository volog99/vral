using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD9: the cost ledger, its aggregates and the overrun notice (measure only, never a limit).</summary>
public sealed class CoordinatorCostLedgerTests : IDisposable
{
    private readonly ReconcilerRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static DateOnly Day => DateOnly.FromDateTime(ReconcilerRig.T0.UtcDateTime);

    private List<(string Source, long Cents, string Kind, string Executor, long? Estimated)> Rows()
    {
        using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT source, cents, kind, executor, estimated_cents FROM coord_cost ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var rows = new List<(string, long, string, string, long?)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetInt64(4)));
        }

        return rows;
    }

    private static CoordinatorCostRow Row(string run, string node, long cents, string executor = "exec-1", long? estimate = null) =>
        new(run, node, executor, "family", "model", NodeKinds.Research, 0, 0, cents, estimate, CostSources.ProviderReported, Day);

    [Fact]
    public async Task A_paid_step_writes_one_coord_cost_row_with_its_source()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 12);

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        var row = Assert.Single(Rows());
        Assert.Equal((CostSources.ProviderReported, 12L, NodeKinds.Research, "exec-1"), (row.Source, row.Cents, row.Kind, row.Executor));
        Assert.Equal(12L, _rig.Ledger.RunCents(run.Id));
    }

    [Fact]
    public async Task The_spend_is_booked_once_in_budget_usage_under_the_run_id()
    {
        using var rig = new ExecutorRig(withUsage: true);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        rig.StrongClient.CostEur = 0.04m;
        var goals = new GoalService(new GoalStore(rig.Paths), rig.Audit, rig.Time);
        var goal = goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", NextAction: "Elenca tre fonti"));
        var store = new CoordinatorStore(rig.Paths);
        var journal = new CoordinatorJournal(rig.Paths, rig.Time);
        var ledger = new CoordinatorCostLedger(rig.Paths, rig.Time, store);
        var run = store.CreateRun(goal.Id, "internal", [new CoordinatorNodeInput(activity.Id, NodeKinds.Research, [], "a", NodeRisks.Medium)], rig.Time.GetUtcNow())!;
        journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
        Assert.True(store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.True(store.TrySetRunState(run.Id, RunStates.AwaitingPlan, RunStates.Active));
        Assert.True(store.TrySetNodeState(store.Nodes(run.Id).Single().Id, NodeStates.Proposed, NodeStates.Ready));
        journal.Append(run.Id, null, JournalEvents.PlanApproved, new JournalData(Code: CoordinatorApprovalChannel.Code(OriginChannel.LocalCli), PlanVersion: run.PlanVersion));
        var orchestrator = new Orchestrator(goals, rig.Service, new CapabilityEmergencyStop(), rig.Audit);
        var reconciler = new CoordinatorReconciler(store, journal, new OrchestratorStepRunner(orchestrator, rig.Service), new FakeCards(), new CapabilityEmergencyStop(), rig.Time, ledger, new CoordinatorEscrow(rig.Paths, new UsageGuard(rig.Paths, rig.Audit, rig.Time), rig.Time));

        await reconciler.RecoverAsync(CancellationToken.None); // as in production: recovery runs before any tick
        var tick = await reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Equal(TickCodes.Ran, tick.Code);
        var cost = ledger.RunCents(run.Id);
        Assert.True(cost > 0, "the rig must charge something or the booking assertion is vacuous");
        using var connection = SqliteConnectionFactory.Open("Data Source=" + rig.Paths.DatabasePath);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*), COALESCE(SUM(cents), 0) FROM budget_usage WHERE mission_id = $run";
        command.Parameters.AddWithValue("$run", run.Id);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal((1L, cost), (reader.GetInt64(0), reader.GetInt64(1)));
    }

    [Fact]
    public async Task A_pending_step_writes_no_cost_row_at_the_tick()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Empty(Rows());
    }

    [Fact]
    public async Task A_null_reported_cost_is_stored_as_estimated()
    {
        var run = _rig.ApprovedRun("a", "b");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null) with { EstimatedCents = 7 };
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        var rows = Rows();
        Assert.Equal(2, rows.Count);
        Assert.Equal((CostSources.Estimated, 7L, (long?)7), (rows[0].Source, rows[0].Cents, rows[0].Estimated));
        Assert.Equal((CostSources.Estimated, 0L, (long?)null), (rows[1].Source, rows[1].Cents, rows[1].Estimated));
    }

    [Fact]
    public async Task Not_started_writes_no_cost_row()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("not_started", cents: null);

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Empty(Rows());
    }

    [Fact]
    public void Aggregate_by_executor_and_day_returns_cents_p50_p90_and_waste()
    {
        var run = _rig.ApprovedRun("a", "b", "c", "d", "e");
        var cents = new[] { 10L, 20, 30, 40, 100 };
        var nodes = new[] { "a", "b", "c", "d", "e" }.Select(x => _rig.Node(run.Id, x)).ToArray();
        for (var i = 0; i < nodes.Length; i++)
        {
            _rig.Ledger.Record(Row(run.Id, nodes[i].Id, cents[i], estimate: 25));
        }

        Assert.True(_rig.Store.TrySetNodeState(nodes[4].Id, NodeStates.Ready, NodeStates.Parked));
        Assert.True(_rig.Store.TrySetNodeState(nodes[0].Id, NodeStates.Ready, NodeStates.Closed));

        var byExecutor = Assert.Single(_rig.Ledger.Aggregate(new CostQuery(null, null, CostGroups.Executor, 7)));
        Assert.Equal(new CostAggregate("exec-1", 200, 5, 30, 100, 200 - 125, 100), byExecutor);
        var byDay = Assert.Single(_rig.Ledger.Aggregate(new CostQuery(run.Id, Day, CostGroups.Day, 7)));
        Assert.Equal(Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), byDay.Key);
        Assert.Equal((200L, 30L, 100L, 100L), (byDay.Cents, byDay.P50Cents, byDay.P90Cents, byDay.WasteCents));
    }

    [Fact]
    public void Aggregate_with_no_rows_is_empty()
    {
        foreach (var group in new[] { CostGroups.Run, CostGroups.Executor, CostGroups.Category, CostGroups.Node, CostGroups.Day })
        {
            Assert.Empty(_rig.Ledger.Aggregate(new CostQuery(null, null, group, 30)));
        }

        Assert.Equal(0L, _rig.Ledger.RunCents("run-0123456789ab"));
        Assert.Null(_rig.Ledger.RunEstimateCents("run-0123456789ab"));
    }

    [Fact]
    public void Record_and_Aggregate_refuse_free_text_and_out_of_range_input()
    {
        var run = _rig.ApprovedRun("a");
        var node = _rig.Node(run.Id, "a").Id;
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Record(Row(run.Id, node, -1)));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Record(Row(run.Id, node, 1, executor: "sk-ant-SENTINEL secret text")));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Record(Row("../run", node, 1)));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Record(Row(run.Id, node, 1) with { Source = "guess" }));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Aggregate(new CostQuery(null, null, "free; DROP TABLE coord_cost", 7)));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Aggregate(new CostQuery(null, null, CostGroups.Run, 0)));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Aggregate(new CostQuery(null, null, CostGroups.Run, 91)));
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Aggregate(new CostQuery("not-a-run", null, CostGroups.Run, 7)));
        Assert.Empty(Rows());
    }

    [Fact]
    public async Task With_no_limit_a_run_far_above_its_estimate_keeps_running_and_posts_one_notice()
    {
        var run = _rig.ApprovedRun("a", "b", "c");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 120) with { EstimatedCents = 100 };
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        Assert.Empty(_rig.Cards.Notices);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 120);
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Equal(3, _rig.Runner.Calls);
        Assert.Equal([("spend_over_estimate", run.Id)], _rig.Cards.Notices);
        Assert.Equal(1, _rig.Journal.All(run.Id).Count(e => e.Event == JournalEvents.Notice && e.Data.Code == "spend_over_estimate"));
        Assert.Equal(360L, _rig.Ledger.RunCents(run.Id));
        Assert.Equal(100L, _rig.Ledger.RunEstimateCents(run.Id));
    }

    [Fact]
    public async Task Spend_at_exactly_one_and_a_half_times_the_estimate_posts_no_notice()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 150) with { EstimatedCents = 100 };

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Empty(_rig.Cards.Notices);
        Assert.DoesNotContain(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice);
    }

    [Fact]
    public async Task A_settled_pending_step_writes_exactly_one_cost_row()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "exec:run-9", cents: null);
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        Assert.Empty(Rows());
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", "exec:run-9", cents: 31));

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        var row = Assert.Single(Rows());
        Assert.Equal((CostSources.ProviderReported, 31L), (row.Source, row.Cents));
        Assert.Equal(31L, _rig.Ledger.RunCents(run.Id));

        // A settle repeated for the same step (crash between the cost row and the node transition) never books it twice.
        var node = _rig.Node(run.Id, "a");
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.ToVerify, NodeStates.AwaitingOwner));
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", "exec:run-9", cents: 31));
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        Assert.Empty(_rig.Runner.ResultOutcomes); // the second settle really asked and consumed the answer
        Assert.Single(Rows());
        Assert.Equal(31L, _rig.Ledger.RunCents(run.Id));
    }

    [Fact]
    public void The_same_idem_key_is_booked_once_and_rows_without_a_key_are_all_kept()
    {
        var run = _rig.ApprovedRun("a");
        var nodeId = _rig.Node(run.Id, "a").Id;
        var keyed = Row(run.Id, nodeId, 5) with { IdemKey = nodeId + ":1" };

        Assert.True(_rig.Ledger.Record(keyed));
        Assert.False(_rig.Ledger.Record(keyed with { Cents = 99 }));
        Assert.True(_rig.Ledger.Record(keyed with { IdemKey = nodeId + ":2" }));
        Assert.True(_rig.Ledger.Record(keyed with { IdemKey = null }));
        Assert.True(_rig.Ledger.Record(keyed with { IdemKey = null }));

        Assert.Equal(4, Rows().Count);
        Assert.Throws<ArgumentException>(() => _rig.Ledger.Record(keyed with { IdemKey = "bad key; drop" }));
    }

    [Fact]
    public async Task A_settle_whose_transition_lost_the_race_books_no_cost()
    {
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "exec:run-9", cents: null);
        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);
        var node = _rig.Node(run.Id, "a");
        _rig.Runner.ResultHook = () => Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.AwaitingOwner, NodeStates.Cancelled));
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", "exec:run-9", cents: 31));

        await _rig.Reconciler.TickAsync(run.Id, CancellationToken.None);

        Assert.Equal(NodeStates.Cancelled, _rig.Node(run.Id, "a").State);
        Assert.Empty(Rows());
        Assert.Equal(0L, _rig.Ledger.RunCents(run.Id));
    }
}
