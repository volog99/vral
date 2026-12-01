using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Health;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK D1: the report cache — TTL, refresh rate limit counted from the start of a run, one shared in-flight run.</summary>
public sealed class HealthReportCacheTests
{
    [Fact]
    public async Task A_cancelled_refresh_still_counts_for_the_rate_limit_and_the_probes_run_once()
    {
        var doctor = new GatedDoctor();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        var cache = new HealthReportCache(doctor, clock);
        using var cts = new CancellationTokenSource();

        var first = cache.GetAsync(refresh: true, cts.Token);
        await doctor.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // The shared run is not tied to the cancelled caller: let it finish, then ask for another refresh inside the window.
        doctor.Release.SetResult();
        var joined = await cache.GetAsync(refresh: false);
        Assert.NotNull(joined.Report);
        clock.Advance(TimeSpan.FromSeconds(3));
        var again = await cache.GetAsync(refresh: true);

        Assert.True(again.RateLimited);
        Assert.Equal(7, again.RetryAfterSeconds);
        Assert.Equal(1, doctor.Calls);
    }

    [Fact]
    public async Task Concurrent_callers_share_a_single_run()
    {
        var doctor = new GatedDoctor();
        var cache = new HealthReportCache(doctor, new HealthTestSupport.MutableClock(HealthTestSupport.Now));

        var a = cache.GetAsync(refresh: false);
        await doctor.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var b = cache.GetAsync(refresh: true);
        var c = cache.GetAsync(refresh: false);
        doctor.Release.SetResult();
        var results = await Task.WhenAll(a, b, c);

        Assert.All(results, r => Assert.NotNull(r.Report));
        Assert.Equal(1, doctor.Calls);
    }

    [Fact]
    public async Task The_report_is_served_for_thirty_seconds_and_refresh_is_limited_to_one_run_per_ten()
    {
        var doctor = new GatedDoctor();
        doctor.Release.SetResult();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        var cache = new HealthReportCache(doctor, clock);

        await cache.GetAsync(refresh: false);
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.True((await cache.GetAsync(refresh: true)).RateLimited);
        Assert.False((await cache.GetAsync(refresh: false)).RateLimited);
        Assert.Equal(1, doctor.Calls);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False((await cache.GetAsync(refresh: true)).RateLimited);
        Assert.Equal(2, doctor.Calls);

        clock.Advance(TimeSpan.FromSeconds(31));
        await cache.GetAsync(refresh: false);
        Assert.Equal(3, doctor.Calls);
    }

    [Fact]
    public async Task A_failed_run_clears_the_in_flight_run_and_leaves_the_cache_empty()
    {
        var doctor = new FlakyDoctor();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        var cache = new HealthReportCache(doctor, clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync(refresh: false));

        // Nothing was cached: a plain read starts a new run instead of being served an old or empty report.
        var next = await cache.GetAsync(refresh: false);
        Assert.NotNull(next.Report);
        Assert.Equal(2, doctor.Calls);
    }

    [Fact]
    public async Task A_failed_refresh_still_counts_for_the_rate_limit_and_the_next_one_starts_a_new_run()
    {
        var doctor = new FlakyDoctor();
        var clock = new HealthTestSupport.MutableClock(HealthTestSupport.Now);
        var cache = new HealthReportCache(doctor, clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync(refresh: true));
        clock.Advance(TimeSpan.FromSeconds(4));
        var limited = await cache.GetAsync(refresh: true);
        Assert.True(limited.RateLimited);
        Assert.Equal(6, limited.RetryAfterSeconds);
        Assert.Equal(1, doctor.Calls);

        clock.Advance(TimeSpan.FromSeconds(7));
        var retried = await cache.GetAsync(refresh: true);
        Assert.NotNull(retried.Report);
        Assert.Equal(2, doctor.Calls);
    }

    private sealed class FlakyDoctor : IHealthDoctor
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<HealthReport> RunAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                throw new InvalidOperationException("probe exploded");
            }

            return Task.FromResult(new HealthReport(HealthTestSupport.Now, HealthStatus.Ok, [new HealthCheckResult("data_dir", "Cartella dati", HealthStatus.Ok, "ok")]));
        }
    }

    private sealed class GatedDoctor : IHealthDoctor
    {
        private int _calls;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        public async Task<HealthReport> RunAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            Started.TrySetResult();
            await Release.Task;
            return new HealthReport(HealthTestSupport.Now, HealthStatus.Ok, [new HealthCheckResult("data_dir", "Cartella dati", HealthStatus.Ok, "ok")]);
        }
    }
}
