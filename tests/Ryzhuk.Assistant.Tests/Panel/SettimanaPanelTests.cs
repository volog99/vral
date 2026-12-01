using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-B (c): the read-only «Settimana» card in the Soldi lens, fed by <c>GET /summary/week</c>.</summary>
public sealed class SettimanaPanelTests
{
    private const string Script = SettimanaPanel.Script;

    [Fact]
    public void The_script_has_no_markup_sink() => ReadOnlyPanelAsserts.NoMarkupSink(Script, SettimanaPanel.SectionHtml);

    [Fact]
    public void Week_card_shows_text_budget_status_and_cap_date()
    {
        Assert.Contains("<section class=\"card\" id=\"settimana\">", SettimanaPanel.SectionHtml, StringComparison.Ordinal);
        ReadOnlyPanelAsserts.RefreshButton(SettimanaPanel.SectionHtml, "wkRefresh");
        Assert.Contains("\"/v1/assistant/summary/week\"", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:\"POST\"", Script, StringComparison.Ordinal);
        Assert.Contains("text_it", Script, StringComparison.Ordinal);
        Assert.Contains("budget.status", Script, StringComparison.Ordinal);
        Assert.Contains("budget.cap_reached_on", Script, StringComparison.Ordinal);
        Assert.Contains("spent_7d_cents", Script, StringComparison.Ordinal);
        Assert.Contains("avg_per_day_cents", Script, StringComparison.Ordinal);
        Assert.Contains("Con questo ritmo il tetto non viene raggiunto", Script, StringComparison.Ordinal);
        Assert.Contains("toLocaleString(\"it-IT\",{style:\"currency\",currency:\"EUR\"})", Script, StringComparison.Ordinal);
        // Known states get an Italian label, an unknown one is shown as the raw text.
        foreach (var state in new[] { "nessun_tetto", "sotto_controllo", "a_rischio", "superato" })
        {
            Assert.Contains(state, Script, StringComparison.Ordinal);
        }

        Assert.Contains("Object.hasOwn(wkStates,", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_field_has_an_italian_explanation()
    {
        ReadOnlyPanelAsserts.HelpRowHelper(Script, "wk");
        foreach (var field in new[] { "Riepilogo", "Stato del tetto", "Il tetto finisce il", "Speso negli ultimi 7 giorni", "Media al giorno" })
        {
            Assert.Contains("wkRow(\"" + field + "\"", Script, StringComparison.Ordinal);
        }

        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(Script, "wkRow\\(\"").Count);
    }

    [Fact]
    public void Error_states_are_plain_italian() => ReadOnlyPanelAsserts.ErrorStatesArePlainItalian(Script, "wk");

    [Fact]
    public void Empty_states_are_shown()
    {
        Assert.Contains("Nessun riepilogo disponibile per ora.", Script, StringComparison.Ordinal);
        Assert.Contains("Premi “Aggiorna” per vedere la settimana.", SettimanaPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_browser_storage() => ReadOnlyPanelAsserts.NoBrowserStorage(Script);
}
