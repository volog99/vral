namespace Ryzhuk.Assistant.Core.Identity;

public enum DiffKind { Added, Updated, Retired, Promoted, Demoted }

/// <param name="From">The entry before (null when added).</param>
/// <param name="To">The entry after (null when retired).</param>
public sealed record DiffItem(DiffKind Kind, string EntryId, IdentityLayer Layer, IdentityEntry? From, IdentityEntry? To);

/// <summary>The semantic difference between two entry sets, keyed by <c>EntryId</c>.</summary>
public static class IdentityDiff
{
    /// <summary>An entry only in <paramref name="to"/> is added, only in <paramref name="from"/> retired; a changed level is promoted or demoted, any other change an update.</summary>
    public static IReadOnlyList<DiffItem> Between(IReadOnlyCollection<IdentityEntry> from, IReadOnlyCollection<IdentityEntry> to)
    {
        var before = from.ToDictionary(e => e.EntryId, StringComparer.Ordinal);
        var after = to.ToDictionary(e => e.EntryId, StringComparer.Ordinal);
        var items = new List<DiffItem>();
        foreach (var e in to)
        {
            if (!before.TryGetValue(e.EntryId, out var old))
            {
                items.Add(new DiffItem(DiffKind.Added, e.EntryId, e.Layer, null, e));
            }
            else if (old.Level != e.Level)
            {
                items.Add(new DiffItem(e.Level > old.Level ? DiffKind.Promoted : DiffKind.Demoted, e.EntryId, e.Layer, old, e));
            }
            else if (!string.Equals(old.ContentHash, e.ContentHash, StringComparison.Ordinal))
            {
                items.Add(new DiffItem(DiffKind.Updated, e.EntryId, e.Layer, old, e));
            }
        }

        items.AddRange(from.Where(e => !after.ContainsKey(e.EntryId)).Select(e => new DiffItem(DiffKind.Retired, e.EntryId, e.Layer, e, null)));
        return items;
    }
}
