using System.Collections.Concurrent;
using System.Globalization;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

public enum StepOutcomeKind
{
    /// <summary>The step's work was done.</summary>
    Succeeded,

    /// <summary>A gate said no BEFORE anything ran (nothing happened, nothing was spent).</summary>
    Refused,

    /// <summary>The executor needs the owner's approval first; nothing ran.</summary>
    WaitingApproval,

    /// <summary>The step ran and failed: whether it had an effect cannot be told.</summary>
    Failed,
}

/// <summary>What an executor reports for one step: a kind and a short closed-set code (never output text).</summary>
public sealed record StepOutcome(StepOutcomeKind Kind, string Code, string? ApprovalId = null);

/// <summary>Runs one plan step on an existing executor (<c>ExecutionService</c> in production); it only does the work, every gate lives in the runner and the service.</summary>
public interface IExperimentStepExecutor
{
    Task<StepOutcome> ExecuteAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct);

    /// <summary>
    /// Where the executor approval a step waits for stands: null while it is still pending (or approved and running), otherwise the outcome the approved run settled with.
    /// An executor that never hands out an approval id has nothing to poll.
    /// </summary>
    Task<StepOutcome?> PollApprovalAsync(string approvalId, CancellationToken ct) => Task.FromResult<StepOutcome?>(null);
}

/// <summary>Tells the owner a run needs them (a paused run, a manual step). The production notifier opens an owner request; a failure here never stops the pause.</summary>
public interface IExperimentNotifier
{
    void Notify(string experimentId, string reasonCode);
}

/// <summary>The owner's cap on identical calls: the same executor, action and step description more than this many times pauses the run.</summary>
public interface IExperimentCaps
{
    int MaxIdenticalCalls { get; }
}

public sealed class ExperimentRunnerOptions
{
    public TimeSpan StepTimeout { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>A running run whose heartbeat is older than this, with no execution in this process, is considered interrupted.</summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromMinutes(1);
}

public enum RunTick
{
    /// <summary>Nothing to do (not running, or another tick is already advancing it).</summary>
    Idle,

    /// <summary>Waiting for the owner (an approval, a manual step) or for the executor's approval.</summary>
    Waiting,

    Paused,

    Finished,
}

/// <summary>
/// Durable, resumable execution of an approved experiment's plan (TASK-047a4). Every step transition is checkpointed in <see cref="ExperimentRunStore"/>, so after a
/// restart <see cref="RecoverAfterRestart"/> resumes from the last checkpoint. Threat model: the dangerous failure is repeating a side effect (a second payment, a second message).
/// The idempotency key (hash of experiment, step, action, amount, description) is reserved BEFORE the action runs and settled after it; a step whose key is
/// reserved but unsettled (crash, timeout, failure) is <c>unknown</c>: the run pauses, the owner is told, and nothing is repeated unless the owner decides. A step
/// with a side effect runs only with an authorised action (per-action approval or an active owner rule) and only while the mode allows acting; it is never
/// retried automatically. Per-step timeout, a heartbeat (stalls are recovered by <see cref="CheckStalls"/>) and a loop detector (the same call more than the owner's cap pauses
/// the run) keep a misbehaving executor from spending the budget; everything fails closed into a paused run with a closed-set reason code.
/// </summary>
public sealed class ExperimentRunner
{
    private readonly OpportunityExperimentService _experiments;
    private readonly ExperimentRunStore _store;
    private readonly IExperimentStepExecutor _executor;
    private readonly IExperimentNotifier _notifier;
    private readonly IExperimentCaps _caps;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly ExperimentRunnerOptions _options;
    private readonly ConcurrentDictionary<string, byte> _active = new(StringComparer.Ordinal);

