using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANELTEST1 (PLAN-1017 P10): drives the real <c>/assistant</c> panel in a headless Chrome/Edge (Playwright .NET, driver only,
/// no browser download) against the production host started by <see cref="HostProcessFixture"/> (temp data dir, ephemeral port,
/// never the owner's data). Covers the "Salute" section and an axe-core accessibility pass.
/// <para>
/// Vendored accessibility engine: <c>Assets/axe.min.js</c> = axe-core 4.14.0 (published 2026-10-05 on npm, MPL-2.0 header kept),
/// obtained with <c>npm pack axe-core@4.14.0</c>, sha256 20c09fe157a8a34a30e241aaa1fcdade657734f08ab379ecfbeb7d45cc46e878.
/// It is injected with a CDP evaluate (no network, not subject to the page CSP).
/// </para>
/// <para>
/// The tests skip only when no Chrome/Edge is installed; a missing panel element makes them fail (waits throw on timeout).
/// Every wait is a polled browser condition bounded by a named timeout, never a fixed sleep.
/// </para>
/// </summary>
[Trait("Category", "Slow")]
public sealed class PanelBrowserTests : IAsyncLifetime
{
    /// <summary>Upper bound for page load and for the health table to be rendered after login.</summary>
    private const float PanelReadyTimeoutMs = 20_000;

    /// <summary>Upper bound for the Ricontrolla round trip (button re-enabled and a result message shown).</summary>
    private const float RecheckTimeoutMs = 20_000;

    /// <summary>Upper bound for axe-core to scan the whole page.</summary>
    private static readonly TimeSpan AxeTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The health report lists at least this many checks (brief criterion 2).</summary>
    private const int MinHealthRows = 10;

    private string? _browserPath;
    private HostProcessFixture? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        _browserPath = PanelBrowser.FindExecutable();
        if (_browserPath is null)
        {
            return; // every test skips with a clear reason; nothing to start.
        }

        _host = await HostProcessFixture.StartAsync("rz-assistant-panel-browser-");
        try
        {
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                ExecutablePath = _browserPath,
            });
        }
        catch
        {
            await DisposeAsync(); // xunit does not call DisposeAsync when InitializeAsync throws.
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_browser is not null)
            {
                await _browser.CloseAsync();
            }
        }
        finally
        {
            try
            {
                _playwright?.Dispose();
            }
            finally
            {
                if (_host is not null)
                {
                    await _host.DisposeAsync();
                }
            }
        }
    }

    [SkippableFact]
    public async Task PanelShowsHealthSectionAfterLogin()
    {
        var page = await LoginAsync();

        Assert.Equal("Salute", (await page.Locator("#health h2").InnerTextAsync()).Trim());
        Assert.Equal("Ricontrolla", (await page.Locator("#hlRecheck").InnerTextAsync()).Trim());
        Assert.Equal(1, await page.Locator("#lens-sistema #health").CountAsync());
        var rows = await page.Locator("#hlList tbody tr").CountAsync();
        Assert.True(rows >= MinHealthRows, $"expected at least {MinHealthRows} health rows, found {rows}");
    }

    [SkippableFact]
    public async Task RecheckKeepsTable()
    {
        var page = await LoginAsync();
        var before = await page.Locator("#hlList tbody tr").CountAsync();

        // The health section sits in the Sistema lens sheet: open it through the rail before clicking inside it.
        await page.Locator("#rail [data-lens=sistema]").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('lens-sistema').classList.contains('open')");
        await page.Locator("#hlRecheck").ClickAsync();
        // Done when the button is enabled again AND a result message (success or the rate-limit text) replaced "Controllo in corso…".
        await page.WaitForFunctionAsync(
            "() => !document.getElementById('hlRecheck').disabled && ['', 'Controllo in corso…'].indexOf(document.getElementById('hlStatus').textContent) < 0",
            null,
            new PageWaitForFunctionOptions { Timeout = RecheckTimeoutMs });

        Assert.True(await page.Locator("#hlRecheck").IsEnabledAsync());
        Assert.Equal(before, await page.Locator("#hlList tbody tr").CountAsync());
    }

    [SkippableFact]
    public async Task PanelHasNoSeriousAccessibilityViolations()
    {
        var page = await LoginAsync();

        var violations = await RunAxeAsync(page);

        var blocking = violations.Where(v => v.Impact is "serious" or "critical").ToList();
        Assert.True(blocking.Count == 0, "axe serious/critical violations: " + string.Join("; ", blocking.Select(v => v.Describe())));
    }

    [SkippableFact]
    public async Task PanelHasNoSeriousAccessibilityViolationsWithALensOpen()
    {
        var page = await LoginAsync();

        foreach (var lens in new[] { "soldi", "sistema" })
        {
            // Open the lens through the rail as the owner does; the sheet that is open must be what axe scans.
            await page.Locator($"#rail [data-lens={lens}]").ClickAsync();
            await page.WaitForFunctionAsync(
                "(id) => document.getElementById('lens-' + id).classList.contains('open')",
                lens);
            // The sheet fades in over 120 ms: axe reads the blended colours of a half-visible sheet (opacity 0.85 gave a false 3.66:1 on the close hint),
            // so the scan starts once the fade has ended. Not a looser check: the same contrast rule runs on the final colours.
            await page.WaitForFunctionAsync(
                "(id) => getComputedStyle(document.getElementById('lens-' + id)).opacity === '1'",
                lens);

            var violations = await RunAxeAsync(page);

            var blocking = violations.Where(v => v.Impact is "serious" or "critical").ToList();
            Assert.True(blocking.Count == 0, $"axe serious/critical violations with lens {lens} open: " + string.Join("; ", blocking.Select(v => v.Describe())));
        }
    }

    private async Task<IPage> LoginAsync()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));

        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PanelReadyTimeoutMs);

        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        // The connect click loads GET /health; wait until the table is rendered.
        await page.WaitForFunctionAsync(
            "(min) => document.querySelectorAll('#hlList tbody tr').length >= min",
            MinHealthRows,
            new PageWaitForFunctionOptions { Timeout = PanelReadyTimeoutMs });
        return page;
    }

    private static async Task<List<AxeViolation>> RunAxeAsync(IPage page)
    {
        var axeSource = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Panel", "Assets", "axe.min.js"));
        await page.EvaluateAsync(axeSource);

        var json = await page.EvaluateAsync<JsonElement>(
            "async () => { const r = await axe.run(document, { resultTypes: ['violations'] }); " +
            "return r.violations.map(v => ({ id: v.id, impact: v.impact, help: v.help, nodes: v.nodes.map(n => n.target.join(' ')) })); }")
            .WaitAsync(AxeTimeout);

        var list = new List<AxeViolation>();
        foreach (var item in json.EnumerateArray())
        {
            list.Add(new AxeViolation(
                item.GetProperty("id").GetString() ?? string.Empty,
                item.GetProperty("impact").GetString() ?? string.Empty,
                item.GetProperty("help").GetString() ?? string.Empty,
                item.GetProperty("nodes").EnumerateArray().Select(n => n.GetString() ?? string.Empty).Take(3).ToArray()));
        }

        return list;
    }

    private sealed record AxeViolation(string Id, string Impact, string Help, string[] Nodes)
    {
        public string Describe() => $"{Id} ({Impact}): {Help} [{string.Join(" | ", Nodes)}]";
    }
}
