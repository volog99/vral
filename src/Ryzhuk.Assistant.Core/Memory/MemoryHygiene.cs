using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>MEMHYGIENE1: one route the owner can use on an entry; always an existing working-memory route, never a new write route.</summary>
public sealed record HygieneRoute(string Id, string Action, string Method, string Path);

/// <summary>
/// MEMHYGIENE1: one entry of the report. <see cref="Text"/> is plain single-line text of at most <see cref="MemoryHygiene.MaxTextLength"/>
/// characters. A contradiction names its second memory in <see cref="OtherId"/>; a summary names the day it becomes dormant in <see cref="DueAt"/>.
/// </summary>
public sealed record HygieneItem(string Id, string Text, string Why, IReadOnlyList<HygieneRoute> Routes, string? OtherId = null, string? DueAt = null);

/// <summary>MEMHYGIENE1: one section, at most <see cref="MemoryHygiene.MaxItemsPerSection"/> entries; <see cref="Total"/> counts them all.</summary>
public sealed record HygieneSection(bool Available, IReadOnlyList<HygieneItem> Items, bool Truncated, int Total, string NoteIt);

/// <summary>MEMHYGIENE1: the «Pulizia dei ricordi» report. Read only: nothing here changes a memory.</summary>
public sealed record MemoryHygieneReport(HygieneSection StaleHypotheses, HygieneSection Contradictions, HygieneSection RetentionDue, string TextIt);

/// <summary>
/// MEMHYGIENE1: pure builder of the report of memories worth a look: preferences still marked «ipotesi» after
/// <see cref="StaleHypothesisDays"/> days, pairs of active memories that contradict each other by a fixed rule (same subject with a different
/// value, or the same text with and without a leading «non»), and session summaries the retention will make dormant within
/// <see cref="RetentionWindowDays"/> days. No model call, no clock of its own, no write. An implicit contradiction (different subject, no
/// negation) is not found: the report says so.
/// </summary>
public static class MemoryHygiene
{
    public const int StaleHypothesisDays = 14;
    public const int RetentionWindowDays = 7;
    public const int MaxItemsPerSection = 50;
    public const int MaxTextLength = 120;
    public const int MinSubjectLength = 2;
    public const int MaxSubjectLength = 60;

    private const string Ellipsis = "…";
    private const string NegationPrefix = "non ";
    private const int MaxPairsGenerated = 10_000;
    private const string RoutePrefix = "/v1/assistant/working-memory/";

    public static MemoryHygieneReport Build(IReadOnlyList<MemoryItem> activeItems, int? summaryDays, DateTimeOffset now)
    {
        var items = activeItems
            .Where(i => i.State == MemoryStates.Active && i.InvalidatedAt is null)
            .OrderBy(i => i.Id, StringComparer.Ordinal)
            .ToList();

        var stale = BuildStale(items, now);
        var contradictions = BuildContradictions(items);
        var retention = BuildRetention(items, summaryDays, now);
        return new MemoryHygieneReport(stale, contradictions, retention, BuildText(stale, contradictions, retention));
    }

