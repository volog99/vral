using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Diagnostics;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Consuma <see cref="IMissionQueue"/> (T-019b3 requisito 1) con concorrenza configurabile
/// (<see cref="MissionQueueOptions"/>, predefinita 1): N cicli worker indipendenti, ognuno
/// prende-esegue-conferma una missione alla volta — mai la stessa missione su due worker
/// insieme, perche' <see cref="IMissionQueue.DequeueAsync"/> marca "in carico" nella stessa
/// transazione SQLite in cui la legge. Requisito 2 (<c>POST /missions</c> risponde subito):
/// <see cref="MissionService.CreateAsync"/> accoda e ritorna — l'esecuzione vera e propria,
/// fino a uno stato terminale del turno (<see cref="MissionRunner.RunToCompletionAsync"/>),
/// avviene qui, fuori dalla richiesta HTTP.
/// </summary>
public sealed class MissionQueueWorker : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly IMissionQueue _queue;
    private readonly Func<string, CancellationToken, Task> _run;
    private readonly AuditLedger? _audit;
    private readonly Func<TimeSpan, CancellationToken, Task> _backoffDelay;
    private readonly MissionQueueOptions _options;
    private readonly BackgroundErrorCounter _auditGaps;

    private readonly CapabilityEmergencyStop _stop;
    private readonly MissionService? _missions;

    public MissionQueueWorker(IMissionQueue queue, MissionRunner runner, MissionQueueOptions options, CapabilityEmergencyStop stop, MissionService? missions = null, AuditLedger? audit = null, BackgroundErrorCounter? auditGaps = null)
        : this(queue, (id, ct) => runner.RunToCompletionAsync(id, ct), options, stop, missions, audit, static (delay, ct) => Task.Delay(delay, ct), auditGaps)
    {
    }

    /// <summary>Test seam (InternalsVisibleTo): the run and the backoff delay are injectable so no test sleeps or needs a real runner.</summary>
    internal MissionQueueWorker(IMissionQueue queue, Func<string, CancellationToken, Task> run, MissionQueueOptions options, CapabilityEmergencyStop stop, MissionService? missions, AuditLedger? audit, Func<TimeSpan, CancellationToken, Task> backoffDelay, BackgroundErrorCounter? auditGaps = null)
    {
        _auditGaps = auditGaps ?? BackgroundErrors.AuditGaps;
        _queue = queue;
        _run = run;
        _options = options;
        _stop = stop;
        _missions = missions;
        _audit = audit;
        _backoffDelay = backoffDelay;
    }

    /// <summary>Capped exponential backoff after consecutive dequeue failures: 1 s, 2 s, 4 s, 8 s, 16 s, then 30 s.</summary>
    internal static TimeSpan BackoffFor(int consecutiveFailures)
    {
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 5);
        return TimeSpan.FromSeconds(Math.Min(MaxBackoff.TotalSeconds, Math.Pow(2, exponent)));
    }

    /// <summary>Audit of a worker-side failure under the <c>mission_queue.</c> action prefix. The audit write itself failing is swallowed (explicit gap):
    /// the loop must survive, and the failing queue/runner already shows in the host health.</summary>
    private void RecordError(string action, Exception ex, string? missionId)
    {
        try
        {
            _audit?.Write(
                actor: "assistant:mission-queue-worker",
                action: "mission_queue." + action,
                outcome: "error",
                reason: ex.GetType().Name + ": " + ex.Message,
                capability: "missions",
                autonomyMode: "mission",
                nodeId: missionId is null ? "" : $"mission:{missionId}");
        }
        catch (Exception)
        {
            // Deliberately ignored, see the summary. The gap stays visible as a count and a constant site id (STAB6).
            _auditGaps.Record("mission_queue.audit");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workerCount = Math.Max(1, _options.Concurrency);
        var workers = new Task[workerCount];
        for (var i = 0; i < workerCount; i++)
        {
            workers[i] = WorkerLoopAsync(stoppingToken);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        var dequeueFailures = 0;
        while (!ct.IsCancellationRequested)
        {
            // SECFIX1 (audit F2): while the emergency stop is engaged nothing is dequeued (so nothing is leased, reclaimed or run);
            // the items stay queued and polling picks them up again once the stop is lifted.
            if (_stop.IsActive)
            {
                try
                {
                    await Task.Delay(PollInterval, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            MissionQueueItem? item;
            try
            {
                item = await _queue.DequeueAsync(ct).ConfigureAwait(false);
                dequeueFailures = 0;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // QUALFIX1 (audit R1): a failing queue (SQLite BUSY, disk full) must not end the loop: a dead BackgroundService stops the host.
                // Audited, then capped exponential backoff (1 s .. 30 s); the counter resets on the first successful dequeue.
                dequeueFailures++;
                RecordError("dequeue_error", ex, missionId: null);
                try
                {
                    await _backoffDelay(BackoffFor(dequeueFailures), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            if (item is null)
            {
                try
                {
                    await Task.Delay(PollInterval, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            try
            {
                await _run(item.MissionId, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Difesa (stesso stile di PermissionSyncService, D7): RunToCompletionAsync
                // gestisce gia' i propri errori come stato Failed — qui solo per non far
                // cadere il worker su un'eccezione davvero imprevista fuori da quel percorso.
                // QUALFIX1 (T2): audited (a shutdown cancel is not an error); the item is still completed below.
                if (!ct.IsCancellationRequested)
                {
                    RecordError("run_error", ex, item.MissionId);
                }
            }

            // "conferma" (E-13): sempre eseguita, anche sull'annullamento del token di
            // spegnimento — CancellationToken.None perche' la conferma deve andare a
            // buon fine anche durante lo shutdown, altrimenti la voce resta "in carico"
            // e la si recupera solo con ReclaimLeasedAsync al prossimo avvio.
            // QUALFIX1 (R1): each step is isolated: a failing CompleteAsync is audited and neither skips the worktree release nor ends the loop
            // (the leased row is then reclaimed at the next start).
            try
            {
                await _queue.CompleteAsync(item.MissionId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                RecordError("complete_error", ex, item.MissionId);
            }

            if (_missions is not null)
            {
                try
                {
                    // T-061: missione terminata -> worktree isolato rimosso (branch conservato).
                    await _missions.ReleaseWorktreeIfTerminalAsync(item.MissionId, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    RecordError("release_worktree_error", ex, item.MissionId);
                }
            }
        }
    }
}
