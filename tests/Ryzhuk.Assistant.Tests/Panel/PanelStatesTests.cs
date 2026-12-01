using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANELKIT1: the shared nine-state kit of the panel cards (<see cref="PanelStates"/>) and the "Salute" card migrated onto it.
/// The first test reads the served page; the others drive the real panel in a headless browser against the production host
/// (temp data dir, ephemeral port) with fake answers for the routes under test and the fake clock installed, never a fixed wait.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PanelStatesTests : IAsyncLifetime
{
    private const float PageTimeoutMs = 20_000;
    private const int MinHealthRows = 10;
    private const string HealthPath = "/v1/assistant/health";
    private const string KitPrefix = "/v1/assistant/pk-test/";

    /// <summary>Script tag, both quote kinds and a closing slash: the payload the panel rules require.</summary>
    private const string Hostile = "<script>alert(1)</script>\"'</";

    /// <summary>Text carried by a 401/403 body: the card must never show it (detail stays empty).</summary>
    private const string SecretMarker = "corpo-risposta-riservato";

    /// <summary>The nine closed states (RFC-008 D11) with their fixed Italian labels.</summary>
    private static readonly (string State, string Label)[] Nine =
    [
        ("loading", "Caricamento…"),
        ("empty", "Nessun dato"),
        ("error", "Errore"),
        ("no-permission", "Permesso negato"),
        ("offline", "Assistente spento"),
        ("connected", "Collegato"),
        ("saving", "Salvataggio…"),
        ("saved", "Salvato"),
        ("rollback", "Annullato, ripristinato"),
    ];

    private string? _browserPath;
    private HostProcessFixture? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        _browserPath = PanelBrowser.FindExecutable();
        if (_browserPath is null)
        {
            return; // every browser test skips with a clear reason; nothing to start.
        }

        _host = await HostProcessFixture.StartAsync("rz-assistant-panel-states-");
        try
        {
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, ExecutablePath = _browserPath });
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

    [Fact]
    public void Kit_is_served_once_before_the_health_script()
    {
        var html = DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

        foreach (var marker in new[] { "function pkSet(", "function pkFetch(", ".pk-state{" })
        {
            Assert.Equal(1, Count(html, marker));
        }

        // After the legacy core (authHeaders, hasAuth) and before the first card that uses the kit.
        var kit = html.IndexOf("function pkSet(", StringComparison.Ordinal);
        Assert.True(kit > html.IndexOf("function authHeaders(", StringComparison.Ordinal), "the kit must follow authHeaders()");
        Assert.True(kit < html.IndexOf("function loadHealth(", StringComparison.Ordinal), "the kit must precede the health script");

        // Text only and no inline handlers, in what the kit adds.
        var kitText = PanelStates.Css + PanelStates.Script;
        Assert.DoesNotContain("innerHTML", kitText, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", kitText, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(kitText, @"\son[a-z]+\s*=", RegexOptions.CultureInvariant), "the kit must not carry inline handlers");
        foreach (var (state, label) in Nine)
        {
            Assert.Contains("\"" + state + "\"", PanelStates.Script, StringComparison.Ordinal);
            Assert.Contains(label, PanelStates.Script, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    public async Task PkSet_maps_every_state_and_escapes_detail()
    {
        var (page, errors) = await LoggedInPageAsync();

        var rows = await page.EvaluateAsync<string[][]>(
            "(states) => { const el = document.createElement('div'); document.body.append(el); const out = []; " +
            "for (const s of states) { pkSet(el, s, 'dettaglio'); out.push([s, el.dataset.pkState, el.querySelector('.pk-label').textContent, el.getAttribute('role'), el.querySelector('.pk-detail').textContent, el.textContent]); } " +
            "el.remove(); return out; }",
            Nine.Select(n => n.State).ToArray());
        for (var i = 0; i < Nine.Length; i++)
        {
            Assert.Equal([Nine[i].State, Nine[i].State, Nine[i].Label, "status", "dettaglio", Nine[i].Label + ": dettaglio"], rows[i]);
        }

        // Unknown state and hostile "state" both become error; the detail stays text and no markup is born from it.
        foreach (var bogus in new[] { "no-such-state", Hostile, "__proto__", "constructor" })
        {
            var r = await page.EvaluateAsync<string[]>(
                "([state, detail]) => { const el = document.createElement('div'); document.body.append(el); pkSet(el, state, detail); " +
                "const out = [el.dataset.pkState, el.querySelector('.pk-label').textContent, el.querySelector('.pk-detail').textContent, String(el.querySelectorAll('*').length), String(el.querySelectorAll('script').length), el.className]; el.remove(); return out; }",
                new[] { bogus, Hostile });
            Assert.Equal("error", r[0]);
            Assert.Equal("Errore", r[1]);
            Assert.Equal(Hostile, r[2]);
            Assert.Equal("3", r[3]); // only the label, separator and detail spans
            Assert.Equal("0", r[4]);
            Assert.DoesNotContain(Hostile, r[5], StringComparison.Ordinal); // never free text as a class
        }

        // No detail: no detail node; the cascade gives the error colour (computed style, not a substring).
        var colour = await page.EvaluateAsync<string[]>(
            "() => { const el = document.createElement('p'); el.className = 'help'; document.body.append(el); pkSet(el, 'error'); " +
            "const out = [String(el.querySelectorAll('.pk-detail').length), getComputedStyle(el).color]; el.remove(); return out; }");
        Assert.Equal("0", colour[0]);
        Assert.Equal("rgb(255, 77, 94)", colour[1]);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task PkFetch_classifies_status_codes()
    {
        var (page, errors) = await LoggedInPageAsync();
        string? sentAuthorization = null;
        await page.RouteAsync("**" + KitPrefix + "*", async route =>
        {
            var name = route.Request.Url[(route.Request.Url.LastIndexOf('/') + 1)..];
            switch (name)
            {
                case "401":
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 401, ContentType = "application/json", Body = "{\"message\":\"" + SecretMarker + "\"}" });
                    break;
                case "403":
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 403, ContentType = "application/json", Body = "{\"message\":\"" + SecretMarker + "\"}" });
                    break;
                case "down":
                    await route.AbortAsync("connectionreset");
                    break;
                case "500":
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{\"message\":\"boom\"}" });
                    break;
                case "empty-array":
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = "[]" });
                    break;
                case "empty-body":
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = string.Empty });
                    break;
                default:
                    route.Request.Headers.TryGetValue("authorization", out sentAuthorization);
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = "{\"a\":1}" });
                    break;
            }
        });

        var expected = new (string Name, string State)[]
        {
            ("401", "no-permission"), ("403", "no-permission"), ("down", "offline"), ("500", "error"),
            ("empty-array", "empty"), ("empty-body", "empty"), ("data", "connected"),
        };
        foreach (var (name, state) in expected)
        {
            var got = await page.EvaluateAsync<string[]>("async (p) => { const r = await pkFetch(p); return [r.state, r.detail, JSON.stringify(r)]; }", "/pk-test/" + name);
            Assert.True(state == got[0], $"pkFetch /{name}: expected {state}, got {got[0]}");
            if (name is "401" or "403")
            {
                Assert.True(got[1] == string.Empty, $"pkFetch /{name}: detail must be empty, got '{got[1]}'");
                Assert.DoesNotContain(SecretMarker, got[2], StringComparison.Ordinal);
            }
        }

        var data = await page.EvaluateAsync<string>("async () => JSON.stringify((await pkFetch('/pk-test/data')).data)");
        Assert.Equal("{\"a\":1}", data);
        Assert.StartsWith("Bearer ", sentAuthorization ?? string.Empty, StringComparison.Ordinal);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Health_card_uses_the_kit_states()
    {
        var (page, errors) = await LoggedInPageAsync();
        await page.WaitForFunctionAsync("(min) => document.querySelectorAll('#hlList tbody tr').length >= min", MinHealthRows);
        var before = await page.Locator("#hlList tbody tr").CountAsync();
        Assert.Equal("connected", await page.Locator("#hlStatus").GetAttributeAsync("data-pk-state"));

        var status = 403;
        var body = "{\"message\":\"" + SecretMarker + "\"}";
        var abort = false;
        await page.RouteAsync("**" + HealthPath + "**", async route =>
        {
            if (abort)
            {
                await route.AbortAsync("connectionreset");
                return;
            }

            await route.FulfillAsync(new RouteFulfillOptions { Status = status, ContentType = "application/json", Body = body });
        });
        await page.Locator("#rail [data-lens=sistema]").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('lens-sistema').classList.contains('open')");

        // 403: the card says so and the previous table is still there.
        await RecheckAsync(page, "no-permission");
        Assert.Equal(before, await page.Locator("#hlList tbody tr").CountAsync());
        Assert.NotEqual(string.Empty, (await page.Locator("#hlStatus").TextContentAsync())!.Trim());
        Assert.DoesNotContain(SecretMarker, await page.Locator("#health").TextContentAsync() ?? string.Empty, StringComparison.Ordinal);

        // Unreachable: offline, table kept.
        abort = true;
        await RecheckAsync(page, "offline");
        Assert.Equal(before, await page.Locator("#hlList tbody tr").CountAsync());

        // Valid data: the table is the same shape as before the migration.
        abort = false;
        status = 200;
        body = "{\"overall\":\"warn\",\"checked_at_utc\":\"2026-11-28T10:00:00Z\",\"checks\":[" +
               "{\"id\":\"a\",\"status\":\"ok\",\"title_it\":\"Uno\",\"detail_it\":\"Va bene\",\"action_it\":\"\"}," +
               "{\"id\":\"b\",\"status\":\"fail\",\"title_it\":\"Due\",\"detail_it\":\"Rotto\",\"action_it\":\"Riparalo\"}]}";
        await RecheckAsync(page, "connected");
        Assert.Equal(["Stato", "Controllo", "Dettaglio", "Cosa fare"], await page.Locator("#hlList thead th").AllInnerTextsAsync());
        Assert.Equal(["✔ Ok", "Uno", "Va bene", ""], await page.Locator("#hlList tbody tr").Nth(0).Locator("td").AllInnerTextsAsync());
        Assert.Equal(["✖ Problema", "Due", "Rotto", "Riparalo"], await page.Locator("#hlList tbody tr").Nth(1).Locator("td").AllInnerTextsAsync());
        Assert.Equal("a", await page.Locator("#hlList tbody tr").Nth(0).GetAttributeAsync("data-check-id"));
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Health_rate_limit_message_is_read_as_label_then_detail()
    {
        var (page, errors) = await LoggedInPageAsync();
        await page.WaitForFunctionAsync("(min) => document.querySelectorAll('#hlList tbody tr').length >= min", MinHealthRows);
        var before = await page.Locator("#hlList tbody tr").CountAsync();
        const string Message = "Controllo appena eseguito: riprova tra 7 secondi.";
        await page.RouteAsync("**" + HealthPath + "**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 429,
            ContentType = "application/json",
            Body = "{\"error\":\"rate_limited\",\"message\":\"" + Message + "\",\"retry_after_seconds\":7}",
        }));
        await page.Locator("#rail [data-lens=sistema]").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('lens-sistema').classList.contains('open')");

        await RecheckAsync(page, "error");

        Assert.Equal(Message, await page.Locator("#hlStatus .pk-detail").TextContentAsync());
        Assert.Equal("Errore: " + Message, await page.Locator("#hlStatus").TextContentAsync());
        Assert.Equal(before, await page.Locator("#hlList tbody tr").CountAsync());
        Assert.Empty(errors);
    }

    private static async Task RecheckAsync(IPage page, string expectedState)
    {
        await page.Locator("#hlRecheck").ClickAsync();
        await page.WaitForFunctionAsync(
            "(s) => !document.getElementById('hlRecheck').disabled && document.getElementById('hlStatus').dataset.pkState === s",
            expectedState);
    }

    private static int Count(string text, string marker)
    {
        var n = 0;
        for (var at = text.IndexOf(marker, StringComparison.Ordinal); at >= 0; at = text.IndexOf(marker, at + marker.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    private async Task<(IPage Page, List<string> Errors)> LoggedInPageAsync()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        await page.Clock.InstallAsync();
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add("pageerror: " + message);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        return (page, errors);
    }
}
