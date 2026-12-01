using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD5A: the write-ahead tick of the reconciler, on the real SQLite store and journal with a counting runner and a recording card fake.</summary>
public sealed class CoordinatorReconcilerTests : IDisposable
{
    private readonly ReconcilerRig _rig = new();

    private CoordinatorReconciler Rec => _rig.Reconciler;

    public void Dispose() => _rig.Dispose();

    private CoordinatorNode Node(string runId, string activity) => _rig.Node(runId, activity);

    private IReadOnlyList<JournalEntry> Rows(string runId) => _rig.Journal.All(runId);

    [Fact]
    public async Task An_approved_run_delegates_the_first_ready_node_once_and_moves_it_to_to_verify()
    {
        var run = _rig.ApprovedRun("a1", "a2>a1");
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Ran, r.Code);
        Assert.Equal(Node(run.Id, "a1").Id, r.NodeId);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(NodeStates.ToVerify, Node(run.Id, "a1").State);
        Assert.Equal(TickCodes.Blocked, (await Rec.TickAsync(run.Id, default)).Code); // a2 waits for a1 closed
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.True(_rig.Journal.Verify(run.Id).Ok);
        var request = Assert.Single(_rig.Runner.Requests);
        Assert.Equal(Node(run.Id, "a1").Id + ":1", request.IdemKey);
        Assert.Equal(OriginChannel.LocalCli, request.ApprovedChannel);
        Assert.Equal(1, request.PlanVersion);
        var finished = _rig.LastStepFinished(run.Id);
        Assert.Equal("step_succeeded", finished.Data.Code);
        Assert.Equal(request.IdemKey, finished.Data.Ref);
        Assert.Equal(12, finished.Data.Cents);
    }

    [Fact]
    public async Task Step_started_is_journaled_before_the_node_becomes_running()
    {
        var run = _rig.ApprovedRun("a1");
        IReadOnlyList<JournalEntry>? rows = null;
        string? state = null;
        Rec.AfterStepStarted = () =>
        {
            rows = Rows(run.Id);
            state = Node(run.Id, "a1").State;
        };
        await Rec.TickAsync(run.Id, default);
        Assert.NotNull(rows);
        var started = rows!.Last(e => e.Event == JournalEvents.StepStarted);
        var running = rows!.Last(e => e.Event == JournalEvents.NodeState && e.Data.Code == NodeStates.Running);
        Assert.True(started.Seq < running.Seq);
        Assert.Equal(NodeStates.Running, state);
        Assert.Equal(1, started.Data.Attempt);
        Assert.Equal(Node(run.Id, "a1").Id + ":1", started.Data.Ref);
    }

    [Fact]
    public async Task A_runner_exception_is_status_unknown_not_a_retry()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Throw = new InvalidOperationException("provider said sk-secret-123 at C:\\private");
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Ran, r.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id, "a1").State);
        Assert.Equal([CoordinatorCardCodes.UnknownState], _rig.Cards.Raised);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal("status_unknown", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.DoesNotContain(Rows(run.Id), e => e.Data.Code?.Contains("secret", StringComparison.Ordinal) == true || e.Data.Ref?.Contains("secret", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task A_runner_exception_never_ends_as_not_started()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Throw = new TimeoutException();
        await Rec.TickAsync(run.Id, default);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.StepFinished && e.Data.Code == "not_started");
        Assert.NotEqual(NodeStates.Ready, Node(run.Id, "a1").State);
    }

    [Fact]
    public async Task With_the_stop_active_tick_does_nothing()
    {
        var run = _rig.ApprovedRun("a1");
        var before = Rows(run.Id).Count;
        _rig.Stop.Engage();
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Stopped, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(before, Rows(run.Id).Count);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.StepStarted);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
    }

    [Fact]
    public async Task Stop_raised_after_step_started_prevents_the_call_and_returns_the_node_to_ready()   // Review Focus 4
    {
        var run = _rig.ApprovedRun("a1");
        Rec.AfterStepStarted = () => _rig.Stop.Engage();
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Stopped, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        Assert.Equal("not_started", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Equal(Node(run.Id, "a1").Id + ":1", _rig.LastStepFinished(run.Id).Data.Ref);
        Assert.Empty(_rig.Cards.Raised);
        // The slot is released: after the stop is lifted the same node is delegated again with a new attempt key.
        _rig.Stop.Reset();
        Rec.AfterStepStarted = null;
        Assert.Equal(TickCodes.Ran, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(Node(run.Id, "a1").Id + ":2", Assert.Single(_rig.Runner.Requests).IdemKey);
    }

    [Fact]
    public async Task A_run_without_a_plan_approved_row_never_delegates()   // Review Focus 3
    {
        var run = _rig.UnapprovedActiveRun("a1");
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.NoApproval, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.StepStarted);
    }

    [Fact]
    public async Task An_approval_of_another_plan_version_or_an_unknown_channel_never_delegates()
    {
        var other = _rig.UnapprovedActiveRun("a1");
        _rig.Journal.Append(other.Id, null, JournalEvents.PlanApproved, new JournalData(Code: CoordinatorApprovalChannel.Code(OriginChannel.LocalCli), PlanVersion: other.PlanVersion + 1));
        Assert.Equal(TickCodes.NoApproval, (await Rec.TickAsync(other.Id, default)).Code);

        var unknown = _rig.UnapprovedActiveRun("a1");
        _rig.Journal.Append(unknown.Id, null, JournalEvents.PlanApproved, new JournalData(Code: "carrier_pigeon", PlanVersion: unknown.PlanVersion));
        Assert.Equal(TickCodes.NoApproval, (await Rec.TickAsync(unknown.Id, default)).Code);

        var literal = _rig.UnapprovedActiveRun("a1");
        _rig.Journal.Append(literal.Id, null, JournalEvents.PlanApproved, new JournalData(Code: "unknown", PlanVersion: literal.PlanVersion));
        Assert.Equal(TickCodes.NoApproval, (await Rec.TickAsync(literal.Id, default)).Code);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_run_cancelled_between_step_started_and_the_call_prevents_the_call()
    {
        var run = _rig.ApprovedRun("a1");
        Rec.AfterStepStarted = () => Assert.True(_rig.Store.TrySetRunState(run.Id, RunStates.Active, RunStates.Cancelled));
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.NotActive, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        Assert.Equal("not_started", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Equal(RunStates.Cancelled, _rig.Store.GetRun(run.Id)!.State); // the tick never cancels, resumes or decides
    }

    [Fact]
    public async Task A_missing_or_malformed_run_is_not_active()
    {
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync("r-0000000000000000", default)).Code);
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync("../../etc\0x", default)).Code);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task Step_failed_parks_the_node_pauses_the_run_and_raises_the_parked_card()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("step_failed", cents: null, reason: "boom");
        Assert.Equal(TickCodes.Ran, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(NodeStates.Parked, Node(run.Id, "a1").State);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal([CoordinatorCardCodes.Parked], _rig.Cards.Raised);
        Assert.Equal("step_failed", _rig.LastStepFinished(run.Id).Data.Code);
    }

    [Fact]
    public async Task A_conflict_parks_the_node_once_and_the_journal_does_not_grow_across_ticks()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("step_failed", cents: null, reason: "conflict");
        await Rec.TickAsync(run.Id, default);
        var n = Rows(run.Id).Count;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync(run.Id, default)).Code);
        }

        Assert.Equal(n, Rows(run.Id).Count);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Single(_rig.Cards.Raised, c => c == CoordinatorCardCodes.Parked);
    }

    [Fact]
    public async Task A_live_slot_lease_blocks_a_second_concurrent_tick()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Rec.TickAsync(run.Id, default);
        await _rig.Runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = await Rec.TickAsync(run.Id, default);
        Assert.NotEqual(TickCodes.Ran, second.Code);
        _rig.Runner.Gate.SetResult();
        Assert.Equal(TickCodes.Ran, (await first).Code);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_needs_owner_outcome_records_the_run_ref_and_leaves_the_node_awaiting_owner()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", runRef: "exec-run-7", cents: null);
        Assert.Equal(TickCodes.Ran, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(NodeStates.AwaitingOwner, Node(run.Id, "a1").State);
        Assert.Equal(RunStates.Active, _rig.Store.GetRun(run.Id)!.State);
        var recorded = Assert.Single(Rows(run.Id), e => e.Event == JournalEvents.NodeState && e.Data.Code == "run_ref_recorded");
        Assert.Equal("exec-run-7", recorded.Data.Ref);
        Assert.Equal(Node(run.Id, "a1").Id, recorded.NodeId);
        Assert.Empty(_rig.Cards.Raised);
    }

    [Fact]
    public async Task When_every_node_is_closed_the_run_completes_and_an_empty_candidate_set_is_blocked_otherwise()
    {
        var run = _rig.ApprovedRun("a1");
        var node = Node(run.Id, "a1");
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Closed));
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Completed, r.Code);
        Assert.Equal(RunStates.Completed, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync(run.Id, default)).Code);
    }

    [Fact]
    public async Task Cards_are_asked_with_the_saved_attempt_and_a_raise_failure_keeps_the_node_blocked_without_repaying()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Cards.Failure = new ArgumentException("too_many_open");
        _rig.Runner.Throw = new IOException();
        Assert.Equal(TickCodes.Ran, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id, "a1").State);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Contains(Rows(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == "card_not_raised");
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync(run.Id, default)).Code);
        Assert.Equal(1, _rig.Runner.Calls);

        var run2 = _rig.ApprovedRun("b1");
        _rig.Cards.Failure = null;
        await Rec.TickAsync(run2.Id, default);
        var ask = Assert.Single(_rig.Cards.Asks);
        Assert.Equal(Node(run2.Id, "b1").Id, ask.NodeId);
        Assert.Equal(1, ask.Attempt); // the node attempt saved in the store, never a per-tick counter
    }

    [Fact]
    public async Task Cancellation_propagates_and_leaves_the_step_open()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Throw = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rec.TickAsync(run.Id, default));
        Assert.Equal(NodeStates.Running, Node(run.Id, "a1").State);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.StepFinished);
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task An_outcome_outside_the_closed_vocabulary_is_treated_as_status_unknown()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("verdict_pass", cents: -5);
        await Rec.TickAsync(run.Id, default);
        Assert.Equal(NodeStates.UnknownState, Node(run.Id, "a1").State);
        Assert.Equal("status_unknown", _rig.LastStepFinished(run.Id).Data.Code);
        Assert.Null(_rig.LastStepFinished(run.Id).Data.Cents);
    }

    [Fact]
    public async Task A_broken_journal_never_delegates_pauses_the_run_and_raises_the_journal_card()
    {
        var run = _rig.ApprovedRun("a1");
        Tamper(run.Id);
        Assert.False(_rig.Journal.Verify(run.Id).Ok);
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Blocked, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal([CoordinatorCardCodes.JournalBroken], _rig.Cards.Raised);
        Assert.Equal(TickCodes.NotActive, (await Rec.TickAsync(run.Id, default)).Code);
    }

    [Fact]
    public async Task A_tampered_journal_with_every_node_closed_pauses_the_run_and_never_completes_it()   // M1
    {
        var run = _rig.ApprovedRun("a1");
        Assert.True(_rig.Store.TrySetNodeState(Node(run.Id, "a1").Id, NodeStates.Ready, NodeStates.Closed));
        Tamper(run.Id);
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Blocked, r.Code);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal([CoordinatorCardCodes.JournalBroken], _rig.Cards.Raised);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.RunState);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_row_with_a_non_iso_timestamp_does_not_throw_out_of_the_tick_and_pauses_the_run()   // M1
    {
        var run = _rig.ApprovedRun("a1");
        Tamper(run.Id, "not-a-date");
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Blocked, r.Code);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
        Assert.Equal([CoordinatorCardCodes.JournalBroken], _rig.Cards.Raised);
        Assert.Equal(0, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_broken_journal_with_a_failing_card_raise_still_pauses_the_run_and_does_not_throw()   // M1
    {
        var run = _rig.ApprovedRun("a1");
        Assert.True(_rig.Store.TrySetNodeState(Node(run.Id, "a1").Id, NodeStates.Ready, NodeStates.Closed));
        Tamper(run.Id);
        _rig.Cards.Failure = new InvalidOperationException("card store down");
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Blocked, r.Code);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
    }

    [Fact]
    public async Task A_slot_claimed_by_another_executor_makes_the_tick_idle_without_a_call()   // L1 step 4
    {
        var run = _rig.ApprovedRun("a1");
        var node = Node(run.Id, "a1");
        Assert.True(_rig.Store.TryClaimSlot(node.Id, "other", ReconcilerRig.T0 + TimeSpan.FromHours(1), ReconcilerRig.T0));
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Idle, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        Assert.DoesNotContain(Rows(run.Id), e => e.Event == JournalEvents.StepStarted);
        Assert.False(_rig.Store.TryClaimSlot(node.Id, "probe", ReconcilerRig.T0 + TimeSpan.FromHours(2), ReconcilerRig.T0), "the foreign slot must be untouched");
    }

    [Fact]
    public async Task A_failed_node_cas_after_step_started_closes_the_step_as_not_started_releases_the_slot_and_never_calls()   // L1 step 5b
    {
        var run = _rig.ApprovedRun("a1");
        var node = Node(run.Id, "a1");
        BlockRunningUpdates();
        var r = await Rec.TickAsync(run.Id, default);
        Assert.Equal(TickCodes.Idle, r.Code);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, Node(run.Id, "a1").State);
        var started = Assert.Single(Rows(run.Id), e => e.Event == JournalEvents.StepStarted);
        var finished = _rig.LastStepFinished(run.Id);
        Assert.Equal(NodeEvents.NotStarted, finished.Data.Code);
        Assert.Equal(started.Data.Ref, finished.Data.Ref);
        Assert.True(_rig.Store.TryClaimSlot(node.Id, "probe", ReconcilerRig.T0 + TimeSpan.FromHours(1), ReconcilerRig.T0), "the slot must be released");
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: literal SQL, no external input.")]
    private void BlockRunningUpdates()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var trigger = connection.CreateCommand();
        trigger.CommandText = "CREATE TRIGGER coord_test_ignore_running BEFORE UPDATE ON coord_node WHEN NEW.state = 'running' BEGIN SELECT RAISE(IGNORE); END";
        trigger.ExecuteNonQuery();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: literal SQL chosen by the calling test; no external input reaches it.")]
    private void Tamper(string runId, string at = "2000-01-01T00:00:00.0000000+00:00")
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var drop = connection.CreateCommand();
        drop.CommandText = "DROP TRIGGER IF EXISTS coord_journal_no_update";
        drop.ExecuteNonQuery();
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE coord_journal SET at = $at WHERE run_id = $run AND event = 'plan_approved'";
        update.Parameters.AddWithValue("$at", at);
        update.Parameters.AddWithValue("$run", runId);
        Assert.Equal(1, update.ExecuteNonQuery());
    }
}
