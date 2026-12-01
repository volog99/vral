using System.Globalization;
using Ryzhuk.Assistant.Core.Budget;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>
/// COORD5B: crash recovery (spec 4.4) and settle of nodes waiting on their executor run. Recovery never calls <c>RunAsync</c>: a step that
/// started and has no recorded end is asked with <c>QueryAsync</c> and otherwise becomes <c>unknown_state</c> (never paid twice).
/// </summary>
public sealed partial class CoordinatorReconciler
{
    private const int RecoverRunLimit = 10_000;

    /// <summary>Settles every open step of every non-terminal run. Call once at startup, before any tick; idempotent.</summary>
    public async Task RecoverAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await RecoverCoreAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _recovered, 1); // only a recovery that ran to the end opens the tick gate
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RecoverCoreAsync(CancellationToken ct)
    {
        foreach (var run in _store.ListRuns(null, RecoverRunLimit))
        {
            ct.ThrowIfCancellationRequested();
            if (RunStates.IsTerminal(run.State))
            {
                continue;
            }

            await RecoverRunAsync(run, ct).ConfigureAwait(false);
        }

        // Runs that ended are skipped above, but a reservation they still hold must be booked (a cancel that crashed before its close, a settle that failed).
        CloseStrandedSlots();
    }

    /// <summary>
    /// COORD11B: books every open reservation that nothing will settle any more. On a run that ended (completed, cancelled, failed) any open slot is closed through
    /// <see cref="CoordinatorEscrow.CloseForCancel"/>, which books the whole reservation as an unknown spend (the day limit stops counting a reservation once its run ends).
    /// On a live run only a slot whose settle failed is closed (its step is over): a slot of a running or waiting step, or of a node still being claimed, is left alone.
    /// A failure is skipped, never thrown: the reservation stays and the next tick tries again.
    /// </summary>
    private void CloseStrandedSlots()
    {
        IReadOnlyList<OpenReservation> open;
        try
        {
            open = _store.OpenReservations();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return;
        }

        foreach (var reservation in open)
        {
            try
            {
                var ended = RunStates.IsTerminal(reservation.RunState);
                if (_store.GetNode(reservation.NodeId) is not { } node)
                {
                    continue;
                }

                var idemKey = node.Id + ":" + node.Attempt.ToString(CultureInfo.InvariantCulture);
                var cost = new CoordinatorCostRow(reservation.RunId, node.Id, "unknown", "unknown", "unknown", node.Kind, 0, 0, 0, null, CostSources.Estimated, default, idemKey);
                if (ended)
                {
                    _escrow.CloseForCancel(reservation.RunId, node.Id, cost); // the marker stays: the run ended, nothing claims this node again
                }
                else if (SettleGap(reservation.RunId, node) is { } gap)
                {
                    // The step is over: nothing settles late, and the node may be claimed again. One compare-and-close in the escrow transaction: a slot that
                    // changed since this read, or was claimed after the notice (a later attempt), is left alone.
                    _escrow.CloseStrandedOnLiveRun(reservation.RunId, node.Id, cost, reservation.ReservedCents, reservation.ExpiresAt, node.Attempt, gap.At);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Journaled gaps and the open reservation remain; the next tick tries again.
            }
        }
    }

    /// <summary>
    /// The latest <c>escrow_not_settled</c> notice of a node that is not running or waiting, when it is newer than its latest step start (its settle failed after the
    /// step ended); null otherwise.
    /// </summary>
    private JournalEntry? SettleGap(string runId, CoordinatorNode node)
    {
        if (node.State is NodeStates.Running or NodeStates.AwaitingOwner)
        {
            return null;
        }

        var rows = _journal.All(runId).ToList();
        var lastStart = rows.FindLastIndex(e => e.NodeId == node.Id && e.Event == JournalEvents.StepStarted);
        var lastGap = rows.FindLastIndex(e => e.NodeId == node.Id && e.Event == JournalEvents.Notice && e.Data.Code == "escrow_not_settled");
        return lastGap > lastStart ? rows[lastGap] : null;
    }

    private async Task RecoverRunAsync(CoordinatorRun run, CancellationToken ct)
    {
        IReadOnlyList<JournalEntry> rows;
        try
        {
            if (!VerifyChain(run.Id))
            {
                PauseBrokenJournal(run);
                return;
            }

            rows = _journal.All(run.Id);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            PauseBrokenJournal(run);
            return;
        }

        foreach (var node in _store.Nodes(run.Id))
        {
            ct.ThrowIfCancellationRequested();
            var started = rows.LastOrDefault(e => e.Event == JournalEvents.StepStarted && e.NodeId == node.Id);
            if (started?.Data.Ref is not { } idemKey)
            {
                continue;
            }

            var finished = rows.LastOrDefault(e => e.Event == JournalEvents.StepFinished && e.NodeId == node.Id && e.Data.Ref == idemKey);
            var running = node.State == NodeStates.Running;
            if (finished is null && !running)
            {
                // Crash between step 5a and 5b: the call is made only after the node update, so it never happened.
                _journal.Append(run.Id, node.Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.NotStarted, Ref: idemKey));
                if (started.Data.Attempt is { } startedAttempt && node.Attempt < startedAttempt)
                {
                    // The closed step used its attempt number: the next one must not reuse the idemKey of a finished step.
                    _store.TrySetNodeState(node.Id, node.State, node.State, incrementAttempt: true);
                }

                ReleaseClaim(run.Id, node.Id);
            }
            else if (finished is null)
            {
                var outcome = await QueryAsync(idemKey, ct).ConfigureAwait(false);
                var evt = outcome is null ? NodeEvents.StatusUnknown : RunnerEvent(outcome.Event);
                var cents = outcome is { ReportedCents: >= 0 and <= BudgetMoney.MaxCents } ? outcome.ReportedCents : null;
                SettleStep(run.Id, node, evt, cents, outcome, idemKey, out var keepSlot);
                Finish(run.Id, node.Id, evt, idemKey, cents);
                if (outcome?.RunRef is { } runRef && RefPattern().IsMatch(runRef))
                {
                    _journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: "run_ref_recorded", Ref: runRef));
                }

                ApplyNodeEvent(run.Id, node.Id, NodeStates.Running, evt, node.Attempt, true);
                if (!keepSlot)
                {
                    _store.ReleaseSlot(node.Id);
                }
            }
            else if (running)
            {
                // Crash between step_finished and the node event: re-apply the stored outcome, no runner call.
                // The settle ran before step_finished was written; a pending step keeps its slot (and so its reservation) until its settle.
                var storedEvent = RunnerEvent(finished.Data.Code);
                ApplyNodeEvent(run.Id, node.Id, NodeStates.Running, storedEvent, node.Attempt, true);
                if (storedEvent != NodeEvents.NeedsOwner)
                {
                    _store.ReleaseSlot(node.Id);
                }
            }
        }
    }

    private static string RunnerEvent(string? code) =>
        code is not null && RunnerEvents.Contains(code, StringComparer.Ordinal) ? code : NodeEvents.StatusUnknown;

    private async Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct)
    {
        try
        {
            return await _runner.QueryAsync(idemKey, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // a failed query is "unknown": safe default is not to pay again
        }
    }

    /// <summary>
    /// Applies a node event from <paramref name="from"/>, journals the new state, raises the cards of the transition and pauses the run when one was raised.
    /// The state change and its journal row are one transaction (both or neither); a verdict that sends the node to another fix round grows <c>fix_round</c> with it.
    /// </summary>
    private bool ApplyNodeEvent(string runId, string nodeId, string from, string evt, int attempt, bool journalOk, int fixRound = 0)
    {
        var next = CoordinatorTransitions.Node(from, evt, new TransitionPolicy(_stop.IsActive, journalOk, FixRound: fixRound));
        if (next.Refusal is not null)
        {
            return false;
        }

        var nextFixRound = evt == NodeEvents.VerdictFail && next.State == NodeStates.NeedsFix;
        var written = _journal.AppendIf(
            runId, nodeId, JournalEvents.NodeState, new JournalData(Code: next.State),
            // The stop is read once more inside the transaction: a forward move is refused when it was engaged since the check above.
            (connection, transaction) => CoordinatorTransitions.Node(from, evt, new TransitionPolicy(_stop.IsActive, journalOk, FixRound: fixRound)).Refusal is null
                && CoordinatorStore.SetNodeState(connection, transaction, nodeId, from, next.State, nextFixRound));
        if (written is null)
        {
            return false;
        }

        var blocked = false;
        foreach (var step in next.Steps)
        {
            var card = step switch
            {
                CoordinatorSteps.CardUnknownState => CoordinatorCardCodes.UnknownState,
                CoordinatorSteps.CardParked => CoordinatorCardCodes.Parked,
                _ => null,
            };
            if (card is null)
            {
                continue;
            }

            blocked = true;
            RaiseCard(runId, nodeId, card, attempt);
        }

        if (blocked)
        {
            PauseRun(runId, new TransitionPolicy(_stop.IsActive, journalOk), RunEvents.NodeBlocked);
        }

        return true;
    }

    /// <summary>Tick step 0: an <c>awaiting_owner</c> node whose executor run finished settles; a pending or unreadable run changes nothing.</summary>
    private async Task SettleAwaitingOwnerAsync(string runId, bool journalOk, CancellationToken ct)
    {
        var waiting = _store.Nodes(runId).Where(n => n.State == NodeStates.AwaitingOwner).ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        var rows = _journal.All(runId);
        foreach (var node in waiting)
        {
            // Only a ref recorded for the node's current attempt counts: an older attempt's run is never settled for this one.
            var startedSeq = rows.LastOrDefault(e => e.NodeId == node.Id && e.Event == JournalEvents.StepStarted)?.Seq ?? 0;
            var recorded = rows.LastOrDefault(e => e.Seq > startedSeq && e.NodeId == node.Id && e.Event == JournalEvents.NodeState && e.Data.Code == "run_ref_recorded")?.Data.Ref;
            if (recorded is null || !RefPattern().IsMatch(recorded))
            {
                // No run to ask about (crash before the ref was recorded, or an unusable ref): never wait silently. The spend is unknown: the whole reservation is booked.
                SettleStep(runId, node, NodeEvents.StatusUnknown, null, null, node.Id + ":" + node.Attempt.ToString(CultureInfo.InvariantCulture), out var keepUnknown);
                ApplyNodeEvent(runId, node.Id, NodeStates.AwaitingOwner, NodeEvents.StatusUnknown, node.Attempt, journalOk);
                if (!keepUnknown)
                {
                    _store.ReleaseSlot(node.Id);
                }


                continue;
            }

            StepOutcome? outcome;
            try
            {
                outcome = await _runner.ResultAsync(recorded, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue; // a failed read changes nothing; the next tick asks again
            }

            // Only a finished run settles: a run still waiting (or an event with no transition from here) stays.
            if (outcome is null || outcome.Event is NodeEvents.NeedsOwner or NodeEvents.NotStarted)
            {
                continue;
            }

            var evt = RunnerEvent(outcome.Event);
            var cents = outcome is { ReportedCents: >= 0 and <= BudgetMoney.MaxCents } ? outcome.ReportedCents : null;
            var runRef = outcome.RunRef is { } r && RefPattern().IsMatch(r) ? r : recorded;
            _journal.Append(runId, node.Id, JournalEvents.NodeState, new JournalData(Code: evt, Ref: runRef, Cents: cents));
            var keepPending = false;
            if (_store.Nodes(runId).Any(n => n.Id == node.Id && n.State == NodeStates.AwaitingOwner))
            {
                // Booked (with its cost row, one transaction) before the transition so a crash after it loses nothing; the idemKey makes any repeat a no-op. A node already moved on by someone else (cancelled) books nothing.
                SettleStep(runId, node, evt, cents, outcome, node.Id + ":" + node.Attempt.ToString(CultureInfo.InvariantCulture), out keepPending);
            }
            else
            {
                ReleaseClaim(runId, node.Id);
            }

            ApplyNodeEvent(runId, node.Id, NodeStates.AwaitingOwner, evt, node.Attempt, journalOk);
            if (!keepPending)
            {
                _store.ReleaseSlot(node.Id);
            }
        }
    }

    /// <summary>
    /// COORD8, tick step 0 (after the executor settle): a <c>to_verify</c> node whose owner verdict is recorded moves on (<c>verdict_pass</c> then <c>close</c>,
    /// or <c>verdict_fail</c> to a fix round or the parking card); a <c>verified</c> node left by an interrupted close is closed. Every move re-reads the stop
    /// inside <see cref="ApplyNodeEvent"/>; an unreadable verdict changes nothing and is asked again next tick.
    /// </summary>
    private void SettleVerdicts(CoordinatorRun run, bool journalOk)
    {
        if (_verdicts is null)
        {
            return; // nothing can be verified: every node stays where it is
        }

        foreach (var node in _store.Nodes(run.Id).Where(n => n.State is NodeStates.ToVerify or NodeStates.Verified))
        {
            if (node.State == NodeStates.Verified)
            {
                ApplyNodeEvent(run.Id, node.Id, NodeStates.Verified, NodeEvents.Close, node.Attempt, journalOk);
                continue;
            }

            NodeVerdict verdict;
            try
            {
                verdict = _verdicts.Read(node, run.GoalId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            if (verdict.Event == NodeEvents.VerdictPass)
            {
                if (ApplyNodeEvent(run.Id, node.Id, NodeStates.ToVerify, NodeEvents.VerdictPass, node.Attempt, journalOk))
                {
                    ApplyNodeEvent(run.Id, node.Id, NodeStates.Verified, NodeEvents.Close, node.Attempt, journalOk);
                }
            }
            else if (verdict.Event == NodeEvents.VerdictFail)
            {
                ApplyNodeEvent(run.Id, node.Id, NodeStates.ToVerify, NodeEvents.VerdictFail, node.Attempt, journalOk, node.FixRound);
            }
        }
    }

    private void PauseBrokenJournal(CoordinatorRun run)
    {
        var t = CoordinatorTransitions.Run(run.State, RunEvents.JournalBroken, new TransitionPolicy(_stop.IsActive, false));
        if (t.Refusal is not null)
        {
            return;
        }

        if (run.State != t.State)
        {
            _store.TrySetRunState(run.Id, run.State, t.State);
        }

        RaiseCardQuietly(run);
    }

    private void RaiseCardQuietly(CoordinatorRun run)
    {
        try
        {
            _cards.Raise(CoordinatorCardCodes.JournalBroken, run.Id, null, run.PlanVersion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The run is already paused; no journal row (the chain is not trusted).
        }
    }
}
