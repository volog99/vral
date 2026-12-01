using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>The sequence watermark the SSE snapshots use to tell an event the snapshot already covers from a newer one.</summary>
public sealed class EventBusSequenceTests
{
    private static EventEnvelope Build(AssistantEventBus bus) =>
        bus.BuildEnvelope("test.event", "subject", new { }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "corr");

    [Fact]
    public void Watermark_taken_before_a_build_orders_the_envelopes_around_it()
    {
        var bus = new AssistantEventBus();
        var before = Build(bus);
        var watermark = bus.CurrentSequence;
        var after = Build(bus);

        Assert.True(AssistantEventBus.TryGetSequence(before, out var b));
        Assert.True(AssistantEventBus.TryGetSequence(after, out var a));
        Assert.True(b <= watermark);
        Assert.True(a > watermark);
    }

    [Theory]
    [InlineData("")]
    [InlineData("other-0000000001-x")]
    [InlineData("rz-assistant-notanumber-x")]
    [InlineData("rz-assistant-0000000001")]
    public void Foreign_ids_have_no_sequence(string id)
    {
        var envelope = Build(new AssistantEventBus()) with { Id = id };
        Assert.False(AssistantEventBus.TryGetSequence(envelope, out _));
    }
}
