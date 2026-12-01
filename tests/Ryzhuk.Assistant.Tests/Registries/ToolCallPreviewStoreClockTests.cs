using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Tests.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Registries;

/// <summary>STAB11: the 10 minute preview TTL reads the injected clock.</summary>
public sealed class ToolCallPreviewStoreClockTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    private static readonly ToolCallRequest Call = new() { ToolId = "tool.fake" };

    [Fact]
    public void Preview_ttl_follows_injected_clock()
    {
        var clock = new MutableClock();
        var store = new ToolCallPreviewStore(clock);
        var early = store.Add(Call).Id;
        var late = store.Add(Call).Id;

        clock.Advance(Ttl - TimeSpan.FromSeconds(1));
        Assert.Same(Call, store.Consume(early));

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(store.Consume(late));
    }

    [Fact]
    public void Preview_with_default_clock_is_consumable_once()
    {
        var store = new ToolCallPreviewStore();
        var id = store.Add(Call).Id;

        Assert.Same(Call, store.Consume(id));
        Assert.Null(store.Consume(id));
        Assert.Null(store.Consume("prev-missing"));
    }
}
