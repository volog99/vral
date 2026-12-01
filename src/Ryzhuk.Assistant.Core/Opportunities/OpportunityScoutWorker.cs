using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Research;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>The analysis step of one completed run; <see cref="OpportunityScoutAnalyzer"/> is the only production implementation.</summary>
public interface IScoutAnalyzer
{
    Task<ScoutResult> AnalyzeAsync(string runId, string category, CancellationToken ct);
}

/// <summary>
/// TASK-045e-b2: every 30 s (a) settles the pending scout jobs (a completed run is analysed once; a failed, cancelled, unknown or
/// 3-hour-old one is abandoned; a model that is down or a report that is not ready keeps the job for the next tick) and (b) starts the weekly
/// batch when it is due. State lives in SQLite, so a restart resumes where it stopped. The weekly slot is claimed with a compare-and-set on
/// <c>last_batch_at</c> BEFORE the batch starts, so concurrent ticks start one batch, and a refused batch waits for the next slot instead of
/// retrying every tick. Analysis uses only local data and the local model, but an engaged emergency stop pauses the whole tick; the weekly
/// start re-checks <c>research.web</c> inside <see cref="OpportunityScoutService.StartBatch"/>. One failing job never stops the others or the
/// loop; failures are audited and logged by exception type only (a message may hold page text).
/// </summary>
public sealed class OpportunityScoutWorker(
    OpportunityScoutService service,
    IScoutAnalyzer analyzer,
    ResearchRunner research,
    OpportunityStore store,
    AuditLedger audit,
    TimeProvider time,
    ILogger<OpportunityScoutWorker>? logger = null) : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan JobTimeout = TimeSpan.FromHours(3);

    private const string JobAuditAction = "opportunity.scout_job";
    private const int MaxFailures = 3;

    private readonly ILogger<OpportunityScoutWorker> _logger = logger ?? NullLogger<OpportunityScoutWorker>.Instance;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _failures = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not run the first (possibly slow) tick inside the host start-up call.
        await Task.Yield();
        using var timer = new PeriodicTimer(TickInterval, time);
        try
        {
            do
            {
                try
                {
                    await RunOnce(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning("Scout tick failed ({ErrorType}).", ex.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    /// <summary>One tick; public so a test can drive it without the timer. Cancellation propagates, any other failure of one job is contained.</summary>
    public async Task RunOnce(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (service.EmergencyStopActive)
        {
            return;
        }

        foreach (var job in store.ListPendingScoutJobs())
        {
            ct.ThrowIfCancellationRequested();

            // Re-checked per job: the stop can be engaged while an earlier job of this tick was running.
            if (service.EmergencyStopActive)
            {
                return;
            }

            try
            {
                await ProcessAsync(job, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail(job, ex);
            }
        }

        StartWeeklyIfDue(ct);
    }

    private async Task ProcessAsync(ScoutJob job, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var expired = OpportunityScoutService.ParseStamp(job.CreatedAt) is not { } created || now - created > JobTimeout;
        var run = research.Get(job.RunId);
        if (run is null)
        {
            Abandon(job, "run_missing");
        }
        else if (run.Status == ResearchStatus.Completed)
        {
            var result = await analyzer.AnalyzeAsync(job.RunId, job.Category, ct).ConfigureAwait(false);
            if (ScoutOutcomes.IsRetryLater(result.Outcome))
            {
                if (expired)
                {
                    Abandon(job, "timeout");
                }

                return;
            }

            store.SetScoutJobState(job.RunId, ScoutJobStates.Analysed, result.Outcome);
            _failures.TryRemove(job.RunId, out _);
        }
        else if (run.Status is ResearchStatus.Failed or ResearchStatus.Cancelled)
        {
            Abandon(job, "run_" + run.Status);
        }
        else if (expired)
        {
            research.RequestCancel(job.RunId);
            Abandon(job, "timeout");
        }
    }

    /// <summary>Audit first, then settle: a failing audit leaves the job pending (retried), never silently dropped.</summary>
    private void Abandon(ScoutJob job, string reason)
    {
        audit.Write(actor: OpportunityScoutAnalyzer.Actor, action: JobAuditAction, outcome: "abandoned", reason: reason, detail: Detail(job));
        store.SetScoutJobState(job.RunId, ScoutJobStates.Abandoned, reason);
        _failures.TryRemove(job.RunId, out _);
    }

    private void Fail(ScoutJob job, Exception ex)
    {
        _logger.LogWarning("Scout job failed ({ErrorType}).", ex.GetType().Name);
        try
        {
            audit.Write(actor: OpportunityScoutAnalyzer.Actor, action: JobAuditAction, outcome: "fail", detail: $"{Detail(job)} type={ex.GetType().Name}");
            if (_failures.AddOrUpdate(job.RunId, 1, (_, n) => n + 1) >= MaxFailures)
            {
                Abandon(job, "error");
            }
        }
        catch (Exception audited) when (audited is not OperationCanceledException)
        {
            // The ledger is down too: the job stays pending and the next tick retries; the log line above is the only trace.
        }
    }

    private void StartWeeklyIfDue(CancellationToken ct)
    {
        if (!service.IsWebAllowed() || store.ListPendingScoutJobs().Count > 0)
        {
            return;
        }

        var now = time.GetUtcNow();
        var raw = store.GetScoutMeta(OpportunityScoutService.LastBatchKey);
        if (OpportunityScoutService.ParseStamp(raw) is { } last && now - last < OpportunityScoutService.Interval)
        {
            return;
        }

        // Claim the slot first (compare-and-set on the value just read): one winner, and a refused start waits for the next slot.
        if (!store.TryAdvanceScoutMeta(OpportunityScoutService.LastBatchKey, raw, OpportunityScoutService.Stamp(now)))
        {
            return;
        }

        try
        {
            service.StartBatch("weekly", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Weekly scout batch not started ({ErrorType}).", ex.GetType().Name);
        }
    }

    private static string Detail(ScoutJob job) => $"run={(job.RunId.Length > 12 ? job.RunId[..12] : job.RunId)} category={job.Category}";
}
