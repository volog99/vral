using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-B (e): the read-only morning cards in the Adesso lens, fed by <c>GET /summary/morning</c> (never the POST that writes the ledger).</summary>
public sealed class MattinoPanelTests
{
    private const string Script = MattinoPanel.Script;

    [Fact]
    public void The_script_has_no_markup_sink() => ReadOnlyPanelAsserts.NoMarkupSink(Script, MattinoPanel.SectionHtml);

    [Fact]
    public void Morning_cards_are_capped_at_seven_with_others_line()
    {
        Assert.Contains("<section class=\"card\" id=\"mattino\">", MattinoPanel.SectionHtml, StringComparison.Ordinal);
        ReadOnlyPanelAsserts.RefreshButton(MattinoPanel.SectionHtml, "mtRefresh");
        Assert.Contains("\"/v1/assistant/summary/morning\"", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("POST", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:", Script, StringComparison.Ordinal);
        Assert.Contains("mtMaxCards=7", Script, StringComparison.Ordinal);
        Assert.Contains(".slice(0,mtMaxCards)", Script, StringComparison.Ordinal);
        Assert.Contains("\"altre \"", Script, StringComparison.Ordinal);
        Assert.Contains("goal_title", Script, StringComparison.Ordinal);
        Assert.Contains("priority", Script, StringComparison.Ordinal);
        // The action is plain text (method and path), never a link.
        Assert.Contains("c.action", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("createElement(\"a\")", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"a\",", Script, StringComparison.Ordinal);
        Assert.DoesNotContain(".href", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_field_has_an_italian_explanation()
    {
        ReadOnlyPanelAsserts.HelpRowHelper(Script, "mt");
        foreach (var field in new[] { "Obiettivo", "Priorità", "Dove guardare" })
        {
            Assert.Contains("mtRow(\"" + field + "\"", Script, StringComparison.Ordinal);
        }

        Assert.Contains("mtRow(\"Altre schede\"", Script, StringComparison.Ordinal);
        Assert.Contains("mtEl(\"div\",\"label\",c.text)", Script, StringComparison.Ordinal);
        Assert.Contains("class=\"help\"", MattinoPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Error_states_are_plain_italian() => ReadOnlyPanelAsserts.ErrorStatesArePlainItalian(Script, "mt");

    [Fact]
    public void Empty_states_are_shown()
    {
        Assert.Contains("Nessuna cosa da segnalare stamattina.", Script, StringComparison.Ordinal);
        Assert.Contains("Premi “Aggiorna” per vedere le schede del mattino.", MattinoPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_browser_storage() => ReadOnlyPanelAsserts.NoBrowserStorage(Script);
}
