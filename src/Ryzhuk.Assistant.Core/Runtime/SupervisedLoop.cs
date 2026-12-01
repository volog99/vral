namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// QUALFIX1-S4 (audit R3/R13): runs a long-lived background loop body and restarts it when it throws, so one unexpected
/// exception cannot end a loop silently (a fire-and-forget <c>Task.Run</c> would swallow it and the feature would stay dead
/// until the process restarts). Restarts wait a capped exponential backoff (1 s, 2 s, 4 s, 8 s, 16 s, then 30 s, the same
/// curve as the mission queue worker). The failure counter resets after a run that lasted at least <see cref="MaxBackoff"/>.
/// A body that returns normally ends the loop; cancellation of the supplied token ends it without a restart.
/// </summary>
public static class SupervisedLoop
{
    /// <summary>Upper bound of the restart delay, and the run length that counts as healthy (resets the failure counter).</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>Delay before restart number <paramref name="consecutiveFailures"/>: 1 s, 2 s, 4 s, 8 s, 16 s, then 30 s.</summary>
    public static TimeSpan BackoffFor(int consecutiveFailures)
    {
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 5);
        return TimeSpan.FromSeconds(Math.Min(MaxBackoff.TotalSeconds, Math.Pow(2, exponent)));
    }

    /// <param name="name">Loop name handed to <paramref name="onError"/>; never put secrets in it.</param>
    /// <param name="onError">Called with each unexpected exception (log or audit it; it must not expose secrets). A throwing callback is ignored.</param>
    /// <param name="time">Clock used to measure how long a run lasted; defaults to the system clock.</param>
    /// <param name="delay">Backoff delay seam (tests); defaults to <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> on <paramref name="time"/>.</param>
    public static async Task RunAsync(
        string name,
        Func<CancellationToken, Task> body,
        Action<string, Exception>? onError,
        CancellationToken ct,
        TimeProvider? time = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        time ??= TimeProvider.System;
        delay ??= (span, token) => Task.Delay(span, time, token);
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            var started = time.GetTimestamp();
            try
            {
                await body(ct).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (time.GetElapsedTime(started) >= MaxBackoff)
                {
                    failures = 0;
                }

                failures++;
                try
                {
                    onError?.Invoke(name, ex);
                }
                catch (Exception)
                {
                    // A broken reporter must not end the loop it reports on.
                }
            }

            try
            {
                await delay(BackoffFor(failures), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
