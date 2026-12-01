using Ryzhuk.Assistant.Core.Diagnostics;

namespace Ryzhuk.Assistant.Tests.Diagnostics;

/// <summary>STAB6-S1: every swallowed background error leaves a trace made of codes only (a count, a time and a constant site id).</summary>
public sealed class BackgroundErrorCounterTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Record_IsThreadSafe()
    {
        var counter = new BackgroundErrorCounter();
        const int Threads = 8;
        const int PerThread = 1000;
        var failures = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        using var start = new ManualResetEventSlim(false);
        var workers = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                start.Wait();
                for (var i = 0; i < PerThread; i++)
                {
                    counter.Record("test.site" + t);
                }
            }
            catch (Exception ex)
            {
                failures.Add(ex);
            }
        })).ToList();

        workers.ForEach(w => w.Start());
        start.Set();
        workers.ForEach(w => w.Join());

        Assert.Empty(failures);
        var snapshot = counter.Snapshot();
        Assert.Equal(Threads * PerThread, snapshot.Count);
        Assert.NotNull(snapshot.LastSite);
        Assert.StartsWith("test.site", snapshot.LastSite, StringComparison.Ordinal);
        Assert.NotNull(snapshot.LastAt);
    }

    [Fact]
    public void Snapshot_OfAFreshCounter_IsEmpty()
    {
        var snapshot = new BackgroundErrorCounter().Snapshot();

        Assert.Equal(0, snapshot.Count);
        Assert.Null(snapshot.LastAt);
        Assert.Null(snapshot.LastSite);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("System.IO.IOException: SECRET-xyz")]
    [InlineData("UPPER.case")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("new\nline")]
    [InlineData("nul\0byte")]
    public void Record_RejectsFreeText(string? site)
    {
        var counter = new BackgroundErrorCounter();

        counter.Record(site!);

        var snapshot = counter.Snapshot();
        Assert.Equal(1, snapshot.Count);
        Assert.Equal("invalid_site", snapshot.LastSite);
    }

    [Fact]
    public void Record_RejectsASiteLongerThan64_AndAcceptsExactly64()
    {
        var counter = new BackgroundErrorCounter();

        counter.Record(new string('a', 65));
        Assert.Equal("invalid_site", counter.Snapshot().LastSite);

        var ok = new string('a', 64);
        counter.Record(ok);
        Assert.Equal(ok, counter.Snapshot().LastSite);
        Assert.Equal(2, counter.Snapshot().Count);
    }

    [Fact]
    public void Record_AcceptsAConstantSiteCode()
    {
        var counter = new BackgroundErrorCounter();

        counter.Record("audit_replication.send_loop");

        Assert.Equal("audit_replication.send_loop", counter.Snapshot().LastSite);
    }

    [Fact]
    public void Snapshot_UsesTimeProvider()
    {
        var now = new DateTimeOffset(2026, 11, 27, 10, 30, 0, TimeSpan.Zero);
        var counter = new BackgroundErrorCounter(new FixedClock(now));

        counter.Record("test.site");

        Assert.Equal(now, counter.Snapshot().LastAt);
    }

    [Fact]
    public void ProcessInstances_AreDistinct_AndStartUsable()
    {
        Assert.NotSame(BackgroundErrors.AuditGaps, BackgroundErrors.SendLoops);
        Assert.NotNull(BackgroundErrors.AuditGaps.Snapshot());
        Assert.NotNull(BackgroundErrors.SendLoops.Snapshot());
    }
}
