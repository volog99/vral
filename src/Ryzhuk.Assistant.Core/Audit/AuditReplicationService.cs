using System.Text.Json;
using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;

namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>
/// Replica in background dell'audit dell'assistente verso <c>POST /audit</c> di Ryzhuk OS
/// (T-015 requisito A.2). Si iscrive allo stesso <see cref="AssistantEventBus"/> di
/// GET /events: ogni evento pubblicato (status/config/processi/approvazioni/grafo) e'
/// anche un fatto d'audit, quindi va accodato per la replica — un solo punto di
/// osservazione, nessun sito di chiamata da toccare uno per uno. La coda e' SQLite
/// (<see cref="AuditReplicaStore"/>): un evento pubblicato mentre Ryzhuk OS e' spento
/// resta li' finche' non viene inviato, anche attraverso un riavvio di questo processo
/// (stesso file <c>assistant.db</c>, stesso <c>dataRoot</c>). L'invio e' idempotente
/// (id envelope = chiave primaria della riga) e ritenta con backoff esponenziale
/// (2^tentativi secondi, tetto 60s) finche' non riceve un 2xx da Ryzhuk OS.
/// </summary>
public sealed class AuditReplicationService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);
    private const int BatchLimit = 20;

    /// <summary>The purge of old sent replica rows runs at most once per this interval (first run right after start).</summary>
    internal static readonly TimeSpan PurgeInterval = TimeSpan.FromDays(1);

    internal const string PurgeAction = "audit_replication.purge";

    private readonly AuditReplicaStore _store;
    private readonly RyzhukOsAdapterClient _adapter;
    private readonly AuditLedger _audit;
    private readonly IDisposable _subscription;
    private readonly ChannelReader<EventEnvelope> _reader;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _consumeLoop;
    private readonly Task _sendLoop;

    private volatile string? _lastSentAt;
    private volatile string? _lastError;
    private volatile string? _lastEnqueueError;
    private int _enqueueFailures;
    private int _sendFailures;
    private volatile string? _lastSendError;
    private readonly BackgroundErrorCounter _sendLoopErrors;
    private readonly BackgroundErrorCounter _auditGaps;
    private readonly TimeProvider _time;
    private long _lastPurgeClaimTicks = long.MinValue;
    private readonly TaskCompletionSource _firstRound = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AuditReplicationService(AssistantEventBus events, AuditReplicaStore store, RyzhukOsAdapterClient adapter, AuditLedger audit, TimeProvider? timeProvider = null, BackgroundErrorCounter? sendLoopErrors = null, BackgroundErrorCounter? auditGaps = null)
    {
        _sendLoopErrors = sendLoopErrors ?? BackgroundErrors.SendLoops;
        _auditGaps = auditGaps ?? BackgroundErrors.AuditGaps;
        _time = timeProvider ?? TimeProvider.System;
        _store = store;
        _adapter = adapter;
        _audit = audit;
        // QUALFIX1-fix1 F2: durable consumer ("never lost"): a lossless queue, not the bounded SSE one.
        _subscription = events.SubscribeLossless(out var reader);
        _reader = reader;
        // QUALFIX1-S4 (audit R3): supervised, so an exception outside the per-item scope restarts the consumer instead of ending it.
        _consumeLoop = Task.Run(() => SupervisedLoop.RunAsync("audit-replication.consume", ConsumeAsync, OnConsumeLoopError, _cts.Token));
        _sendLoop = Task.Run(() => SendLoopAsync(_cts.Token));
    }

    /// <summary>
    /// Completes once the send loop has finished its first round (first flush and the first purge, with its audit record). Read only by tests:
    /// the loop starts on a pool thread before the host is up, so under load its first-round audit record can land after a test's baseline snapshot.
    /// </summary>
    internal Task FirstRoundCompleted => _firstRound.Task;

    /// <summary>Envelopes whose enqueue failed (and were therefore NOT queued for replication) since this process started.</summary>
    internal int EnqueueFailures => Volatile.Read(ref _enqueueFailures);

    /// <summary>Exception type name of the last failed enqueue (never the message or the envelope payload).</summary>
    internal string? LastEnqueueError => _lastEnqueueError;

    /// <summary>Exceptions that escaped one round of the send loop since this process started (the loop survived each one).</summary>
    internal int SendFailures => Volatile.Read(ref _sendFailures);

    /// <summary>Last send-loop failure as <c>send_loop: &lt;ExceptionType&gt;</c> (never the message); null when there was none.</summary>
    internal string? LastSendError => _lastSendError;

    /// <summary>Accoda ogni envelope pubblicato sul bus, non appena arriva (mai perso, anche se l'invio fallisce subito dopo).</summary>
    private async Task ConsumeAsync(CancellationToken ct)
    {
        await foreach (var envelope in _reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            try
            {
                var json = JsonSerializer.Serialize(envelope, RyzhukJson.Options);
                _store.Enqueue(envelope.Id, json, DateTimeOffset.UtcNow);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // QUALFIX1-S4 (audit R3): one failing item (SQLite BUSY, disk full) must not end the loop, or replication stays dead
                // until restart. The envelope is not queued: that gap is audited and counted, never silent.
                RecordEnqueueFailure(envelope.Id, ex);
            }
        }
    }

    /// <summary>Audits one dropped envelope with the exception TYPE only: the message or the payload could carry secrets. A failing audit write is swallowed, the counter and <see cref="LastEnqueueError"/> keep the gap visible.</summary>
    private void RecordEnqueueFailure(string envelopeId, Exception ex)
    {
        Interlocked.Increment(ref _enqueueFailures);
        var type = ex.GetType().Name;
        _lastEnqueueError = type;
        try
        {
            _audit.Write(
                actor: "ryzhuk-assistant",
                action: "audit_replication.enqueue_failed",
                outcome: "error",
                reason: type,
                capability: "ryzhuk_os_control",
                detail: $"envelope {envelopeId} was not queued for replication");
        }
        catch (Exception)
        {
            // Deliberately ignored: the loop must survive a failing audit write too. The gap stays visible as a count (STAB6).
            _auditGaps.Record("audit_replication.enqueue_audit");
        }
    }

    private void OnConsumeLoopError(string name, Exception ex) => _lastEnqueueError = name + ": " + ex.GetType().Name;

    /// <summary>Il ciclo di invio: appena all'avvio (recupera cio' che e' rimasto in coda da un riavvio precedente), poi ogni <see cref="PollInterval"/>.</summary>
    private async Task SendLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await FlushDueAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Il ciclo di invio non deve mai fermarsi per un errore imprevisto:
                // il prossimo giro ritenta comunque le righe ancora in coda.
                // STAB6: tracciato con il solo nome del tipo (mai il messaggio) e un codice di sito.
                Interlocked.Increment(ref _sendFailures);
                _lastSendError = "send_loop: " + ex.GetType().Name;
                _sendLoopErrors.Record("audit_replication.send_loop");
            }
            catch (OperationCanceledException)
            {
                // Shutdown: not an error.
            }

            PurgeIfDue();
            _firstRound.TrySetResult();

            try
            {
                await Task.Delay(PollInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task FlushDueAsync(CancellationToken ct)
    {
        var due = _store.ListDue(DateTimeOffset.UtcNow, BatchLimit);
        foreach (var row in due)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            EventEnvelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<EventEnvelope>(row.EnvelopeJson, RyzhukJson.Options);
            }
            catch (JsonException)
            {
                // Riga corrotta (non dovrebbe succedere: scritta da questo stesso processo):
                // marcarla inviata, non ritentare all'infinito qualcosa che non si puo' mai
                // rispedire.
                _store.MarkSent(row.Id, DateTimeOffset.UtcNow);
                continue;
            }

            if (envelope is null)
            {
                _store.MarkSent(row.Id, DateTimeOffset.UtcNow);
                continue;
            }

            var result = await _adapter.PostAuditAsync(envelope, commandId: row.Id, ct).ConfigureAwait(false);
            if (result.IsOk)
            {
                _store.MarkSent(row.Id, DateTimeOffset.UtcNow);
                _lastSentAt = DateTimeOffset.UtcNow.ToString("O");
                _lastError = null;
            }
            else
            {
                var attempts = row.Attempts + 1;
                var backoffSeconds = Math.Min(Math.Pow(2, attempts), MaxBackoff.TotalSeconds);
                var error = result.Error ?? "errore sconosciuto";
                _store.MarkFailed(row.Id, attempts, DateTimeOffset.UtcNow.AddSeconds(backoffSeconds), error);
                _lastError = error;
            }
        }
    }

    /// <summary>
    /// Purges the replica rows SENT more than <see cref="AuditReplicaStore.DefaultSentRetention"/> ago, at most once per <see cref="PurgeInterval"/>
    /// (QUALFIX1-S7, audit R11). The slot is claimed atomically BEFORE the work, so concurrent callers and a failing purge cannot cause a retry storm.
    /// Never throws: the outcome is audited (count only, never a payload or id); a failing audit write is deliberately swallowed (explicit gap),
    /// because the send loop must survive it. Returns true when this call ran the purge.
    /// </summary>
    internal bool PurgeIfDue()
    {
        var now = _time.GetUtcNow();
        var last = Interlocked.Read(ref _lastPurgeClaimTicks);
        if (last != long.MinValue && now.UtcTicks - last < PurgeInterval.Ticks)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _lastPurgeClaimTicks, now.UtcTicks, last) != last)
        {
            return false;
        }

        try
        {
            var removed = _store.PurgeSentBefore(now - AuditReplicaStore.DefaultSentRetention);
            WritePurgeAudit("allow", string.Empty, $"removed={removed} retention_days={(int)AuditReplicaStore.DefaultSentRetention.TotalDays}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WritePurgeAudit("error", ex.GetType().Name, "purge of sent replica rows failed");
        }

        return true;
    }

    private void WritePurgeAudit(string outcome, string reason, string detail)
    {
        try
        {
            _audit.Write(actor: "ryzhuk-assistant", action: PurgeAction, outcome: outcome, reason: reason, capability: "ryzhuk_os_control", detail: detail);
        }
        catch (Exception)
        {
            // Deliberately ignored (explicit gap): a failing audit write must never stop the send loop.
        }
    }

    /// <summary>
    /// <see cref="AuditReplicaStatusDto.Queued"/> is -1 (unknown) when the replica table cannot be read: GET /status must keep working
    /// exactly when the enqueue-failure counters matter, and 0 would wrongly say "nothing waits".
    /// </summary>
    public AuditReplicaStatusDto GetStatus() => new()
    {
        Queued = SafePendingCount(),
        LastSentAt = _lastSentAt,
        LastError = _lastError,
        EnqueueFailures = EnqueueFailures,
        LastEnqueueError = LastEnqueueError,
        SendFailures = SendFailures,
        LastSendError = LastSendError,
    };

    private int SafePendingCount()
    {
        try
        {
            return _store.CountPending();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return -1;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _subscription.Dispose();
        try
        {
            Task.WaitAll([_consumeLoop, _sendLoop], TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // best-effort: lo spegnimento del processo non deve mai bloccarsi qui.
        }

        _cts.Dispose();
    }
}
