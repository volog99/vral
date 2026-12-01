using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-B (d): the read-only «Pulizia ricordi» view in the Memoria lens, fed by <c>GET /memory/hygiene</c>.</summary>
public sealed class PuliziaRicordiPanelTests
{
    private const string Script = PuliziaRicordiPanel.Script;

    [Fact]
    public void The_script_has_no_markup_sink() => ReadOnlyPanelAsserts.NoMarkupSink(Script, PuliziaRicordiPanel.SectionHtml);

    [Fact]
    public void Hygiene_view_has_three_sections_and_reuses_existing_actions()
    {
        Assert.Contains("<section class=\"card\" id=\"puliziaricordi\">", PuliziaRicordiPanel.SectionHtml, StringComparison.Ordinal);
        ReadOnlyPanelAsserts.RefreshButton(PuliziaRicordiPanel.SectionHtml, "hyRefresh");
        Assert.Contains("\"/v1/assistant/memory/hygiene\"", Script, StringComparison.Ordinal);
        foreach (var key in new[] { "stale_hypotheses", "contradictions", "retention_due" })
        {
            Assert.Contains("\"" + key + "\"", Script, StringComparison.Ordinal);
        }

        foreach (var title in new[] { "Ipotesi vecchie", "Ricordi in contraddizione", "Da riassumere o cancellare" })
        {
            Assert.Contains(title, Script, StringComparison.Ordinal);
        }

        Assert.Contains("Mostrati ", Script, StringComparison.Ordinal);
        Assert.Contains(" di ", Script, StringComparison.Ordinal);
        Assert.Contains("note_it", Script, StringComparison.Ordinal);
        // «Dimentica» reuses the existing two-step confirmation; the page never uses the path the server sends.
        Assert.Contains("memAskInvalidate(meta,id)", Script, StringComparison.Ordinal);
        Assert.Contains("hyForget(box,it.id,", Script, StringComparison.Ordinal);
        Assert.Contains("hyForget(box,it.other_id,", Script, StringComparison.Ordinal);
        Assert.DoesNotContain(".path", Script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"path\"", Script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("method:", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"POST\"", Script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"PATCH\"", Script, StringComparison.Ordinal);
        Assert.Contains("Correggi dall'elenco Memoria qui sopra", Script, StringComparison.Ordinal);
        Assert.Contains("\"dimentica\"", Script, StringComparison.Ordinal);
        Assert.Contains("\"correggi_o_conferma\"", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_field_has_an_italian_explanation()
    {
        ReadOnlyPanelAsserts.HelpRowHelper(Script, "hy");
        foreach (var field in new[] { "Perché", "In contrasto con", "Da trattare entro" })
        {
            Assert.Contains("hyRow(\"" + field + "\"", Script, StringComparison.Ordinal);
        }

        Assert.Contains("hyEl(\"div\",\"label\",it.text)", Script, StringComparison.Ordinal);
        Assert.Contains("hyEl(\"p\",\"help\"", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Error_states_are_plain_italian() => ReadOnlyPanelAsserts.ErrorStatesArePlainItalian(Script, "hy");

    [Fact]
    public void Empty_states_are_shown()
    {
        Assert.Contains("Niente da sistemare in questa parte.", Script, StringComparison.Ordinal);
        Assert.Contains("Premi “Aggiorna” per cercare ricordi da pulire.", PuliziaRicordiPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_browser_storage() => ReadOnlyPanelAsserts.NoBrowserStorage(Script);
}
