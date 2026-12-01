using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Ticks the pending change queue every 30 s (and once at start, so changes that came due while the host was down apply on restart).</summary>
public sealed class PendingChangeTicker : BackgroundService
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(30);

    private readonly IPendingChangeQueue _queue;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;

    public PendingChangeTicker(IPendingChangeQueue queue, TimeProvider time)
        : this(queue, time, DefaultInterval)
    {
    }

    internal PendingChangeTicker(IPendingChangeQueue queue, TimeProvider time, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        _queue = queue;
        _time = time;
        _interval = interval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            do
            {
                await TickOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task TickOnceAsync(CancellationToken ct)
    {
        try
        {
            await _queue.TickAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A fault of one tick (store unavailable) must not stop the loop: the next period retries, and nothing was applied.
        }
    }
}
