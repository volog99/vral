using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>MEMTEMP1B: the Memory panel offers «Non più vero» (inline confirm) and «Storico» (text-only history list).</summary>
public sealed partial class MemoryPanelTemporalTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [Fact]
    public void MemoryPanel_Temporal_UsesSafeDomAndTheNewRoutes()
    {
        var script = MemoryPanel.Script;

        Assert.Contains("memCall(\"POST\",\"/working-memory/\"+encodeURIComponent(id)+\"/invalidate\")", script, StringComparison.Ordinal);
        Assert.Contains("memCall(\"GET\",\"/working-memory/\"+encodeURIComponent(it.id)+\"/history\")", script, StringComparison.Ordinal);
        Assert.Contains("\"Non più vero\"", script, StringComparison.Ordinal);
        Assert.Contains("\"Storico\"", script, StringComparison.Ordinal);
        Assert.Contains("Nessuna versione precedente.", script, StringComparison.Ordinal);
        Assert.Contains("\"mem-history\"", script, StringComparison.Ordinal);
        Assert.Contains("#memory .mem-history", MemoryPanel.Css, StringComparison.Ordinal);

        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(InlineEventHandler(), script + MemoryPanel.SectionHtml);
        Assert.DoesNotContain("style=", script + MemoryPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
    }
}
