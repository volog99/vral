using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>
/// COORD11 fix round: a booked spend always leaves its <c>coord_cost</c> row in the same transaction as the settle (the day and node limits read the rows),
/// an unknown spend books the reservation on every path (waiting step, failed write, cancel, recovery), and open reservations alone make a caller wait.
/// </summary>
public sealed class CoordinatorEscrowLedgerTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly ReconcilerRig _rig = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _rig.Dispose();
    }

    private CoordinatorEscrow Escrow => _rig.Escrow;

    private void SetLimits(long? run = null, long? node = null, long? day = null) =>
        _rig.Usage.SetCoordinatorLimits(new CoordinatorLimits(run, node, day, 10, false), Owner, "corr-1");

    private CoordinatorRun Run(string runId) => _rig.Store.GetRun(runId)!;

    private string NodeId(CoordinatorRun run, string activity) => _rig.Node(run.Id, activity).Id;

    private CoordinatorReconciler Restarted() =>
        new(new CoordinatorStore(_rig.Paths), new CoordinatorJournal(_rig.Paths, _rig.Clock), _rig.Runner, _rig.Cards, _rig.Stop, _rig.Clock, new CoordinatorCostLedger(_rig.Paths, _rig.Clock, _rig.Store), new CoordinatorEscrow(_rig.Paths, _rig.Usage, _rig.Clock));

    private SqliteConnection Open() => SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private void Exec(string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<(string Node, long Cents, string Source)> CostRows()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT node_id, cents, source FROM coord_cost ORDER BY id";
        using var reader = command.ExecuteReader();
        var rows = new List<(string, long, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetString(2)));
        }

        return rows;
    }

    private long? SlotCents(string nodeId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT reserved_cents FROM coord_slot WHERE node_id = $node";
        command.Parameters.AddWithValue("$node", nodeId);
        return command.ExecuteScalar() is long cents ? cents : null;
    }

    private string LeaveRunning(CoordinatorRun run, string activity)
    {
        var node = _rig.Node(run.Id, activity);
        var key = node.Id + ":1";
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: key, Attempt: 1));
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, key, incrementAttempt: true));
        return key;
    }

    [Fact]
    public async Task A_waiting_step_without_a_run_ref_books_its_reservation_into_the_cost_ledger()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(day: 100);
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", null, cents: null);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);
        Assert.Equal(NodeStates.AwaitingOwner, _rig.Node(run.Id, "a").State);
        Assert.Equal(100L, SlotCents(NodeId(run, "a")));

        await _rig.Reconciler.TickAsync(run.Id, default); // no run to ask about: the spend is unknown

        var row = Assert.Single(CostRows());
        Assert.Equal((NodeId(run, "a"), 100L, CostSources.Estimated), row);
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        var other = _rig.ApprovedRun("b");
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(other.Id, NodeId(other, "b"), null).Code);
        Assert.Equal(0, Run(other.Id).ReservedCents);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_failed_cost_row_write_keeps_the_reservation_and_a_second_run_cannot_pass_the_limit()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(day: 100);
        Exec("CREATE TRIGGER fail_cost_insert BEFORE INSERT ON coord_cost BEGIN SELECT RAISE(ABORT, 'injected'); END");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 30);

        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);

        Assert.Contains(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == "escrow_not_settled");
        Assert.Empty(CostRows());
        Assert.Equal((0L, 100L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents)); // nothing booked, the reservation still holds the headroom
        Assert.Equal(100L, SlotCents(NodeId(run, "a")));
        var other = _rig.ApprovedRun("b");
        Assert.NotEqual(EscrowCodes.Allowed, Escrow.TryReserve(other.Id, NodeId(other, "b"), null).Code);
        Assert.Equal(0, Run(other.Id).ReservedCents);
    }

    [Fact]
    public async Task Cancelling_a_run_while_a_step_runs_books_the_reservation_for_the_unknown_spend()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(day: 100);
        var audit = new AuditLedger(_rig.Paths);
        var service = new CoordinatorRunService(_rig.Store, _rig.Journal, new GoalService(new GoalStore(_rig.Paths), audit, _rig.Clock), _rig.Cards, _rig.Stop, audit, _rig.Clock, Escrow);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        _rig.Runner.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tick = Task.Run(() => _rig.Reconciler.TickAsync(run.Id, default));
        await _rig.Runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(RunOutcomes.Ok, service.Cancel(run.Id, Owner).Outcome);
        Assert.Equal(RunStates.Cancelled, Run(run.Id).State);
        _rig.Runner.Gate.SetResult();
        await tick.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        var row = Assert.Single(CostRows());
        Assert.Equal((NodeId(run, "a"), 100L), (row.Node, row.Cents));
        var other = _rig.ApprovedRun("b");
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(other.Id, NodeId(other, "b"), null).Code);
    }

    [Fact]
    public async Task Cancelling_a_run_whose_step_never_returns_still_books_the_reservation_and_keeps_the_slot_closed()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(day: 100);
        var audit = new AuditLedger(_rig.Paths);
        var service = new CoordinatorRunService(_rig.Store, _rig.Journal, new GoalService(new GoalStore(_rig.Paths), audit, _rig.Clock), _rig.Cards, _rig.Stop, audit, _rig.Clock, Escrow);
        _rig.Runner.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tick = Task.Run(() => _rig.Reconciler.TickAsync(run.Id, default));
        await _rig.Runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(RunOutcomes.Ok, service.Cancel(run.Id, Owner).Outcome);

        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.Equal(-101L, SlotCents(NodeId(run, "a"))); // closed through the escrow (settled, 100 booked), not deleted
        var row = Assert.Single(CostRows());
        Assert.Equal(100L, row.Cents);
        _rig.Runner.Gate.SetResult();
        await tick.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(100L, Run(run.Id).SpentCents); // the late settle books nothing twice
        Assert.Single(CostRows());
    }

    [Fact]
    public void Settle_with_no_slot_row_under_a_set_limit_books_the_worst_case_never_zero()
    {
        var run = _rig.ApprovedRun("a", "b", "c");
        SetLimits(day: 100);

        Assert.Equal(100, Escrow.Settle(run.Id, NodeId(run, "a"), null));
        Assert.Equal(30, Escrow.Settle(run.Id, NodeId(run, "b"), 30)); // a known spend is booked as it is

        Assert.Equal((130L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.Equal(100, Escrow.Settle(run.Id, NodeId(run, "a"), null)); // the marker makes a repeat book nothing
        Assert.Equal(130, Run(run.Id).SpentCents);
    }

    [Fact]
    public void Settle_with_no_slot_row_and_no_limit_books_the_measure_only_estimate_or_zero()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits();

        Assert.Equal(7, Escrow.Settle(run.Id, NodeId(run, "a"), null, 7));
        Assert.Equal(0, Escrow.Settle(run.Id, NodeId(run, "b"), null));

        Assert.Equal(7, Run(run.Id).SpentCents);
    }

    [Fact]
    public async Task Open_reservations_alone_make_other_runs_wait_without_a_pause_or_a_card_and_they_proceed_after_the_settle()
    {
        var first = _rig.ApprovedRun("a");
        var second = _rig.ApprovedRun("b");
        SetLimits(day: 100);
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(first.Id, default)).Code);
        Assert.Equal(100L, SlotCents(NodeId(first, "a")));

        var waiting = await _rig.Reconciler.TickAsync(second.Id, default);

        Assert.Equal(TickCodes.Idle, waiting.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(RunStates.Active, Run(second.Id).State);
        Assert.Equal(NodeStates.Ready, _rig.Node(second.Id, "b").State);
        Assert.Empty(_rig.Cards.Raised);
        Assert.DoesNotContain(_rig.Journal.All(second.Id), e => e.Event == JournalEvents.Notice);
        Assert.Equal((0L, 0L), (Run(second.Id).SpentCents, Run(second.Id).ReservedCents));
        Assert.Equal(RunStates.Active, Run(first.Id).State);

        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok(cents: 40));
        await _rig.Reconciler.TickAsync(first.Id, default);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 10);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(second.Id, default)).Code);

        Assert.Equal(2, _rig.Runner.Calls);
        Assert.Equal((40L, 0L), (Run(first.Id).SpentCents, Run(first.Id).ReservedCents));
    }

    [Fact]
    public async Task A_pending_step_holding_the_run_headroom_makes_the_next_node_of_the_run_wait()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(run: 100);
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);

        var waiting = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Idle, waiting.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(RunStates.Active, Run(run.Id).State);
        Assert.Equal(NodeStates.Ready, _rig.Node(run.Id, "b").State);
        Assert.Empty(_rig.Cards.Raised);
        Assert.DoesNotContain(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == EscrowCodes.LimitReached);
        Assert.Equal((0L, 100L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public void Open_reservations_alone_give_waiting_and_spent_money_gives_limit_reached()
    {
        var run = _rig.ApprovedRun("a", "b", "c");
        SetLimits(run: 100);
        Assert.Equal(100, Escrow.TryReserve(run.Id, NodeId(run, "a"), null).ReservedCents);

        var waiting = Escrow.TryReserve(run.Id, NodeId(run, "b"), null);
        var tooBig = Escrow.TryReserve(run.Id, NodeId(run, "b"), 150); // would not fit even with every reservation given back

        Assert.Equal((EscrowCodes.Waiting, 0L, "run"), (waiting.Code, waiting.ReservedCents, waiting.Limit));
        Assert.Equal(EscrowCodes.LimitReached, tooBig.Code);
        Assert.Equal(100, Run(run.Id).ReservedCents);
        Assert.Equal(100, Escrow.Settle(run.Id, NodeId(run, "a"), null));
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(run.Id, NodeId(run, "c"), null).Code);
    }

    [Fact]
    public async Task Recovery_settles_a_running_step_with_the_reported_cents_under_a_set_limit()
    {
        var run = _rig.ApprovedRun("a1");
        SetLimits(run: 100);
        Assert.Equal(100, Escrow.TryReserve(run.Id, NodeId(run, "a1"), null).ReservedCents);
        LeaveRunning(run, "a1");
        _rig.Runner.QueryOutcome = CountingStepRunner.Ok(cents: 30);

        await Restarted().RecoverAsync(default);

        Assert.Equal((30L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        var row = Assert.Single(CostRows());
        Assert.Equal((NodeId(run, "a1"), 30L, CostSources.ProviderReported), row);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task Recovery_of_an_unknown_step_books_the_whole_reservation_and_its_cost_row()
    {
        var run = _rig.ApprovedRun("a1");
        SetLimits(day: 100);
        Assert.Equal(100, Escrow.TryReserve(run.Id, NodeId(run, "a1"), null).ReservedCents);
        LeaveRunning(run, "a1");
        _rig.Runner.QueryOutcome = null;

        await Restarted().RecoverAsync(default);

        Assert.Equal(NodeStates.UnknownState, _rig.Node(run.Id, "a1").State);
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        var row = Assert.Single(CostRows());
        Assert.Equal((NodeId(run, "a1"), 100L, CostSources.Estimated), row);
        var other = _rig.ApprovedRun("b");
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(other.Id, NodeId(other, "b"), null).Code);
        Assert.Equal(0, _rig.Runner.Calls);
    }
}
