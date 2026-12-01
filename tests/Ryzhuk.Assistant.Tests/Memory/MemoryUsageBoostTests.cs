using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// FEATM3B: the pure usage boost of the "Memoria" ranking: a small capped push for items used in the last 30 days, a hard ceiling,
/// the relevance threshold on the pure cosine and a fixed share of slots kept for items that were not pushed.
/// </summary>
public sealed class MemoryUsageBoostTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private const string Stamp = "2026-01-01T00:00:00.0000000+00:00";

    private static MemoryScoredItem Scored(string id, double score) =>
        new(new MemoryItem(id, MemoryKinds.Decision, "Decisione " + id, null, null, null, "owner", Stamp, Stamp), score);

    private static MemoryUsageEntry Used(string id, double daysAgo, int uses) =>
        new(id, MemoryStore.Iso(Now.AddDays(-daysAgo)), uses);

    private static Dictionary<string, MemoryUsageEntry> Usage(params MemoryUsageEntry[] entries) => entries.ToDictionary(e => e.ItemId);

    private static List<string> Ids(IEnumerable<MemoryItem> items) => [.. items.Select(i => i.Id)];

    [Fact]
    public void Constants_AreTheSpecValues()
    {
        Assert.Equal((30, 5, 0.01, 0.05, 3), (MemoryUsageRules.BoostWindowDays, MemoryUsageRules.BoostUsesCap, MemoryUsageRules.BoostPerUse, MemoryUsageRules.MaxBoost, MemoryUsageRules.DiscoveryShareDivisor));
        Assert.Equal((90, 50, 120, 90), (MemoryUsageRules.RestAfterDays, MemoryUsageRules.RestProposalMax, MemoryUsageRules.RestTextChars, MemoryUsageRules.NeverUsedDays));
        Assert.Equal(MemoryUsageRules.MaxBoost, MemoryUsageRules.BoostUsesCap * MemoryUsageRules.BoostPerUse, 12);
    }

    [Fact]
    public void EmptyUsage_SameOrderAsPlainRanking()
    {
        var ranking = new[] { Scored("a", 0.9), Scored("b", 0.7), Scored("c", 0.7), Scored("d", 0.5), Scored("e", 0.4), Scored("f", 0.3), Scored("g", 0.26), Scored("h", 0.1) };

        var chosen = MemoryUsageRules.Select(ranking, new Dictionary<string, MemoryUsageEntry>(), Now, 5, 0.25);

        Assert.Equal(Ids(ranking.Where(s => s.Score >= 0.25).Take(5).Select(s => s.Item)), Ids(chosen));
    }

    [Fact]
    public void Boost_RecentUseRaisesItem()
    {
        var ranking = new[] { Scored("a", 0.50), Scored("b", 0.495) };

        var chosen = MemoryUsageRules.Select(ranking, Usage(Used("b", 3, 1)), Now, 6, 0.25);

        Assert.Equal(["b", "a"], Ids(chosen));
        Assert.Equal(0.01, MemoryUsageRules.Boost(Used("b", 3, 1), Now), 12);
    }

    [Fact]
    public void Boost_UseOlderThanWindow_NoBoost()
    {
        var ranking = new[] { Scored("a", 0.50), Scored("b", 0.495) };

        var chosen = MemoryUsageRules.Select(ranking, Usage(Used("b", 31, 5)), Now, 6, 0.25);

        Assert.Equal(["a", "b"], Ids(chosen));
        Assert.Equal(0, MemoryUsageRules.Boost(Used("b", 31, 5), Now));
        Assert.True(MemoryUsageRules.Boost(Used("b", 29, 5), Now) > 0, "an use 29 days ago is inside the window");
    }

    [Fact]
    public void Boost_IsCappedAtMaxBoost()
    {
        Assert.Equal(MemoryUsageRules.MaxBoost, MemoryUsageRules.Boost(Used("b", 1, 1000), Now));
        Assert.Equal(MemoryUsageRules.MaxBoost, MemoryUsageRules.Boost(Used("b", 1, MemoryUsageRules.BoostUsesCap), Now));
        var ranking = new[] { Scored("a", 0.60), Scored("b", 0.54) };

        var chosen = MemoryUsageRules.Select(ranking, Usage(Used("b", 1, 1000)), Now, 6, 0.25);

        Assert.Equal(["a", "b"], Ids(chosen)); // 0.54 + 0.05 stays under 0.60: the cap holds
    }

    [Fact]
    public void Boost_NeverLiftsBelowMinRelevance()
    {
        var ranking = new[] { Scored("a", 0.50), Scored("x", 0.24) };

        var chosen = MemoryUsageRules.Select(ranking, Usage(Used("x", 1, 1000)), Now, 6, 0.25);

        Assert.Equal(["a"], Ids(chosen));
    }

    [Theory]
    [InlineData(6, 2)]
    [InlineData(12, 4)]
    [InlineData(3, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    public void DiscoverySlots_AreAThirdWithAtLeastOneFromTwo(int relevantItems, int expected)
    {
        Assert.Equal(expected, MemoryUsageRules.DiscoverySlots(relevantItems));
    }

    [Fact]
    public void DiscoveryShare_ReservesSlotsForUnboostedItems()
    {
        var boosted = Enumerable.Range(0, 10).Select(i => Scored($"p{i}", 0.90 - (i * 0.01))).ToList();
        var plain = new[] { Scored("u0", 0.50), Scored("u1", 0.49), Scored("u2", 0.48) };
        var usage = Usage([.. boosted.Select(s => Used(s.Item.Id, 2, 5))]);
        var ranking = boosted.Concat(plain).OrderByDescending(s => s.Score).ToList();

        var chosen = Ids(MemoryUsageRules.Select(ranking, usage, Now, 6, 0.25));

        Assert.Equal(["p0", "p1", "p2", "p3", "u0", "u1"], chosen);
    }

    [Fact]
    public void DiscoveryShare_NoUnboosted_SlotsStayEmpty()
    {
        var boosted = Enumerable.Range(0, 10).Select(i => Scored($"p{i}", 0.90 - (i * 0.01))).ToList();
        var usage = Usage([.. boosted.Select(s => Used(s.Item.Id, 2, 5))]);

        var chosen = Ids(MemoryUsageRules.Select(boosted, usage, Now, 6, 0.25));

        Assert.Equal(["p0", "p1", "p2", "p3"], chosen);
    }

    private static List<MemoryScoredItem> PushedPrefix() =>
        [.. Enumerable.Range(0, 10).Select(i => Scored($"p{i}", 0.90 - (i * 0.01)))];

    [Fact]
    public void DiscoverySlots_FilledOnlyByNeverUsedItems()
    {
        var pushed = PushedPrefix();
        var usage = Usage([.. pushed.Select(s => Used(s.Item.Id, 2, 5)), Used("old0", 60, 3), Used("old1", 60, 2)]);
        var ranking = pushed.Concat([Scored("old0", 0.50), Scored("old1", 0.49), Scored("n0", 0.40), Scored("n1", 0.39)]).OrderByDescending(s => s.Score).ToList();

        var chosen = Ids(MemoryUsageRules.Select(ranking, usage, Now, 6, 0.25));

        Assert.Equal(["p0", "p1", "p2", "p3", "n0", "n1"], chosen);
    }

    [Fact]
    public void DiscoverySlots_NoNeverUsed_StayEmpty()
    {
        var pushed = PushedPrefix();
        var usage = Usage([.. pushed.Select(s => Used(s.Item.Id, 2, 5)), Used("old0", 60, 3), Used("old1", 60, 2)]);
        var ranking = pushed.Concat([Scored("old0", 0.50), Scored("old1", 0.49)]).OrderByDescending(s => s.Score).ToList();

        var chosen = Ids(MemoryUsageRules.Select(ranking, usage, Now, 6, 0.25));

        Assert.Equal(["p0", "p1", "p2", "p3"], chosen);
    }

    [Fact]
    public void DiscoverySlots_ZeroUsesCountsAsNeverUsed()
    {
        var pushed = PushedPrefix();
        var usage = Usage([.. pushed.Select(s => Used(s.Item.Id, 2, 5)), Used("old0", 60, 3), Used("zero", 2, 0)]);
        var ranking = pushed.Concat([Scored("old0", 0.60), Scored("zero", 0.40)]).OrderByDescending(s => s.Score).ToList();

        var chosen = Ids(MemoryUsageRules.Select(ranking, usage, Now, 6, 0.25));

        Assert.Equal(["p0", "p1", "p2", "p3", "zero"], chosen);
    }

    [Fact]
    public void RestProposalRoute_IsInTheMemoryReadMap()
    {
        Assert.Contains("GET /memory/rest-proposal", TrustRouteTable.MemoryRead);
    }
}
