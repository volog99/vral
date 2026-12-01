using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Changes that wait for their security delay (spec section 10) before a handler applies them.</summary>
public interface IPendingChangeQueue
{
    /// <summary>Stores a waiting change that activates after <paramref name="wait"/> (> 0, else <see cref="ArgumentOutOfRangeException"/>).</summary>
    PendingChange Enqueue(PendingRequest request, TimeSpan wait);

    void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply);

    /// <summary>Applies the due changes and returns how many handlers ran to completion.</summary>
    Task<int> TickAsync(CancellationToken ct);

    /// <summary>Cancels a waiting change with an L2 proof of the text <c>Annulla modifica &lt;id&gt;</c>; the proof is consumed.</summary>
    bool Cancel(string id, OperationProof proof);

    IReadOnlyList<PendingChange> ListWaiting();
}

/// <summary>
/// The queue over <see cref="TrustStore"/>. A change is applied only when <c>ActivatesAt &lt;= now</c> on the injected clock, its payload
/// still hashes to the stored digest and a handler exists; the audit record and the alert are written first, then the compare-and-set
/// <c>Waiting -> Applied</c> claims the change, then the handler runs. A failing audit or alert leaves the change waiting (retried).
/// </summary>
public sealed partial class PendingChangeQueue(TrustStore store, ITrustEngine engine, ITrustAlertSink alerts, AuditLedger audit, TimeProvider time) : IPendingChangeQueue
{
    /// <summary>The text the owner signs to cancel; the id is the stored one.</summary>
    public const string CancelTextPrefix = "Annulla modifica ";

    // One tick at a time per instance (DI makes the queue a singleton, so per host): two tickers in one host never write the same notice twice,
    // and hosts in one process (parallel test hosts) do not wait on each other. The compare-and-set in the store still decides across processes.
    private readonly SemaphoreSlim _tickGate = new(1, 1);

    // A halfway notice later than this after the halfway instant counts as late (one ticker interval).
    private static readonly TimeSpan HalfwayGrace = PendingChangeTicker.DefaultInterval;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;

    private readonly ConcurrentDictionary<string, Func<PendingChange, CancellationToken, Task>> _handlers = new(StringComparer.Ordinal);

