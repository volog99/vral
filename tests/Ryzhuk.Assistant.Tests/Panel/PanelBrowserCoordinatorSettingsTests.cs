using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// COORD13 fix round: behavioural browser tests of the "Impostazioni coordinatore" form in the real <c>/assistant</c> panel
/// (production host from <see cref="HostProcessFixture"/>, temp data dir). Only the coordinator settings route is stubbed.
/// A Save on a form that was never loaded would PUT all-null limits and switch "merge requires owner" off, so it must send nothing.
/// Skipped (= not run) only when no Chrome/Edge is installed.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PanelBrowserCoordinatorSettingsTests : IAsyncLifetime
{
    private const float PanelReadyTimeoutMs = 20_000;
    private const string SettingsRoute = "**/v1/assistant/orchestrator/settings";

    private const string LoadedJson = "{\"coord_run_eur\":2.5,\"coord_node_eur\":1,\"coord_day_eur\":10,\"coord_explore_pct\":15,\"coord_merge_requires_owner\":true,\"readable\":true}";

    private string? _browserPath;
    private HostProcessFixture? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        _browserPath = PanelBrowser.FindExecutable();
        if (_browserPath is null)
        {
            return;
        }

        _host = await HostProcessFixture.StartAsync("rz-assistant-coord-settings-");
        try
        {
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, ExecutablePath = _browserPath });
        }
        catch
        {
            await DisposeAsync();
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
    public async Task Save_on_a_form_that_failed_to_load_sends_nothing()
    {
        var puts = new List<string>();
        var page = await NewPageAsync(async route =>
        {
            if (route.Request.Method == "PUT")
            {
                puts.Add(route.Request.PostData ?? string.Empty);
                await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = LoadedJson });
                return;
            }

            await route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{\"error\":\"boom\"}" });
        });

        await ConnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('coordStatus').textContent !== ''");
        await page.Locator("#coord_explore_pct").FillAsync("20");
        await page.Locator("#coordSave").ClickAsync();

        await page.WaitForFunctionAsync("() => document.getElementById('coordStatus').textContent.indexOf('Impostazioni non caricate') === 0");
        Assert.Equal("Impostazioni non caricate: premi Collega e aggiorna", (await page.Locator("#coordStatus").InnerTextAsync()).Trim());
        Assert.Empty(puts);
    }

    [SkippableFact]
    public async Task Save_after_a_successful_load_sends_the_five_loaded_values()
    {
        var puts = new List<string>();
        var page = await NewPageAsync(async route =>
        {
            if (route.Request.Method == "PUT")
            {
                puts.Add(route.Request.PostData ?? string.Empty);
            }

            await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = LoadedJson });
        });

        await ConnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('coord_run_eur').value === '2,5'");
        await page.Locator("#coord_explore_pct").FillAsync("20");
        await page.Locator("#coordSave").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('coordStatus').textContent === 'Impostazioni salvate.'");

        var body = Assert.Single(puts);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal(2.5, root.GetProperty("coord_run_eur").GetDouble());
        Assert.Equal(1, root.GetProperty("coord_node_eur").GetDouble());
        Assert.Equal(10, root.GetProperty("coord_day_eur").GetDouble());
        Assert.Equal(20, root.GetProperty("coord_explore_pct").GetInt32());
        Assert.True(root.GetProperty("coord_merge_requires_owner").GetBoolean());
    }

    [SkippableFact]
    public async Task A_stale_settings_GET_landing_after_a_PUT_does_not_overwrite_the_form()
    {
        const string savedJson = "{\"coord_run_eur\":7,\"coord_node_eur\":3,\"coord_day_eur\":30,\"coord_explore_pct\":25,\"coord_merge_requires_owner\":false,\"readable\":true}";
        var getCount = 0;
        var heldGetSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHeldGet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = await NewPageAsync(async route =>
        {
            if (route.Request.Method == "PUT")
            {
                await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = savedJson });
                return;
            }

            if (Interlocked.Increment(ref getCount) == 2)
            {
                heldGetSeen.TrySetResult();
                await releaseHeldGet.Task; // the reload's GET answers with the OLD values only after the PUT landed.
            }

            await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = LoadedJson });
        });

        await ConnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('coord_run_eur').value === '2,5'");

        await page.EvaluateAsync("() => { window.__reload = budLoad(); }");
        await heldGetSeen.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await page.Locator("#coordSave").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('coordStatus').textContent === 'Impostazioni salvate.'");
        Assert.Equal("7", await page.Locator("#coord_run_eur").InputValueAsync());

        releaseHeldGet.SetResult();
        await page.EvaluateAsync("() => window.__reload");

        Assert.Equal("7", await page.Locator("#coord_run_eur").InputValueAsync());
        Assert.Equal("25", await page.Locator("#coord_explore_pct").InputValueAsync());
        Assert.False(await page.Locator("#coord_merge_requires_owner").IsCheckedAsync());
    }

    private async Task<IPage> NewPageAsync(Func<IRoute, Task> settingsHandler)
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));

        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PanelReadyTimeoutMs);
        var pageErrors = new List<string>();
        page.PageError += (_, message) => pageErrors.Add(message);
        await page.RouteAsync(SettingsRoute, settingsHandler);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        Assert.Empty(pageErrors);
        return page;
    }

    private async Task ConnectAsync(IPage page)
    {
        await PanelBrowser.LoginWithTokenAsync(page, _host!.Token);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#hlList tbody tr').length > 0");

        // PANEL-P1: the coordinator form lives in the Soldi lens, a closed and inert sheet until the rail opens it.
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('lens-soldi'); return s.classList.contains('open') && !s.inert; }");
    }
}
