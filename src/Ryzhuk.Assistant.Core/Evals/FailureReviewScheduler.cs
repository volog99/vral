using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>OBS1d: every <see cref="CheckInterval"/> (first check one interval after start) checks whether the weekly failure review is due and runs it. Never throws: a failed review waits for the next check.</summary>
public sealed class FailureReviewScheduler(FailureReviewService review) : BackgroundService
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The first check comes one interval after start-up, so a start (or a test host) never calls the local model by itself.
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await review.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The next check tries again; the review audits its own outcome.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }
}
