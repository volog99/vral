using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.RyzhukOs;

/// <summary>
/// Sincronizza la matrice permessi D8 dell'Assistant verso <c>PUT /permissions</c>
/// dell'Adapter di Ryzhuk OS (RFC-008 §5, requisito 3): all'avvio del collegamento
/// (<c>rz.assistant.status_changed</c> quando lo stato diventa <c>Online</c> - Start o
/// Resume) e a ogni modifica della matrice (<c>rz.assistant.config_changed</c>, PATCH
/// /config con <c>Permissions</c> - "spegnimento con effetto immediato": un permesso
/// spento nella patch arriva subito anche li'). Si iscrive allo stesso
/// <see cref="AssistantEventBus"/> di <see cref="AuditReplicationService"/>: un solo
/// punto di osservazione, nessun sito di chiamata da toccare uno per uno.
///
/// A differenza della coda di replica dell'audit, qui non serve la storia: l'ultima
/// matrice sostituisce sempre la precedente, quindi si tiene solo l'ULTIMO stato
/// desiderato e lo si ritenta con lo stesso backoff esponenziale (tetto 60s) finche'
/// Ryzhuk OS non risponde 2xx - "se Ryzhuk OS non risponde, ritenta alla riconnessione"
/// e' esattamente questo ciclo che ritenta ogni <see cref="PollInterval"/>. Un errore
/// finisce nell'audit PROPRIO dell'assistente (mai un'eccezione non gestita, D7): la
/// sincronizzazione non deve mai far cadere il processo.
/// </summary>
public sealed class PermissionSyncService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);

    // Solo i 19 permessi di D8 (RFC-008 §5): PermissionCatalog.Names include anche
    // model_route/context_build/memory_search/memory_propose (T-018a2/T-018b3a, stesso
    // motore di regole ma NON parte della matrice sincronizzata qui).
    private static readonly IReadOnlySet<string> D8Permissions = new HashSet<string>(
        [
            "read_files", "write_files", "delete_files", "execute_commands",
            "network_access", "browser_control", "repo_read", "repo_write",
            "git_commit", "app_control", "ryzhuk_os_control", "memory_read",
            "memory_write", "memory_delete", "model_manage", "tool_manage",
            "self_improve_experimental", "self_improve_stable", "governor_manage",
        ]);

    private static readonly IReadOnlySet<string> TriggerEventTypes = new HashSet<string>(
        ["rz.assistant.status_changed", "rz.assistant.config_changed"]);

    private readonly RyzhukOsAdapterClient _adapter;
    private readonly Func<IReadOnlyDictionary<string, PermissionEntry>> _getPermissions;
    private readonly AuditLedger _audit;
    private readonly IDisposable _subscription;
    private readonly ChannelReader<EventEnvelope> _reader;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _consumeLoop;
    private readonly Task _sendLoop;
    private readonly Lock _lock = new();

    private IReadOnlyDictionary<string, PermissionEntry>? _pending;

    // Bumped by every trigger. A sync only clears (or backs off) the pending matrix if no newer trigger arrived while it was in flight.
    private long _generation;
    private int _attempts;
    private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;
    private volatile string? _lastSyncedAt;
    private volatile string? _lastError;
    private int _sendFailures;
    private volatile string? _lastSendError;
    private readonly BackgroundErrorCounter _sendLoopErrors;

    // AUDITFIX1B: last effective levels received from Ryzhuk OS and the trigger generation they answer; written only under _lock.
    private EffectiveLevels? _levels;
    private long _levelsGeneration;

    public PermissionSyncService(AssistantEventBus events, RyzhukOsAdapterClient adapter, AssistantService assistant, AuditLedger audit)
        : this(events, adapter, () => assistant.GetConfig().Permissions, audit, startLoops: true)
    {
    }

    /// <summary>Test seam (InternalsVisibleTo): the matrix source is injectable and the loops can be left off so a test drives flushes and triggers by hand.</summary>
    internal PermissionSyncService(AssistantEventBus events, RyzhukOsAdapterClient adapter, Func<IReadOnlyDictionary<string, PermissionEntry>> getPermissions, AuditLedger audit, bool startLoops, BackgroundErrorCounter? sendLoopErrors = null)
    {
        _sendLoopErrors = sendLoopErrors ?? BackgroundErrors.SendLoops;
        _adapter = adapter;
        _getPermissions = getPermissions;
        _audit = audit;
        // QUALFIX1-fix1 F2: a dropped config_changed trigger would leave Ryzhuk OS on the old matrix: lossless, not the bounded SSE queue.
        _subscription = events.SubscribeLossless(out var reader);
        _reader = reader;

        // Invia subito lo stato corrente all'avvio del servizio - non solo alla
        // prossima transizione a Online: se l'Assistant riparte gia' online (stato
        // persistito), nessun evento status_changed arriverebbe a innescarlo.
        lock (_lock)
        {
            _pending = _getPermissions();
            _generation++;
        }

        if (startLoops)
        {
            // QUALFIX1-S4 (audit R3): supervised, so an exception outside the per-item scope restarts the consumer instead of ending it.
            _consumeLoop = Task.Run(() => SupervisedLoop.RunAsync("permission-sync.consume", ConsumeAsync, OnConsumeLoopError, _cts.Token));
            _sendLoop = Task.Run(() => SendLoopAsync(_cts.Token));
        }
        else
        {
            _consumeLoop = Task.CompletedTask;
            _sendLoop = Task.CompletedTask;
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        await foreach (var envelope in _reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            try
            {
                OnEnvelope(envelope);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // QUALFIX1-S4 (audit R3): an unreadable config for one trigger must not end the consumer (later triggers would be lost
                // until restart). The previous pending matrix stays queued; the failure is visible in the status.
                _lastError = "trigger failed: " + ex.GetType().Name;
            }
        }
    }

    private void OnConsumeLoopError(string name, Exception ex) => _lastError = name + ": " + ex.GetType().Name;

    internal void OnEnvelope(EventEnvelope envelope)
    {
        if (TriggerEventTypes.Contains(envelope.Type))
        {
            ApplyTrigger();
        }
    }

    /// <summary>A new desired state: replaces the pending matrix, resets the backoff (attempt at the next round) and starts a new generation.</summary>
    internal void ApplyTrigger()
    {
        var matrix = _getPermissions();
        lock (_lock)
        {
            _pending = matrix;
            _generation++;
            _attempts = 0;
            _nextAttempt = DateTimeOffset.MinValue; // tentativo subito al prossimo giro
        }
    }

    private async Task SendLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await FlushIfDueAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Il ciclo di invio non deve mai fermarsi per un errore imprevisto
                // (D7): il prossimo giro ritenta comunque, con lo stesso backoff.
                // STAB6: tracciato con il solo nome del tipo (mai il messaggio) e un codice di sito.
                Interlocked.Increment(ref _sendFailures);
                _lastSendError = "send_loop: " + ex.GetType().Name;
                _sendLoopErrors.Record("permission_sync.send_loop");
            }
            catch (OperationCanceledException)
            {
                // Shutdown: not an error.
            }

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

    internal async Task FlushIfDueAsync(CancellationToken ct)
    {
        IReadOnlyDictionary<string, PermissionEntry>? matrix;
        long generation;
        lock (_lock)
        {
            if (_pending is null || DateTimeOffset.UtcNow < _nextAttempt)
            {
                return;
            }

            matrix = _pending;
            generation = _generation;
        }

        var payload = matrix!
            .Where(kv => D8Permissions.Contains(kv.Key))
            .ToDictionary(
                kv => kv.Key,
                kv => new RyzhukOsPermissionEntryDto
                {
                    // PERMREAL1A: a permission with no enforcement site never travels "on" to Ryzhuk OS.
                    State = kv.Value.State == PermissionToggle.On && PermissionCatalog.IsEnforced(kv.Key) ? "on" : "off",
                    Scope = kv.Value.Scope,
                });

        var result = await _adapter.SyncPermissionsAsync(payload, Guid.NewGuid().ToString("n"), ct).ConfigureAwait(false);

        // AUDITFIX1B (GAP-S3): a 2xx whose body does not carry the effective levels is not a confirmed sync; no level is ever invented.
        var levels = result.IsOk ? ReadLevels(result.Value) : null;
        var ok = levels is not null;
        var error = ok ? null : result.IsOk ? "risposta di Ryzhuk OS non conforme: livelli effettivi mancanti" : result.Error ?? "errore sconosciuto";

        int attemptsForAudit;
        lock (_lock)
        {
            // QUALFIX1-S4 (audit T4): a trigger that arrived while this sync was in flight carries a newer matrix. The completion of the
            // older sync must not wipe it (_pending stays, sent at the next round) nor push it behind the older attempt's backoff.
            var superseded = generation != _generation;
            if (ok)
            {
                if (!superseded)
                {
                    _pending = null;
                    _attempts = 0;
                }

                // Never let an older answer replace levels already received for a newer generation.
                if (generation > _levelsGeneration)
                {
                    _levels = levels;
                    _levelsGeneration = generation;
                }

                _lastSyncedAt = DateTimeOffset.UtcNow.ToString("O");
                _lastError = null;
            }
            else
            {
                if (!superseded)
                {
                    _attempts++;
                    var backoffSeconds = Math.Min(Math.Pow(2, _attempts), MaxBackoff.TotalSeconds);
                    _nextAttempt = DateTimeOffset.UtcNow.AddSeconds(backoffSeconds);
                }

                _lastError = error;
            }

            attemptsForAudit = _attempts;
        }

        if (!ok)
        {
            // Registrato nell'audit PROPRIO dell'assistente (mai un crash, D7): un
            // Ryzhuk OS spento o bloccato (423) e' un degrado atteso, non un errore
            // di programma - il prossimo giro ritenta da solo.
            _audit.Write(
                actor: "ryzhuk-assistant",
                action: "permission_sync",
                outcome: "error",
                reason: error!,
                capability: "ryzhuk_os_control",
                detail: $"tentativo {attemptsForAudit} verso Ryzhuk OS Adapter PUT /permissions");
        }
    }

    /// <summary>Stato della sincronizzazione, per un futuro GET /status (stesso stile di <see cref="AuditReplicaStatusDto"/>).</summary>
    public PermissionSyncStatusDto GetStatus()
    {
        lock (_lock)
        {
            return new PermissionSyncStatusDto
            {
                Pending = _pending is not null,
                LastSyncedAt = _lastSyncedAt,
                LastError = _lastError,
                SendFailures = Volatile.Read(ref _sendFailures),
                LastSendError = _lastSendError,
                Applied = _levels?.Applied,
                Reduced = _levels?.Reduced,
                Blocked = _levels?.Blocked,
                Unmapped = _levels?.Unmapped,
                LevelsAt = _levels?.At,
                // Known levels belong to an older generation once a newer matrix was triggered and not (yet) confirmed.
                LevelsStale = _levels is not null && _levelsGeneration != _generation,
            };
        }
    }

    /// <summary>Validated, copied snapshot of a PUT /permissions answer, or null when any part is missing (malformed body).</summary>
    private static EffectiveLevels? ReadLevels(RyzhukOsPermissionSyncResult? value)
    {
        if (value?.Applied is null || value.Diff is null || value.Blocked is null || value.Unmapped is null
            || value.Applied.Values.Any(v => v is null)
            || value.Diff.Values.Any(d => d is null || d.Before is null || d.Requested is null || d.After is null)
            || value.Blocked.Any(b => b is null) || value.Unmapped.Any(u => u is null))
        {
            return null;
        }

        return new EffectiveLevels(
            new Dictionary<string, string>(value.Applied),
            value.Diff.Where(kv => !string.Equals(kv.Value.After, kv.Value.Requested, StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key, kv => kv.Value),
            value.Blocked.ToArray(),
            value.Unmapped.ToArray(),
            DateTimeOffset.UtcNow.ToString("O"));
    }

    private sealed record EffectiveLevels(
        IReadOnlyDictionary<string, string> Applied,
        IReadOnlyDictionary<string, RyzhukOsPermissionDiffEntry> Reduced,
        IReadOnlyList<string> Blocked,
        IReadOnlyList<string> Unmapped,
        string At);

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

/// <summary>Stato della sincronizzazione permessi verso Ryzhuk OS (stesso stile di <see cref="AuditReplicaStatusDto"/>).</summary>
public sealed record PermissionSyncStatusDto
{
    public required bool Pending { get; init; }

    public string? LastSyncedAt { get; init; }

    public string? LastError { get; init; }

    /// <summary>Exceptions that escaped one round of the send loop since the process started (0 = none).</summary>
    public int SendFailures { get; init; }

    /// <summary><c>send_loop: &lt;ExceptionType&gt;</c> of the last send-loop failure (never a message); null when there was none.</summary>
    public string? LastSendError { get; init; }

    /// <summary>Effective levels Ryzhuk OS applied at the last readable 2xx answer (keys = Ryzhuk OS capabilities); null until one arrives.</summary>
    public IReadOnlyDictionary<string, string>? Applied { get; init; }

    /// <summary>Permissions Ryzhuk OS lowered: diff entries whose After differs from Requested.</summary>
    public IReadOnlyDictionary<string, RyzhukOsPermissionDiffEntry>? Reduced { get; init; }

    public IReadOnlyList<string>? Blocked { get; init; }

    public IReadOnlyList<string>? Unmapped { get; init; }

    /// <summary>When the levels above were received (ISO 8601); null when none are known.</summary>
    public string? LevelsAt { get; init; }

    /// <summary>True when the levels above are known but a later sync failed, was unreadable or is still pending a newer matrix.</summary>
    public bool LevelsStale { get; init; }
}
