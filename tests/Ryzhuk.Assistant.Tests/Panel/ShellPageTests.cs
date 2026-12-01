using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>PANEL-P1 Task 2: the served page (in-process host, ephemeral port, temp data root) carries the new tokens, inlined fonts and a title that stays first.</summary>
[Trait("Category", "Slow")]
public sealed class ShellPageTests : IDisposable
{
    // The title carries the instance display name (ProductInfo.DefaultDisplayName "Carlo" on a fresh host), so match its shape, not a fixed name.
    private const string PanelMarker = "<meta name=\"ryzhuk-assistant-panel\"";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-shellpage-" + Guid.NewGuid().ToString("n"));

    public ShellPageTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Page_has_no_banned_visual_effects()
    {
        var html = await GetPageAsync();

        Assert.True(html.Length > 100_000, "the page must carry the inlined fonts; length " + html.Length);
        foreach (var banned in ShellPanelTests.BannedEffects)
        {
            Assert.DoesNotContain(banned, html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Page_has_a_single_root_block_with_the_new_tokens()
    {
        var html = await GetPageAsync();

        Assert.Single(Regex.Matches(html, Regex.Escape(":root{")));
        Assert.DoesNotContain("--bg:#0b1020", html, StringComparison.Ordinal);
        Assert.Contains("--bg:#08090b", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Title_comes_first_before_the_inlined_fonts()
    {
        var html = await GetPageAsync();

        var titleMatch = Regex.Match(html, "<title>Pannello [^<]+</title>");
        var title = titleMatch.Success ? titleMatch.Index : -1;
        var marker = html.IndexOf(PanelMarker, StringComparison.Ordinal);
        var firstStyle = html.IndexOf("<style", StringComparison.OrdinalIgnoreCase);
        var firstFont = html.IndexOf("@font-face", StringComparison.Ordinal);
        Assert.True(title >= 0, "title missing");
        Assert.True(title < 4096, "title at " + title);
        Assert.True(firstStyle >= 0 && title < firstStyle, $"title {title} must precede first <style at {firstStyle}");
        // HealthProbes reads only the first 64 KiB for the panel marker: it must sit before the fonts too.
        Assert.True(marker >= 0 && marker < firstFont, $"panel marker at {marker} must precede the fonts at {firstFont}");
        Assert.True(firstFont > title, $"fonts at {firstFont} must come after the title at {title}");
    }

    [Fact]
    public async Task Every_section_is_in_exactly_one_lens_as_mapped()
    {
        var html = await GetPageAsync();

        foreach (var (lens, _, sections) in PanelHtml.LensMap)
        {
            foreach (var section in sections)
            {
                Assert.Equal(lens, PanelHtml.LensOf(html, section));
            }
        }

        Assert.Equal("filo", PanelHtml.LensOf(html, "chat"));
        foreach (var section in PanelHtml.AllSectionIds)
        {
            Assert.Single(Regex.Matches(html, "\\sid=\"" + section + "\""));
        }

        // The sections sit in mapping order inside each sheet.
        foreach (var (_, _, sections) in PanelHtml.LensMap)
        {
            var positions = sections.Select(s => html.IndexOf("id=\"" + s + "\"", StringComparison.Ordinal)).ToList();
            Assert.Equal(positions.OrderBy(p => p).ToList(), positions);
        }
    }

    [Fact]
    public async Task Rail_lists_the_seven_lenses_in_order()
    {
        var html = await GetPageAsync();

        var rail = Regex.Match(html, "<nav class=\"rail\" id=\"rail\" aria-label=\"Lenti\">.*?</nav>", RegexOptions.Singleline);
        Assert.True(rail.Success, "rail missing");
        var lenses = Regex.Matches(rail.Value, "<a class=\"lens\" href=\"#([a-z]+)\" data-lens=\"([a-z]+)\" aria-current=\"false\">.*?</a>", RegexOptions.Singleline);
        Assert.Equal(PanelHtml.LensMap.Select(l => l.Id), lenses.Select(m => m.Groups[2].Value));
        Assert.Equal(PanelHtml.LensMap.Select(l => l.Id), lenses.Select(m => m.Groups[1].Value));
        for (var i = 0; i < lenses.Count; i++)
        {
            Assert.EndsWith(PanelHtml.LensMap[i].Label + "</a>", lenses[i].Value, StringComparison.Ordinal);
            Assert.Contains("<svg aria-hidden=\"true\"", lenses[i].Value, StringComparison.Ordinal);
        }

        // «Filo» comes first and is not a lens; Memoria is last, after a spacer.
        Assert.StartsWith("<nav class=\"rail\" id=\"rail\" aria-label=\"Lenti\">\n<a class=\"rail-filo\" href=\"#filo\">Filo</a>", rail.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"lens\" href=\"#filo\"", rail.Value, StringComparison.Ordinal);
        Assert.Contains("<span class=\"rail-sp\"></span>\n<a class=\"lens\" href=\"#memoria\"", rail.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closed_sheets_are_inert_in_the_served_html()
    {
        var html = await GetPageAsync();

        var sheets = Regex.Matches(html, "<div class=\"sheet\"[^>]*>");
        Assert.Equal(PanelHtml.LensMap.Length, sheets.Count);
        foreach (var (id, label, _) in PanelHtml.LensMap)
        {
            var open = $"<div class=\"sheet\" id=\"lens-{id}\" data-lens=\"{id}\" role=\"dialog\" aria-modal=\"false\" aria-labelledby=\"lens-{id}-t\" inert>";
            Assert.Contains(open, html, StringComparison.Ordinal);
            Assert.Contains($"<div class=\"sh-head\"><h2 id=\"lens-{id}-t\" tabindex=\"-1\">{label}</h2><a class=\"btn\" href=\"#filo\" data-close>Chiudi <kbd>Esc</kbd></a></div>\n<div class=\"sh-body\">", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(" open ", string.Join(' ', sheets.Select(s => s.Value)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shell_keeps_title_and_legacy_ids()
    {
        var html = await GetPageAsync();

        var title = Regex.Match(html, "<title>Pannello [^<]+</title>");
        Assert.True(title.Success && title.Index < html.IndexOf("<style", StringComparison.Ordinal), "the title must stay before any <style>");
        Assert.Contains("<header class=\"battito\" id=\"battito\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--BATTITO-->", html, StringComparison.Ordinal);
        Assert.Contains("<main class=\"main\" id=\"main\">", html, StringComparison.Ordinal);
        Assert.Contains("<section class=\"filo\" id=\"filo\" aria-label=\"Conversazione con l'assistente\">", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"filo\"", StringComparison.Ordinal) < html.IndexOf("id=\"lens-nucleo\"", StringComparison.Ordinal), "#filo comes before the sheets");
        foreach (var id in new[] { "token", "connect", "panelLogout", "connection", "message", "conn", "rail", "main", "filo", "chInput" }.Concat(PanelHtml.AllSectionIds))
        {
            Assert.Single(Regex.Matches(html, "\\sid=\"" + id + "\""));
        }

        Assert.Contains("data-panel-session=", html, StringComparison.Ordinal);
        Assert.Contains("Il pannello è locale.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connection_row_is_outside_filo_and_sheets()
    {
        var html = await GetPageAsync();

        Assert.Contains("<div class=\"conn\" id=\"conn\">", html, StringComparison.Ordinal);
        foreach (var id in new[] { "token", "connect", "panelLogout", "connection", "message", "conn" })
        {
            Assert.Null(PanelHtml.LensOf(html, id));
        }
    }

    [Fact]
    public async Task Legacy_layout_selectors_are_gone()
    {
        var html = await GetPageAsync();

        foreach (var gone in new[] { "header{", "nav{", "nav a{", ".layout{", "<nav aria-label=\"Sezioni", "class=\"layout\"" })
        {
            Assert.DoesNotContain(gone, html, StringComparison.Ordinal);
        }

        Assert.Contains("grid-template-rows:64px auto minmax(0,1fr)", html, StringComparison.Ordinal);
        Assert.Contains("grid-template-columns:76px minmax(0,1fr)", html, StringComparison.Ordinal);
    }

    private async Task<string> GetPageAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            return await client.GetStringAsync("/assistant");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
