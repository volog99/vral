using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANELNEW1-A: the «Perché?» answer in the real <c>/assistant</c> page (production host from <see cref="HostProcessFixture"/>, temp data dir;
/// only the decisions, missions and explain routes are stubbed). A hostile summary must be text, never markup. Skipped (= not run) only when
/// no Chrome/Edge is installed.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PerchePanelBrowserTests : IAsyncLifetime
{
    private const float PanelReadyTimeoutMs = 20_000;
    private const string Hostile = "<script>alert(1)</script>\"'</";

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

        _host = await HostProcessFixture.StartAsync("rz-assistant-perche-");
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
    public async Task Why_payload_is_rendered_as_text()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));

        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PanelReadyTimeoutMs);
        var pageErrors = new List<string>();
        page.PageError += (_, message) => pageErrors.Add(message);
        page.Dialog += (_, dialog) =>
        {
            pageErrors.Add("dialog: " + dialog.Message);
            _ = dialog.DismissAsync();
        };
        var explainPaths = new List<string>();

        await page.RouteAsync("**/v1/assistant/decisions", route => route.FulfillAsync(Json("{\"items\":[{\"id\":\"approval:ap1\",\"source\":\"approval\",\"source_id\":\"ap1\",\"area\":\"x\",\"kind\":\"k\",\"title\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"subject\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"why\":\"w\",\"effect\":\"e\",\"risk\":\"low\",\"default_it\":\"d\",\"group_key\":\"g\",\"created_at\":\"2026-11-27T10:00:00Z\"}],\"truncated\":false}")));
        await page.RouteAsync("**/v1/assistant/missions", route => route.FulfillAsync(Json("[{\"id\":\"ms1\",\"goal\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"status\":\"running\"}]")));
        await page.RouteAsync(new System.Text.RegularExpressions.Regex("/v1/assistant/policies/simulate"), route => route.FulfillAsync(Json("{\"decision\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"reason_it\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"note_it\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + ",\"assumptions\":[" + System.Text.Json.JsonSerializer.Serialize(Hostile) + "]}")));
        await page.RouteAsync("**/v1/assistant/explain/**", route =>
        {
            explainPaths.Add(new Uri(route.Request.Url).AbsolutePath);
            var body = "{\"kind\":\"approval\",\"id\":\"ap1\",\"found\":true,\"summary_it\":" + System.Text.Json.JsonSerializer.Serialize(Hostile)
                + ",\"steps\":[{\"at\":\"2026-11-27T10:00:00Z\",\"action\":" + System.Text.Json.JsonSerializer.Serialize(Hostile)
                + ",\"outcome\":\"ok\",\"reason_it\":\"r\",\"capability\":\"read_files\",\"risk_class\":\"low\"}],\"approved_by\":null,\"truncated\":true,\"ledger_verified\":false}";
            return route.FulfillAsync(Json(body));
        });

        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#hlList tbody tr').length > 0");
        await page.Locator("#rail [data-lens=adesso]").ClickAsync();
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('lens-adesso'); return s.classList.contains('open') && !s.inert; }");

        await page.Locator("#perche button", new PageLocatorOptions { HasTextString = "Perché?" }).First.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('#perche .why-summary') !== null");

        Assert.Equal(Hostile, await page.Locator("#perche .why-summary").First.InnerTextAsync());
        Assert.Equal(0, await page.Locator("#perche script").CountAsync());
        Assert.Contains("/explain/approval/ap1", Assert.Single(explainPaths), StringComparison.Ordinal);
        var text = await page.Locator("#perche").InnerTextAsync();
        Assert.Contains("Mostrati solo i passi più recenti", text, StringComparison.Ordinal);
        Assert.Contains("Registro non verificato: la spiegazione potrebbe essere incompleta", text, StringComparison.Ordinal);

        // Approval and mission rows: title, goal and subject are text, the risk has its Italian label.
        Assert.Equal(0, await page.Locator("#perche script").CountAsync());
        Assert.Equal(2, await page.EvaluateAsync<int>("(t) => [...document.querySelectorAll('#perche .label')].filter(e => e.textContent === t).length", Hostile));
        Assert.Equal(1, await page.EvaluateAsync<int>("(t) => [...document.querySelectorAll('#whyApprovals .help')].filter(e => e.textContent === t).length", Hostile));
        Assert.Contains("BASSO", await page.Locator("#whyApprovals .pill").First.InnerTextAsync(), StringComparison.Ordinal);

        // Simulator: every server field is text.
        await page.Locator("#rail [data-lens=sicurezza]").ClickAsync();
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('lens-sicurezza'); return s.classList.contains('open') && !s.inert; }");
        await page.Locator("#simRun").ClickAsync();
        await page.WaitForFunctionAsync("(t) => document.getElementById('simResult').textContent.includes(t)", Hostile);
        Assert.Equal(0, await page.Locator("#simResult script").CountAsync());
        Assert.Equal(4, await page.EvaluateAsync<int>("(t) => [...document.querySelectorAll('#simResult *')].filter(e => e.children.length === 0 && e.textContent === t).length", Hostile));
        Assert.Empty(pageErrors);
    }

    [SkippableFact]
    public async Task Mission_list_truncation_is_noted()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var page = await NewPanelPageAsync();
        var missions = "[" + string.Join(",", Enumerable.Range(0, 51).Select(n => "{\"id\":\"ms" + n + "\",\"goal\":\"Lavoro " + n + "\",\"status\":\"done\"}")) + "]";
        await page.RouteAsync("**/v1/assistant/decisions", route => route.FulfillAsync(Json("{\"items\":[],\"truncated\":false}")));
        await page.RouteAsync("**/v1/assistant/missions", route => route.FulfillAsync(Json(missions)));

        await OpenAdessoAsync(page);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#whyMissions .why-row').length > 0");

        Assert.Equal(50, await page.Locator("#whyMissions .why-row").CountAsync());
        Assert.Contains("Mostrate 50 missioni: le più recenti.", await page.Locator("#whyMissions").InnerTextAsync(), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Why_and_try_always_show_a_message()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var page = await NewPanelPageAsync();
        var explainCalls = 0;
        var simCalls = 0;
        var expired = false;
        var release = new TaskCompletionSource();
        string Item(string id) => "{\"id\":\"approval:" + id + "\",\"source\":\"approval\",\"source_id\":\"" + id + "\",\"title\":\"Voce " + id + "\",\"subject\":\"s\",\"risk\":\"high\"}";
        await page.RouteAsync("**/v1/assistant/decisions", route => route.FulfillAsync(Json("{\"items\":[" + Item("ap1") + "," + Item("ap2") + "],\"truncated\":false}")));
        await page.RouteAsync("**/v1/assistant/missions", route => route.FulfillAsync(Json("[]")));
        await page.RouteAsync("**/v1/assistant/explain/**", async route =>
        {
            var call = Interlocked.Increment(ref explainCalls);
            if (call == 1)
            {
                await release.Task;
            }

            if (expired)
            {
                await route.FulfillAsync(new RouteFulfillOptions { Status = 401, ContentType = "application/json", Body = "{}" });
                return;
            }

            await route.FulfillAsync(Json("{\"kind\":\"approval\",\"id\":\"ap1\",\"found\":true,\"summary_it\":\"Fatto\",\"steps\":[],\"truncated\":false,\"ledger_verified\":true}"));
        });
        await page.RouteAsync(new System.Text.RegularExpressions.Regex("/v1/assistant/policies/simulate"), route =>
        {
            var call = Interlocked.Increment(ref simCalls);
            return call == 1
                ? route.FulfillAsync(new RouteFulfillOptions { Status = 401, ContentType = "application/json", Body = "{}" })
                : route.FulfillAsync(Json("{\"decision\":\"allow\",\"reason_it\":\"ok\",\"assumptions\":[]}"));
        });

        await OpenAdessoAsync(page);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#whyApprovals .why-row').length === 2");
        var rows = page.Locator("#whyApprovals .why-row");

        // While the first explanation is loading, a click on the second row says to wait.
        await rows.Nth(0).Locator("button").ClickAsync();
        await rows.Nth(1).Locator("button").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#whyApprovals .why-row')[1].querySelector('.why-box').textContent.includes('Attendi')");
        Assert.Equal(1, explainCalls);
        expired = true;
        release.SetResult();

        // After a 401 every row says what to do instead of opening an empty box.
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#whyApprovals .why-row')[0].querySelector('.why-box').textContent.includes('Accesso scaduto')");
        await rows.Nth(1).Locator("button").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#whyApprovals .why-row')[1].querySelector('.why-box').textContent.includes('Collega e aggiorna')");
        Assert.Contains("Accesso scaduto", await rows.Nth(1).Locator(".why-box").InnerTextAsync(), StringComparison.Ordinal);
        Assert.Equal(1, explainCalls);

        // The simulator: 401, then a second press says what to do, then a new token makes it run again.
        await page.Locator("#rail [data-lens=sicurezza]").ClickAsync();
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('lens-sicurezza'); return s.classList.contains('open') && !s.inert; }");
        await page.Locator("#simRun").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('simStatus').textContent.includes('Accesso scaduto')");
        await page.Locator("#simRun").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('simStatus').textContent.includes('Collega e aggiorna')");
        Assert.Equal(1, simCalls);
        await page.EvaluateAsync("() => document.dispatchEvent(new Event('panel:connected'))");
        await page.Locator("#simRun").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('simStatus').textContent.includes('Prova eseguita')");
        Assert.Equal(2, simCalls);
    }

    private async Task<IPage> NewPanelPageAsync()
    {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PanelReadyTimeoutMs);
        return page;
    }

    private async Task OpenAdessoAsync(IPage page)
    {
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        await page.Locator("#rail [data-lens=adesso]").ClickAsync();
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('lens-adesso'); return s.classList.contains('open') && !s.inert; }");
    }

    private static RouteFulfillOptions Json(string body) => new() { Status = 200, ContentType = "application/json", Body = body };
}