    public ExperimentRunner(
        OpportunityExperimentService experiments,
        ExperimentRunStore store,
        IExperimentStepExecutor executor,
        IExperimentNotifier notifier,
        IExperimentCaps caps,
        AuditLedger audit,
        TimeProvider time,
        ExperimentRunnerOptions? options = null)
    {
        _experiments = experiments;
        _store = store;
        _executor = executor;
        _notifier = notifier;
        _caps = caps;
        _audit = audit;
        _time = time;
        _options = options ?? new ExperimentRunnerOptions();
    }

    /// <summary>Starts the run of an approved experiment, or resumes a paused one (owner only). False when it is already running.</summary>
    public bool Start(string experimentId, string actor)
    {
        if (actor != ExperimentActors.Owner)
        {
            throw new ExperimentException(ExperimentCodes.Forbidden, "Only the owner starts a run.");
        }

        var experiment = _experiments.Get(experimentId) ?? throw new ExperimentException(ExperimentCodes.NotFound, "Unknown experiment.");
        if (experiment.Status != ExperimentStatuses.Approved)
        {
            throw new ExperimentException(ExperimentCodes.InvalidState, "Only an approved experiment runs.");
        }

        if (!_experiments.CanActNow)
        {
            throw new ExperimentException(ExperimentCodes.ModeBlocked, "The current mode does not allow acting on the owner's behalf.");
        }

        var started = _store.StartOrResume(experimentId, _time.GetUtcNow());
        if (started)
        {
            _audit.Write(actor: actor, action: "experiment.run_started", outcome: "ok", detail: $"id={experimentId}");
        }

        return started;
    }

    public ExperimentRun? GetRun(string experimentId) => _store.GetRun(experimentId);

    public IReadOnlyList<StepRun> Steps(string experimentId) => _store.ListSteps(experimentId);

    /// <summary>
    /// The owner's decision about a step that is stuck (unknown outcome, failed, timed out, or a manual step): <c>done</c> (it happened or was done by hand) or
    /// <c>retry</c> (it did not happen: the idempotency key is released and the step asked again). The run resumes when this was the last stuck step.
    /// </summary>
    public void ResolveStep(string experimentId, int stepIndex, string outcome, string actor)
    {
        if (actor != ExperimentActors.Owner)
        {
            throw new ExperimentException(ExperimentCodes.Forbidden, "Only the owner decides a stuck step.");
        }

        if (outcome is not ("done" or "retry"))
        {
            throw new ExperimentException(ExperimentCodes.InvalidField, "The outcome is done or retry.");
        }

        var step = _store.ListSteps(experimentId).FirstOrDefault(s => s.StepIndex == stepIndex);
        if (step is null || step.State is not (StepStates.Unknown or StepStates.Failed or StepStates.TimedOut or StepStates.WaitingOwner))
        {
            throw new ExperimentException(ExperimentCodes.InvalidState, "The step is not waiting for the owner.");
        }

        var now = _time.GetUtcNow();
        if (outcome == "done")
        {
            if (step.IdempotencyKey is not null)
            {
                _store.ForceKeyCompleted(step.IdempotencyKey, now);
            }

            _store.SaveStep(experimentId, stepIndex, StepStates.Succeeded, now, outcomeCode: "owner_confirmed", idempotencyKey: step.IdempotencyKey);
        }
        else
        {
            if (step.IdempotencyKey is not null)
            {
                _store.ReleaseKey(step.IdempotencyKey);
            }

            _store.SaveStep(experimentId, stepIndex, StepStates.Pending, now, outcomeCode: "owner_retry");
        }

        _audit.Write(actor: actor, action: "experiment.step_resolved", outcome: "ok", detail: $"id={experimentId} step={stepIndex} outcome={outcome}");
        if (_store.ListSteps(experimentId).All(s => s.State is not (StepStates.Unknown or StepStates.WaitingOwner)) && _store.GetRun(experimentId) is { State: RunStates.Paused })
        {
            _store.StartOrResume(experimentId, now);
        }
    }

