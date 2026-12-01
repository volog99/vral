using System.Diagnostics;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Runtime;

/// <summary>
/// QUALFIX1-S3 (R4): the per-subscriber queue is bounded (1024, drop-oldest) so a stalled SSE client or consumer cannot
/// grow memory without limit, Publish never blocks, and a draining consumer still sees every event in order.
/// </summary>
public sealed class AssistantEventBusBoundsTests
{
    private static EventEnvelope Make(AssistantEventBus bus, string subject, EventVisibility visibility = EventVisibility.Owner) =>
        bus.BuildEnvelope("rz.assistant.status_changed", subject, new { n = subject }, ActorType.Owner, "owner", visibility, EventRisk.Low, "corr-bounds");

    [Fact]
    public void Default_subscriber_queue_bound_is_1024()
    {
        Assert.Equal(1024, AssistantEventBus.SubscriberQueueCapacity);
    }

    [Fact]
    public void Stalled_subscriber_queue_stays_at_the_bound_and_drops_are_counted_without_blocking_publish()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.Subscribe(out var reader);
        const int total = 100_000;

        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < total; i++)
        {
            bus.Publish(Make(bus, i.ToString()));
        }

        stopwatch.Stop();

        var queued = 0;
        string? first = null;
        string? last = null;
        while (reader.TryRead(out var envelope))
        {
            first ??= envelope.Subject;
            last = envelope.Subject;
            queued++;
        }

        Assert.Equal(AssistantEventBus.SubscriberQueueCapacity, queued);
        Assert.Equal((total - AssistantEventBus.SubscriberQueueCapacity).ToString(), first);
        Assert.Equal((total - 1).ToString(), last);
        Assert.Equal(total - AssistantEventBus.SubscriberQueueCapacity, bus.DroppedEventCount);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Publish blocked: {stopwatch.Elapsed}");
    }

    [Fact]
    public void Publishing_below_the_bound_drops_nothing()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.Subscribe(out var reader);

        for (var i = 0; i < AssistantEventBus.SubscriberQueueCapacity; i++)
        {
            bus.Publish(Make(bus, i.ToString()));
        }

        Assert.Equal(0, bus.DroppedEventCount);
        var queued = 0;
        while (reader.TryRead(out _)) queued++;
        Assert.Equal(AssistantEventBus.SubscriberQueueCapacity, queued);
    }

    [Fact]
    public void Drops_are_counted_per_bus_across_stalled_subscribers()
    {
        var bus = new AssistantEventBus();
        using var a = bus.Subscribe(out _);
        using var b = bus.Subscribe(out _);
        var extra = 10;

        for (var i = 0; i < AssistantEventBus.SubscriberQueueCapacity + extra; i++)
        {
            bus.Publish(Make(bus, i.ToString()));
        }

        Assert.Equal(2 * extra, bus.DroppedEventCount);
    }

    [Fact]
    public async Task Draining_consumer_receives_5000_events_in_order_while_publishing_concurrently()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.Subscribe(out var reader);
        const int total = 5000;

        var consumed = 0;
        var consumer = Task.Run(async () =>
        {
            var seen = new List<string>(total);
            while (seen.Count < total && await reader.WaitToReadAsync())
            {
                while (reader.TryRead(out var envelope)) seen.Add(envelope.Subject);
                Volatile.Write(ref consumed, seen.Count);
            }

            return seen;
        });

        var producer = Task.Run(() =>
        {
            for (var i = 0; i < total; i++)
            {
                // Explicit gate instead of timing: stay at most half a queue ahead of the draining consumer, so the test
                // is about delivery and order under concurrency and cannot flake on a descheduled consumer thread.
                var spin = new SpinWait();
                while (i - Volatile.Read(ref consumed) >= AssistantEventBus.SubscriberQueueCapacity / 2) spin.SpinOnce();
                bus.Publish(Make(bus, i.ToString()));
            }
        });

        await producer.WaitAsync(TimeSpan.FromSeconds(30));
        var received = await consumer.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Enumerable.Range(0, total).Select(i => i.ToString()), received);
        Assert.Equal(0, bus.DroppedEventCount);
    }

    [Fact]
    public async Task Disposed_subscription_completes_the_reader()
    {
        var bus = new AssistantEventBus();
        var subscription = bus.Subscribe(out var reader);
        subscription.Dispose();

        Assert.False(await reader.WaitToReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
