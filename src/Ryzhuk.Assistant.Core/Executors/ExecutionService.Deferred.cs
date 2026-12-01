using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>EXEC2c: where the answer of a deferred run goes when the run named a mission to resume. The text is executor output: untrusted data for the receiver.</summary>
public interface IDeferredResultSink
{
    Task DeliverAsync(string missionId, string runId, string reasonCode, string? answer, CancellationToken ct);

    /// <summary>True when the mission exists, so a package that names it to resume can be accepted; a composition without missions says false.</summary>
    bool MissionExists(string missionId);
}

public sealed partial class ExecutionService
{
    /// <summary>
    /// EXEC2c: one pass over the batches still at the provider. A batch that has ended is collected under its own single-use grant, its cost
    /// (at the batch price) is booked, its answer becomes an artifact and the run is completed; a mission named by the run is resumed with the answer
    /// as labelled data. Anything still in progress is left for the next pass. Returns how many runs were settled. Never throws for one run's failure.
    /// </summary>
    /// <param name="stopActive">EXEC2 review: re-asked before every run, before the result fetch and before the claim, so a stop that engages mid-pass halts the rest of it.</param>
    public async Task<int> CompleteDeferredAsync(CancellationToken ct, Func<bool>? stopActive = null)
    {
        // Bookings a crash or a throw left behind after their claim: local only, idempotent by run id.
        RetryDeferredSpends();

        IReadOnlyList<DeferredRun> pending;
        try
        {
            pending = _store.PendingDeferred();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: "assistant", action: "executor.deferred", outcome: "error", reason: "list_failed", detail: $"cause={ex.GetType().Name}");
            return 0;
        }

        var settled = 0;
        foreach (var run in pending)
        {
            ct.ThrowIfCancellationRequested();
            if (stopActive?.Invoke() == true)
            {
                break;
            }

            try
            {
                if (await SettleDeferredAsync(run, stopActive, ct).ConfigureAwait(false))
                {
                    settled++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _audit.Write(actor: run.Actor, action: "executor.deferred", outcome: "error", reason: "poll_failed", detail: $"correlation={run.CorrelationId} run={run.RunId} cause={ex.GetType().Name}");
            }
        }

        return settled;
    }