    private static HygieneSection BuildStale(List<MemoryItem> items, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-StaleHypothesisDays);
        var entries = items
            .Where(i => i.Kind == MemoryKinds.Preference && i.PreferenceClass == PreferenceClasses.Ipotesi)
            .Select(i => (Item: i, At: Parse(i.CreatedAt)))
            .Where(x => x.At is { } at && at < cutoff)
            .OrderBy(x => x.At)
            .ThenBy(x => x.Item.Id, StringComparer.Ordinal)
            .Select(x => new HygieneItem(
                x.Item.Id,
                Plain(x.Item.Text),
                "Ipotesi non confermata da più di 14 giorni: confermala, correggila o dimenticala.",
                RoutesFor(x.Item.Id)))
            .ToList();
        return Section(entries, "Preferenze ancora segnate come ipotesi dopo più di 14 giorni.");
    }

    private static HygieneSection BuildContradictions(List<MemoryItem> items)
    {
        var eligible = items.Where(i => i.Kind == MemoryKinds.Preference || i.Form == MemoryForms.Fact).ToList();
        var pairs = new SortedDictionary<(string, string), MemoryItem[]>(Comparer<(string, string)>.Create(
            (a, b) => a.Item1 != b.Item1 ? string.CompareOrdinal(a.Item1, b.Item1) : string.CompareOrdinal(a.Item2, b.Item2)));

        bool Full() => pairs.Count >= MaxPairsGenerated;

        void Add(MemoryItem x, MemoryItem y)
        {
            if (Full() || x.Id == y.Id)
            {
                return;
            }

            var (first, second) = string.CompareOrdinal(x.Id, y.Id) < 0 ? (x, y) : (y, x);
            pairs.TryAdd((first.Id, second.Id), [first, second]);
        }

        var normalized = eligible.Select(i => (Item: i, Text: Normalize(i.Text))).ToList();

        // Rule 1: same subject (before the first ':' or '='), different value.
        var bySubject = new SortedDictionary<string, List<(MemoryItem Item, string Value)>>(StringComparer.Ordinal);
        foreach (var (item, text) in normalized)
        {
            if (SplitSubject(text) is { } parts)
            {
                if (!bySubject.TryGetValue(parts.Subject, out var group))
                {
                    bySubject[parts.Subject] = group = [];
                }

                group.Add((item, parts.Value));
            }
        }

        foreach (var group in bySubject.Values)
        {
            for (var i = 0; i < group.Count && !Full(); i++)
            {
                for (var j = i + 1; j < group.Count && !Full(); j++)
                {
                    if (!string.Equals(group[i].Value, group[j].Value, StringComparison.Ordinal))
                    {
                        Add(group[i].Item, group[j].Item);
                    }
                }
            }
        }

        // Rule 2: the same normalized text with and without a leading «non ».
        var byText = new Dictionary<string, List<MemoryItem>>(StringComparer.Ordinal);
        foreach (var (item, text) in normalized)
        {
            if (!byText.TryGetValue(text, out var group))
            {
                byText[text] = group = [];
            }

            group.Add(item);
        }

        foreach (var (item, text) in normalized)
        {
            if (Full())
            {
                break;
            }

            if (text.StartsWith(NegationPrefix, StringComparison.Ordinal) && text.Length > NegationPrefix.Length
                && byText.TryGetValue(text[NegationPrefix.Length..], out var positives))
            {
                foreach (var positive in positives.TakeWhile(_ => !Full()))
                {
                    Add(item, positive);
                }
            }
        }

        var entries = pairs.Values
            .Select(p => new HygieneItem(
                p[0].Id,
                Truncate(Plain(p[0].Text) + " ↔ " + Plain(p[1].Text)),
                "Due ricordi attivi sembrano in contrasto: tieni quello giusto e dimentica o correggi l'altro.",
                RoutesFor(p[0].Id).Concat(RoutesFor(p[1].Id)).ToList(),
                OtherId: p[1].Id))
            .ToList();
        // At the cap the generation stopped early: the total is a lower bound, never an exact count.
        return Section(entries, "Coppie con lo stesso soggetto e valore diverso, o con e senza «non» iniziale.", Full());
    }

    private static HygieneSection BuildRetention(List<MemoryItem> items, int? summaryDays, DateTimeOffset now)
    {
        if (summaryDays is not { } days)
        {
            return new HygieneSection(true, [], false, 0, "I riassunti si conservano per sempre: nessuno diventa inattivo.");
        }

        var horizon = now.AddDays(RetentionWindowDays);
        var entries = items
            .Where(i => i.Kind == MemoryKinds.SessionSummary)
            .Select(i => (Item: i, Due: Parse(i.UpdatedAt)?.AddDays(days)))
            .Where(x => x.Due is { } due && due < horizon)
            .OrderBy(x => x.Due)
            .ThenBy(x => x.Item.Id, StringComparer.Ordinal)
            .Select(x => new HygieneItem(
                x.Item.Id,
                Plain(x.Item.Text),
                "Il riassunto diventa inattivo secondo la conservazione (nulla viene cancellato).",
                RoutesFor(x.Item.Id),
                DueAt: x.Due!.Value.ToString("O", CultureInfo.InvariantCulture)))
            .ToList();
        return Section(entries, $"Riassunti che la conservazione ({days} giorni) rende inattivi entro {RetentionWindowDays} giorni.");
    }

    private static HygieneSection Section(List<HygieneItem> entries, string note, bool capped = false) =>
        new(true, entries.Take(MaxItemsPerSection).Select(e => e with { Text = Truncate(e.Text) }).ToList(), capped || entries.Count > MaxItemsPerSection, entries.Count, note);

    private static string BuildText(HygieneSection stale, HygieneSection contradictions, HygieneSection retention)
    {
        var text = new StringBuilder("Pulizia dei ricordi: ");
        text.Append(CultureInfo.InvariantCulture, $"{stale.Total} ipotesi da confermare da più di {StaleHypothesisDays} giorni, ");
        var atLeast = contradictions.Total >= MaxPairsGenerated ? "almeno " : "";
        text.Append(CultureInfo.InvariantCulture, $"{atLeast}{contradictions.Total} {(contradictions.Total == 1 ? "contraddizione" : "contraddizioni")}, ");
        text.Append(CultureInfo.InvariantCulture, $"{retention.Total} {(retention.Total == 1 ? "riassunto" : "riassunti")} che diventa inattivo entro {RetentionWindowDays} giorni. ");
        text.Append("Le contraddizioni implicite (senza lo stesso soggetto e senza negazione) non sono rilevate. Non cancello nulla: decidi tu.");
        return text.ToString();
    }

    // Forgetting is the invalidate route (the memory is archived, never removed); there is no delete route to offer.
    private static IReadOnlyList<HygieneRoute> RoutesFor(string id) =>
    [
        new(id, "correggi_o_conferma", HttpMethod.Patch.Method, RoutePrefix + id),
        new(id, "dimentica", HttpMethod.Post.Method, RoutePrefix + id + "/invalidate"),
    ];

    internal static (string Subject, string Value)? SplitSubject(string normalized)
    {
        var index = normalized.IndexOfAny([':', '=']);
        if (index <= 0)
        {
            return null;
        }

        var subject = normalized[..index].Trim();
        var value = normalized[(index + 1)..].Trim();
        return subject.Length is >= MinSubjectLength and <= MaxSubjectLength && value.Length > 0 ? (subject, value) : null;
    }

    /// <summary>FEATM1A: true when both texts name the same subject (before the first ':' or '=') with a different value, the first rule of the hygiene pre-filter.</summary>
    internal static bool SameSubjectOtherValue(string first, string second) =>
        SplitSubject(Normalize(first)) is { } a && SplitSubject(Normalize(second)) is { } b
        && string.Equals(a.Subject, b.Subject, StringComparison.Ordinal) && !string.Equals(a.Value, b.Value, StringComparison.Ordinal);

    private static DateTimeOffset? Parse(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;

    /// <summary>Lower case, every run of white space or control characters collapsed to one space, trimmed.</summary>
    private static string Normalize(string text) => Plain(text).ToLowerInvariant();

    private static string Plain(string text)
    {
        // Line breaks and tabs become spaces first, then zero-width and bidi characters go (UntrustedText.StripInvisible).
        var spaced = string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = char.IsWhiteSpace(source[i]) || char.IsControl(source[i]) ? ' ' : source[i];
            }
        });
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in UntrustedText.StripInvisible(spaced))
        {
            if (c == ' ')
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static string Truncate(string plain)
    {
        if (plain.Length <= MaxTextLength)
        {
            return plain;
        }

        var cut = MaxTextLength - Ellipsis.Length;
        if (char.IsHighSurrogate(plain[cut - 1]))
        {
            cut--;
        }

        return plain[..cut] + Ellipsis;
    }
}
