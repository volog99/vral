using Ryzhuk.Assistant.Api;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>QUALFIX1-S3 (R5): the /events stream cap is atomic (claim before the side effect) and a released slot is reusable.</summary>
public sealed class EventStreamLimiterTests
{
    [Fact]
    public void Acquire_stops_at_the_cap_and_release_frees_a_slot()
    {
        var limiter = new EventStreamLimiter(new EventStreamOptions { MaxConcurrentStreams = 2 });

        Assert.True(limiter.TryAcquire());
        Assert.True(limiter.TryAcquire());
        Assert.False(limiter.TryAcquire());
        Assert.Equal(2, limiter.Active);

        limiter.Release();
        Assert.True(limiter.TryAcquire());
        Assert.False(limiter.TryAcquire());
    }

    [Fact]
    public async Task Concurrent_acquires_never_exceed_the_production_cap()
    {
        var limiter = new EventStreamLimiter(new EventStreamOptions());
        var granted = 0;
        using var gate = new ManualResetEventSlim(false);

        var callers = Enumerable.Range(0, 64).Select(_ => Task.Run(() =>
        {
            gate.Wait();
            if (limiter.TryAcquire()) Interlocked.Increment(ref granted);
        })).ToArray();

        gate.Set();
        await Task.WhenAll(callers);

        Assert.Equal(16, granted);
        Assert.Equal(16, limiter.Active);
    }

    [Fact]
    public void Release_never_drives_the_counter_below_zero()
    {
        var limiter = new EventStreamLimiter(new EventStreamOptions { MaxConcurrentStreams = 1 });
        limiter.Release();
        Assert.Equal(0, limiter.Active);
        Assert.True(limiter.TryAcquire());
        Assert.False(limiter.TryAcquire());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_cap_is_rejected(int cap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EventStreamLimiter(new EventStreamOptions { MaxConcurrentStreams = cap }));
    }
}
