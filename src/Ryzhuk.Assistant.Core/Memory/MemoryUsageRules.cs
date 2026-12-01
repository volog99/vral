using System.Globalization;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// FEATM3B: every constant and the pure rules of the usage boost in the "Memoria" ranking and of the "at rest" proposal, in one place.
/// </summary>
public static class MemoryUsageRules
{
    public const int BoostWindowDays = 30;
    public const int BoostUsesCap = 5;
    public const double BoostPerUse = 0.01;

    /// <summary>The hard ceiling of the boost (<see cref="BoostUsesCap"/> times <see cref="BoostPerUse"/>).</summary>
    public const double MaxBoost = 0.05;

    public const int DiscoveryShareDivisor = 3;
    public const int RestAfterDays = 90;
    public const int RestProposalMax = 50;
    public const int RestTextChars = 120;

    /// <summary>FEATM3A: an active item not used for this many days counts as "never used" in the owner reading.</summary>
    public const int NeverUsedDays = 90;

    /// <summary>The push for one item: <c>min(uses, BoostUsesCap) * BoostPerUse</c> when it was used inside the window, else 0; never above <see cref="MaxBoost"/>.</summary>
    public static double Boost(MemoryUsageEntry? usage, DateTimeOffset now)
    {
        if (usage is null || usage.Uses <= 0 || !DateTimeOffset.TryParse(usage.LastUsedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last) || last < now.AddDays(-BoostWindowDays))
        {
            return 0;
        }

        return Math.Min(MaxBoost, Math.Min(usage.Uses, BoostUsesCap) * BoostPerUse);
    }

    /// <summary>Slots of the block kept for relevant items never used: a third of them, at least one from two slots up.</summary>
    public static int DiscoverySlots(int relevantItems) => relevantItems < 2 ? 0 : Math.Max(1, relevantItems / DiscoveryShareDivisor);

    /// <summary>An item with no usage row or with <c>uses = 0</c> was never used (FEATM3C).</summary>
    private static bool NeverUsed(IReadOnlyDictionary<string, MemoryUsageEntry> usage, string id) =>
        !usage.TryGetValue(id, out var entry) || entry.Uses <= 0;

    /// <summary>
    /// The items of the block, best first. The threshold applies to the pure cosine (the boost never admits an item). FEATM3C: the
    /// <c>relevantItems - DiscoverySlots</c> main slots go to the best by cosine plus boost (ties keep the ranking order) with at most that
    /// many pushed items; the discovery slots go by cosine only to relevant items that were never used (no usage row or <c>uses = 0</c>,
    /// whatever the window) and not already chosen: they stay empty when there are none. The output is ordered by final score. <paramref name="usage"/>
    /// is the whole usage table (the boost itself is limited to the window by <see cref="Boost"/>); an empty map gives exactly the plain ranking.
    /// </summary>
    public static IReadOnlyList<MemoryItem> Select(IReadOnlyList<MemoryScoredItem> ranking, IReadOnlyDictionary<string, MemoryUsageEntry> usage, DateTimeOffset now, int relevantItems, double minRelevance)
    {
        var discoverySlots = DiscoverySlots(relevantItems);
        var mainSlots = relevantItems - discoverySlots;
        var relevant = ranking
            .Where(s => s.Score >= minRelevance)
            .Select((s, index) => (Item: s.Item, Boost: usage.TryGetValue(s.Item.Id, out var entry) ? Boost(entry, now) : 0, Score: s.Score, Index: index))
            .ToList();
        var chosen = new List<(MemoryItem Item, double Final, int Index)>();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var pushed = 0;
        foreach (var candidate in relevant.OrderByDescending(x => x.Score + x.Boost).ThenBy(x => x.Index))
        {
            if (chosen.Count >= mainSlots)
            {
                break;
            }

            if (candidate.Boost > 0 && pushed++ >= mainSlots)
            {
                continue;
            }

            chosen.Add((candidate.Item, candidate.Score + candidate.Boost, candidate.Index));
            taken.Add(candidate.Item.Id);
        }

        foreach (var candidate in relevant.Where(x => !taken.Contains(x.Item.Id) && NeverUsed(usage, x.Item.Id)).OrderByDescending(x => x.Score).ThenBy(x => x.Index).Take(discoverySlots))
        {
            chosen.Add((candidate.Item, candidate.Score + candidate.Boost, candidate.Index));
        }

        return [.. chosen.OrderByDescending(x => x.Final).ThenBy(x => x.Index).Select(x => x.Item)];
    }
}
