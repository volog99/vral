using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P1: test helper that answers "which lens holds this section" on the served page, so tests pin containment instead of the
/// removed legacy nav links and the old section order. <see cref="LensMap"/> is the provisional lens mapping of the plan (P12 reworks it).
/// </summary>
internal static class PanelHtml
{
    /// <summary>Lens id, rail label, sections in order. The plan table lists 21 sections; the page has 23: <c>orchestrator</c> sits after <c>goals</c> and <c>mcp</c> after <c>executors</c> (the plan table predates both panels).</summary>
    internal static readonly (string Id, string Label, string[] Sections)[] LensMap =
    [
        ("nucleo", "Nucleo", ["graph", "traces", "perception"]),
        ("adesso", "Adesso", ["overview", "mattino", "perche"]),
        ("lavori", "Lavori", ["roadmap", "goals", "orchestrator", "opportunities", "research", "commercial", "codingtasks"]),
        ("soldi", "Soldi", ["budget", "settimana"]),
        ("sicurezza", "Sicurezza", ["permessi", "provapermesso"]),
        ("sistema", "Sistema", ["health", "environment", "agents", "executors", "mcp", "quality", "benchmarks", "availability"]),
        ("memoria", "Memoria", ["memory", "puliziaricordi"]),
    ];

    /// <summary>Every section id the page holds: the lens sections and the chat in the Filo.</summary>
    internal static IEnumerable<string> AllSectionIds => LensMap.SelectMany(l => l.Sections).Append("chat");

    private static readonly Regex SheetOpen = new("<div class=\"sheet\" id=\"lens-([a-z]+)\"", RegexOptions.CultureInvariant);

    /// <summary>
    /// The <c>data-lens</c> of the sheet whose open tag comes before <c>id="{sectionId}"</c> and whose matching close comes after it;
    /// <c>"filo"</c> when the section is inside <c>id="filo"</c>; <c>null</c> otherwise.
    /// </summary>
    internal static string? LensOf(string html, string sectionId)
    {
        var at = Regex.Match(html, "\\sid=\"" + Regex.Escape(sectionId) + "\"", RegexOptions.CultureInvariant);
        if (!at.Success)
        {
            return null;
        }

        foreach (Match sheet in SheetOpen.Matches(html))
        {
            if (Contains(html, sheet.Index, "div", at.Index))
            {
                return sheet.Groups[1].Value;
            }
        }

        var filo = html.IndexOf("<section class=\"filo\" id=\"filo\"", StringComparison.Ordinal);
        return filo >= 0 && Contains(html, filo, "section", at.Index) ? "filo" : null;
    }

    /// <summary>True when <paramref name="position"/> lies inside the element that opens at <paramref name="openIndex"/> (depth count over its tag name).</summary>
    private static bool Contains(string html, int openIndex, string tag, int position)
    {
        if (position <= openIndex)
        {
            return false;
        }

        var depth = 0;
        foreach (Match m in Regex.Matches(html[openIndex..], "<" + tag + "\\b|</" + tag + ">", RegexOptions.CultureInvariant))
        {
            var absolute = openIndex + m.Index;
            if (absolute > position && depth > 0)
            {
                return true;
            }

            depth += m.Value[1] == '/' ? -1 : 1;
            if (depth == 0)
            {
                return position > openIndex && position < absolute;
            }
        }

        return false;
    }
}