    /// <summary>After a process restart nothing is executing: every running run is brought back to a consistent checkpoint (see <see cref="RecoverRun"/>).</summary>
    public int RecoverAfterRestart()
    {
        var count = 0;
        foreach (var run in _store.ListRuns(RunStates.Running))
        {
            RecoverRun(run.ExperimentId);
            count++;
        }

        return count;
    }

    /// <summary>A running run with no execution in this process and a stale heartbeat is recovered like after a restart. Returns how many were recovered.</summary>
    public int CheckStalls()
    {
        var count = 0;
        var now = _time.GetUtcNow();
        foreach (var run in _store.ListRuns(RunStates.Running))
        {
            if (!_active.ContainsKey(run.ExperimentId) && now - run.HeartbeatAt > _options.StaleAfter)
            {
                RecoverRun(run.ExperimentId);
                _store.Heartbeat(run.ExperimentId, now);
                Record("experiment.run_stalled", run.ExperimentId, "recovered");
                count++;
            }
        }

        return count;
    }

    /// <summary>Advances every running run one tick (the supervisor's loop body); one failing run never stops the others.</summary>
    public async Task TickAllAsync(CancellationToken ct)
    {
        foreach (var run in _store.ListRuns(RunStates.Running))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await AdvanceAsync(run.ExperimentId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Pause(run.ExperimentId, "runner_error");
            }
        }
    }

