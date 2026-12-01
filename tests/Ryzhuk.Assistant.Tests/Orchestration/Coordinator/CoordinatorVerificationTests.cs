using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD8: the bridge between a <c>to_verify</c> node and the owner's TASK046D verdict (real goals, orchestrator and executor ledger; fake provider).</summary>
public sealed class CoordinatorVerificationTests : IDisposable
{
    private readonly VerificationRig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task An_owner_pass_verdict_closes_the_node_and_the_next_node_runs()
    {
        var run = _rig.Run("a1", "a2>a1");
        Assert.Equal(TickCodes.Ran, (await _rig.TickAsync(run)).Code);
        var first = _rig.Node(run, 0);
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(first.Id)!.State);
        Assert.Equal(TickCodes.Blocked, (await _rig.TickAsync(run)).Code); // a2 waits for a1 to be closed, not merely done
        Assert.Equal(1, _rig.Runner.Calls);

        var submitted = await _rig.SubmitAsync(first, "pass");
        var second = await _rig.TickAsync(run);

        Assert.Equal((NodeEvents.VerdictPass, DelegationOutcomes.Recorded), (submitted.Event, submitted.Code));
        Assert.Equal(NodeStates.Closed, _rig.Store.GetNode(first.Id)!.State);
        Assert.Equal(2, _rig.Runner.Calls);
        Assert.Equal(_rig.Node(run, 1).Id, second.NodeId);
        Assert.Equal(1, _rig.NodeStateRows(run, NodeStates.Verified));
        Assert.Equal(1, _rig.NodeStateRows(run, NodeStates.Closed));
    }

    [Fact]
    public async Task A_pass_verdict_without_accepted_completion_evidence_stays_to_verify()
    {
        var run = _rig.Run("a1", "a2");
        await _rig.TickAsync(run);
        await _rig.TickAsync(run);
        var (a1, a2) = (_rig.Node(run, 0), _rig.Node(run, 1));

        // a1: the run's verdict is stored as accepted but the activity never moved to done (the TASK046D "state_not_updated" case).
        Assert.True(_rig.Exec.Service.RecordVerdict(_rig.RunRefOf(a1), ExecutionVerdict.Accepted, VerificationRig.Owner));
        // a2: the activity was closed by hand; the executor run has no recorded verdict at all.
        _rig.Goals.UpdateActivity(a2.ActivityId, new ActivityUpdate(Status: ActivityStatuses.Done));

        var read1 = _rig.Verification.Read(_rig.Store.GetNode(a1.Id)!, run.GoalId);
        var read2 = _rig.Verification.Read(_rig.Store.GetNode(a2.Id)!, run.GoalId);
        await _rig.TickAsync(run);

        Assert.Equal(string.Empty, read1.Event);
        Assert.Equal("check_failed", read1.Code);
        Assert.Equal(string.Empty, read2.Event);
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(a1.Id)!.State);
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(a2.Id)!.State);

        // The owner's own pass on a1 completes the move (the same verdict again is a safe retry) and then it closes.
        Assert.Equal(DelegationOutcomes.Recorded, (await _rig.SubmitAsync(a1, "pass")).Code);
        await _rig.TickAsync(run);
        Assert.Equal(NodeStates.Closed, _rig.Store.GetNode(a1.Id)!.State);
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(a2.Id)!.State);
    }

    [Fact]
    public async Task A_fail_verdict_moves_to_needs_fix_then_the_third_parks()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);

        // Fix rounds 1 and 2: each fail sends the node back to needs_fix and the same tick delegates the fix once.
        for (var round = 1; round <= 2; round++)
        {
            Assert.Equal(NodeEvents.VerdictFail, (await _rig.SubmitAsync(node, "fail")).Event);
            Assert.Equal(TickCodes.Ran, (await _rig.TickAsync(run)).Code);
            var after = _rig.Store.GetNode(node.Id)!;
            Assert.Equal((NodeStates.ToVerify, round, round + 1), (after.State, after.FixRound, _rig.Runner.Calls));
        }

        Assert.Equal(NodeEvents.VerdictFail, (await _rig.SubmitAsync(node, "fail")).Event);
        var third = await _rig.TickAsync(run);

        var parked = _rig.Store.GetNode(node.Id)!;
        Assert.Equal(TickCodes.NotActive, third.Code);
        Assert.Equal((NodeStates.Parked, 2, 3), (parked.State, parked.FixRound, _rig.Runner.Calls)); // no fourth paid call
        Assert.Contains(CoordinatorCardCodes.Parked, _rig.Cards.Raised);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run.Id)!.State);
    }

    [Theory, InlineData("pass", "accepted"), InlineData("fail", "rejected")]
    public async Task The_verdict_is_forwarded_as_accepted_or_rejected_with_the_node_run_ref(string v, string expected)
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);
        var runRef = _rig.RunRefOf(node);

        await _rig.SubmitAsync(node, v);

        var verdict = _rig.Exec.AuditOf("orchestrator.verdict").Single(r => r.Outcome == "allow");
        Assert.Contains("run=" + runRef, verdict.Detail, StringComparison.Ordinal);
        Assert.Contains("verdict=" + expected, verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(expected == "accepted" ? ExecutionVerdict.Accepted : ExecutionVerdict.Rejected, _rig.Exec.Service.GetResult(runRef)!.Verdict);
        Assert.Equal("accepted", CoordinatorVerdicts.ToActivityVerdict(CoordinatorVerdicts.Pass));
        Assert.Equal("rejected", CoordinatorVerdicts.ToActivityVerdict(CoordinatorVerdicts.Fail));
    }

    [Theory, InlineData("PASS"), InlineData(" pass"), InlineData(""), InlineData("pass\0"), InlineData("accepted"), InlineData("pass\r\n")]
    public async Task Odd_verdict_words_are_refused_before_anything_is_asked(string word)
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);

        var result = await _rig.SubmitAsync(node, word);

        Assert.Equal((string.Empty, "invalid_verdict"), (result.Event, result.Code));
        Assert.Throws<ArgumentException>(() => CoordinatorVerdicts.ToActivityVerdict(word));
        Assert.Empty(_rig.Exec.AuditOf("orchestrator.verdict"));
        Assert.Equal(ActivityStatuses.Doing, _rig.ActivityStatus(run, node));
    }

    [Fact]
    public async Task A_node_without_a_recorded_run_ref_is_refused_no_run_and_TASK046D_is_not_called()
    {
        var run = _rig.Run("a1");
        var node = _rig.Node(run, 0);
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.ToVerify));

        var result = await _rig.SubmitAsync(node, "pass");

        Assert.Equal((string.Empty, "no_run"), (result.Event, result.Code));
        Assert.Empty(_rig.Exec.AuditOf("orchestrator.verdict"));
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(node.Id)!.State);
        Assert.Contains(_rig.Exec.AuditOf("coordinator.verdict"), r => r.Outcome == "deny" && r.Detail.Contains("code=no_run", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_node_that_is_not_waiting_for_a_verdict_and_unknown_or_malformed_ids_are_refused_without_a_change()
    {
        var run = _rig.Run("a1");
        var node = _rig.Node(run, 0); // ready: never delegated

        Assert.Equal("not_to_verify", (await _rig.SubmitAsync(node, "pass")).Code);
        Assert.Equal("node_not_found", (await _rig.Verification.SubmitAsync("n-0123456789abcdef", "pass", VerificationRig.Owner, CancellationToken.None)).Code);
        Assert.Equal("invalid_id", (await _rig.Verification.SubmitAsync("n-%00aaaaaaaaaaaaaa", "pass", VerificationRig.Owner, CancellationToken.None)).Code);
        Assert.Equal(NodeStates.Ready, _rig.Store.GetNode(node.Id)!.State);
        Assert.Empty(_rig.Exec.AuditOf("orchestrator.verdict"));
    }

    [Fact]
    public async Task A_refusal_stands_when_the_audit_write_itself_fails()
    {
        var run = _rig.Run("a1");
        var node = _rig.Node(run, 0);
        var failing = new CoordinatorVerification(_rig.Orchestrator, _rig.Store, _rig.Journal, _rig.Goals, new ThrowingAudit(_rig.Exec.Paths));

        var result = await failing.SubmitAsync(node.Id, "pass", VerificationRig.Owner, CancellationToken.None);

        Assert.Equal("not_to_verify", result.Code);
        Assert.Equal(NodeStates.Ready, _rig.Store.GetNode(node.Id)!.State);
    }

    [Fact]
    public async Task A_non_owner_origin_changes_nothing()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);

        var result = await _rig.SubmitAsync(node, "pass", new ActionOrigin { Type = ActionOriginType.UntrustedContent });

        Assert.Equal((string.Empty, DelegationOutcomes.NotOwner), (result.Event, result.Code));
        Assert.Equal(ActivityStatuses.Doing, _rig.ActivityStatus(run, node));
        Assert.Equal(ExecutionVerdict.Unverified, _rig.Exec.Service.GetResult(_rig.RunRefOf(node))!.Verdict);
    }

    [Fact]
    public async Task A_non_recorded_TASK046D_outcome_is_returned_as_its_code_and_the_node_stays()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);
        _rig.Goals.UpdateActivity(node.ActivityId, new ActivityUpdate(Status: ActivityStatuses.Todo)); // the owner reset it by hand

        var result = await _rig.SubmitAsync(node, "pass");

        Assert.Equal((string.Empty, DelegationOutcomes.Conflict), (result.Event, result.Code));
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(node.Id)!.State);
        Assert.Equal(ActivityStatuses.Todo, _rig.ActivityStatus(run, node));
    }

    [Fact]
    public async Task A_cancelled_submit_asks_nothing_and_changes_nothing()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.SubmitAsync(node, "pass", ct: cts.Token));

        Assert.Equal(ActivityStatuses.Doing, _rig.ActivityStatus(run, node));
        Assert.Empty(_rig.Exec.AuditOf("orchestrator.verdict"));
    }

    [Fact]
    public async Task Concurrent_submits_record_the_verdict_once_and_concurrent_ticks_close_the_node_once()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _rig.SubmitAsync(node, "pass"))));
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _rig.TickAsync(run))));

        Assert.Equal(1, results.Count(r => r.Code == DelegationOutcomes.Recorded));
        Assert.Single(_rig.Exec.AuditOf("orchestrator.verdict"), r => r.Outcome == "allow");
        Assert.Equal(NodeStates.Closed, _rig.Store.GetNode(node.Id)!.State);
        Assert.Equal((1, 1), (_rig.NodeStateRows(run, NodeStates.Verified), _rig.NodeStateRows(run, NodeStates.Closed)));
    }

    [Theory, InlineData("pass"), InlineData("fail")]
    public async Task A_failing_journal_write_in_the_settle_leaves_the_node_unchanged_and_the_next_tick_settles(string verdict)
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);
        await _rig.SubmitAsync(node, verdict);
        var before = _rig.Journal.All(run.Id).Count;
        _rig.BreakNodeStateJournal(true);

        await Assert.ThrowsAnyAsync<Exception>(() => _rig.TickAsync(run));

        var unchanged = _rig.Store.GetNode(node.Id)!;
        Assert.Equal((NodeStates.ToVerify, 0), (unchanged.State, unchanged.FixRound));
        Assert.Equal(before, _rig.Journal.All(run.Id).Count);

        _rig.BreakNodeStateJournal(false);
        await _rig.TickAsync(run);
        var settled = _rig.Store.GetNode(node.Id)!;
        // A pass closes the node; a fail grows the fix round once and the same tick delegates the fix (a second call, then to_verify again).
        Assert.Equal(verdict == "pass" ? (NodeStates.Closed, 0, 1) : (NodeStates.ToVerify, 1, 2), (settled.State, settled.FixRound, _rig.Runner.Calls));
    }

    [Fact]
    public async Task A_pass_under_the_emergency_stop_does_not_advance_and_settles_after_the_stop_is_released()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);
        await _rig.SubmitAsync(node, "pass");

        _rig.Stop.Engage();
        var stopped = await _rig.TickAsync(run);
        _rig.Stop.Reset();

        Assert.Equal(TickCodes.Stopped, stopped.Code);
        Assert.Equal(NodeStates.ToVerify, _rig.Store.GetNode(node.Id)!.State);
        Assert.Equal(0, _rig.NodeStateRows(run, NodeStates.Verified));
        await _rig.TickAsync(run);
        Assert.Equal(NodeStates.Closed, _rig.Store.GetNode(node.Id)!.State);
    }

    [Fact]
    public async Task No_key_and_no_free_text_reach_the_journal_or_the_codes()
    {
        var run = _rig.Run("a1");
        await _rig.TickAsync(run);
        var node = _rig.Node(run, 0);

        var result = await _rig.SubmitAsync(node, "pass");
        await _rig.TickAsync(run);

        var everything = JsonSerializer.Serialize(_rig.Journal.All(run.Id)) + JsonSerializer.Serialize(result) + _rig.Exec.EverythingStored();
        Assert.DoesNotContain(ExecutorRig.Key, everything, StringComparison.Ordinal);
        Assert.Matches("^[a-z_]{1,40}$", result.Code);
    }

    /// <summary>A reconciler whose verdict reader answers a pass for every <c>to_verify</c> node, over the fake-runner rig; the journal may read a hooked clock.</summary>
    private static CoordinatorReconciler StopRaceReconciler(ReconcilerRig rig, CoordinatorJournal journal, INodeVerdictReader verdicts)
    {
        var reconciler = new CoordinatorReconciler(rig.Store, journal, rig.Runner, rig.Cards, rig.Stop, rig.Clock, rig.Ledger, rig.Escrow, verdicts);
        reconciler.RecoverAsync(CancellationToken.None).GetAwaiter().GetResult(); // as in production: recovery runs before any tick
        return reconciler;
    }

    /// <summary>Two nodes: a1 waits on its executor run (a run ref is recorded), b1 is to_verify with an owner pass on file.</summary>
    private static (CoordinatorRun Run, CoordinatorNode Waiting, CoordinatorNode Verifying) AwaitingAndToVerify(ReconcilerRig rig)
    {
        var run = rig.ApprovedRun("a1", "b1");
        var waiting = rig.Node(run.Id, "a1");
        rig.Journal.Append(run.Id, waiting.Id, JournalEvents.StepStarted, new JournalData(Ref: waiting.Id + ":1", Attempt: 1));
        rig.Journal.Append(run.Id, waiting.Id, JournalEvents.NodeState, new JournalData(Code: "run_ref_recorded", Ref: "exec:run-1"));
        Assert.True(rig.Store.TrySetNodeState(waiting.Id, NodeStates.Ready, NodeStates.AwaitingOwner, waiting.Id + ":1", incrementAttempt: true));
        var verifying = rig.Node(run.Id, "b1");
        Assert.True(rig.Store.TrySetNodeState(verifying.Id, NodeStates.Ready, NodeStates.ToVerify));
        return (rig.Store.GetRun(run.Id)!, waiting, verifying);
    }

    [Fact]
    public async Task A_stop_engaged_while_the_executor_result_is_read_records_the_result_but_writes_no_verified_row()
    {
        using var rig = new ReconcilerRig();
        var (run, waiting, verifying) = AwaitingAndToVerify(rig);
        var reconciler = StopRaceReconciler(rig, rig.Journal, new PassVerdicts());
        rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", runRef: "exec:run-1", cents: 20));
        rig.Runner.ResultHook = rig.Stop.Engage;

        await reconciler.TickAsync(run.Id, default);

        Assert.Equal(1, rig.Runner.ResultCalls);
        // Recording the executor result is not a forward move (the transition table allows it under the stop); both verdict passes are forward moves and are refused.
        Assert.Equal(NodeStates.ToVerify, rig.Store.GetNode(waiting.Id)!.State);
        Assert.Equal(NodeStates.ToVerify, rig.Store.GetNode(verifying.Id)!.State);
        Assert.DoesNotContain(rig.Journal.All(run.Id), e => e.Event == JournalEvents.NodeState && e.Data.Code is NodeStates.Verified or NodeStates.Closed);
        Assert.True(rig.Journal.Verify(run.Id).Ok);
    }

    [Fact]
    public async Task A_stop_engaged_inside_the_settle_transaction_refuses_the_verdict_move_and_leaves_no_verified_row()
    {
        using var rig = new ReconcilerRig();
        var run = rig.ApprovedRun("b1");
        var verifying = rig.Node(run.Id, "b1");
        Assert.True(rig.Store.TrySetNodeState(verifying.Id, NodeStates.Ready, NodeStates.ToVerify));
        // The stop engages when the journal reads its clock: after the outer check of the move, before its transaction ends.
        var clock = new ArmedStopClock(rig.Clock, rig.Stop);
        var journal = new CoordinatorJournal(rig.Paths, clock);
        var reconciler = StopRaceReconciler(rig, journal, new PassVerdicts(clock.Arm));

        await reconciler.TickAsync(run.Id, default);

        Assert.True(rig.Stop.IsActive);
        Assert.Equal(NodeStates.ToVerify, rig.Store.GetNode(verifying.Id)!.State);
        Assert.DoesNotContain(rig.Journal.All(run.Id), e => e.Event == JournalEvents.NodeState && e.Data.Code is NodeStates.Verified or NodeStates.Closed);
        Assert.True(rig.Journal.Verify(run.Id).Ok);
    }

    private sealed class PassVerdicts(Action? onRead = null) : INodeVerdictReader
    {
        public NodeVerdict Read(CoordinatorNode node, string goalId)
        {
            onRead?.Invoke();
            return new NodeVerdict(NodeEvents.VerdictPass, DelegationOutcomes.Recorded);
        }
    }

    /// <summary>One-shot: the first clock read after <see cref="Arm"/> engages the stop.</summary>
    private sealed class ArmedStopClock(TimeProvider inner, CapabilityEmergencyStop stop) : TimeProvider
    {
        private int _armed;

        public void Arm() => Volatile.Write(ref _armed, 1);

        public override DateTimeOffset GetUtcNow()
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                stop.Engage();
            }

            return inner.GetUtcNow();
        }
    }

    private sealed class ThrowingAudit(Ryzhuk.Assistant.Core.Storage.AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("ledger unavailable");
    }
}
