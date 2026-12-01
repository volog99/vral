using System.Net;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-A: the «Prova un permesso» form of the Sicurezza lens (read only dry run through GET /policies/simulate).</summary>
public sealed partial class ProvaPermessoPanelTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [GeneratedRegex("<option value=\"([^\"]*)\"")]
    private static partial Regex OptionValue();

    private static string Page() => DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

    private static string SelectBlock(string id)
    {
        var m = Regex.Match(ProvaPermessoPanel.SectionHtml, "<select id=\"" + id + "\"[^>]*>(.*?)</select>", RegexOptions.Singleline);
        Assert.True(m.Success, "select " + id + " missing");
        return m.Groups[1].Value;
    }

    [Fact]
    public void The_script_has_no_markup_sink()
    {
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function" })
        {
            Assert.DoesNotContain(forbidden, ProvaPermessoPanel.Script, StringComparison.Ordinal);
        }

        Assert.Contains("e.textContent=", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotMatch(InlineEventHandler(), ProvaPermessoPanel.Script + ProvaPermessoPanel.SectionHtml);
    }

    [Fact]
    public void Simulator_has_closed_lists_from_the_catalog()
    {
        var html = Page();
        Assert.Equal("sicurezza", PanelHtml.LensOf(html, "provapermesso"));
        Assert.Equal(3, Regex.Matches(ProvaPermessoPanel.SectionHtml, "<select ").Count);

        var permissions = OptionValue().Matches(SelectBlock("simPermission")).Select(m => m.Groups[1].Value).ToList();
        foreach (var name in PermissionCatalog.Names)
        {
            Assert.Contains(WebUtility.HtmlEncode(name), permissions);
        }

        Assert.Equal(PermissionCatalog.Names.Count, permissions.Count);
        Assert.Equal(permissions.OrderBy(p => p, StringComparer.Ordinal).ToList(), permissions);
        Assert.Equal(["owner_command", "self_initiative", "untrusted_content"], OptionValue().Matches(SelectBlock("simOrigin")).Select(m => m.Groups[1].Value).ToList());
        Assert.Equal(["low", "medium", "high", "critical"], OptionValue().Matches(SelectBlock("simRisk")).Select(m => m.Groups[1].Value).ToList());
        Assert.Contains("\"/policies/simulate?permission=\"+encodeURIComponent(", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"&origin=\"+encodeURIComponent(", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("\"&risk=\"+encodeURIComponent(", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("method:\"GET\"", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        Assert.Contains("niente viene eseguito", ProvaPermessoPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains(ProvaPermessoPanel.Script, html, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_field_has_an_italian_explanation()
    {
        Assert.Contains("class=\"help\"", ProvaPermessoPanel.SectionHtml, StringComparison.Ordinal);
        foreach (var text in new[]
        {
            "Permesso: la cosa che l'assistente vorrebbe fare, scelta dall'elenco dei permessi.",
            "Origine: chi ha chiesto l'azione.",
            "Rischio: quanto è delicata l'azione.",
        })
        {
            Assert.Contains(text, ProvaPermessoPanel.SectionHtml, StringComparison.Ordinal);
        }

        foreach (var text in new[]
        {
            "Decisione: la risposta del controllo.",
            "Motivo: perché il controllo ha risposto così.",
            "Nota: un avviso in più sulla prova.",
            "Ipotesi: le condizioni date per vere in questa prova.",
        })
        {
            Assert.Contains(text, ProvaPermessoPanel.Script, StringComparison.Ordinal);
        }

        Assert.Contains("\"help\"", ProvaPermessoPanel.Script, StringComparison.Ordinal);
        foreach (var key in new[] { "in_scope", "irreversible_external", "untainted", "channel" })
        {
            Assert.Contains(key, ProvaPermessoPanel.Script, StringComparison.Ordinal);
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
            Assert.Contains(text, ProvaPermessoPanel.Script, StringComparison.Ordinal);
        }

        var script = ProvaPermessoPanel.Script;
        Assert.Contains("credentials:\"same-origin\"", script, StringComparison.Ordinal);
        foreach (var code in new[] { "401", "403", "404", "400", "503" })
        {
            Assert.Contains("r.status==="+ code, script, StringComparison.Ordinal);
        }

        Assert.Contains("if(r.status===401){simStopped=true;", script, StringComparison.Ordinal);
        Assert.Contains("message", script, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_browser_storage()
    {
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "?token", "&token", "access_token" })
        {
            Assert.DoesNotContain(forbidden, ProvaPermessoPanel.Script, StringComparison.Ordinal);
        }
    }
}