    public PendingChange Enqueue(PendingRequest request, TimeSpan wait)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.PayloadJson);
        if (wait <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(wait), "a pending change waits for a positive time");
        }

        var now = time.GetUtcNow();
        var change = new PendingChange("pc-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), request.Kind, request.Summary, request.PayloadJson,
            Sha256Hex(request.PayloadJson), now, now + wait, PendingState.Waiting, false);
        store.InsertPending(change);
        try
        {
            Audit("trust.pending.enqueued", "ok", $"id={change.Id};kind={change.Kind};payloadsha256={change.PayloadSha256};waitseconds={((long)wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)}");
            alerts.Raise(new TrustAlert(TrustAlertKind.PendingStarted, "trust.pending.started", $"A security change ({change.Id}) is waiting until {change.ActivatesAt:O}", now));
        }
        catch
        {
            // No record or no notice: the change must not stay armed. Compare-and-set on the state this call wrote.
            TryUndo(change.Id);
            throw;
        }

        return change;
    }

    public void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (!KindPattern().IsMatch(kind ?? string.Empty))
        {
            throw new ArgumentException("invalid change kind", nameof(kind));
        }

        if (!_handlers.TryAdd(kind!, apply))
        {
            throw new InvalidOperationException("a handler is already registered for this kind");
        }
    }

    public IReadOnlyList<PendingChange> ListWaiting() => store.ListPending(PendingState.Waiting);

    public async Task<int> TickAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _tickGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var applied = 0;
            foreach (var item in store.ListPending(PendingState.Waiting).OrderBy(p => p.ActivatesAt).ThenBy(p => p.Id, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    applied += await ProcessAsync(item, ct).ConfigureAwait(false) ? 1 : 0;
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not TrustStoreUnavailableException)
                {
                    // The audit or the alert could not be written: nothing was claimed, so the change stays waiting and the next tick retries.
                }
            }

            return applied;
        }
        finally
        {
            _tickGate.Release();
        }
    }

    public bool Cancel(string id, OperationProof proof)
    {
        if (proof is null || !IdPattern().IsMatch(id ?? string.Empty))
        {
            return RefuseCancel(proof is null ? "proof_missing" : "id_invalid", null);
        }

        if (store.ListPending(PendingState.Waiting).All(p => !string.Equals(p.Id, id, StringComparison.Ordinal)))
        {
            return RefuseCancel("not_waiting", id);
        }

        if (TrustLevelCalculator.LevelFor(proof.Factors, proof.Place) < TrustLevel.L2)
        {
            return RefuseCancel("level", id);
        }

        var expected = Encoding.ASCII.GetBytes(Sha256Hex(CancelTextPrefix + id));
        if (!CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(proof.TransactionTextSha256 ?? string.Empty)))
        {
            return RefuseCancel("text", id);
        }

        // The engine consumes it once and only when every field is its own record.
        if (!engine.TryConsumeOperationProof(proof))
        {
            return RefuseCancel("proof", id);
        }

        // The intent is recorded first (a failing ledger leaves the change waiting); the final outcome and the notice only after the compare-and-set won.
        Audit("trust.pending.cancel_attempt", "pending", $"id={id};challenge={proof.ChallengeId}");
        if (!store.TryTransitionPending(id!, PendingState.Waiting, PendingState.Cancelled))
        {
            return RefuseCancel("lost_race", id);
        }

        BestEffort(() => Audit("trust.pending.cancelled", "ok", $"id={id};challenge={proof.ChallengeId}"));
        BestEffort(() => alerts.Raise(new TrustAlert(TrustAlertKind.PendingCancelled, "trust.pending.cancelled", $"The security change {id} was cancelled", time.GetUtcNow())));
        return true;
    }

    private async Task<bool> ProcessAsync(PendingChange item, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var wait = item.ActivatesAt - item.RequestedAt;
        if (wait <= TimeSpan.Zero)
        {
            // Enqueue never stores a zero wait: this row was edited.
            Fail(item, "invalid_wait");
            return false;
        }

        if (now < item.ActivatesAt)
        {
            var halfwayAt = item.RequestedAt + (wait / 2);
            if (!item.HalfwayNotified && now >= halfwayAt)
            {
                // A notice later than one ticker interval (the host was down) leaves the owner little time to cancel: restart the second half (DEC-045).
                // The wait is the original one: the row was never rescheduled while the marker is off.
                NotifyHalfway(item, now - halfwayAt > HalfwayGrace ? Max(item.ActivatesAt, now + (wait / 2)) : null);
            }

            return false;
        }

        if (!item.HalfwayNotified)
        {
            // The host was down across the halfway point: the owner still gets the halfway notice and a second half of the wait before it applies.
            NotifyHalfway(item, now + (wait / 2));
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha256Hex(item.PayloadJson)), Encoding.ASCII.GetBytes(item.PayloadSha256)))
        {
            Fail(item, "payload_hash");
            return false;
        }

        if (!_handlers.TryGetValue(item.Kind, out var handler))
        {
            Fail(item, "no_handler");
            return false;
        }

        Audit("trust.pending.applied", "allow", $"id={item.Id};kind={item.Kind};payloadsha256={item.PayloadSha256}");
        alerts.Raise(new TrustAlert(TrustAlertKind.PendingEnded, "trust.pending.ended", $"The security change {item.Id} takes effect now", now));
        if (!store.TryTransitionPending(item.Id, PendingState.Waiting, PendingState.Applied))
        {
            return false;
        }

        try
        {
            await handler(item, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            // Claimed already: it is never run twice. The failure is recorded (best effort, the original error is not hidden).
            var cancelled = ex is OperationCanceledException && ct.IsCancellationRequested;
            BestEffort(() => Audit("trust.pending.handler_failed", "deny", $"id={item.Id};kind={item.Kind};error={ex.GetType().Name}"));
            BestEffort(() => alerts.Raise(new TrustAlert(TrustAlertKind.PendingFailed, "trust.pending.failed", $"The security change {item.Id} could not be applied", time.GetUtcNow())));
            if (cancelled)
            {
                throw;
            }

            return false;
        }
    }

    private void NotifyHalfway(PendingChange item, DateTimeOffset? rescheduleTo)
    {
        // The record and the notice first; the marker only after both were written, so a failed write is retried.
        Audit("trust.pending.halfway", "ok", $"id={item.Id};kind={item.Kind}");
        alerts.Raise(new TrustAlert(TrustAlertKind.PendingHalfway, "trust.pending.halfway", $"The security change {item.Id} is halfway through its wait", time.GetUtcNow()));
        _ = rescheduleTo is { } to ? store.TryMarkHalfwayAndReschedule(item.Id, to) : store.MarkHalfwayNotified(item.Id);
    }

    private void Fail(PendingChange item, string code)
    {
        Audit("trust.pending.failed", "deny", $"id={item.Id};kind={item.Kind};code={code}");
        alerts.Raise(new TrustAlert(TrustAlertKind.PendingFailed, "trust.pending.failed", $"The security change {item.Id} was not applied ({code})", time.GetUtcNow()));
        store.TryTransitionPending(item.Id, PendingState.Waiting, PendingState.Failed);
    }

    private bool RefuseCancel(string code, string? id)
    {
        BestEffort(() => Audit("trust.pending.cancel_refused", "deny", $"code={code};id={id ?? "none"}"));
        return false;
    }

    private void TryUndo(string id) => BestEffort(() => store.TryTransitionPending(id, PendingState.Waiting, PendingState.Cancelled));

    private static void BestEffort(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Reporting must never replace the refusal or the original error.
        }
    }

    private void Audit(string action, string outcome, string detail) => audit.Write("trust", action, outcome, detail: detail);

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,128}$")]
    private static partial Regex KindPattern();

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,128}$")]
    private static partial Regex IdPattern();
}
