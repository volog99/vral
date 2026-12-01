using Ryzhuk.Assistant.Core.Profile;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>The facts of the legacy profile (name, address, tone, style, then one entry per trait) as <c>style</c> entries, and back.</summary>
public static class IdentityProfileMapping
{
    private const string Traits = "traits";
    private static readonly string[] Singles = ["name", "address", "tone", "style"];

    /// <summary>
    /// Entries in the order name, address, tone, style, then one per trait (same <c>style:traits</c> tag, order kept). Text is <c>&lt;field&gt;: &lt;value&gt;</c>;
    /// a trait is one entry so that it always fits the entry limit, whatever the profile limits allow.
    /// </summary>
    public static IReadOnlyList<IdentityEntry> ToStyleEntries(AssistantProfile p, Provenance provenance, DateTimeOffset at)
    {
        var facts = new List<(string Field, string Value)> { ("name", p.Name), ("address", p.Address), ("tone", p.Tone), ("style", p.Style) };
        facts.AddRange(p.Traits.Select(t => (Traits, t)));
        return facts.Select(f =>
        {
            var entry = new IdentityEntry(IdentityIds.NewId(), IdentityLayer.Style, f.Field + ": " + f.Value, "Carried over from the assistant profile",
                EpistemicLevel.Observed, ["style:" + f.Field], provenance, [], at, null, string.Empty);
            return entry with { ContentHash = IdentityHashing.ContentHash(entry) };
        }).ToList();
    }

    /// <summary>The profile the style entries describe, or null (fail closed) when a single fact is missing, duplicated or unreadable, or the traits are too many or blank.</summary>
    public static AssistantProfile? FromStyleEntries(IReadOnlyCollection<IdentityEntry> style, string status, DateTimeOffset at, string by)
    {
        var values = new string[Singles.Length];
        for (var i = 0; i < Singles.Length; i++)
        {
            var found = Tagged(style, Singles[i]);
            if (found.Count != 1 || Value(found[0], Singles[i]) is not { } value)
            {
                return null;
            }

            values[i] = value;
        }

        var traits = new List<string>();
        foreach (var entry in Tagged(style, Traits))
        {
            if (Value(entry, Traits) is not { Length: > 0 } trait || traits.Count >= ProfileLimits.MaxTraits)
            {
                return null;
            }

            traits.Add(trait);
        }

        return new AssistantProfile(values[0], values[1], values[2], values[3], traits, status, at, by);
    }

    private static List<IdentityEntry> Tagged(IReadOnlyCollection<IdentityEntry> style, string field) =>
        style.Where(e => e.Layer == IdentityLayer.Style && e.Scope.Contains("style:" + field, StringComparer.Ordinal)).ToList();

    private static string? Value(IdentityEntry e, string field)
    {
        var prefix = field + ": ";
        return e.Text.StartsWith(prefix, StringComparison.Ordinal) ? e.Text[prefix.Length..] : null;
    }
}
