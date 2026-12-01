using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;
using System.Reflection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Missions;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-A: the «Perché?» button on every approval and mission row of the Adesso lens (read only, Italian, text only).</summary>
public sealed partial class PerchePanelTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    private static string Page() => DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

    [Fact]
    public void The_script_has_no_markup_sink()
    {
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function" })
        {
            Assert.DoesNotContain(forbidden, PerchePanel.Script, StringComparison.Ordinal);
        }

        Assert.Contains("e.textContent=", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("document.createElement(tag)", PerchePanel.Script, StringComparison.Ordinal);
        Assert.DoesNotMatch(InlineEventHandler(), PerchePanel.Script + PerchePanel.SectionHtml);
    }

    [Fact]
    public void Adesso_lens_has_why_button_for_approvals_and_missions()
    {
        var html = Page();

        Assert.Equal("adesso", PanelHtml.LensOf(html, "perche"));
        Assert.Contains("Da decidere e missioni", PerchePanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("Perché?", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"/decisions\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"/missions\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"/explain/approval/\"+encodeURIComponent(", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"/explain/mission/\"+encodeURIComponent(", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("method:\"GET\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:\"POST\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:\"PUT\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:\"PATCH\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("method:\"DELETE\"", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains(PerchePanel.Script, html, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_field_has_an_italian_explanation()
    {
        Assert.Contains("class=\"help\"", PerchePanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("\"help\"", PerchePanel.Script, StringComparison.Ordinal);
        foreach (var text in new[]
        {
            "Sommario: in una frase, che cosa è successo e perché.",
            "Passi: le azioni registrate che riguardano questo elemento, dalla più vecchia alla più recente.",
            "Quando: data e ora in cui il passo è stato registrato.",
            "Azione: che cosa è stato fatto o chiesto.",
            "Esito: come è andato il passo.",
            "Motivo: perché il sistema ha deciso così.",
            "Permesso: la capacità coinvolta nel passo.",
            "Rischio: quanto è delicato il passo.",
            "Mostrati solo i passi più recenti",
            "Registro non verificato: la spiegazione potrebbe essere incompleta",
        })
        {
            Assert.Contains(text, PerchePanel.Script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Error_states_are_plain_italian()
    {
        foreach (var text in new[]
        {
            "Accesso scaduto: inserisci di nuovo il token del proprietario.",
            "Solo il proprietario può vedere questo.",
            "Elemento non trovato: forse è già stato chiuso.",
            "Servizio non disponibile ora: riprova più tardi.",
            "Il servizio non risponde.",
        })
        {
            Assert.Contains(text, PerchePanel.Script, StringComparison.Ordinal);
        }

        var script = PerchePanel.Script;
        Assert.Contains("credentials:\"same-origin\"", script, StringComparison.Ordinal);
        Assert.Contains("r.status===401", script, StringComparison.Ordinal);
        Assert.Contains("r.status===403", script, StringComparison.Ordinal);
        Assert.Contains("r.status===404", script, StringComparison.Ordinal);
        Assert.Contains("r.status===400", script, StringComparison.Ordinal);
        Assert.Contains("r.status===503", script, StringComparison.Ordinal);
        // A 401 stops: no further automatic request is scheduled.
        Assert.Contains("if(r.status===401){whyStopped=true;", script, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_states_are_shown()
    {
        Assert.Contains("Nessuna approvazione in attesa.", PerchePanel.Script, StringComparison.Ordinal);
        Assert.Contains("Nessuna missione.", PerchePanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_browser_storage()
    {
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "?token", "&token", "access_token" })
        {
            Assert.DoesNotContain(forbidden, PerchePanel.Script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_section_css_is_scoped_and_has_no_shadow_or_blur()
    {
        Assert.Contains("<section class=\"card\" id=\"perche\">", PerchePanel.SectionHtml, StringComparison.Ordinal);
        Assert.All(PerchePanel.Css.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.StartsWith("#perche", line, StringComparison.Ordinal));
        foreach (var forbidden in new[] { "box-shadow", "blur(", "text-shadow" })
        {
            Assert.DoesNotContain(forbidden, PerchePanel.Css, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("const whyMissionStates=\\{(?<body>[^}]*)\\}")]
    private static partial Regex MissionStatesMap();

    [GeneratedRegex("(?<key>[a-z_]+):\"(?<label>[^\"]+)\"")]
    private static partial Regex MapEntry();

    [Fact]
    public void Mission_states_cover_the_server_vocabulary()
    {
        // The closed vocabulary the server really sends: every MissionStatus value through the private ToPublicStatus.
        var toPublic = typeof(MissionService).GetMethod("ToPublicStatus", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(toPublic);
        var server = Enum.GetValues<MissionStatus>().Select(s => (string)toPublic.Invoke(null, [s])!).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("paused", server);
        Assert.Contains("failed", server);

        var map = MissionStatesMap().Match(PerchePanel.Script);
        Assert.True(map.Success, "whyMissionStates map not found");
        var entries = MapEntry().Matches(map.Groups["body"].Value).ToDictionary(m => m.Groups["key"].Value, m => m.Groups["label"].Value, StringComparer.Ordinal);

        Assert.Equal(server.OrderBy(k => k, StringComparer.Ordinal), entries.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.All(entries.Values, label => Assert.False(string.IsNullOrWhiteSpace(label)));
        // An unknown value stays raw text.
        Assert.Contains("Object.hasOwn(whyMissionStates,m.status)?whyMissionStates[m.status]:m.status", PerchePanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Approval_risk_has_italian_label()
    {
        var script = PerchePanel.Script;
        foreach (var text in new[] { "low:\"BASSO\"", "medium:\"MEDIO\"", "high:\"ALTO\"", "external:\"ESTERNO\"" })
        {
            Assert.Contains(text, script, StringComparison.Ordinal);
        }

        Assert.Contains("Rischio:", script, StringComparison.Ordinal);
        Assert.Contains("Object.hasOwn(whyRisk,i.risk)", script, StringComparison.Ordinal);
        Assert.Contains("whyRiskHelp", script, StringComparison.Ordinal);
    }
}
