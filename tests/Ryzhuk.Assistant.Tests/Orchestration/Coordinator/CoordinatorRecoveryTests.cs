using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD5B: crash recovery and the settle of awaiting_owner nodes, on the real store and journal.</summary>
public sealed class CoordinatorRecoveryTests : IDisposable
{
    private readonly ReconcilerRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private CoordinatorNode Node(string runId, string activity = "a1") => _rig.Node(runId, activity);

    private IReadOnlyList<JournalEntry> Rows(string runId) => _rig.Journal.All(runId);

    /// <summary>A reconciler as built after a restart: fresh store and journal over the same data dir, same runner, cards and stop.</summary>
    private CoordinatorReconciler Restarted() =>
        new(new CoordinatorStore(_rig.Paths), new CoordinatorJournal(_rig.Paths, _rig.Clock), _rig.Runner, _rig.Cards, _rig.Stop, _rig.Clock, new CoordinatorCostLedger(_rig.Paths, _rig.Clock, _rig.Store), new CoordinatorEscrow(_rig.Paths, _rig.Usage, _rig.Clock));

    /// <summary>The state a crash right after step 5b leaves: step_started journaled, node running with its idemKey and attempt.</summary>
    private string LeaveRunning(CoordinatorRun run)
    {
        var node = Node(run.Id);
        var key = node.Id + ":1";
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: key, Attempt: 1));
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, key, incrementAttempt: true));
        return key;
    }

    [Fact]
    public async Task Simulated_crash_between_step_started_and_step_finished_never_pays_twice()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Throw = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.Reconciler.TickAsync(run.Id, default));
        Assert.Equal(1, _rig.Runner.Calls);
        _rig.Runner.Throw = null;

        var after = Restarted();
        await after.RecoverAsync(default);

        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(1, _rig.Runner.QueryCalls);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
        Assert.Equal("status_unknown", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(TickCodes.NotActive, (await after.TickAsync(run.Id, default)).Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.True(_rig.Journal.Verify(run.Id).Ok);
    }

    [Fact]
    public async Task A_started_step_the_runner_can_answer_for_finishes_as_a_normal_step()
    {
        var run = _rig.ApprovedRun("a1");
        LeaveRunning(run);
        _rig.Runner.QueryOutcome = CountingStepRunner.Ok(cents: 7);
        await Restarted().RecoverAsync(default);
        Assert.Equal(NodeStates.ToVerify, Node(run.Id).State);
        Assert.Equal("step_succeeded", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Equal(7, _rig.LastStepFinished(run.Id).Data.Cents);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Empty(_rig.Cards.Raised);
    }

    [Fact]
    public async Task A_recovered_step_books_its_cost_once_even_when_recovery_runs_twice()
    {
        var run = _rig.ApprovedRun("a1");
        LeaveRunning(run);
        _rig.Runner.QueryOutcome = CountingStepRunner.Ok(cents: 7);

        await Restarted().RecoverAsync(default);
        await Restarted().RecoverAsync(default);

        Assert.Equal(7L, _rig.Ledger.RunCents(run.Id));
    }

    [Fact]
    public async Task Crash_between_step_started_and_the_node_update_closes_the_step_as_not_started_and_never_calls()
    {
        var run = _rig.ApprovedRun("a1");
        var node = Node(run.Id);
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: node.Id + ":1", Attempt: 1));

        var after = Restarted();
        await after.RecoverAsync(default);

        Assert.Equal("not_started", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Equal(NodeStates.Ready, Node(run.Id).State);
        Assert.Empty(_rig.Cards.Raised);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(0, _rig.Runner.QueryCalls);
        Assert.Equal(TickCodes.Ran, (await after.TickAsync(run.Id, default)).Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(node.Id + ":2", Assert.Single(_rig.Runner.Requests).IdemKey);
    }

    [Fact]
    public async Task Crash_between_step_finished_and_the_node_event_reapplies_the_stored_outcome()
    {
        var run = _rig.ApprovedRun("a1");
        var key = LeaveRunning(run);
        _rig.Journal.Append(run.Id, Node(run.Id).Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.StepSucceeded, Ref: key, Cents: 5));

        await Restarted().RecoverAsync(default);

        Assert.Equal(NodeStates.ToVerify, Node(run.Id).State);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(0, _rig.Runner.QueryCalls);
        Assert.Empty(_rig.Cards.Raised);
    }

    [Fact]
    public async Task Crash_after_a_stored_step_failed_reapplies_it_parks_and_raises_one_card()
    {
        var run = _rig.ApprovedRun("a1", "a2");
        var key = LeaveRunning(run);
        _rig.Journal.Append(run.Id, Node(run.Id).Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.StepFailed, Ref: key));

        await Restarted().RecoverAsync(default);

        Assert.Equal(NodeStates.Parked, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.Parked], _rig.Cards.Raised);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_stored_outcome_with_an_unknown_code_is_applied_as_status_unknown()
    {
        var run = _rig.ApprovedRun("a1");
        var key = LeaveRunning(run);
        _rig.Journal.Append(run.Id, Node(run.Id).Id, JournalEvents.StepFinished, new JournalData(Code: "assign", Ref: key));
        await Restarted().RecoverAsync(default);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
    }

    [Fact]
    public async Task Running_recovery_twice_adds_no_rows_and_no_cards()
    {
        var run = _rig.ApprovedRun("a1", "a2");
        LeaveRunning(run);
        var second = _rig.Store.Nodes(run.Id).Single(n => n.ActivityId == "a2");
        _rig.Journal.Append(run.Id, second.Id, JournalEvents.StepStarted, new JournalData(Ref: second.Id + ":1", Attempt: 1));

        var after = Restarted();
        await after.RecoverAsync(default);
        var rows = Rows(run.Id).Count;
        var cards = _rig.Cards.Raised.ToArray();
        var states = _rig.Store.Nodes(run.Id).Select(n => n.State).ToArray();
        await after.RecoverAsync(default);

        Assert.Equal(rows, Rows(run.Id).Count);
        Assert.Equal(cards, _rig.Cards.Raised);
        Assert.Equal(states, _rig.Store.Nodes(run.Id).Select(n => n.State));
        Assert.Single(cards);
        Assert.Equal(1, _rig.Runner.QueryCalls);
    }

    [Fact]
    public async Task A_tampered_chain_at_startup_pauses_the_run_and_raises_one_card()
    {
        var run = _rig.ApprovedRun("a1");
        LeaveRunning(run);
        Tamper(run.Id);

        var after = Restarted();
        await after.RecoverAsync(default);

        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal([CoordinatorCardCodes.JournalBroken], _rig.Cards.Raised);
        Assert.Equal(NodeStates.Running, Node(run.Id).State); // a tampered chain is never trusted to settle anything
        Assert.Equal(0, _rig.Runner.QueryCalls);
        Assert.Equal(TickCodes.NotActive, (await after.TickAsync(run.Id, default)).Code);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task Recovering_a_tampered_chain_twice_leaves_one_open_journal_broken_card_on_the_real_cards()
    {
        var run = _rig.ApprovedRun("a1");
        LeaveRunning(run);
        Tamper(run.Id);
        var requests = new OwnerRequestService(new OwnerRequestStore(_rig.Paths), new AuditLedger(_rig.Paths), _rig.Clock, new NoMissions(), new NoMemory());
        var real = new CoordinatorReconciler(new CoordinatorStore(_rig.Paths), new CoordinatorJournal(_rig.Paths, _rig.Clock), _rig.Runner, new CoordinatorCards(requests, null), _rig.Stop, _rig.Clock, _rig.Ledger, _rig.Escrow);

        await real.RecoverAsync(default);
        await real.RecoverAsync(default);

        var open = requests.List("open", 50).Where(r => r.What.StartsWith("Registro del coordinatore alterato", StringComparison.Ordinal)).ToList();
        Assert.True(open.Count == 1, $"open journal_broken cards: {open.Count}");
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
    }

    [Fact]
    public async Task A_terminal_run_is_left_alone_by_recovery()
    {
        var run = _rig.ApprovedRun("a1");
        LeaveRunning(run);
        Assert.True(_rig.Store.TrySetRunState(run.Id, RunStates.Active, RunStates.Cancelled));
        var rows = Rows(run.Id).Count;
        await Restarted().RecoverAsync(default);
        Assert.Equal(rows, Rows(run.Id).Count);
        Assert.Equal(0, _rig.Runner.QueryCalls);
        Assert.Empty(_rig.Cards.Raised);
    }

    [Fact]
    public async Task An_awaiting_owner_node_settles_when_its_executor_run_completes()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9");
        await _rig.Reconciler.TickAsync(run.Id, default);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);
        Assert.Equal(1, _rig.Runner.Calls);
        _rig.Runner.ResultOutcomes.Enqueue(null);
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", runRef: "exec:run-9", cents: 31));

        var rows = Rows(run.Id).Count;
        await _rig.Reconciler.TickAsync(run.Id, default);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);
        Assert.Equal(rows, Rows(run.Id).Count);

        await _rig.Reconciler.TickAsync(run.Id, default);
        Assert.Equal(NodeStates.ToVerify, Node(run.Id).State);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Single(Rows(run.Id), e => e.Event == JournalEvents.StepFinished); // never a second step_finished for the same idemKey
        var settle = Rows(run.Id).Single(e => e.Event == JournalEvents.NodeState && e.Data.Code == NodeEvents.StepSucceeded);
        Assert.Equal("exec:run-9", settle.Data.Ref);
        Assert.Equal(31, settle.Data.Cents);
        Assert.True(_rig.Journal.Verify(run.Id).Ok);
    }

    [Fact]
    public async Task An_awaiting_owner_node_whose_run_is_unknown_becomes_unknown_state_with_a_card()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9");
        await _rig.Reconciler.TickAsync(run.Id, default);
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("status_unknown", runRef: "exec:run-9", cents: null));

        var r = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.NotActive, r.Code);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task An_awaiting_owner_node_is_not_settled_under_the_emergency_stop()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9");
        await _rig.Reconciler.TickAsync(run.Id, default);
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", runRef: "exec:run-9"));
        _rig.Stop.Engage();

        Assert.Equal(TickCodes.Stopped, (await _rig.Reconciler.TickAsync(run.Id, default)).Code);
        Assert.Equal(0, _rig.Runner.ResultCalls);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);
    }

    [Fact]
    public async Task A_crash_between_step_finished_needs_owner_and_the_run_ref_ends_in_unknown_state_with_one_card()
    {
        var run = _rig.ApprovedRun("a1");
        var key = LeaveRunning(run);
        _rig.Journal.Append(run.Id, Node(run.Id).Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.NeedsOwner, Ref: key));
        await Restarted().RecoverAsync(default);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);

        await _rig.Reconciler.TickAsync(run.Id, default);
        await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(NodeStates.UnknownState, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(0, _rig.Runner.ResultCalls);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_run_ref_of_an_earlier_attempt_never_settles_the_current_attempt()
    {
        var run = _rig.ApprovedRun("a1");
        var node = Node(run.Id);
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: node.Id + ":1", Attempt: 1));
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: "run_ref_recorded", Ref: "exec:run-1"));
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.NeedsOwner, Ref: node.Id + ":1"));
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: node.Id + ":2", Attempt: 2));
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.AwaitingOwner, node.Id + ":2", incrementAttempt: true));
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", runRef: "exec:run-1", cents: 31));

        await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(0, _rig.Runner.ResultCalls);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id).State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
    }

    [Fact]
    public async Task A_query_exception_never_pays_again_and_does_not_abort_recovery_of_other_runs()
    {
        var first = _rig.ApprovedRun("a1");
        var second = _rig.ApprovedRun("a1");
        LeaveRunning(first);
        LeaveRunning(second);
        _rig.Runner.QueryThrow = new InvalidOperationException("query down");

        await Restarted().RecoverAsync(default);
        await _rig.Reconciler.TickAsync(first.Id, default);
        await _rig.Reconciler.TickAsync(second.Id, default);

        Assert.Equal(NodeStates.UnknownState, Node(first.Id).State);
        Assert.Equal(NodeStates.UnknownState, Node(second.Id).State);
        Assert.Equal("status_unknown", _rig.LastStepFinished(first.Id).Data.Code);
        Assert.Equal(2, _rig.Runner.QueryCalls);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(2, _rig.Cards.Raised.Count);
    }

    [Fact]
    public async Task A_result_exception_leaves_the_node_awaiting_owner_and_writes_nothing()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9");
        await _rig.Reconciler.TickAsync(run.Id, default);
        _rig.Runner.ResultThrow = new InvalidOperationException("result down");
        var rows = Rows(run.Id).Count;

        await _rig.Reconciler.TickAsync(run.Id, default);
        await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(2, _rig.Runner.ResultCalls);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);
        Assert.Equal(rows, Rows(run.Id).Count);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Empty(_rig.Cards.Raised);
    }

    [Fact]
    public async Task A_pending_result_of_needs_owner_or_not_started_appends_no_row_over_repeated_ticks()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9");
        await _rig.Reconciler.TickAsync(run.Id, default);
        var rows = Rows(run.Id).Count;
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("needs_owner", runRef: "exec:run-9"));
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("not_started", runRef: "exec:run-9"));
        _rig.Runner.ResultOutcomes.Enqueue(null);

        for (var i = 0; i < 3; i++)
        {
            await _rig.Reconciler.TickAsync(run.Id, default);
        }

        Assert.Equal(3, _rig.Runner.ResultCalls);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id).State);
        Assert.Equal(rows, Rows(run.Id).Count);
        Assert.Empty(_rig.Cards.Raised);
    }

    private void Tamper(string runId)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var drop = connection.CreateCommand();
        drop.CommandText = "DROP TRIGGER IF EXISTS coord_journal_no_update";
        drop.ExecuteNonQuery();
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE coord_journal SET at = $at WHERE run_id = $run AND event = 'plan_approved'";
        update.Parameters.AddWithValue("$at", "2000-01-01T00:00:00.0000000+00:00");
        update.Parameters.AddWithValue("$run", runId);
        Assert.Equal(1, update.ExecuteNonQuery());
    }

    private sealed class NoMissions : IMissionPauser
    {
        public bool Exists(string missionId) => false;

        public bool Pause(string missionId, string reason) => false;

        public bool IsPausedForRequest(string missionId) => false;

        public Task<bool> ResumeAsync(string missionId, CancellationToken ct) => Task.FromResult(false);
    }

    private sealed class NoMemory : IRequestMemorySink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }
    }
}
