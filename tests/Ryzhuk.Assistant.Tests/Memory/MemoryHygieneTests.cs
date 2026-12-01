using System.Globalization;
using Ryzhuk.Assistant.Core.Memory;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMHYGIENE1: the pure «Pulizia dei ricordi» report: stale hypotheses, deterministic contradictions, summaries the retention will make dormant.</summary>
public sealed class MemoryHygieneTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static MemoryItem Pref(string id, string text, string? cls = PreferenceClasses.Preferenza, double ageDays = 1, string? form = null) =>
        new(id, MemoryKinds.Preference, text, null, null, cls, "owner", Iso(Now.AddDays(-ageDays)), Iso(Now.AddDays(-ageDays)), Form: form);

    private static MemoryItem Fact(string id, string text) =>
        new(id, MemoryKinds.Decision, text, null, null, null, "owner", Iso(Now.AddDays(-1)), Iso(Now.AddDays(-1)), Form: MemoryForms.Fact);

    private static MemoryItem Fact(string id) => Fact(id, "Nota: vecchia");

    private static MemoryItem Summary(string id, double updatedDaysAgo) =>
        new(id, MemoryKinds.SessionSummary, "Riassunto " + id, null, null, null, "chat:c1", Iso(Now.AddDays(-updatedDaysAgo - 1)), Iso(Now.AddDays(-updatedDaysAgo)));

    [Fact]
    public void StaleHypotheses_OlderThan14Days_Listed()
    {
        var report = MemoryHygiene.Build(
            [Pref("old", "Mi piace il tè", PreferenceClasses.Ipotesi, ageDays: 15), Pref("young", "Mi piace il caffè", PreferenceClasses.Ipotesi, ageDays: 13), Pref("rule", "Sempre in italiano", PreferenceClasses.Regola, ageDays: 40)],
            null, Now);

        var item = Assert.Single(report.StaleHypotheses.Items);
        Assert.Equal("old", item.Id);
        Assert.True(report.StaleHypotheses.Available);
        Assert.False(report.StaleHypotheses.Truncated);
        Assert.Empty(report.Contradictions.Items);
    }

    [Fact]
    public void Contradictions_SameSubjectDifferentValue_Paired()
    {
        var report = MemoryHygiene.Build(
            [Pref("b", "  Colore   Preferito = Verde "), Pref("a", "colore preferito: blu"), Pref("c", "Colore preferito: BLU"), Pref("x", "lingua: italiano"), Fact("f", "Città: Roma")],
            null, Now);

        // a/c share the value (no pair); b differs from both; the smaller id comes first and every pair appears once.
        var pairs = report.Contradictions.Items.Select(i => (i.Id, i.OtherId)).ToList();
        Assert.Equal([("a", "b"), ("b", "c")], pairs);
        Assert.All(report.Contradictions.Items, i => Assert.False(string.IsNullOrWhiteSpace(i.Why)));
    }

    [Fact]
    public void Contradictions_FactForm_Paired_AndSubjectLengthEnforced()
    {
        var longSubject = new string('s', 61);
        var report = MemoryHygiene.Build([Fact("f1", "Città: Roma"), Fact("f2", "città: Milano"), Pref("p1", longSubject + ": uno"), Pref("p2", longSubject + ": due"), Pref("p3", "a: uno"), Pref("p4", "a: due")], null, Now);

        var pair = Assert.Single(report.Contradictions.Items);
        Assert.Equal(("f1", "f2"), (pair.Id, pair.OtherId));
    }

    [Fact]
    public void Contradictions_Negation_Paired()
    {
        var report = MemoryHygiene.Build([Pref("n", "Non  mi piace il fumo"), Pref("p", "mi piace il fumo"), Pref("z", "mi piace il mare")], null, Now);

        var pair = Assert.Single(report.Contradictions.Items);
        Assert.Equal(("n", "p"), (pair.Id, pair.OtherId));
    }

    [Fact]
    public void RetentionDue_Within7Days_Listed()
    {
        // SummaryDays = 30: a summary updated 24 days ago becomes dormant in 6 days (listed); one updated 22 days ago in 8 days (not listed).
        // An old preference and an old decision are never announced: only session summaries go dormant.
        var report = MemoryHygiene.Build([Summary("soon", 24), Summary("later", 22), Summary("past", 35), Pref("oldpref", "tema: chiaro", PreferenceClasses.Preferenza, 40), Fact("olddec") with { UpdatedAt = Iso(Now.AddDays(-40)) }], 30, Now);

        Assert.Equal(["past", "soon"], report.RetentionDue.Items.Select(i => i.Id));
        var soon = report.RetentionDue.Items.Single(i => i.Id == "soon");
        Assert.Equal(Iso(Now.AddDays(-24).AddDays(30)), soon.DueAt);
        Assert.True(report.RetentionDue.Available);
    }

    [Fact]
    public void RetentionDue_NoLimit_EmptyWithNote()
    {
        var report = MemoryHygiene.Build([Summary("s", 400), Pref("d", "x: y", PreferenceClasses.Preferenza, 400)], null, Now);

        Assert.True(report.RetentionDue.Available);
        Assert.Empty(report.RetentionDue.Items);
        Assert.Contains("sempre", report.RetentionDue.NoteIt, StringComparison.Ordinal);
    }

    [Fact]
    public void Item_TextTruncatedTo120_AndRoutesListed()
    {
        var report = MemoryHygiene.Build([Pref("h1", "riga uno\n\triga   due " + new string('x', 300), PreferenceClasses.Ipotesi, ageDays: 30)], null, Now);

        var item = Assert.Single(report.StaleHypotheses.Items);
        Assert.Equal(120, item.Text.Length);
        Assert.EndsWith("…", item.Text, StringComparison.Ordinal);
        Assert.StartsWith("riga uno riga due ", item.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(item.Text, char.IsControl);
        Assert.Contains(item.Routes, r => r.Method == "PATCH" && r.Path == "/v1/assistant/working-memory/h1");
        Assert.Contains(item.Routes, r => r.Method == "POST" && r.Path == "/v1/assistant/working-memory/h1/invalidate");
        Assert.DoesNotContain(item.Routes, r => r.Method == "DELETE");
        Assert.Equal(2, item.Routes.Count);
        Assert.False(string.IsNullOrWhiteSpace(item.Why));
    }

    [Fact]
    public void Section_CappedAt50_Truncated()
    {
        var items = Enumerable.Range(0, 51).Select(i => Pref($"h{i:000}", $"ipotesi {i}", PreferenceClasses.Ipotesi, ageDays: 20)).ToList();

        var report = MemoryHygiene.Build(items, null, Now);

        Assert.Equal(50, report.StaleHypotheses.Items.Count);
        Assert.True(report.StaleHypotheses.Truncated);
        Assert.Equal(51, report.StaleHypotheses.Total);
        Assert.False(report.Contradictions.Truncated);
    }

    [Fact]
    public void Contradictions_AtPairCap_StopsAndMarksTruncatedNotExact()
    {
        // 150 memories with one subject and distinct values give 11,175 pairs: the generator stops at 10,000 and says so.
        var items = Enumerable.Range(0, 150).Select(i => Pref($"p{i:000}", $"stesso soggetto: valore {i}")).ToList();

        var report = MemoryHygiene.Build(items, null, Now);

        Assert.True(report.Contradictions.Truncated);
        Assert.Equal(10_000, report.Contradictions.Total);
        Assert.Equal(50, report.Contradictions.Items.Count);
        Assert.Contains("almeno 10000 contraddizioni", report.TextIt, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_InvisibleAndBidiCharacters_Removed_AndCannotHideSubject()
    {
        var report = MemoryHygiene.Build(
            [Pref("h", "a‮b​c ‏ d", PreferenceClasses.Ipotesi, ageDays: 30), Pref("a", "co​lore: blu"), Pref("b", "colore: verde")], null, Now);

        Assert.Equal("abc d", Assert.Single(report.StaleHypotheses.Items).Text);
        var pair = Assert.Single(report.Contradictions.Items);
        Assert.Equal(("a", "b"), (pair.Id, pair.OtherId));
        Assert.Equal("colore: blu ↔ colore: verde", pair.Text);
    }

    [Fact]
    public void TextIt_Deterministic()
    {
        MemoryItem[] items = [Pref("h", "x", PreferenceClasses.Ipotesi, ageDays: 20), Pref("a", "tema: chiaro"), Pref("b", "tema: scuro"), Summary("s", 25)];

        var first = MemoryHygiene.Build(items, 30, Now).TextIt;
        var second = MemoryHygiene.Build(Enumerable.Reverse(items).ToArray(), 30, Now).TextIt;

        Assert.Equal(first, second);
        Assert.Contains("1 ipotesi", first, StringComparison.Ordinal);
        Assert.Contains("1 contraddizion", first, StringComparison.Ordinal);
        Assert.Contains("1 riassunt", first, StringComparison.Ordinal);
        Assert.Contains("implicite", first, StringComparison.Ordinal);
        Assert.Contains("non sono rilevate", first, StringComparison.Ordinal);
    }
}
