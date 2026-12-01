using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANELNEW1-B: the assertions the three read-only modules (Settimana, Mattino, Pulizia ricordi) share.</summary>
internal static partial class ReadOnlyPanelAsserts
{
    internal const string Expired = "Accesso scaduto: inserisci di nuovo il token del proprietario.";
    internal const string OwnerOnly = "Solo il proprietario può vedere questo.";
    internal const string NotFound = "Funzione non trovata su questo servizio.";
    internal const string Unavailable = "Servizio non disponibile ora: riprova più tardi.";
    internal const string NoAnswer = "Il servizio non risponde.";

    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    internal static void NoMarkupSink(string script, string sectionHtml)
    {
        Assert.NotEmpty(script);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        Assert.Contains("document.createElement(tag)", script, StringComparison.Ordinal);
        Assert.Contains(".textContent=", script, StringComparison.Ordinal);
        Assert.DoesNotMatch(InlineEventHandler(), script + sectionHtml);
    }

    internal static void NoBrowserStorage(string script)
    {
        Assert.NotEmpty(script);
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "?token=", "&token=", "access_token", "document.cookie" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        Assert.Contains("authHeaders()", script, StringComparison.Ordinal);
        // The owner routes answer 400 without the owner origin headers (the host test pins the real call).
        Assert.Contains("\"X-Ryzhuk-Origin-Type\":\"owner_command\"", script, StringComparison.Ordinal);
        Assert.Contains("\"X-Ryzhuk-Origin-Channel\":\"assistant_owner_session\"", script, StringComparison.Ordinal);
        Assert.Contains("credentials:\"same-origin\"", script, StringComparison.Ordinal);
    }

    /// <summary>The module has its own fetch that tells the statuses apart; a 401 stops the automatic loads; no timer at all.</summary>
    internal static void ErrorStatesArePlainItalian(string script, string prefix)
    {
        Assert.NotEmpty(script);
        foreach (var text in new[] { Expired, OwnerOnly, NotFound, Unavailable, NoAnswer })
        {
            Assert.Contains(text, script, StringComparison.Ordinal);
        }

        Assert.Contains("r.status===401", script, StringComparison.Ordinal);
        Assert.Contains("r.status===403", script, StringComparison.Ordinal);
        Assert.Contains("r.status===404", script, StringComparison.Ordinal);
        Assert.Contains("r.status===503", script, StringComparison.Ordinal);
        Assert.Contains(prefix + "Stopped=true", script, StringComparison.Ordinal);
        Assert.Contains("if(" + prefix + "Stopped)return", script, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", script, StringComparison.Ordinal);
        Assert.DoesNotContain("setTimeout", script, StringComparison.Ordinal);
    }

    /// <summary>Every shown field is a row whose last child is a <c>help</c> line; the helper and its use are pinned here.</summary>
    internal static void HelpRowHelper(string script, string prefix)
    {
        Assert.Contains("function " + prefix + "Row(", script, StringComparison.Ordinal);
        Assert.Contains("\"help\"", script, StringComparison.Ordinal);
    }

    internal static void RefreshButton(string sectionHtml, string buttonId)
    {
        Assert.Contains("<button id=\"" + buttonId + "\"", sectionHtml, StringComparison.Ordinal);
        Assert.Contains("Aggiorna", sectionHtml, StringComparison.Ordinal);
        Assert.Contains("class=\"help\"", sectionHtml, StringComparison.Ordinal);
    }
}
