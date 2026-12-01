using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class TickCodes
{
    public const string Idle = "idle";
    public const string Ran = "ran";
    public const string Stopped = "stopped";
    public const string NotActive = "not_active";
    public const string NoApproval = "no_approval";
    public const string Blocked = "blocked";
    public const string Completed = "completed";
    public const string NotRecovered = "not_recovered";
}

public sealed record TickResult(string Code, string? NodeId);

/// <summary>The snake-case code of an <see cref="OriginChannel"/> as journaled in the <c>plan_approved</c> row; anything unknown fails closed.</summary>
public static class CoordinatorApprovalChannel
{
    private static readonly Dictionary<string, OriginChannel> ByCode = Enum.GetValues<OriginChannel>()
        .ToDictionary(c => JsonSerializer.Serialize(c).Trim('"'), c => c, StringComparer.Ordinal);

    public static string Code(OriginChannel channel) => JsonSerializer.Serialize(channel).Trim('"');

    public static bool TryParse(string? code, out OriginChannel channel)
    {
        channel = default;
        return code is not null && ByCode.TryGetValue(code, out channel);
    }
}

/// <summary>
/// COORD5A: one write-ahead tick of a run (spec 4.4). The step start is journaled before the node becomes running and before the call; the stop
/// is read again right before the call; a call that may have been paid and has no recorded end is never repeated. No tick or recovery path
/// decides a plan, cancels or resumes a run: those are owner decisions.
/// </summary>
public sealed partial class CoordinatorReconciler(CoordinatorStore store, CoordinatorJournal journal, ICoordinatorStepRunner runner, ICoordinatorCards cards, CapabilityEmergencyStop stop, TimeProvider time, CoordinatorCostLedger ledger, CoordinatorEscrow escrow, INodeVerdictReader? verdicts = null)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(30);
    private static readonly string[] RunnerEvents =
        [NodeEvents.StepSucceeded, NodeEvents.StepFailed, NodeEvents.NeedsOwner, NodeEvents.StatusUnknown, NodeEvents.NotStarted];

    /// <summary>COORD11B: serializes the claim phase of <see cref="TickAsync"/> and <see cref="RecoverAsync"/>; neither calls the other, so one flow never takes it twice.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _recovered;

    /// <summary>COORDFU2: true once <see cref="RecoverAsync"/> ran to the end; until then <see cref="TickAsync"/> starts no step (it would later be settled as crashed) and writes nothing.</summary>
    public bool IsRecovered => Volatile.Read(ref _recovered) == 1;

    private readonly CoordinatorStore _store = store;
    private readonly CoordinatorJournal _journal = journal;
    private readonly ICoordinatorStepRunner _runner = runner;
    private readonly ICoordinatorCards _cards = cards;
    private readonly CapabilityEmergencyStop _stop = stop;
    private readonly TimeProvider _time = time;
    private readonly CoordinatorCostLedger _ledger = ledger;
    private readonly CoordinatorEscrow _escrow = escrow;
    private readonly INodeVerdictReader? _verdicts = verdicts;

    /// <summary>The verdict reader the production wiring gave this reconciler (null: no <c>to_verify</c> node ever moves).</summary>
    internal INodeVerdictReader? Verdicts => _verdicts;

    /// <summary>Test seam: invoked after the node is running, before the stop is read again; null in production.</summary>
    internal Action? AfterStepStarted { get; set; }

    /// <summary>Test seam: invoked after the reservation is committed, before <c>step_started</c> is written (the window a sweep of another instance can hit); null in production.</summary>
    internal Action? AfterReserved { get; set; }

    [GeneratedRegex(@"^[A-Za-z0-9:_.-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RefPattern();

    /// <summary>
    /// One tick of one run. The claim phase of a tick (the sweep, the choice of the node, claim, reservation, <c>step_started</c>, the running state) and a recovery of this
    /// reconciler run one at a time: the hosted loop and the owner verdict route share the instance, and the sweep at the top of a tick must never read a node another tick
    /// is half way through claiming. The gate is given back right before the executor call (a long step must not hold the verdict route or the other runs); a caller that
    /// waits for it honours its cancellation.
    /// </summary>
    public async Task<TickResult> TickAsync(string runId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var lease = new GateLease(_gate);
        try
        {
            return await TickCoreAsync(runId, lease, ct).ConfigureAwait(false);
        }
        finally
        {
            lease.Release();
        }
    }

    /// <summary>One acquisition of <see cref="_gate"/>; <see cref="Release"/> is idempotent so the tick can give it back early and still release in <c>finally</c>.</summary>
    private sealed class GateLease(SemaphoreSlim gate)
    {
        private int _released;

        public void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    private async Task<TickResult> TickCoreAsync(string runId, GateLease lease, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsRecovered)
        {
            return new TickResult(TickCodes.NotRecovered, null); // checked inside the gate: a recovery in flight has finished by now
        }

        CloseStrandedSlots(); // COORD11B: a reservation nothing will settle is booked before this tick reserves anything
        var run = CoordinatorIds.IsRunId(runId) ? _store.GetRun(runId) : null;
        if (run is null || run.State != RunStates.Active)
        {
            return new TickResult(TickCodes.NotActive, null);
        }

        if (_stop.IsActive)
        {
            return new TickResult(TickCodes.Stopped, null);
        }

        // The chain is verified before anything reads it or any transition runs: a tampered journal pauses the run (never completes it).
        var journalOk = VerifyChain(run.Id);
        if (!journalOk)
        {
            return BrokenJournal(run);
        }

        if (!TryFindApproval(run, out var channel, out var chainReadable))
        {
            return chainReadable ? new TickResult(TickCodes.NoApproval, null) : BrokenJournal(run);
        }

        var policy = new TransitionPolicy(_stop.IsActive, journalOk);

        // Step 0: a node waiting on its executor run settles before anything new is chosen; a card raised there pauses the run.
        await SettleAwaitingOwnerAsync(run.Id, journalOk, ct).ConfigureAwait(false);
        SettleVerdicts(run, journalOk);
        if (_store.GetRun(run.Id)?.State != RunStates.Active)
        {
            return new TickResult(TickCodes.NotActive, null);
        }

        var nodes = _store.Nodes(run.Id);
        var node = nodes.FirstOrDefault(n =>
            (n.State is NodeStates.Ready or NodeStates.NeedsFix)
            && n.DependsOn.All(d => nodes.Any(x => x.Id == d && x.State == NodeStates.Closed)));
        if (node is null)
        {
            if (nodes.Count > 0 && nodes.All(n => n.State == NodeStates.Closed))
            {
                var done = CoordinatorTransitions.Run(RunStates.Active, RunEvents.AllClosed, policy);
                if (done.Refusal == TransitionRefusals.EmergencyStop)
                {
                    return new TickResult(TickCodes.Stopped, null);
                }

                if (done.Refusal == TransitionRefusals.JournalBroken)
                {
                    return BrokenJournal(run);
                }

                if (done.Refusal is null && _store.TrySetRunState(run.Id, RunStates.Active, done.State))
                {
                    _journal.Append(run.Id, null, JournalEvents.RunState, new JournalData(Code: done.State));
                    return new TickResult(TickCodes.Completed, null);
                }

                return new TickResult(TickCodes.Idle, null);
            }

            return new TickResult(TickCodes.Blocked, null);
        }

        // Pure check first: a refused forward transition changes nothing and writes nothing.
        // Fresh policy at assign time: the stop may have been engaged since the tick started.
        policy = new TransitionPolicy(_stop.IsActive, journalOk);
        var assign = CoordinatorTransitions.Node(node.State, NodeEvents.Assign, policy);
        if (assign.Refusal == TransitionRefusals.EmergencyStop)
        {
            return new TickResult(TickCodes.Stopped, null);
        }

        if (assign.Refusal == TransitionRefusals.JournalBroken)
        {
            return BrokenJournal(run);
        }

        if (assign.Refusal is not null)
        {
            return new TickResult(TickCodes.Blocked, null);
        }

        var now = _time.GetUtcNow();
        var claimedUntil = now + Lease;
        if (!_store.TryClaimSlot(node.Id, "coordinator", claimedUntil, now))
        {
            return new TickResult(TickCodes.Idle, null);
        }

        // Fresh state after the claim: a concurrent tick may have finished this node, or the run may have left active (approve/cancel race).
        var fresh = _store.GetNode(node.Id);
        if (fresh is null || fresh.State != node.State || _store.GetRun(run.Id)?.State != RunStates.Active)
        {
            _store.ReleaseSlot(node.Id);
            return new TickResult(TickCodes.Idle, null);
        }

        // COORD11: the escrow is reserved after the claim and before step_started; no estimate exists before the call, so a set limit reserves its worst case.
        EscrowDecision decision;
        try
        {
            decision = _escrow.TryReserve(run.Id, node.Id, null);
        }
        catch
        {
            ReleaseClaim(run.Id, node.Id);
            throw;
        }

        if (decision.Code != EscrowCodes.Allowed)
        {
            ReleaseClaim(run.Id, node.Id);
            // Open reservations alone hold the headroom: nothing is spent, so the run waits (no pause, no card, no journal row) and is asked again next tick.
            return decision.Code == EscrowCodes.Waiting ? new TickResult(TickCodes.Idle, null) : RefuseByEscrow(run, decision);
        }

        AfterReserved?.Invoke();
        var attempt = fresh.Attempt + 1;
        var idemKey = node.Id + ":" + attempt.ToString(CultureInfo.InvariantCulture);
        try
        {
            _journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: idemKey, Attempt: attempt));
        }
        catch
        {
            ReleaseClaim(run.Id, node.Id); // nothing was written: no step is open
            throw;
        }

        if (!_store.TrySetNodeState(node.Id, node.State, assign.State, idemKey, incrementAttempt: true))
        {
            Finish(run.Id, node.Id, NodeEvents.NotStarted, idemKey, null);
            ReleaseClaim(run.Id, node.Id);
            return new TickResult(TickCodes.Idle, null);
        }

        _journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: assign.State, Ref: idemKey));
        AfterStepStarted?.Invoke();

        // The stop (and the run state) is read again right before the effect.
        var stopped = _stop.IsActive;
        if (stopped || _store.GetRun(run.Id)?.State != RunStates.Active)
        {
            Finish(run.Id, node.Id, NodeEvents.NotStarted, idemKey, null);
            var back = CoordinatorTransitions.Node(NodeStates.Running, NodeEvents.NotStarted, policy);
            if (_store.TrySetNodeState(node.Id, NodeStates.Running, back.State))
            {
                _journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: back.State));
            }

            ReleaseClaim(run.Id, node.Id);
            return new TickResult(stopped ? TickCodes.Stopped : TickCodes.NotActive, null);
        }

        var request = new CoordinatorStepRequest(run.Id, node.Id, run.GoalId, node.ActivityId, idemKey, run.PlanVersion, channel);
        lease.Release(); // the node is running and its reservation is booked under its idem key: a long step no longer holds the gate
        StepOutcome outcome;
        try
        {
            // The spend is booked into budget_usage by BudgetService under this scope (mission id = run id); the coordinator never books it a second time.
            using (UsageScope.Enter(run.Id))
            {
                outcome = await _runner.RunAsync(request, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw; // the step stays open: RecoverAsync settles it
        }
        catch (Exception)
        {
            // The call may have been paid: never not_started, never a retry.
            outcome = new StepOutcome(NodeEvents.StatusUnknown, null, null, "unknown", "unknown", null, 0, 0, "runner_exception");
        }

        var evt = outcome is not null && RunnerEvents.Contains(outcome.Event, StringComparer.Ordinal) ? outcome.Event : NodeEvents.StatusUnknown;
        var cents = outcome is { ReportedCents: >= 0 and <= BudgetMoney.MaxCents } ? outcome.ReportedCents : null;
        // The escrow books the spend and writes the cost row in one transaction; a crash before it leaves an open journal, which recovery closes (a repeated settle books nothing twice).
        SettleStep(run.Id, node, evt, cents, outcome, idemKey, out var keepSlot);
        Finish(run.Id, node.Id, evt, idemKey, cents);
        if (outcome?.RunRef is { } runRef && RefPattern().IsMatch(runRef))
        {
            _journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: "run_ref_recorded", Ref: runRef));
        }

        ApplyNodeEvent(run.Id, node.Id, NodeStates.Running, evt, attempt, journalOk);
        if (!keepSlot)
        {
            _store.ReleaseSlot(node.Id, claimedUntil); // only this attempt's row: a step that outlived its lease never deletes a newer claim
        }

        return new TickResult(evt == NodeEvents.NotStarted ? TickCodes.Stopped : TickCodes.Ran, node.Id);
    }

    private void Finish(string runId, string nodeId, string code, string idemKey, long? cents) =>
        _journal.Append(runId, nodeId, JournalEvents.StepFinished, new JournalData(Code: code, Ref: idemKey, Cents: cents));

    /// <summary>Once per run: the spend is above 1.5 times the estimate. The run keeps going (no limit); only the owner is told.</summary>
    private void NoticeIfOverEstimate(string runId)
    {
        var estimate = _ledger.RunEstimateCents(runId);
        if (estimate is not > 0)
        {
            return;
        }

        var spent = _ledger.RunCents(runId);
        if (spent * 2 <= estimate.Value * 3
            || _journal.All(runId).Any(e => e.Event == JournalEvents.Notice && e.Data.Code == CoordinatorNoticeCodes.SpendOverEstimate))
        {
            return;
        }

        _journal.Append(runId, null, JournalEvents.Notice, new JournalData(Code: CoordinatorNoticeCodes.SpendOverEstimate, Cents: spent));
        try
        {
            _cards.Notify(CoordinatorNoticeCodes.SpendOverEstimate, runId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Journaled above; the missing live notice is not a reason to stop the run.
        }
    }

    private static long? EstimateOf(StepOutcome? outcome) => outcome?.EstimatedCents is >= 0 and <= BudgetMoney.MaxCents ? outcome.EstimatedCents : null;

    /// <summary>
    /// COORD11 + COORD9: ends the step's reservation, books its spend and writes its <c>coord_cost</c> row in one escrow transaction (the day and node limits read those rows, so a
    /// booked spend never lacks its row). An unknown spend books the whole reservation, never the estimate or zero. A pending <c>needs_owner</c> step keeps its reservation until its settle
    /// and is costed then; a step that never started gives the reservation back and has no row; a failed settle writes nothing, keeps the slot (the reservation stays, which only blocks
    /// more spend) and is journaled as a gap.
    /// </summary>
    private void SettleStep(string runId, CoordinatorNode node, string evt, long? cents, StepOutcome? outcome, string idemKey, out bool keepSlot)
    {
        keepSlot = evt == NodeEvents.NeedsOwner;
        if (keepSlot)
        {
            return;
        }

        var estimate = EstimateOf(outcome);
        try
        {
            if (evt == NodeEvents.NotStarted)
            {
                _escrow.Release(runId, node.Id);
                return;
            }

            _escrow.Settle(runId, node.Id, cents, estimate, CostRowOf(runId, node, outcome, cents, estimate, idemKey));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            keepSlot = true;
            _journal.Append(runId, node.Id, JournalEvents.Notice, new JournalData(Code: "escrow_not_settled"));
            return;
        }

        try
        {
            NoticeIfOverEstimate(runId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The row exists: a failed notice is not a missing cost. The notice is journal-checked, so the next booking tries again.
        }
    }

    /// <summary>The cost row of a step that reached the executor; the escrow fills in the booked cents and the day. Reported cents make the source <c>provider_reported</c>, otherwise <c>estimated</c> (unknown outcome: codes <c>unknown</c>).</summary>
    private static CoordinatorCostRow CostRowOf(string runId, CoordinatorNode node, StepOutcome? outcome, long? reportedCents, long? estimate, string idemKey) =>
        new(
            runId,
            node.Id,
            SafeCode(outcome?.ExecutorId),
            SafeCode(outcome?.Family),
            SafeCode(outcome?.ModelId),
            node.Kind,
            Math.Max(0, outcome?.InputTokens ?? 0),
            Math.Max(0, outcome?.OutputTokens ?? 0),
            0,
            estimate,
            reportedCents is null ? CostSources.Estimated : CostSources.ProviderReported,
            default,
            idemKey);

    /// <summary>Gives back the node's open reservation (if any), then the slot.</summary>
    private void ReleaseClaim(string runId, string nodeId)
    {
        try
        {
            _escrow.Release(runId, nodeId);
        }
        finally
        {
            _store.ReleaseSlot(nodeId);
        }
    }

    /// <summary>Unreadable settings assign nothing (journaled once, the run stays active); a limit reached by spent money pauses the run and asks the owner to raise it.</summary>
    private TickResult RefuseByEscrow(CoordinatorRun run, EscrowDecision decision)
    {
        if (decision.Code == EscrowCodes.SettingsUnreadable)
        {
            if (_journal.All(run.Id).LastOrDefault()?.Event != JournalEvents.SettingsUnreadable)
            {
                _journal.Append(run.Id, null, JournalEvents.SettingsUnreadable, new JournalData());
            }

            return new TickResult(TickCodes.Blocked, null);
        }

        _journal.Append(run.Id, null, JournalEvents.Notice, new JournalData(Code: EscrowCodes.LimitReached, Ref: decision.Limit));
        PauseRun(run.Id, new TransitionPolicy(_stop.IsActive, true), RunEvents.LimitReached);
        if (_store.GetRun(run.Id)?.State == RunStates.Paused)
        {
            try
            {
                _cards.Raise(CoordinatorCardCodes.LimitReached, run.Id, null, run.PlanVersion);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _journal.Append(run.Id, null, JournalEvents.Notice, new JournalData(Code: "card_not_raised", Ref: CoordinatorCardCodes.LimitReached));
            }
        }

        return new TickResult(TickCodes.Blocked, null);
    }

    private static string SafeCode(string? value) => value is not null && RefPattern().IsMatch(value) ? value : "unknown";

    private void RaiseCard(string runId, string nodeId, string card, int attempt)
    {
        try
        {
            _cards.Raise(card, runId, nodeId, attempt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The node stays blocked and is never repaid; the missing card is an explicit gap in the journal.
            _journal.Append(runId, nodeId, JournalEvents.Notice, new JournalData(Code: "card_not_raised", Ref: card));
        }
    }

    private void PauseRun(string runId, TransitionPolicy policy, string evt)
    {
        var t = CoordinatorTransitions.Run(RunStates.Active, evt, policy);
        if (t.Refusal is null && _store.TrySetRunState(runId, RunStates.Active, t.State))
        {
            _journal.Append(runId, null, JournalEvents.RunState, new JournalData(Code: t.State));
        }
    }

    /// <summary>The chain failed verification (or a row is unreadable): the run is paused and the owner is asked; nothing delegates.</summary>
    private TickResult BrokenJournal(CoordinatorRun run)
    {
        var t = CoordinatorTransitions.Run(RunStates.Active, RunEvents.JournalBroken, new TransitionPolicy(_stop.IsActive, false));
        if (t.Refusal is null && _store.TrySetRunState(run.Id, RunStates.Active, t.State))
        {
            try
            {
                _cards.Raise(CoordinatorCardCodes.JournalBroken, run.Id, null, run.PlanVersion);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The run is already paused; the card is retried by the owner-facing path (no journal row: the chain is not trusted).
            }
        }

        return new TickResult(TickCodes.Blocked, null);
    }

    /// <summary>True when the hash chain verifies; an unreadable chain (including a non-ISO <c>at</c>) counts as broken.</summary>
    private bool VerifyChain(string runId)
    {
        try
        {
            return _journal.Verify(runId).Ok;
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Latest <c>plan_approved</c> of the run's current plan version with a known channel. <paramref name="readable"/> is false when the journal cannot be read.</summary>
    private bool TryFindApproval(CoordinatorRun run, out OriginChannel channel, out bool readable)
    {
        channel = default;
        readable = true;
        IReadOnlyList<JournalEntry> rows;
        try
        {
            rows = _journal.All(run.Id);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            readable = false;
            return false;
        }

        var row = rows.LastOrDefault(e => e.Event == JournalEvents.PlanApproved && e.Data.PlanVersion == run.PlanVersion);
        return row is not null && CoordinatorApprovalChannel.TryParse(row.Data.Code, out channel);
    }
}
