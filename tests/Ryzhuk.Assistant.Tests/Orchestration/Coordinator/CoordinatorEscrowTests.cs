using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD11: optional coordinator limits enforced with escrow on the real store, ledger, usage guard and reconciler.</summary>
public sealed class CoordinatorEscrowTests : IDisposable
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

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<(string Node, long Cents, string Source)> CostRows(string runId)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT node_id, cents, source FROM coord_cost WHERE run_id = $run ORDER BY id";
        command.Parameters.AddWithValue("$run", runId);
        using var reader = command.ExecuteReader();
        var rows = new List<(string, long, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetString(2)));
        }

        return rows;
    }

    private void Book(CoordinatorRun run, string nodeId, long cents) =>
        Assert.True(_rig.Ledger.Record(new CoordinatorCostRow(run.Id, nodeId, "exec-1", "family", "model", NodeKinds.Research, 0, 0, cents, null, CostSources.Estimated, DateOnly.FromDateTime(_rig.Clock.GetUtcNow().UtcDateTime))));

    [Fact]
    public async Task Concurrent_reservations_never_exceed_a_set_run_limit()
    {
        var run = _rig.ApprovedRun(Enumerable.Range(0, 16).Select(i => "a" + i).ToArray());
        SetLimits(run: 100);
        var second = new CoordinatorEscrow(_rig.Paths, _rig.Usage, _rig.Clock); // two instances: a per-instance lock would hide a missing transaction
        var nodes = _rig.Store.Nodes(run.Id);

        var decisions = await Task.WhenAll(nodes.Select((n, i) => Task.Run(() => (i % 2 == 0 ? Escrow : second).TryReserve(run.Id, n.Id, 30))));

        var allowed = decisions.Where(d => d.Code == EscrowCodes.Allowed).ToList();
        Assert.True(allowed.Count == 3, $"allowed={allowed.Count} codes={string.Join(',', decisions.Select(d => d.Code))}");
        Assert.True(allowed.Sum(d => d.ReservedCents) <= 100);
        Assert.All(decisions.Where(d => d.Code != EscrowCodes.Allowed), d => Assert.Equal((EscrowCodes.Waiting, 0L, "run"), (d.Code, d.ReservedCents, d.Limit))); // only open reservations hold the headroom: wait, never limit_reached
        Assert.Equal(90, Run(run.Id).ReservedCents);
    }

    [Fact]
    public async Task Concurrent_reservations_with_no_estimate_serialize_through_worst_case_escrow()
    {
        var run = _rig.ApprovedRun(Enumerable.Range(0, 16).Select(i => "a" + i).ToArray());
        SetLimits(run: 100);
        var second = new CoordinatorEscrow(_rig.Paths, _rig.Usage, _rig.Clock);
        var nodes = _rig.Store.Nodes(run.Id);

        var decisions = await Task.WhenAll(nodes.Select((n, i) => Task.Run(() => (i % 2 == 0 ? Escrow : second).TryReserve(run.Id, n.Id, null))));

        var winner = Assert.Single(decisions, d => d.Code == EscrowCodes.Allowed);
        Assert.Equal(100, winner.ReservedCents);
        var winnerNode = nodes[Array.FindIndex(decisions, d => d.Code == EscrowCodes.Allowed)];
        Assert.Equal(40, Escrow.Settle(run.Id, winnerNode.Id, 40));
        var next = Escrow.TryReserve(run.Id, nodes.First(n => n.Id != winnerNode.Id).Id, null);
        Assert.Equal((EscrowCodes.Allowed, 60L), (next.Code, next.ReservedCents));
    }

    [Fact]
    public void With_all_limits_null_reserve_always_allows()
    {
        var run = _rig.ApprovedRun("a", "b", "c");
        var decisions = new[]
        {
            Escrow.TryReserve(run.Id, NodeId(run, "a"), 5_000_000),
            Escrow.TryReserve(run.Id, NodeId(run, "b"), null),
            Escrow.TryReserve(run.Id, NodeId(run, "c"), 0),
        };

        Assert.All(decisions, d => Assert.Equal(EscrowCodes.Allowed, d.Code));
        Assert.Equal([5_000_000L, 0L, 0L], decisions.Select(d => d.ReservedCents));
    }

    [Fact]
    public async Task Corrupt_settings_mean_no_assignment()
    {
        var run = _rig.ApprovedRun("a");
        Exec("INSERT INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)");
        var before = Run(run.Id);

        var direct = Escrow.TryReserve(run.Id, NodeId(run, "a"), 5);
        Assert.Equal((EscrowCodes.SettingsUnreadable, 0L), (direct.Code, direct.ReservedCents));
        Assert.Equal(before, Run(run.Id));

        var tick = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Blocked, tick.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(1, _rig.Journal.All(run.Id).Count(e => e.Event == JournalEvents.SettingsUnreadable));
        await _rig.Reconciler.TickAsync(run.Id, default);
        Assert.Equal(1, _rig.Journal.All(run.Id).Count(e => e.Event == JournalEvents.SettingsUnreadable)); // once per run, not once per tick
        Assert.Equal(before, Run(run.Id));
        Assert.Equal(NodeStates.Ready, _rig.Node(run.Id, "a").State);
        Assert.Empty(_rig.Cards.Raised);
        Assert.True(_rig.Store.TryClaimSlot(NodeId(run, "a"), "coordinator", _rig.Clock.GetUtcNow().AddMinutes(1), _rig.Clock.GetUtcNow()), "the slot claimed for the refused tick is released");
    }

    [Fact]
    public async Task Explicit_null_settings_mean_unlimited()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(); // an explicit row with every limit null, not a corrupt one

        var tick = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Ran, tick.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(12, Run(run.Id).SpentCents);
        Assert.Equal(0, Run(run.Id).ReservedCents);
    }

    [Fact]
    public async Task Reaching_the_limit_pauses_the_run_and_raises_the_limit_card()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(run: 50);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 60);

        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);
        var second = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Blocked, second.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(RunStates.Paused, Run(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.LimitReached], _rig.Cards.Raised);
        Assert.Equal(NodeStates.Ready, _rig.Node(run.Id, "b").State);
        var reached = Assert.Single(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == EscrowCodes.LimitReached);
        Assert.Equal("run", reached.Data.Ref);
        Assert.Equal((60L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.True(_rig.Journal.Verify(run.Id).Ok);
    }

    [Fact]
    public void Settle_releases_the_reservation_and_adds_the_actual_spend()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        var node = NodeId(run, "a");
        Assert.Equal(30, Escrow.TryReserve(run.Id, node, 30).ReservedCents);
        Assert.Equal((0L, 30L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));

        var booked = Escrow.Settle(run.Id, node, 22);

        Assert.Equal(22, booked);
        Assert.Equal((22L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.Equal(22, Escrow.Settle(run.Id, node, 22)); // a repeated settle (recovery) books nothing more
        Assert.Equal((22L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public void Zero_headroom_with_a_set_limit_refuses_even_without_an_estimate()
    {
        var run = _rig.ApprovedRun("a", "b", "c");
        SetLimits(run: 100);
        Assert.Equal(100, Escrow.TryReserve(run.Id, NodeId(run, "a"), 100).ReservedCents);
        Assert.Equal(100, Escrow.Settle(run.Id, NodeId(run, "a"), 100));
        var before = Run(run.Id);

        var none = Escrow.TryReserve(run.Id, NodeId(run, "b"), null);
        var zero = Escrow.TryReserve(run.Id, NodeId(run, "c"), 0);

        Assert.Equal((EscrowCodes.LimitReached, 0L, "run"), (none.Code, none.ReservedCents, none.Limit));
        Assert.Equal((EscrowCodes.LimitReached, 0L, "run"), (zero.Code, zero.ReservedCents, zero.Limit));
        Assert.Equal(before, Run(run.Id));
    }

    [Fact]
    public void Settle_with_unknown_spend_books_the_reservation_not_zero()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(run: 100);
        Assert.Equal(100, Escrow.TryReserve(run.Id, NodeId(run, "a"), null).ReservedCents);

        Assert.Equal(100, Escrow.Settle(run.Id, NodeId(run, "a"), null));

        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(run.Id, NodeId(run, "b"), null).Code);
    }

    [Fact]
    public async Task A_step_with_unknown_cost_books_the_reservation_into_its_cost_row()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);

        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);

        var row = Assert.Single(CostRows(run.Id));
        Assert.Equal((100L, CostSources.Estimated), (row.Cents, row.Source));
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public async Task A_pending_step_keeps_its_reservation_and_the_settle_books_the_unknown_spend()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);
        Assert.Equal((0L, 100L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.Empty(CostRows(run.Id));

        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok(cents: null));
        await _rig.Reconciler.TickAsync(run.Id, default);

        var row = Assert.Single(CostRows(run.Id));
        Assert.Equal((100L, CostSources.Estimated), (row.Cents, row.Source));
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public async Task A_stop_after_the_reservation_releases_it()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        _rig.Reconciler.AfterStepStarted = () => _rig.Stop.Engage();

        Assert.Equal(TickCodes.Stopped, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);

        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal((0L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public void A_raised_limit_takes_effect_on_the_next_reservation()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(run: 50);
        Assert.Equal(EscrowCodes.LimitReached, Escrow.TryReserve(run.Id, NodeId(run, "a"), 80).Code);
        Assert.Equal(0, Run(run.Id).ReservedCents);

        SetLimits(run: 200);

        var raised = Escrow.TryReserve(run.Id, NodeId(run, "a"), 80);
        Assert.Equal((EscrowCodes.Allowed, 80L), (raised.Code, raised.ReservedCents));
    }

    [Fact]
    public void Reserving_a_node_again_replaces_its_reservation_instead_of_stacking_it()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        Assert.Equal(30, Escrow.TryReserve(run.Id, NodeId(run, "a"), 30).ReservedCents);

        Assert.Equal(20, Escrow.TryReserve(run.Id, NodeId(run, "a"), 20).ReservedCents);

        Assert.Equal(20, Run(run.Id).ReservedCents);
    }

    [Fact]
    public void The_node_limit_counts_the_settled_cost_rows_of_the_node()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(node: 50);
        Book(run, NodeId(run, "a"), 40);

        var over = Escrow.TryReserve(run.Id, NodeId(run, "a"), 20);

        Assert.Equal((EscrowCodes.LimitReached, 0L, "node"), (over.Code, over.ReservedCents, over.Limit));
        Assert.Equal(10, Escrow.TryReserve(run.Id, NodeId(run, "a"), null).ReservedCents); // worst case: the node's own headroom
        Assert.Equal(50, Escrow.TryReserve(run.Id, NodeId(run, "b"), null).ReservedCents);
    }

    [Fact]
    public void The_day_limit_counts_the_cost_rows_of_the_day_and_every_reservation()
    {
        var run = _rig.ApprovedRun("a", "b");
        SetLimits(day: 100);
        Book(run, NodeId(run, "a"), 40);
        Assert.Equal(60, Escrow.TryReserve(run.Id, NodeId(run, "b"), null).ReservedCents);

        var over = Escrow.TryReserve(run.Id, NodeId(run, "a"), 10); // 100 - 40 booked - 60 reserved = 0: only a reservation holds the rest

        Assert.Equal((EscrowCodes.Waiting, 0L, "day"), (over.Code, over.ReservedCents, over.Limit));
    }

    [Fact]
    public void A_negative_estimate_and_hostile_ids_are_refused_before_any_write()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        var before = Run(run.Id);

        Assert.Throws<ArgumentException>(() => Escrow.TryReserve(run.Id, NodeId(run, "a"), -1));
        Assert.Throws<ArgumentException>(() => Escrow.TryReserve("r-../x", NodeId(run, "a"), 1));
        Assert.Throws<ArgumentException>(() => Escrow.TryReserve(run.Id, "n-zz", 1));
        Assert.Throws<ArgumentException>(() => Escrow.Settle(run.Id, NodeId(run, "a"), -5));
        Assert.Equal(before, Run(run.Id));
    }

    [Fact]
    public void A_failed_slot_write_rolls_the_run_reservation_back()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        Exec("CREATE TRIGGER fail_slot_insert BEFORE INSERT ON coord_slot BEGIN SELECT RAISE(ABORT, 'injected'); END");
        var before = Run(run.Id);

        Assert.Throws<SqliteException>(() => Escrow.TryReserve(run.Id, NodeId(run, "a"), 30));

        Assert.Equal(before, Run(run.Id)); // the run update ran first inside the transaction and was undone
        Exec("DROP TRIGGER fail_slot_insert");
        Assert.Equal(30, Escrow.TryReserve(run.Id, NodeId(run, "a"), 30).ReservedCents);
    }

    [Fact]
    public void A_failed_settle_write_leaves_the_reservation_and_the_spend_unchanged()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        Assert.Equal(40, Escrow.TryReserve(run.Id, NodeId(run, "a"), 40).ReservedCents);
        Exec("CREATE TRIGGER fail_slot_update BEFORE UPDATE ON coord_slot BEGIN SELECT RAISE(ABORT, 'injected'); END");
        var before = Run(run.Id);

        Assert.Throws<SqliteException>(() => Escrow.Settle(run.Id, NodeId(run, "a"), 25));

        Assert.Equal(before, Run(run.Id));
        Exec("DROP TRIGGER fail_slot_update");
        Assert.Equal(25, Escrow.Settle(run.Id, NodeId(run, "a"), 25)); // the retry books once
        Assert.Equal((25L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public void An_unknown_run_is_refused_and_writes_nothing()
    {
        var run = _rig.ApprovedRun("a");
        SetLimits(run: 100);
        var ghost = CoordinatorIds.NewRunId();

        Assert.Throws<ArgumentException>(() => Escrow.TryReserve(ghost, NodeId(run, "a"), 10));

        Assert.Equal(0, Run(run.Id).ReservedCents);
        Assert.True(_rig.Store.TryClaimSlot(NodeId(run, "a"), "coordinator", _rig.Clock.GetUtcNow().AddMinutes(1), _rig.Clock.GetUtcNow()), "no slot row was left behind");
    }

    private void EndRun(string runId, string state = "completed") => Exec($"UPDATE coord_run SET state = '{state}' WHERE id = '{runId}'");

    [Fact]
    public async Task A_failed_settle_then_run_end_is_booked_by_the_next_tick_and_the_day_limit_holds()
    {
        SetLimits(day: 100);
        var first = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        Exec("CREATE TRIGGER fail_cost BEFORE INSERT ON coord_cost BEGIN SELECT RAISE(ABORT, 'injected'); END");
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(first.Id, default)).Code);
        Exec("DROP TRIGGER fail_cost");
        Assert.Contains(_rig.Journal.All(first.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == "escrow_not_settled");
        EndRun(first.Id);
        var second = _rig.ApprovedRun("b");

        var tick = await _rig.Reconciler.TickAsync(second.Id, default);

        Assert.NotEqual(TickCodes.Ran, tick.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal([100L], CostRows(first.Id).Select(r => r.Cents));
        Assert.Equal(100, Run(first.Id).SpentCents);
    }

    [Fact]
    public async Task A_failed_settle_then_run_end_is_booked_at_startup_recovery()
    {
        SetLimits(day: 100);
        var first = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        Exec("CREATE TRIGGER fail_cost BEFORE INSERT ON coord_cost BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await _rig.Reconciler.TickAsync(first.Id, default);
        Exec("DROP TRIGGER fail_cost");
        EndRun(first.Id);

        await _rig.Reconciler.RecoverAsync(default);
        await _rig.Reconciler.RecoverAsync(default); // idempotent

        Assert.Equal([100L], CostRows(first.Id).Select(r => r.Cents));
        Assert.Equal((100L, 0L), (Run(first.Id).SpentCents, Run(first.Id).ReservedCents));
        var second = _rig.ApprovedRun("b");
        Assert.NotEqual(TickCodes.Ran, (await _rig.Reconciler.TickAsync(second.Id, default)).Code);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_failed_settle_on_a_live_run_is_booked_by_step_zero_of_the_next_tick()
    {
        SetLimits(day: 100);
        var run = _rig.ApprovedRun("a", "b");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        _rig.Runner.OnRun = () => _rig.Clock.Advance(TimeSpan.FromSeconds(5)); // the step takes time: its notice is later than its claim
        Exec("CREATE TRIGGER fail_cost BEFORE INSERT ON coord_cost BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await _rig.Reconciler.TickAsync(run.Id, default);
        Exec("DROP TRIGGER fail_cost");
        Assert.Empty(CostRows(run.Id));

        await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Equal(1, _rig.Runner.Calls); // the day limit is spent: the second node was never paid
    }

    [Fact]
    public async Task A_crash_between_the_cancelled_state_and_the_close_is_closed_and_booked_after_restart()
    {
        SetLimits(day: 100);
        var first = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(first.Id, default)).Code);
        Assert.Equal((0L, 100L), (Run(first.Id).SpentCents, Run(first.Id).ReservedCents));
        EndRun(first.Id, RunStates.Cancelled); // the cancel marked the run and crashed before CloseForCancel
        var second = _rig.ApprovedRun("b");

        await _rig.Reconciler.RecoverAsync(default);
        var tick = await _rig.Reconciler.TickAsync(second.Id, default);

        Assert.Equal([100L], CostRows(first.Id).Select(r => r.Cents));
        Assert.Equal((100L, 0L), (Run(first.Id).SpentCents, Run(first.Id).ReservedCents));
        Assert.NotEqual(TickCodes.Ran, tick.Code);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task An_open_reservation_of_a_node_still_being_claimed_on_a_live_run_is_left_alone()
    {
        SetLimits(day: 100);
        var run = _rig.ApprovedRun("a");
        Assert.Equal(40, Escrow.TryReserve(run.Id, NodeId(run, "a"), 40).ReservedCents); // reserved, step_started not written yet: no notice

        await _rig.Reconciler.RecoverAsync(default);

        Assert.Empty(CostRows(run.Id));
        Assert.Equal((0L, 40L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    private long? SlotCents(string nodeId)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT reserved_cents FROM coord_slot WHERE node_id = $node";
        command.Parameters.AddWithValue("$node", nodeId);
        return command.ExecuteScalar() is long cents ? cents : null;
    }

    [Fact]
    public async Task The_step_end_cleanup_keeps_a_reservation_claimed_after_the_lease_of_the_step_expired()
    {
        var run = _rig.ApprovedRun("a");
        var node = NodeId(run, "a");
        _rig.Runner.OnRun = () =>
        {
            // A step over the 30 minute lease: another claim takes the expired row (a new lease text) before this attempt ends.
            _rig.Clock.Advance(TimeSpan.FromMinutes(31));
            var now = _rig.Clock.GetUtcNow();
            Assert.True(_rig.Store.TryClaimSlot(node, "coordinator", now.AddMinutes(30), now));
        };

        var result = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Ran, result.Code);
        Assert.NotNull(SlotCents(node)); // the row of the newer claim is not this attempt's to delete
    }

    [Fact]
    public async Task The_step_end_cleanup_still_gives_back_the_slot_this_attempt_holds()
    {
        var run = _rig.ApprovedRun("a");
        var node = NodeId(run, "a");

        var result = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.Ran, result.Code);
        Assert.Null(SlotCents(node));
    }

    /// <summary>
    /// Node a ran once, its settle failed (escrow_not_settled), a later sweep booked that first reservation, and the owner sent it back (needs_fix).
    /// The next claim leaves the slot with no reservation; the caller reserves (or ticks) from here. Day limit 1000 after the first 100 were booked.
    /// </summary>
    private (CoordinatorRun Run, string Node) NodeSentBackAfterAFailedSettle()
    {
        SetLimits(day: 100);
        var run = _rig.ApprovedRun("a");
        var node = NodeId(run, "a");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: null);
        _rig.Runner.OnRun = () => _rig.Clock.Advance(TimeSpan.FromSeconds(5)); // the step takes time: the notice is later than the claim
        Exec("CREATE TRIGGER fail_cost BEFORE INSERT ON coord_cost BEGIN SELECT RAISE(ABORT, 'injected'); END");
        Assert.Equal(TickCodes.Ran, _rig.Reconciler.TickAsync(run.Id, default).GetAwaiter().GetResult().Code);
        Exec("DROP TRIGGER fail_cost");
        Assert.Contains(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == "escrow_not_settled");
        _rig.Clock.Advance(TimeSpan.FromMinutes(1));
        _rig.Reconciler.RecoverAsync(default).GetAwaiter().GetResult(); // the sweep books the first reservation and gives the slot back
        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Null(SlotCents(node));
        Assert.True(_rig.Store.TrySetNodeState(node, _rig.Store.GetNode(node)!.State, NodeStates.NeedsFix));
        SetLimits(day: 1000);
        _rig.Clock.Advance(TimeSpan.FromMinutes(1));
        return (run, node);
    }

    [Fact]
    public async Task A_new_reservation_of_a_node_sent_back_after_a_failed_settle_is_left_alone_on_a_live_run()
    {
        var (run, node) = NodeSentBackAfterAFailedSettle();
        var now = _rig.Clock.GetUtcNow();
        Assert.True(_rig.Store.TryClaimSlot(node, "coordinator", now.AddMinutes(30), now));
        Assert.Equal(40, Escrow.TryReserve(run.Id, node, 40).ReservedCents); // second attempt: reserved, step_started not written yet

        await _rig.Reconciler.RecoverAsync(default);

        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents)); // no second cost row
        Assert.Equal(40L, SlotCents(node));
        Assert.Equal((100L, 40L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public async Task A_sweep_of_another_instance_between_the_reservation_and_step_started_keeps_the_new_reservation()
    {
        var (run, node) = NodeSentBackAfterAFailedSettle();
        var other = new CoordinatorReconciler(_rig.Store, _rig.Journal, _rig.Runner, _rig.Cards, _rig.Stop, _rig.Clock, _rig.Ledger, Escrow); // its own gate: nothing but the escrow protects the slot
        (long? Slot, long Reserved, int Rows)? seen = null;
        _rig.Reconciler.AfterReserved = () =>
        {
            other.RecoverAsync(default).GetAwaiter().GetResult();
            seen = (SlotCents(node), Run(run.Id).ReservedCents, CostRows(run.Id).Count);
        };
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 30);

        var tick = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal((900L, 900L, 1), seen); // the 900 reserved by the claimed node survived the sweep and no cost row was added
        Assert.Equal(TickCodes.Ran, tick.Code);
        Assert.Equal([100L, 30L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Equal((130L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public void A_stale_snapshot_of_a_stranded_slot_closes_nothing_once_the_slot_changed()
    {
        var (run, node) = NodeSentBackAfterAFailedSettle();
        var now = _rig.Clock.GetUtcNow();
        Assert.True(_rig.Store.TryClaimSlot(node, "coordinator", now.AddMinutes(30), now));
        Assert.Equal(40, Escrow.TryReserve(run.Id, node, 40).ReservedCents);
        var gap = _rig.Journal.All(run.Id).Last(e => e.Event == JournalEvents.Notice && e.Data.Code == "escrow_not_settled");
        var cost = CancelCost(run.Id, node);

        // The snapshot says 100 cents with the old lease; the row holds the new claim's 40: nothing is booked or deleted.
        Assert.False(Escrow.CloseStrandedOnLiveRun(run.Id, node, cost, 100, now.AddMinutes(-60).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture), 1, gap.At));

        Assert.Equal(40L, SlotCents(node));
        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Equal((100L, 40L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    [Fact]
    public async Task Cancel_closes_and_books_a_needs_owner_slot_even_when_the_settings_are_unreadable()
    {
        SetLimits(run: 100);
        var run = _rig.ApprovedRun("a");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "run-ref-1", cents: null);
        await _rig.Reconciler.TickAsync(run.Id, default);
        Exec("INSERT OR REPLACE INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)");
        var node = NodeId(run, "a");

        var closed = Escrow.CloseForCancel(run.Id, node, CancelCost(run.Id, node));

        Assert.True(closed);
        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
        Assert.True(Escrow.CloseForCancel(run.Id, node, CancelCost(run.Id, node))); // a repeat books nothing more
        Assert.Equal(100, Run(run.Id).SpentCents);
    }

    [Fact]
    public void A_missing_slot_with_unreadable_settings_still_fails_closed()
    {
        var run = _rig.ApprovedRun("a");
        Exec("INSERT OR REPLACE INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)");
        var node = NodeId(run, "a");

        Assert.Throws<InvalidOperationException>(() => Escrow.CloseForCancel(run.Id, node, CancelCost(run.Id, node)));
        Assert.Equal(0, Run(run.Id).SpentCents);
    }

    [Fact]
    public void A_cancel_that_lost_its_marker_to_the_tick_books_the_run_spend_once()
    {
        SetLimits(run: 100);
        var run = _rig.ApprovedRun("a");
        var node = NodeId(run, "a");
        Assert.Equal(100, Escrow.TryReserve(run.Id, node, null).ReservedCents);
        Assert.True(Escrow.CloseForCancel(run.Id, node, CancelCost(run.Id, node)));
        _rig.Store.ReleaseSlot(node); // the racing tick deleted the settled marker
        SetLimits(run: 300);

        Assert.True(Escrow.CloseForCancel(run.Id, node, CancelCost(run.Id, node)));

        Assert.Equal([100L], CostRows(run.Id).Select(r => r.Cents));
        Assert.Equal((100L, 0L), (Run(run.Id).SpentCents, Run(run.Id).ReservedCents));
    }

    private static CoordinatorCostRow CancelCost(string runId, string nodeId) =>
        new(runId, nodeId, "unknown", "unknown", "unknown", NodeKinds.Research, 0, 0, 0, null, CostSources.Estimated, default, nodeId + ":1");
}
