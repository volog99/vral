using Microsoft.Extensions.Hosting;

namespace Ryzhuk.Assistant.Core.Retention;

/// <summary>
/// Applies the effective retention configuration at startup and then every <see cref="DefaultInterval"/> (TASK-031). The run
/// itself (<see cref="RetentionCenter.RunAutomatic"/>) is skipped while the emergency stop is active and never throws; this
/// loop adds a last guard so that nothing can stop the host. Clock and interval are injectable for tests.
/// </summary>
public sealed class RetentionService : BackgroundService
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(6);

    private readonly RetentionCenter _center;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;

    public RetentionService(RetentionCenter center, TimeProvider? time = null, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(center);
        var period = interval ?? DefaultInterval;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero, nameof(interval));
        _center = center;
        _time = time ?? TimeProvider.System;
        _interval = period;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not run the first (possibly slow) application inside the host start-up call.
        await Task.Yield();
        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            do
            {
                RunOnce();
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    /// <summary>One application; public so a test can drive it without waiting for the timer.</summary>
    public void RunOnce()
    {
        try
        {
            _center.RunAutomatic();
        }
        catch (Exception)
        {
            // RunAutomatic already contains and audits its failures; this only protects the host from a bug in it.
        }
    }
}
