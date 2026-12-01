using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>Result of <see cref="HealthReportCache.GetAsync"/>: the report, or (rate limited) how long to wait before refreshing again.</summary>
public sealed record HealthCacheResult(HealthReport? Report, int RetryAfterSeconds)
{
    public bool RateLimited => Report is null;
}

/// <summary>
/// Keeps the probes from being hammered by <c>GET /health</c>: a report is served for <see cref="Ttl"/> without running them
/// again, and an explicit refresh may start a new run at most once per <see cref="MinRefreshInterval"/>, counted from the
/// moment the previous run STARTED (so a refresh whose caller disconnects cannot be repeated to restart the probes).
/// A run is one shared in-flight task that does not depend on any caller's cancellation token: concurrent callers await it.
/// </summary>
public sealed class HealthReportCache
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(10);

    private readonly IHealthDoctor _doctor;
    private readonly TimeProvider _clock;
    private readonly object _sync = new();
    private HealthReport? _cached;
    private DateTimeOffset _cachedAt;
    private DateTimeOffset? _lastRunStartedAt;
    private Task<HealthReport>? _inFlight;

    public HealthReportCache(IHealthDoctor doctor, TimeProvider clock)
    {
        _doctor = doctor ?? throw new ArgumentNullException(nameof(doctor));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <param name="refresh">Bypass the cached report. Refused (rate limited) when a run started less than <see cref="MinRefreshInterval"/> ago.</param>
    /// <param name="cancellationToken">Only stops this caller from waiting; the shared run itself always completes (it is bounded by the doctor's own timeouts).</param>
    public async Task<HealthCacheResult> GetAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<HealthReport> run;
        lock (_sync)
        {
            var now = _clock.GetUtcNow();
            if (!refresh && _cached is not null)
            {
                var age = now - _cachedAt;
                // A clock that went backwards makes the age negative: the cache is then treated as stale.
                if (age >= TimeSpan.Zero && age < Ttl)
                {
                    return new HealthCacheResult(_cached, 0);
                }
            }

            if (_inFlight is { } running)
            {
                run = running;
            }
            else
            {
                if (refresh && _lastRunStartedAt is { } last)
                {
                    var sinceStart = now - last;
                    if (sinceStart >= TimeSpan.Zero && sinceStart < MinRefreshInterval)
                    {
                        return new HealthCacheResult(null, (int)Math.Ceiling((MinRefreshInterval - sinceStart).TotalSeconds));
                    }
                }

                _lastRunStartedAt = now;
                run = _inFlight = Task.Run(RunAndStoreAsync, CancellationToken.None);
            }
        }

        return new HealthCacheResult(await run.WaitAsync(cancellationToken).ConfigureAwait(false), 0);
    }

    private async Task<HealthReport> RunAndStoreAsync()
    {
        try
        {
            var report = await _doctor.RunAsync(CancellationToken.None).ConfigureAwait(false);
            lock (_sync)
            {
                _cached = report;
                _cachedAt = _clock.GetUtcNow();
            }

            return report;
        }
        finally
        {
            lock (_sync)
            {
                _inFlight = null;
            }
        }
    }
}
