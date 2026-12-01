using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Meccanica di pub/sub dietro GET /events (rz.event.envelope 1.1, source=ryzhuk-assistant),
/// senza HTTP: la prova end-to-end reale e' nel resoconto di T-013 ("prova manuale reale",
/// avvio + curl -N su porta effimera), qui si copre solo la logica di consegna.
/// </summary>
public sealed class EventBusTests
{
    [Fact]
    public async Task Un_sottoscrittore_riceve_l_evento_pubblicato_dopo_la_sottoscrizione()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.Subscribe(out var reader);

        var envelope = bus.BuildEnvelope(
            type: "rz.assistant.status_changed",
            subject: "ryzhuk-assistant/status",
            data: new { state = "online" },
            actorType: ActorType.Owner,
            actorId: "owner",
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: "corr-test");

        bus.Publish(envelope);

        var received = await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("rz.assistant.status_changed", received.Type);
        Assert.Equal(EventSource.RyzhukAssistant, received.Source);
        Assert.Equal("corr-test", received.CorrelationId);
    }

    [Fact]
    public async Task Piu_sottoscrittori_ricevono_ciascuno_la_propria_copia()
    {
        var bus = new AssistantEventBus();
        using var subscriptionA = bus.Subscribe(out var readerA);
        using var subscriptionB = bus.Subscribe(out var readerB);

        bus.Publish(bus.BuildEnvelope("rz.assistant.starting", "s", new { }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c1"));

        var a = await readerA.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var b = await readerB.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(a.Id, b.Id);
    }

    [Fact]
    public async Task Un_sottoscrittore_annullato_non_riceve_piu_eventi_successivi()
    {
        var bus = new AssistantEventBus();
        var subscription = bus.Subscribe(out var reader);
        subscription.Dispose();

        bus.Publish(bus.BuildEnvelope("rz.assistant.stopping", "s", new { }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c2"));

        // Il canale e' stato completato alla Dispose: ReadAsync deve terminare
        // (canale chiuso), non restare in attesa di un evento che non arrivera'.
        await Assert.ThrowsAsync<ChannelClosedException>(async () =>
            await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    }
    [Fact]
    public void Recent_history_returns_only_requested_latest_events_in_order()
    {
        var bus = new AssistantEventBus();
        var first = bus.BuildEnvelope("rz.test.one", "test", new { value = 1 }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c1");
        var second = bus.BuildEnvelope("rz.test.two", "test", new { value = 2 }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c2");
        var third = bus.BuildEnvelope("rz.test.three", "test", new { value = 3 }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c3");

        bus.Publish(first);
        bus.Publish(second);
        bus.Publish(third);

        var recent = bus.GetRecent(2);

        Assert.Equal(2, recent.Count);
        Assert.Equal(new[] { second.Id, third.Id }, recent.Select(x => x.Id));
    }

    [Fact]
    public void Recent_history_is_bounded_and_defaults_to_recent_events()
    {
        var bus = new AssistantEventBus();
        for (var i = 0; i < 2105; i++)
            bus.Publish(bus.BuildEnvelope($"rz.test.{i}", "test", new { i }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, $"c{i}"));

        var recent = bus.GetRecent();

        Assert.Equal(2000, recent.Count);
        Assert.Equal("rz.test.105", recent[0].Type);
        Assert.Equal("rz.test.2104", recent[^1].Type);
        Assert.Single(bus.GetRecent(0));
    }

    [Fact]
    public async Task Restricted_events_are_delivered_live_but_never_kept_in_the_in_memory_history()
    {
        var bus = new AssistantEventBus();
        using var subscription = bus.Subscribe(out var reader);
        var visible = bus.BuildEnvelope("rz.test.visible", "test", new { }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c-visible");
        var restricted = bus.BuildEnvelope("rz.test.restricted", "test", new { }, ActorType.System, "test", EventVisibility.Restricted, EventRisk.Low, "c-restricted");

        bus.Publish(visible);
        bus.Publish(restricted);

        // Live delivery to subscribers (audit replication, permission sync, the SSE stream) is unchanged.
        Assert.Equal(visible.Id, (await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Id);
        Assert.Equal(restricted.Id, (await reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Id);

        Assert.Equal([visible.Id], bus.GetRecent().Select(e => e.Id));
        Assert.Equal([visible.Id], bus.Query(new EventQuery()).Select(e => e.Id));
        Assert.Empty(bus.Query(new EventQuery { CorrelationId = "c-restricted" }));
    }

    [Fact]
    public void A_restricted_event_never_matches_a_history_query()
    {
        var bus = new AssistantEventBus();
        var restricted = bus.BuildEnvelope("rz.test.restricted", "test", new { }, ActorType.System, "test", EventVisibility.Restricted, EventRisk.Low, "c1");

        Assert.False(new EventQuery().Matches(restricted));
    }
}
