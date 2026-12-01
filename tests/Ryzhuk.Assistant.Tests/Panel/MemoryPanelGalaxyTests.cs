using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>MEMLOCAL1D: the Memory panel draws the galaxy (phase 1 of spec 4.7) from the <c>/memories</c> routes, with an accessible list and a status header.</summary>
public sealed partial class MemoryPanelGalaxyTests
{
    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [GeneratedRegex("--mem-area-([a-z]+):(#[0-9a-fA-F]{6})")]
    private static partial Regex AreaVar();

    // Area colours (coordinator pre-step 2026-11-21): WCAG contrast by the relative-luminance formula of docs/design/pannello-strumento/src/tokens.css,
    // every value >= 4.8:1. Dark values on --bg #08090b are the defaults (the panel has no light theme today); the light values on #ffffff are kept
    // here for the day a light theme exists:
    //   projects   dark #4280d7 (5.03:1)  light #2866bd (5.64:1)
    //   owner      dark #9663de (4.87:1)  light #6628bd (8.07:1)
    //   experience dark #d79942 (8.09:1)  light #976620 (4.96:1)
    //   knowledge  dark #42bed7 (9.09:1)  light #1e7c8f (4.84:1)
    //   skills     dark #42d780 (10.68:1) light #1c8246 (4.85:1)
    //   people     dark #d742a5 (4.94:1)  light #bd288c (5.46:1)
    //   economy    dark #d7be42 (10.75:1) light #82711c (4.85:1)
    //   security   dark #da4e4e (4.91:1)  light #bd2828 (6.00:1)
    private static readonly Dictionary<string, string> DarkColours = new()
    {
        ["projects"] = "#4280d7",
        ["owner"] = "#9663de",
        ["experience"] = "#d79942",
        ["knowledge"] = "#42bed7",
        ["skills"] = "#42d780",
        ["people"] = "#d742a5",
        ["economy"] = "#d7be42",
        ["security"] = "#da4e4e",
    };

    [Fact]
    public void MemoryPanel_Galaxy_ReadsMemoriesRoutes()
    {
        var script = MemoryPanel.Script;

        Assert.Contains("memCall(\"GET\",\"/memories/galaxy\")", script, StringComparison.Ordinal);
        Assert.Contains("\"/memories/status\"", script, StringComparison.Ordinal);
        Assert.Contains("\"/memories/\"+encodeURIComponent(", script, StringComparison.Ordinal);
        Assert.Contains("\"/memories/search?mode=", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"/memory/\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\"/memory\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryPanel_Galaxy_DefinesTheIdsAndFunctions()
    {
        foreach (var id in new[] { "id=\"memGalaxy\"", "id=\"memGalaxyList\"", "id=\"memStatus\"", "id=\"memCard\"" })
        {
            Assert.Contains(id, MemoryPanel.SectionHtml, StringComparison.Ordinal);
        }

        foreach (var name in new[] { "function memGalaxyLoad(", "function memGalaxyDraw(", "function memStatusLoad(", "function memCardOpen(" })
        {
            Assert.Contains(name, MemoryPanel.Script, StringComparison.Ordinal);
        }

        Assert.Contains("Memoria locale: ", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("ricerca semantica: ", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("memoria condivisa: ", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("mostrati i 2000 più recenti", MemoryPanel.Script, StringComparison.Ordinal);
        Assert.Contains("fillText(", MemoryPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryPanel_Galaxy_SafeDom()
    {
        var script = MemoryPanel.Script;

        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(", "prompt(" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(InlineEventHandler(), script + MemoryPanel.SectionHtml);
        Assert.DoesNotContain("style=", script + MemoryPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MemoryPanel_Galaxy_ReducedMotionFallbackAndEmptyReason()
    {
        var script = MemoryPanel.Script;

        Assert.Contains("matchMedia(\"(prefers-reduced-motion: reduce)\")", script, StringComparison.Ordinal);
        Assert.Contains("\"Nessun ricordo ancora\"", script, StringComparison.Ordinal);
        Assert.Contains("\"Memoria non raggiungibile: \"", script, StringComparison.Ordinal);
        Assert.Contains("memGalaxyList", script, StringComparison.Ordinal);
        Assert.Contains("memGalaxyList", MemoryPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryPanel_Galaxy_AreaColoursScoped()
    {
        // Every rule of the panel CSS starts with the #memory prefix (one rule per line).
        var rules = MemoryPanel.Css.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.NotEmpty(rules);
        Assert.All(rules, rule => Assert.StartsWith("#memory", rule, StringComparison.Ordinal));
        Assert.DoesNotContain("@media", MemoryPanel.Css, StringComparison.Ordinal);

        var vars = AreaVar().Matches(MemoryPanel.Css).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant(), StringComparer.Ordinal);
        Assert.Equal(DarkColours.Count, vars.Count);
        foreach (var (slug, hex) in DarkColours)
        {
            Assert.Equal(hex, vars[slug]);
        }

        Assert.Contains("#memory .mem-galaxy", MemoryPanel.Css, StringComparison.Ordinal);
    }
}