    private async Task<bool> SettleDeferredAsync(DeferredRun run, Func<bool>? stopActive, CancellationToken ct)
    {
        if (_registry.Find(run.ExecutorId) is not IBatchExecutor executor)
        {
            return false;
        }

        // The owner's exclusion also stops collecting: an excluded executor's batch stays pending until the owner puts it back.
        if (_store.ExcludedExecutors().Contains(run.ExecutorId))
        {
            HoldDeferred(run, "excluded_by_owner");
            return false;
        }

        // A grant does not look at the stop or the pause, so the policy is asked per run before the first provider call. A denial or an error leaves the run pending.
        try
        {
            var decision = _policy.Evaluate(ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession, "deferred:" + run.RunId), executor);
            _deferredFailures.TryRemove("policy:" + run.RunId, out _);
            if (decision.Decision is not (PolicyOutcome.Allow or PolicyOutcome.RequireApproval))
            {
                HoldDeferred(run, "policy_denied");
                return false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AuditFailureOnce("policy:" + run.RunId, ex.GetType().Name, attempt => _audit.Write(
                actor: run.Actor, action: "executor.deferred", outcome: "error", reason: "policy_error", detail: $"correlation={run.CorrelationId} run={run.RunId} cause={ex.GetType().Name} attempt={attempt}"));
            return false;
        }

        _deferredHolds.TryRemove(run.RunId, out _);
        var status = await WithGrantAsync(executor, run.RunId, token => executor.GetBatchStatusAsync(run.BatchRef, token), ct).ConfigureAwait(false);
        if (status.State == BatchState.Pending)
        {
            return false;
        }

        // The stop may have engaged while the status call was out: no result fetch, the run stays pending for the pass after the reset.
        ct.ThrowIfCancellationRequested();
        if (stopActive?.Invoke() == true)
        {
            return false;
        }

        ExecutorOutput output = status.State == BatchState.Failed
            ? ExecutorOutput.Fail(status.ReasonCode)
            : await WithGrantAsync(executor, run.RunId, token => executor.GetBatchResultAsync(run.BatchRef, run.RunId, token), ct).ConfigureAwait(false);

        // An ended batch is charged. A transient failure while collecting it (key store, network, 5xx, cut body) must not settle it as a free failure: it stays pending for the next pass.
        if (status.State == BatchState.Ended && output.Status != ExecutionStatus.Completed
            && (output.ReasonCode is "key_missing" or "transport_error" or "rate_limited" or "batch_result_missing" || output.ReasonCode.StartsWith("http_5", StringComparison.Ordinal)))
        {
            return false;
        }

        // Last re-check before anything is written: the artifact, the claim, the booking and the mission resume follow directly (no orphan artifact).
        if (stopActive?.Invoke() == true)
        {
            return false;
        }

        var cost = Math.Round(Math.Max(0m, output.CostEur), 6, MidpointRounding.AwayFromZero);
        var final = output.Status;
        var reason = output.ReasonCode;
        string? artifactId = null;
        if (output.Status == ExecutionStatus.Completed && output.Text.Length > 0)
        {
            try
            {
                artifactId = _store.WriteArtifact(output.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                (final, reason) = (ExecutionStatus.Failed, "artifact_error");
            }
        }
        else if (output.Status != ExecutionStatus.Completed)
        {
            final = ExecutionStatus.Failed;
        }

        // The booking marker is written in the claim's transaction and booked only by the pass that won the claim: a lost claim books nothing,
        // and a crash or a throw before the ledger holds the entry leaves the marker for the next pass (booked once: the entry id is the run's).
        var spend = executor.CostModel == ExecutorCostModel.PerUse && !output.SpendBooked && cost > 0m
            ? new DeferredSpend(run.RunId, executor.Id, run.CorrelationId, cost, (output.InputTokens ?? 0L) + (output.CacheWriteTokens ?? 0L) + (output.CacheReadTokens ?? 0L), output.OutputTokens ?? 0L)
            : null;
        if (!_store.CompleteDeferred(run.RunId, final, reason, cost, artifactId, spend))
        {
            return false;
        }

        if (spend is not null)
        {
            BookDeferredSpend(spend);
        }

        _audit.Write(
            actor: run.Actor,
            action: "executor.deferred",
            outcome: final == ExecutionStatus.Completed ? "ok" : "error",
            reason: reason,
            detail: Detail(run.CorrelationId, run.RunId, run.ExecutorId, cost, artifactId, approvalId: null));

        RecordDeferredResultMessage(run, final, reason, artifactId);

        if (run.MissionId is { } missionId && _deferredSink is { } sink)
        {
            try
            {
                await sink.DeliverAsync(missionId, run.RunId, reason, final == ExecutionStatus.Completed ? output.Text : null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _audit.Write(actor: run.Actor, action: "executor.deferred", outcome: "error", reason: "resume_failed", detail: $"correlation={run.CorrelationId} run={run.RunId} cause={ex.GetType().Name}");
            }
        }

        return true;
    }

    /// <summary>Why a run is held, per run: one audit record when the reason changes, not one per pass (a batch held until it expires still leaves a trace).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _deferredHolds = new(StringComparer.Ordinal);

    private void HoldDeferred(DeferredRun run, string reason)
    {
        if (_deferredHolds.TryGetValue(run.RunId, out var previous) && previous == reason)
        {
            return;
        }

        _deferredHolds[run.RunId] = reason;
        _audit.Write(actor: run.Actor, action: "executor.deferred", outcome: "deny", reason: reason, detail: $"correlation={run.CorrelationId} run={run.RunId} executor={run.ExecutorId} state=held");
    }

    /// <summary>Failing retries of local bookkeeping, per marker or run: the cause last audited and how many attempts failed so far.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Cause, int Attempts)> _deferredFailures = new(StringComparer.Ordinal);

    /// <summary>A retry that fails every pass writes one record per failure cause (with the attempt it first appeared at), not one per pass; success forgets the key.</summary>
    private void AuditFailureOnce(string key, string cause, Action<int> write)
    {
        var known = _deferredFailures.TryGetValue(key, out var previous);
        var attempts = known ? previous.Attempts + 1 : 1;
        _deferredFailures[key] = (cause, attempts);
        if (known && previous.Cause == cause)
        {
            return;
        }

        write(attempts);
    }

    private void RetryDeferredSpends()
    {
        IReadOnlyList<DeferredSpend> spends;
        try
        {
            spends = _store.PendingDeferredSpends();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: "assistant", action: "executor.deferred", outcome: "error", reason: "spend_list_failed", detail: $"cause={ex.GetType().Name}");
            return;
        }

        foreach (var spend in spends)
        {
            BookDeferredSpend(spend);
        }
    }

    /// <summary>Books a settled batch keyed by its run id (a retry finds the entry and books nothing more), then drops the marker. A failure keeps the marker for the next pass.</summary>
    private void BookDeferredSpend(DeferredSpend spend)
    {
        try
        {
            _budget.RecordModelSpend(spend.ExecutorId, spend.CostEur, _gateway.Settings.BudgetProject, _gateway.Settings.BudgetCategory, spend.CorrelationId,
                inputTokens: spend.InputTokens, outputTokens: spend.OutputTokens, entryId: DeferredSpendEntryId(spend.RunId));
            _store.ClearDeferredSpend(spend.RunId);
            _deferredFailures.TryRemove("spend:" + spend.RunId, out _);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AuditFailureOnce("spend:" + spend.RunId, ex.GetType().Name, attempt => _audit.Write(
                actor: "assistant", action: "budget.model_spend_unknown", outcome: "error",
                detail: $"correlation={spend.CorrelationId} executor={spend.ExecutorId} cause={ex.GetType().Name} stage=record_deferred retry=next_pass attempt={attempt}"));
        }
    }

    /// <summary>The ledger id of a deferred run's booking: "bud-" + 12 hex derived from the run id, so the same run always books under the same id.</summary>
    internal static string DeferredSpendEntryId(string runId) =>
        "bud-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("deferred-spend:" + runId)))[..12];

    /// <summary>
    /// TASK-046a: the settled batch becomes a result line of the same run (same correlation, project and activity as the request; status, reason and artifact id
    /// only, never the answer). Fail-open like every registry write; a run the registry never saw still gets the line under the stored correlation.
    /// </summary>
    private void RecordDeferredResultMessage(DeferredRun run, ExecutionStatus status, string reason, string? artifactId) =>
        TryAppendMessage(run.CorrelationId, run.RunId, () =>
        {
            var request = _agentMessages?.FindRequest(run.RunId);
            return new AgentMessage(
                AgentMessageStore.NewId(), DateTimeOffset.UtcNow, RegistryRecipient(run.ExecutorId), AgentIds.Assistant, AgentMessageKinds.Result, request?.ProjectId, request?.ActivityId,
                request?.CorrelationId ?? run.CorrelationId, run.RunId, AgentCertainty.For(status, ExecutionVerdict.Unverified),
                $"{status} {reason}" + (artifactId is null ? "" : " " + artifactId), "solo esito, costo e id; il testo della risposta resta nell'artefatto");
        });

    /// <summary>Runs one provider call inside its own single-use grant for <paramref name="executor"/>'s host (cost 0: a status check or a fetch spends nothing new).</summary>
    private async Task<T> WithGrantAsync<T>(IBatchExecutor executor, string runId, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        string? grantId = null;
        if (_grants is not null)
        {
            grantId = _grants.Issue(new GrantScope(GrantEnforcingExecutorHttp.RunAction, executor.EgressHost, 0m, null, runId));
        }

        using var ambient = grantId is null ? null : GrantScopeContext.Enter(grantId);
        try
        {
            return await call(ct).ConfigureAwait(false);
        }
        finally
        {
            if (grantId is not null)
            {
                _grants!.Revoke(grantId);
            }
        }
    }
}

/// <summary>EXEC2c: the background job that collects ended batches. The interval is a setting (shipped default), not a limit on what may run.</summary>
public sealed class DeferredRunPoller(ExecutionService executions, ExecutorOptions options, Microsoft.Extensions.Logging.ILogger<DeferredRunPoller> logger,
    Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop? stop = null) : Microsoft.Extensions.Hosting.BackgroundService
{
    private readonly Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop? _stop = stop;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.DeferredPollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await PollOnceAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    /// <summary>One pass, public for tests that drive the job without a clock.</summary>
    public async Task<int> PollOnceAsync(CancellationToken ct)
    {
        // The emergency stop halts every outward call, and collecting a batch is one: nothing is sent to the provider until the owner resets it.
        if (_stop?.IsActive == true)
        {
            return 0;
        }

        // A stop that engages mid-pass cancels the provider call in flight and is re-asked before every later step.
        using var link = _stop?.LinkTo(ct);
        try
        {
            return await executions.CompleteDeferredAsync(link?.Token ?? ct, _stop is null ? null : () => _stop.IsActive).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The stop, not the host: this pass ends, the poller keeps running for the pass after the reset.
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Deferred run poll failed: {Cause}", ex.GetType().Name);
            return 0;
        }
    }
}
