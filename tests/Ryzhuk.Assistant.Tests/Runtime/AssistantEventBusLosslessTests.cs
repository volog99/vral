using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Runtime;

/// <summary>
/// QUALFIX1-fix1 F2: internal durable consumers (audit replication, permission sync) must never lose an event to the per-subscriber
/// bound that protects the SSE streams. A lossless subscriber is unbounded; a default (SSE) subscriber stays bounded.
/// </summary>
public sealed class AssistantEventBusLosslessTests
{
    private static EventEnvelope Make(AssistantEventBus bus, string subject) =>
        bus.BuildEnvelope("rz.assistant.status_changed", subject, new { n = subject }, ActorType.Owner, "owner", EventVisibility.Owner, EventRisk.Low, "corr-lossless");

    [Fact]
    public void Lossless_subscriber_that_does_not_drain_receives_all_5000_events_in_order()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.SubscribeLossless(out var reader);
        const int total = 5000;

        for (var i = 0; i < total; i++)
        {
            bus.Publish(Make(bus, i.ToString()));
        }

        var received = new List<string>(total);
        while (reader.TryRead(out var envelope)) received.Add(envelope.Subject);

        Assert.Equal(Enumerable.Range(0, total).Select(i => i.ToString()), received);
        Assert.Equal(0, bus.DroppedEventCount);
    }

    [Fact]
    public void Default_sse_subscriber_beside_a_lossless_one_stays_bounded_and_only_its_drops_are_counted()
    {
        var bus = new AssistantEventBus();
        using var sse = bus.Subscribe(out var sseReader);
        using var internalSubscriber = bus.SubscribeLossless(out var internalReader);
        const int total = 5000;

        for (var i = 0; i < total; i++)
        {
            bus.Publish(Make(bus, i.ToString()));
        }

        var sseCount = 0;
        while (sseReader.TryRead(out _)) sseCount++;
        var internalCount = 0;
        while (internalReader.TryRead(out _)) internalCount++;

        Assert.Equal(AssistantEventBus.SubscriberQueueCapacity, sseCount);
        Assert.Equal(total, internalCount);
        Assert.Equal(total - AssistantEventBus.SubscriberQueueCapacity, bus.DroppedEventCount);
    }

    [Fact]
    public async Task Disposed_lossless_subscription_completes_the_reader()
    {
        var bus = new AssistantEventBus();
        var subscription = bus.SubscribeLossless(out var reader);
        subscription.Dispose();

        Assert.False(await reader.WaitToReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Concurrent_publishers_lose_nothing_for_a_lossless_subscriber()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.SubscribeLossless(out var reader);
        const int perPublisher = 2000;
        const int publishers = 4;

        await Task.WhenAll(Enumerable.Range(0, publishers).Select(p => Task.Run(() =>
        {
            for (var i = 0; i < perPublisher; i++) bus.Publish(Make(bus, $"{p}-{i}"));
        }))).WaitAsync(TimeSpan.FromSeconds(30));

        var count = 0;
        while (reader.TryRead(out _)) count++;
        Assert.Equal(publishers * perPublisher, count);
    }
}
