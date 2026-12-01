using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Core.Budget;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>
/// COORD6B: the coordinator loop. <see cref="CoordinatorReconciler.RecoverAsync"/> settles open steps first (retried every period until it succeeds, and
/// only then are runs ticked); every period each active run gets one <see cref="CoordinatorReconciler.TickAsync"/>. One sequential loop: recovery and
/// ticks never overlap and the ticks of one run are serialized. The owner's coordinator limits are read before each tick: unreadable
/// limits (<see cref="UsageGuard.GetCoordinatorLimits"/>) assign nothing and are journaled once per run as <c>settings_unreadable</c>.
/// A failure is logged with the run id and the exception type name only: never the message, which may carry provider text or paths.
/// </summary>
public sealed class CoordinatorHostedService(CoordinatorReconciler reconciler, CoordinatorStore store, UsageGuard usage, CoordinatorJournal journal, TimeProvider time, ILogger<CoordinatorHostedService> log) : BackgroundService
{
    internal static readonly TimeSpan TickPeriod = TimeSpan.FromSeconds(5);
    internal const int MaxRunsPerPeriod = 50;

    private readonly HashSet<string> _unreadableNoted = [];

    /// <summary>Id of the last run of the previous batch (newest-first order): the next period resumes after it, so with more than <see cref="MaxRunsPerPeriod"/> active runs none starves. Null starts from the newest.</summary>
    private string? _cursor;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickPeriod, time);
        var recovered = false;
        try
        {
            while (true)
            {
                if (!recovered)
                {
                    recovered = await TryRecoverAsync(stoppingToken).ConfigureAwait(false);
                }

                if (recovered)
                {
                    await TickPassAsync(stoppingToken).ConfigureAwait(false);
                }

                if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown: a step left open is settled by the next RecoverAsync.
        }
    }

    private async Task<bool> TryRecoverAsync(CancellationToken ct)
    {
        try
        {
            await reconciler.RecoverAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Also a cancellation the runner raised on its own (a step timeout): only the stopping token ends the host.
            log.LogError("Coordinator recovery failed ({ExceptionType}); no run is ticked until it succeeds.", ex.GetType().Name);
            return false;
        }
    }

    private async Task TickPassAsync(CancellationToken ct)
    {
        IReadOnlyList<CoordinatorRun> runs;
        try
        {
            runs = NextBatch();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            log.LogError("Coordinator could not list the active runs ({ExceptionType}).", ex.GetType().Name);
            return;
        }

        // A short batch is the end of the list: the next period wraps around to the newest runs.
        _cursor = runs.Count >= MaxRunsPerPeriod ? runs[^1].Id : null;
        foreach (var run in runs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!LimitsReadable(run.Id))
                {
                    continue;
                }

                await reconciler.TickAsync(run.Id, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.LogError("Coordinator tick failed for run {RunId} ({ExceptionType}).", run.Id, ex.GetType().Name);
            }
        }
    }

    private IReadOnlyList<CoordinatorRun> NextBatch()
    {
        if (_cursor is { } after)
        {
            var next = store.ListRunsAfter(RunStates.Active, after, MaxRunsPerPeriod);
            if (next.Count > 0)
            {
                return next;
            }
        }

        return store.ListRuns(RunStates.Active, MaxRunsPerPeriod);
    }

    /// <summary>Fail closed: unreadable limits mean no assignment. The first unreadable read of a run is journaled; it is noted again only after the limits were readable in between.</summary>
    private bool LimitsReadable(string runId)
    {
        if (usage.GetCoordinatorLimits().Readable)
        {
            _unreadableNoted.Remove(runId);
            return true;
        }

        if (_unreadableNoted.Add(runId))
        {
            journal.Append(runId, null, JournalEvents.SettingsUnreadable, new JournalData());
        }

        return false;
    }
}
