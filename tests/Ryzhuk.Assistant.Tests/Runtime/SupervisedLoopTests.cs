using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests.Runtime;

/// <summary>QUALFIX1-S4 (audit R3/R13): a background loop body that throws is restarted after a capped exponential backoff.</summary>
public sealed class SupervisedLoopTests
{
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    [Fact]
    public void ProductionDefaults_BackoffStartsAtOneSecond_AndIsCappedAtThirtySeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), SupervisedLoop.BackoffFor(1));
        Assert.Equal([1d, 2, 4, 8, 16, 30, 30, 30], Enumerable.Range(1, 8).Select(i => SupervisedLoop.BackoffFor(i).TotalSeconds));
        Assert.Equal(TimeSpan.FromSeconds(30), SupervisedLoop.MaxBackoff);
        Assert.Equal(TimeSpan.FromSeconds(30), SupervisedLoop.BackoffFor(int.MaxValue));
        Assert.Equal(TimeSpan.FromSeconds(1), SupervisedLoop.BackoffFor(0));
    }

    [Fact]
    public async Task ThrowingBody_IsRestartedAfterBackoff_UsingTheDelaySeam()
    {
        using var cts = new CancellationTokenSource();
        var runs = 0;
        var delays = new List<TimeSpan>();
        var errors = new List<(string Name, Type Type)>();

        await SupervisedLoop.RunAsync(
            "unit",
            _ =>
            {
                runs++;
                if (runs == 4)
                {
                    cts.Cancel();
                    return Task.CompletedTask;
                }

                throw new InvalidOperationException("boom");
            },
            (name, ex) => errors.Add((name, ex.GetType())),
            cts.Token,
            delay: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        Assert.Equal(4, runs);
        Assert.Equal([1d, 2, 4], delays.Select(d => d.TotalSeconds));
        Assert.Equal(3, errors.Count);
        Assert.All(errors, e => Assert.Equal(("unit", typeof(InvalidOperationException)), e));
    }

    [Fact]
    public async Task Cancellation_EndsPromptly_WithoutRestart()
    {
        using var cts = new CancellationTokenSource();
        var runs = 0;
        var delays = 0;

        await SupervisedLoop.RunAsync(
            "unit",
            async ct =>
            {
                runs++;
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
            },
            null,
            cts.Token,
            delay: (_, _) =>
            {
                delays++;
                return Task.CompletedTask;
            });

        Assert.Equal(1, runs);
        Assert.Equal(0, delays);
    }

    [Fact]
    public async Task CancellationDuringBackoff_EndsWithoutRestart()
    {
        using var cts = new CancellationTokenSource();
        var runs = 0;

        await SupervisedLoop.RunAsync(
            "unit",
            _ =>
            {
                runs++;
                throw new IOException("x");
            },
            null,
            cts.Token,
            delay: (_, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task BodyThatReturnsNormally_EndsTheLoop()
    {
        var runs = 0;

        await SupervisedLoop.RunAsync("unit", _ => { runs++; return Task.CompletedTask; }, null, CancellationToken.None);

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task OnErrorThatThrows_DoesNotEndTheLoop()
    {
        using var cts = new CancellationTokenSource();
        var runs = 0;

        await SupervisedLoop.RunAsync(
            "unit",
            _ =>
            {
                if (++runs == 3)
                {
                    cts.Cancel();
                    return Task.CompletedTask;
                }

                throw new InvalidOperationException("boom");
            },
            (_, _) => throw new InvalidOperationException("reporter is broken"),
            cts.Token,
            delay: (_, _) => Task.CompletedTask);

        Assert.Equal(3, runs);
    }

    [Fact]
    public async Task LongRun_ResetsTheBackoff_ShortRunsKeepGrowing()
    {
        using var cts = new CancellationTokenSource();
        var clock = new ManualClock();
        var runs = 0;
        var delays = new List<double>();

        await SupervisedLoop.RunAsync(
            "unit",
            _ =>
            {
                runs++;
                switch (runs)
                {
                    case 3:
                        clock.Advance(SupervisedLoop.MaxBackoff); // ran for the full cap before failing: healthy, reset
                        break;
                    case 6:
                        cts.Cancel();
                        return Task.CompletedTask;
                }

                throw new InvalidOperationException("boom");
            },
            null,
            cts.Token,
            time: clock,
            delay: (d, _) =>
            {
                delays.Add(d.TotalSeconds);
                return Task.CompletedTask;
            });

        Assert.Equal([1d, 2, 1, 2, 4], delays);
    }
}
