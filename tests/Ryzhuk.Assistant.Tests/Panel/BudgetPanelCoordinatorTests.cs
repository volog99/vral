using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>COORD13: content of the "Impostazioni coordinatore" section of the budget panel (settings form, measured-costs table, no markup sink or dialog).</summary>
public sealed partial class BudgetPanelCoordinatorTests
{
    private static readonly string[] Fields = ["coord_run_eur", "coord_node_eur", "coord_day_eur", "coord_explore_pct", "coord_merge_requires_owner"];

    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [Fact]
    public void Script_reads_and_saves_coordinator_settings()
    {
        Assert.Contains("\"/orchestrator/settings\"", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("bud-coord", BudgetPanel.Script, StringComparison.Ordinal); // tokens that exist only in the new section
        Assert.Contains("coord_merge_requires_owner", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("budCall(\"GET\",\"/orchestrator/settings\")", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("budCall(\"PUT\",\"/orchestrator/settings\"", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("class=\"bud-coord\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_sends_all_five_fields()
    {
        foreach (var f in Fields)
        {
            Assert.Contains(f, BudgetPanel.Script, StringComparison.Ordinal);
        }

        // The body is one object literal with every field, built by one function (a PUT always replaces all five).
        var body = Regex.Match(BudgetPanel.Script, "function budCoordBody\\(\\)\\{.*?\\nfunction ", RegexOptions.Singleline).Value;
        Assert.NotEmpty(body);
        foreach (var f in Fields)
        {
            Assert.Contains(f + ":", body, StringComparison.Ordinal);
        }

        foreach (var f in Fields)
        {
            Assert.Contains("id=\"" + f + "\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Empty_limits_say_nessun_limite_solo_misura()
    {
        Assert.Contains("nessun limite — solo misura", BudgetPanel.Script, StringComparison.Ordinal);
        foreach (var f in new[] { "coord_run_eur", "coord_node_eur", "coord_day_eur" })
        {
            var input = Regex.Match(BudgetPanel.SectionHtml, "<input id=\"" + f + "\"[^>]*>").Value;
            Assert.NotEmpty(input);
            Assert.DoesNotContain("value=", input, StringComparison.Ordinal); // empty by default
            Assert.Contains("placeholder=\"nessun limite — solo misura\"", input, StringComparison.Ordinal);
        }

        // An empty field is sent as null (a cleared limit), never as 0.
        Assert.Contains("budParse($(\"coord_run_eur\").value,\"Limite per esecuzione\",true)", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("budParse($(\"coord_node_eur\").value,\"Limite per attività\",true)", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("budParse($(\"coord_day_eur\").value,\"Limite al giorno\",true)", BudgetPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_is_refused_until_the_form_was_loaded_and_the_load_is_not_inside_the_budget_try()
    {
        Assert.Contains("Impostazioni non caricate: premi Collega e aggiorna", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("budCoordLoaded", BudgetPanel.Script, StringComparison.Ordinal);
        var load = Regex.Match(BudgetPanel.Script, "async function budLoad\\(\\)\\{.*?async function budRun", RegexOptions.Singleline).Value;
        Assert.NotEmpty(load);
        // budCoordLoad runs after the GET /budget try/catch closed, so a failing GET /budget cannot skip it.
        var tryEnd = load.IndexOf("catch(e)", StringComparison.Ordinal);
        Assert.True(tryEnd > 0 && load.IndexOf("budCoordLoad()", StringComparison.Ordinal) > tryEnd, "budCoordLoad() must come after the catch of the GET /budget try: " + load);
    }

    [Fact]
    public void Explore_percent_shows_ten_and_merge_toggle_is_unchecked_by_default()
    {
        var explore = Regex.Match(BudgetPanel.SectionHtml, "<input id=\"coord_explore_pct\"[^>]*>").Value;
        Assert.Contains("value=\"10\"", explore, StringComparison.Ordinal);
        var merge = Regex.Match(BudgetPanel.SectionHtml, "<input id=\"coord_merge_requires_owner\"[^>]*>").Value;
        Assert.Contains("type=\"checkbox\"", merge, StringComparison.Ordinal);
        Assert.DoesNotContain("checked", merge, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_toggle_has_the_spec_label() => Assert.Contains("Il merge in main richiede la mia carta", BudgetPanel.Script, StringComparison.Ordinal);

    [Fact]
    public void Script_carries_the_spec_copy()
    {
        Assert.Contains("Impostazioni illeggibili: nessuna assegnazione finché non le salvi di nuovo.", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("readable===false", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("non disponibile", BudgetPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Costs_table_asks_for_7_and_30_days()
    {
        Assert.Contains("\"/orchestrator/costs?group=\"", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("&days=", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("value=\"7\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("value=\"30\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
        foreach (var group in new[] { "run", "executor", "category", "node" })
        {
            Assert.Contains("value=\"" + group + "\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
        }

        foreach (var column in new[] { "p50", "p90", "Errore di stima", "Spreco" })
        {
            Assert.Contains(column, BudgetPanel.SectionHtml, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("innerHTML")]
    [InlineData("outerHTML")]
    [InlineData("insertAdjacentHTML")]
    [InlineData("onclick=")]
    [InlineData("confirm(")]
    [InlineData("alert(")]
    [InlineData("document.write")]
    [InlineData("eval(")]
    public void Section_uses_no_markup_sinks_or_dialogs(string forbidden)
    {
        Assert.DoesNotContain(forbidden, BudgetPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain(forbidden, BudgetPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Section_has_no_inline_handler_and_scopes_its_css_under_budget()
    {
        Assert.DoesNotMatch(InlineEventHandler(), BudgetPanel.Script + BudgetPanel.SectionHtml);
        foreach (var line in BudgetPanel.Css.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.StartsWith("#budget", line.TrimStart(), StringComparison.Ordinal);
        }

        Assert.Contains("#budget .bud-coord", BudgetPanel.Css, StringComparison.Ordinal);
    }

    [Fact]
    public void Saved_values_are_rendered_from_the_response_and_user_data_is_text_only()
    {
        // After Salva the form shows what the server returned, not what was typed.
        Assert.Contains("budCoordFill(await budCall(\"PUT\"", BudgetPanel.Script, StringComparison.Ordinal);
        // The costs table cells are created with budEl (textContent), including the server key.
        Assert.Contains("budEl(\"td\",null,String(r.key", BudgetPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Orchestrator_panel_links_to_the_settings()
    {
        Assert.Contains("<a href=\"#budCoord\">Impostazioni coordinatore</a>", OrchestratorPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"budCoord\"", BudgetPanel.SectionHtml, StringComparison.Ordinal);
    }
}