    /// <summary>Runs steps until the run waits, pauses or finishes. Single flight per experiment: a second concurrent call returns <see cref="RunTick.Idle"/>.</summary>
    public async Task<RunTick> AdvanceAsync(string experimentId, CancellationToken ct = default)
    {
        if (!_active.TryAdd(experimentId, 0))
        {
            return RunTick.Idle;
        }

        // OBS1a: one trace per advance of an experiment.
        using var trace = AssistantTelemetry.Start(SpanKinds.Experiment, newTrace: true);
        AssistantTelemetry.Set(trace, SpanAttributes.SubjectId, experimentId);
        using var usage = Budget.UsageScope.Enter(experimentId); // OBS1b
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (_store.GetRun(experimentId) is not { State: RunStates.Running })
                {
                    return RunTick.Idle;
                }

                _store.Heartbeat(experimentId, _time.GetUtcNow());
                var experiment = _experiments.Get(experimentId);
                if (experiment is null || experiment.Status != ExperimentStatuses.Approved)
                {
                    Finish(experimentId, experiment?.Status ?? "missing");
                    return RunTick.Finished;
                }

                if (!_experiments.CanActNow)
                {
                    Pause(experimentId, "mode_blocked");
                    return RunTick.Paused;
                }

                var next = NextStep(experiment, out var verdict);
                if (verdict is not null)
                {
                    if (verdict == RunTick.Paused)
                    {
                        Pause(experimentId, "step_needs_owner");
                    }

                    return verdict.Value;
                }

                if (next is null)
                {
                    Finish(experimentId, "completed");
                    return RunTick.Finished;
                }

                var result = await RunStepAsync(experiment, next, ct).ConfigureAwait(false);
                if (result != RunTick.Idle)
                {
                    return result;
                }
            }
        }
        finally
        {
            _active.TryRemove(experimentId, out _);
        }
    }

    /// <summary>The first step still to do, or null when all are done. <paramref name="verdict"/> is set when the run must stop here (waiting or paused).</summary>
    private ExperimentStep? NextStep(OpportunityExperiment experiment, out RunTick? verdict)
    {
        verdict = null;
        var rows = _store.ListSteps(experiment.Id).ToDictionary(r => r.StepIndex);
        foreach (var step in experiment.Plan)
        {
            if (!rows.TryGetValue(step.Index, out var row))
            {
                return step;
            }

            switch (row.State)
            {
                case StepStates.Succeeded:
                    continue;
                case StepStates.WaitingOwner:
                    verdict = RunTick.Waiting;
                    return null;
                case StepStates.Unknown:
                    verdict = RunTick.Paused;
                    return null;
                // A step that ran and did not succeed is never repeated by the run itself, whatever its (self-declared) action label says:
                // the owner decides done or retry.
                case StepStates.Failed or StepStates.TimedOut:
                    verdict = RunTick.Paused;
                    return null;
                default:
                    return step;
            }
        }

        return null;
    }

    /// <summary>One step. <see cref="RunTick.Idle"/> means "continue with the next step".</summary>
    private async Task<RunTick> RunStepAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct)
    {
        var id = experiment.Id;
        if (step.ExecutorKind == ExperimentExecutorKinds.Manual)
        {
            _store.SaveStep(id, step.Index, StepStates.WaitingOwner, _time.GetUtcNow(), outcomeCode: "manual_step");
            Notify(id, "manual_step");
            return RunTick.Waiting;
        }

        // A step that asked the owner for its executor approval is settled from that approval; it is never run again while the approval is pending.
        if (_store.ListSteps(id).FirstOrDefault(r => r.StepIndex == step.Index) is { State: StepStates.WaitingApproval, ApprovalId: { } approvalId, IdempotencyKey: { } approvedKey })
        {
            return await SettleApprovedStepAsync(id, step, approvalId, approvedKey, ct).ConfigureAwait(false);
        }

        double amount = 0;
        if (step.ActionKind != ExperimentActionKinds.None)
        {
            // Only an action the runner asked for itself, for this step: an approval granted for another purpose (a commercial draft the owner sends by hand)
            // shares the step and kind but never authorises the executor.
            var action = _experiments.Actions(id).FirstOrDefault(a => a.StepIndex == step.Index && a.ActionKind == step.ActionKind
                && a.RequestedBy == ExperimentActors.System && a.Reason == step.Description && _experiments.IsAuthorised(a.Id));
            if (action is null)
            {
                try
                {
                    var requested = _experiments.RequestAction(
                        id, step.Index, step.ActionKind, step.ActionKind == ExperimentActionKinds.Spend ? step.BudgetEur : 0, step.Description, step.SuccessCheck, ExperimentActors.System);
                    if (requested.Status == ExperimentActionStatuses.Denied)
                    {
                        Pause(id, "action_denied");
                        return RunTick.Paused;
                    }

                    if (!ExperimentActionStatuses.IsAuthorised(requested.Status))
                    {
                        _store.SaveStep(id, step.Index, StepStates.WaitingApproval, _time.GetUtcNow(), outcomeCode: "awaiting_action_approval");
                        return RunTick.Waiting;
                    }

                    action = requested;
                }
                catch (ExperimentException ex)
                {
                    Pause(id, ex.Code);
                    return RunTick.Paused;
                }
            }

            amount = action.AmountEur;
        }

        // Every executor step gets a key, whatever its action label: the label is declared by the assistant and proves nothing about side effects,
        // so a step that may have run is never silently repeated (after a crash, a timeout or a failure it is 'unknown' and the owner decides).
        var key = ExperimentRunStore.IdempotencyKey(id, step.Index, step.ActionKind, amount, step.Description);
        if (!_store.TryReserveKey(key, id, step.Index, _time.GetUtcNow()))
        {
            if (_store.GetKey(key) is { State: IdempotencyStates.Completed })
            {
                _store.SaveStep(id, step.Index, StepStates.Succeeded, _time.GetUtcNow(), outcomeCode: "idempotent_replay", idempotencyKey: key);
                Record("experiment.step_replayed", id, $"step={step.Index}");
                return RunTick.Idle;
            }

            _store.SettleKey(key, IdempotencyStates.Unknown, "outcome_unknown", _time.GetUtcNow());
            _store.SaveStep(id, step.Index, StepStates.Unknown, _time.GetUtcNow(), outcomeCode: "outcome_unknown", idempotencyKey: key);
            Pause(id, "side_effect_outcome_unknown");
            return RunTick.Paused;
        }

        var calls = _store.CountCall(id, ExperimentRunStore.CallHash(step.ExecutorKind, step.ActionKind, step.Description));
        if (calls > _caps.MaxIdenticalCalls)
        {
            _store.ReleaseKey(key);
            Pause(id, "loop_detected");
            return RunTick.Paused;
        }

        // Checkpoint BEFORE the work: a crash from here on leaves the step 'running' with its key, which recovery turns into done / pending / unknown.
        _store.SaveStep(id, step.Index, StepStates.Running, _time.GetUtcNow(), startAttempt: true, idempotencyKey: key);
        StepOutcome? outcome = null;
        var timedOut = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.StepTimeout);
        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = BeatAsync(id, heartbeatStop.Token);
        try
        {
            outcome = await _executor.ExecuteAsync(experiment, step, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            timedOut = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            outcome = new StepOutcome(StepOutcomeKind.Failed, "executor_exception");
        }
        finally
        {
            await heartbeatStop.CancelAsync().ConfigureAwait(false);
            await heartbeat.ConfigureAwait(false);
        }

        var now = _time.GetUtcNow();
        if (timedOut)
        {
            return Unsettled(id, step, key, StepStates.TimedOut, "step_timeout", now);
        }

        var code = SafeCode(outcome!.Code);
        switch (outcome.Kind)
        {
            case StepOutcomeKind.Succeeded:
                _store.SettleKey(key, IdempotencyStates.Completed, code, now);

                _store.SaveStep(id, step.Index, StepStates.Succeeded, now, outcomeCode: code, idempotencyKey: key);
                return RunTick.Idle;
            case StepOutcomeKind.WaitingApproval when outcome.ApprovalId is not null:
                // The key stays reserved: the approved run happens outside this call and must not be repeatable by another tick or an owner retry race.
                _store.SaveStep(id, step.Index, StepStates.WaitingApproval, now, outcomeCode: code, idempotencyKey: key, approvalId: outcome.ApprovalId);
                return RunTick.Waiting;
            case StepOutcomeKind.WaitingApproval:
                _store.ReleaseKey(key);
                _store.SaveStep(id, step.Index, StepStates.WaitingApproval, now, outcomeCode: code);
                return RunTick.Waiting;
            case StepOutcomeKind.Refused:
                _store.ReleaseKey(key);
                _store.SaveStep(id, step.Index, StepStates.Failed, now, outcomeCode: code);
                return RunTick.Idle;
            default:
                return Unsettled(id, step, key, StepStates.Failed, code, now);
        }
    }

    /// <summary>One tick of a step waiting for its executor approval: still pending is a quiet wait, a settled approved run settles the step and its key.</summary>
    private async Task<RunTick> SettleApprovedStepAsync(string id, ExperimentStep step, string approvalId, string key, CancellationToken ct)
    {
        StepOutcome? polled;
        try
        {
            polled = await _executor.PollApprovalAsync(approvalId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return RunTick.Waiting;
        }

        if (polled is null || polled.Kind == StepOutcomeKind.WaitingApproval)
        {
            return RunTick.Waiting;
        }

        var now = _time.GetUtcNow();
        var code = SafeCode(polled.Code);
        switch (polled.Kind)
        {
            case StepOutcomeKind.Succeeded:
                _store.SettleKey(key, IdempotencyStates.Completed, code, now);
                _store.SaveStep(id, step.Index, StepStates.Succeeded, now, outcomeCode: code, idempotencyKey: key);
                return RunTick.Idle;
            case StepOutcomeKind.Refused:
                // Denied, expired or refused at the gate: nothing ran, so the key is free and the owner decides done or retry.
                _store.ReleaseKey(key);
                _store.SaveStep(id, step.Index, StepStates.Failed, now, outcomeCode: code);
                return RunTick.Idle;
            default:
                return Unsettled(id, step, key, StepStates.Failed, code, now);
        }
    }

    /// <summary>A step that ran without a clean answer: its outcome is unknown, it is never retried automatically and the run pauses for the owner.</summary>
    private RunTick Unsettled(string id, ExperimentStep step, string key, string state, string code, DateTimeOffset now)
    {
        _store.SettleKey(key, IdempotencyStates.Unknown, code, now);
        _store.SaveStep(id, step.Index, StepStates.Unknown, now, outcomeCode: code, idempotencyKey: key);
        Pause(id, "side_effect_outcome_unknown");
        return RunTick.Paused;
    }

    private async Task BeatAsync(string id, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(_options.HeartbeatInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                _store.Heartbeat(id, _time.GetUtcNow());
            }
        }
        catch (OperationCanceledException)
        {
            // The step finished: the heartbeat stops with it.
        }
    }

    /// <summary>Brings a run's steps back to a consistent checkpoint: a 'running' step with no side effect goes back to pending; one with a key is done if the key completed, pending if it was never reserved, unknown (run paused) otherwise.</summary>
    private void RecoverRun(string experimentId)
    {
        var now = _time.GetUtcNow();
        var unknown = false;
        foreach (var row in _store.ListSteps(experimentId).Where(r => r.State == StepStates.Running))
        {
            var record = row.IdempotencyKey is null ? null : _store.GetKey(row.IdempotencyKey);
            if (row.IdempotencyKey is null)
            {
                // Every executor step reserves its key before it starts, so a running step without one cannot be told apart from one that ran.
                _store.SaveStep(experimentId, row.StepIndex, StepStates.Unknown, now, outcomeCode: "interrupted");
                unknown = true;
            }
            else if (record is null)
            {
                _store.SaveStep(experimentId, row.StepIndex, StepStates.Pending, now, outcomeCode: "recovered");
            }
            else if (record.State == IdempotencyStates.Completed)
            {
                _store.SaveStep(experimentId, row.StepIndex, StepStates.Succeeded, now, outcomeCode: "recovered_completed", idempotencyKey: row.IdempotencyKey);
            }
            else
            {
                _store.SettleKey(row.IdempotencyKey, IdempotencyStates.Unknown, "interrupted", now);
                _store.SaveStep(experimentId, row.StepIndex, StepStates.Unknown, now, outcomeCode: "interrupted", idempotencyKey: row.IdempotencyKey);
                unknown = true;
            }
        }

        Record("experiment.run_recovered", experimentId, unknown ? "side_effect_unknown" : "ok");
        if (unknown)
        {
            Pause(experimentId, "side_effect_outcome_unknown");
        }
    }

    private void Pause(string experimentId, string reason)
    {
        var code = SafeCode(reason);
        if (_store.Transition(experimentId, RunStates.Paused, code, _time.GetUtcNow()))
        {
            Record("experiment.run_paused", experimentId, code);
            Notify(experimentId, code);
        }
    }

    private void Finish(string experimentId, string reason)
    {
        if (_store.Transition(experimentId, RunStates.Finished, SafeCode(reason), _time.GetUtcNow()))
        {
            Record("experiment.run_finished", experimentId, SafeCode(reason));
        }
    }

    private void Notify(string experimentId, string reason)
    {
        try
        {
            _notifier.Notify(experimentId, reason);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Record("experiment.notice_failed", experimentId, reason);
        }
    }

    private void Record(string action, string experimentId, string detail)
    {
        try
        {
            _audit.Write(actor: ExperimentActors.System, action: action, outcome: "ok", detail: $"id={experimentId} {detail}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // The checkpoint is the record that matters; a failing audit never leaves a run half-moved.
        }
    }

    /// <summary>Codes are stored and audited, so they are closed-set shaped: lowercase letters, digits, underscore, dot, at most 64 characters.</summary>
    private static string SafeCode(string? code)
    {
        var cleaned = new string((code ?? string.Empty).ToLower(CultureInfo.InvariantCulture).Where(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.').Take(64).ToArray());
        return cleaned.Length == 0 ? "unknown" : cleaned;
    }
}
