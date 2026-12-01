using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANELNEW1-B: the three read-only modules against the production host (temp data dir, ephemeral port): hostile server text is
/// rendered as text only, and the JSON names the modules read are the ones the host really sends.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ReadOnlyPanelsBrowserTests : IAsyncLifetime
{
    private const float PageTimeoutMs = 20_000;

    /// <summary>Script tag, both quote kinds and a closing slash: the payload the panel rules require.</summary>
    private const string Hostile = "<script>alert(1)</script>\"'</";

    private string? _browserPath;
    private HostProcessFixture? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        _host = await HostProcessFixture.StartAsync("rz-assistant-readonly-panels-");
        _browserPath = PanelBrowser.FindExecutable();
        if (_browserPath is null)
        {
            return;
        }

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

    [Fact]
    public async Task Host_json_names_match_what_the_panels_read()
    {
        using var client = new HttpClient { BaseAddress = _host!.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _host.Token);
        client.DefaultRequestHeaders.Add("X-Ryzhuk-Origin-Type", "owner_command");
        client.DefaultRequestHeaders.Add("X-Ryzhuk-Origin-Channel", "assistant_owner_session");

        using var morning = JsonDocument.Parse(await client.GetStringAsync("/v1/assistant/summary/morning"));
        Assert.True(morning.RootElement.TryGetProperty("cards", out _), "morning: cards");
        Assert.True(morning.RootElement.TryGetProperty("altre", out _), "morning: altre");

        using var week = JsonDocument.Parse(await client.GetStringAsync("/v1/assistant/summary/week"));
        Assert.True(week.RootElement.TryGetProperty("text_it", out _), "week: text_it");
        var budget = week.RootElement.GetProperty("budget");
        foreach (var name in new[] { "status", "cap_reached_on", "spent_7d_cents", "avg_per_day_cents" })
        {
            Assert.True(budget.TryGetProperty(name, out _), "week budget: " + name);
        }

        using var hygiene = JsonDocument.Parse(await client.GetStringAsync("/v1/assistant/memory/hygiene"));
        Assert.True(hygiene.RootElement.TryGetProperty("text_it", out _), "hygiene: text_it");
        foreach (var section in new[] { "stale_hypotheses", "contradictions", "retention_due" })
        {
            var s = hygiene.RootElement.GetProperty(section);
            foreach (var name in new[] { "available", "items", "truncated", "total", "note_it" })
            {
                Assert.True(s.TryGetProperty(name, out _), section + ": " + name);
            }
        }
    }

    [SkippableFact]
    public async Task Payloads_are_rendered_as_text()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add("pageerror: " + message);
        page.Dialog += (_, dialog) =>
        {
            errors.Add("dialog: " + dialog.Message);
            _ = dialog.DismissAsync();
        };

        var morning = JsonSerializer.Serialize(new
        {
            cards = new[] { new { id = "c1", type = "approval", priority = 1, text = Hostile, goal_title = Hostile, action = new { method = "GET", path = "/v1/assistant/" + Hostile } } },
            altre = 0,
        });
        var hygiene = JsonSerializer.Serialize(new
        {
            text_it = "x",
            stale_hypotheses = new { available = true, items = new[] { new { id = "m1", text = Hostile, why = Hostile, routes = Array.Empty<object>() } }, truncated = false, total = 1, note_it = "" },
            contradictions = new { available = false, items = Array.Empty<object>(), truncated = false, total = 0, note_it = Hostile },
            retention_due = new { available = true, items = Array.Empty<object>(), truncated = false, total = 0, note_it = "" },
        });
        await page.RouteAsync("**/v1/assistant/summary/morning", route => route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = morning }));
        await page.RouteAsync("**/v1/assistant/memory/hygiene", route => route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = hygiene }));

        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        await page.Locator("#rail [data-lens=adesso]").ClickAsync();
        await page.WaitForFunctionAsync("(t) => document.getElementById('mattino').textContent.includes(t)", Hostile);
        await page.Locator("#rail [data-lens=memoria]").ClickAsync();
        await page.WaitForFunctionAsync("(t) => document.getElementById('puliziaricordi').textContent.includes(t)", Hostile);

        // The payload is text: no element was created from it, and nothing fired.
        Assert.Equal(0, await page.EvaluateAsync<int>("() => document.querySelectorAll('#mattino script, #puliziaricordi script').length"));
        Assert.Equal(1, await page.EvaluateAsync<int>("(t) => [...document.querySelectorAll('#mattino .label')].filter(e => e.textContent === t).length", Hostile));
        Assert.Equal(1, await page.EvaluateAsync<int>("(t) => [...document.querySelectorAll('#puliziaricordi .label')].filter(e => e.textContent === t).length", Hostile));
        Assert.Empty(errors);
    }

    private const string PairId = "m 2/x";

    /// <summary>Opens the Memoria lens with a hygiene stub holding one contradiction pair; invalidate POSTs are recorded and stubbed.</summary>
    private async Task<(IPage Page, List<string> Posts)> OpenContradictionAsync(string text = "casa: Roma \u2194 casa: Milano")
    {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var posts = new List<string>();
        var routes = new[] { new { action = "dimentica" }, new { action = "correggi_o_conferma" } };
        var hygiene = JsonSerializer.Serialize(new
        {
            text_it = "x",
            stale_hypotheses = new { available = true, items = Array.Empty<object>(), truncated = false, total = 0, note_it = "" },
            contradictions = new { available = true, items = new[] { new { id = "m1", text, why = "w", other_id = PairId, routes } }, truncated = false, total = 1, note_it = "" },
            retention_due = new { available = true, items = Array.Empty<object>(), truncated = false, total = 0, note_it = "" },
        });
        await page.RouteAsync("**/v1/assistant/memory/hygiene", route => route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = hygiene }));
        await page.RouteAsync("**/v1/assistant/working-memory/**", route =>
        {
            if (route.Request.Method != "POST")
            {
                return route.ContinueAsync();
            }

            posts.Add(route.Request.Url);
            return route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = "{}" });
        });
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        await page.Locator("#rail [data-lens=memoria]").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#puliziaricordi button').length >= 2");
        return (page, posts);
    }

    [SkippableFact]
    public async Task Contradiction_pair_offers_one_forget_per_memory()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var (page, posts) = await OpenContradictionAsync();

        var labels = await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('#puliziaricordi button')].map(b => b.textContent).filter(t => t.startsWith('Dimentica'))");
        Assert.Equal(new[] { "Dimentica il primo: casa: Roma", "Dimentica il secondo: casa: Milano" }, labels);

        await page.Locator("#puliziaricordi button", new PageLocatorOptions { HasTextString = "Dimentica il secondo" }).ClickAsync();
        await page.Locator("#puliziaricordi .mem-ask-inv button", new PageLocatorOptions { HasTextString = "Sì" }).ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('hyStatus').textContent.length > 0");

        var url = Assert.Single(posts);
        Assert.EndsWith("/v1/assistant/working-memory/" + Uri.EscapeDataString(PairId) + "/invalidate", url, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Truncated_pair_text_gets_plain_labels()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        // The server cut the text inside the first memory, which itself contains the separator: the split gives two parts that are not the two memories.
        var truncated = "nota: usa sempre il formato data \u2194 ISO 8601 nei report, nei verbali e nei documenti condivisi con i clienti dello studio legale associato\u2026";
        var (page, posts) = await OpenContradictionAsync(truncated);

        var labels = await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('#puliziaricordi button')].map(b => b.textContent).filter(t => t.startsWith('Dimentica'))");
        Assert.Equal(new[] { "Dimentica il primo", "Dimentica il secondo" }, labels);

        await page.Locator("#puliziaricordi button", new PageLocatorOptions { HasTextString = "Dimentica il secondo" }).ClickAsync();
        await page.Locator("#puliziaricordi .mem-ask-inv button", new PageLocatorOptions { HasTextString = "Sì" }).ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('hyStatus').textContent.length > 0");

        var url = Assert.Single(posts);
        Assert.EndsWith("/v1/assistant/working-memory/" + Uri.EscapeDataString(PairId) + "/invalidate", url, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Forget_outcome_is_shown_in_the_hygiene_card()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var (page, posts) = await OpenContradictionAsync();

        await page.Locator("#puliziaricordi button", new PageLocatorOptions { HasTextString = "Dimentica il primo" }).ClickAsync();
        Assert.Equal(1, await page.Locator("#puliziaricordi .mem-ask-inv").CountAsync());
        await page.Locator("#puliziaricordi .mem-ask-inv button", new PageLocatorOptions { HasTextString = "Sì" }).ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('hyStatus').textContent.includes('Segnato come non più vero.')");

        Assert.Equal(0, await page.Locator("#puliziaricordi .mem-ask-inv").CountAsync());
        Assert.EndsWith("/v1/assistant/working-memory/m1/invalidate", Assert.Single(posts), StringComparison.Ordinal);
    }
}
