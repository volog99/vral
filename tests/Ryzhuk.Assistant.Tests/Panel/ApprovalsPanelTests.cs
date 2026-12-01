using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANELKIT2: the «Approvazioni» card (<see cref="ApprovalsPanel"/>) on the state kit of PANELKIT1. The first test reads the served page;
/// the others drive the real panel in a headless browser against the production host (temp data dir, ephemeral port) with fake answers
/// for the approvals routes and the fake clock installed, never a fixed wait.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ApprovalsPanelTests : IAsyncLifetime
{
    private const float PageTimeoutMs = 20_000;
    private const string ApprovalsGlob = "**/v1/assistant/approvals**";

    /// <summary>Script tag, both quote kinds and a closing slash: the payload the panel rules require.</summary>
    private const string Hostile = "<script>alert(1)</script>\"'</";

    private const string Expiry = "2030-01-02T03:04:05Z";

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

        _host = await HostProcessFixture.StartAsync("rz-assistant-approvals-panel-");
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
    public void Card_is_served_once_after_the_kit()
    {
        var html = DashboardEndpoints.RenderPage(new ProductInfo("Prova"), "n0nce", hasSession: false);

        foreach (var marker in new[] { "id=\"approvals\"", "function apLoad(", "#approvals{" })
        {
            Assert.Equal(1, Count(html, marker));
        }

        // After "Da decidere" (section) and after the kit (style and script): the card calls pkFetch/pkSet.
        var section = html.IndexOf("id=\"approvals\"", StringComparison.Ordinal);
        Assert.True(section > html.IndexOf("id=\"perche\"", StringComparison.Ordinal), "the card must follow «Da decidere»");
        Assert.True(html.IndexOf("function apLoad(", StringComparison.Ordinal) > html.IndexOf("function pkFetch(", StringComparison.Ordinal), "the card script must follow the kit");
        Assert.True(html.IndexOf("#approvals{", StringComparison.Ordinal) > html.IndexOf(".pk-state{", StringComparison.Ordinal), "the card style must follow the kit style");

        // Text only and no inline handlers, in what the card adds.
        var own = ApprovalsPanel.Css + ApprovalsPanel.SectionHtml + ApprovalsPanel.Script;
        Assert.NotEqual(string.Empty, own);
        Assert.DoesNotContain("innerHTML", own, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", own, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(own, @"\son[a-z]+\s*=", RegexOptions.CultureInvariant), "the card must not carry inline handlers");
    }

    [SkippableFact]
    public async Task List_states_and_escaping()
    {
        var fake = new Fake { ListBody = Items() };
        var (page, errors) = await OpenAsync(fake);

        // Two fake items, one with a hostile type: type, risk and expiry as plain text, state connected.
        Assert.Equal(2, await page.Locator("#apList .ap-row").CountAsync());
        Assert.Equal("connected", await page.Locator("#apStatus").GetAttributeAsync("data-pk-state"));
        var expiry = await page.EvaluateAsync<string>("(iso) => new Date(iso).toLocaleString('it-IT')", Expiry);
        var first = (await page.Locator("#apList .ap-row").Nth(0).TextContentAsync())!;
        Assert.Contains("tool_call.execute", first, StringComparison.Ordinal);
        Assert.Contains("Rischio: ALTO", first, StringComparison.Ordinal);
        Assert.DoesNotContain("Rischio: ALTO", (await page.Locator("#apList .ap-row").Nth(1).TextContentAsync())!, StringComparison.Ordinal);
        Assert.Contains("Scade: " + expiry, first, StringComparison.Ordinal);
        var second = (await page.Locator("#apList .ap-row").Nth(1).TextContentAsync())!;
        Assert.Contains(Hostile, second, StringComparison.Ordinal);
        Assert.Contains("Rischio: non indicato", second, StringComparison.Ordinal); // a request with the same id, not an approval, gives no risk
        Assert.Equal(0, await page.Locator("#approvals script").CountAsync());
        Assert.Equal(0, await page.Locator("#approvals [onerror], #approvals [onclick]").CountAsync());
        Assert.Equal(4, await page.Locator("#apList .ap-row button[data-verb]").CountAsync());

        // Empty list.
        fake.ListBody = "[]";
        await RefreshAsync(page, "empty");
        Assert.Contains("Nessuna approvazione in attesa", (await page.Locator("#apStatus").TextContentAsync())!, StringComparison.Ordinal);

        // 403: no-permission, and the body of the answer is never shown.
        fake.ListStatus = 403;
        fake.ListBody = "{\"message\":\"" + "corpo-riservato" + "\"}";
        await RefreshAsync(page, "no-permission");
        Assert.DoesNotContain("corpo-riservato", await page.Locator("#approvals").TextContentAsync() ?? string.Empty, StringComparison.Ordinal);

        // Unreachable: offline.
        fake.ListStatus = 200;
        fake.Abort = true;
        await RefreshAsync(page, "offline");
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Approve_needs_two_clicks_and_sends_owner_origin_and_hash()
    {
        var fake = new Fake { ListBody = Items() };
        var (page, errors) = await OpenAsync(fake);
        var approve = page.Locator("#apList .ap-row").Nth(0).Locator("button[data-verb=approve]");
        var deny = page.Locator("#apList .ap-row").Nth(0).Locator("button[data-verb=deny]");

        // First click only arms the confirmation; arming the other verb disarms this one.
        await approve.ClickAsync();
        Assert.Equal("Conferma: approva", (await approve.TextContentAsync())!.Trim());
        Assert.Empty(fake.Posts);
        await deny.ClickAsync();
        Assert.Equal("Approva", (await approve.TextContentAsync())!.Trim());
        Assert.Equal("Conferma: nega", (await deny.TextContentAsync())!.Trim());
        Assert.Empty(fake.Posts);

        // Second click sends; during the call: saving and every button disabled.
        await approve.ClickAsync();
        fake.Gate = new TaskCompletionSource();
        var getsBefore = fake.Gets;
        await page.Clock.RunForAsync(500);
        await approve.ClickAsync();
        await page.Locator("#apAction[data-pk-state=saving]").WaitForAsync();
        Assert.Equal(await page.Locator("#approvals button").CountAsync(), await page.Locator("#approvals button:disabled").CountAsync());
        fake.ListBody = "[]";
        fake.Gate.SetResult();
        await page.Locator("#apAction[data-pk-state=saved]").WaitForAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('apStatus').dataset.pkState === 'empty'");
        Assert.True(fake.Gets > getsBefore, "the list is read again after saving");

        var post = Assert.Single(fake.Posts);
        Assert.EndsWith("/v1/assistant/approvals/ap-1/approve", post.Url, StringComparison.Ordinal);
        Assert.Equal("owner_command", post.Headers["x-ryzhuk-origin-type"]);
        Assert.Equal("assistant_owner_session", post.Headers["x-ryzhuk-origin-channel"]);
        using var doc = JsonDocument.Parse(post.Body!);
        Assert.Equal("hash-uno", doc.RootElement.GetProperty("current_hash").GetString());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Deny_sends_owner_origin()
    {
        var fake = new Fake { ListBody = Items() };
        var (page, errors) = await OpenAsync(fake);
        var deny = page.Locator("#apList .ap-row").Nth(1).Locator("button[data-verb=deny]");

        await deny.ClickAsync();
        Assert.Empty(fake.Posts);
        fake.ListBody = "[]";
        await page.Clock.RunForAsync(500);
        await deny.ClickAsync();
        await page.Locator("#apAction[data-pk-state=saved]").WaitForAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('apStatus').dataset.pkState === 'empty'");

        var post = Assert.Single(fake.Posts);
        Assert.EndsWith("/v1/assistant/approvals/ap-2/deny", post.Url, StringComparison.Ordinal);
        Assert.Equal("owner_command", post.Headers["x-ryzhuk-origin-type"]);
        Assert.Equal("assistant_owner_session", post.Headers["x-ryzhuk-origin-channel"]);
        Assert.True(string.IsNullOrEmpty(post.Body), "deny carries no body");
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Refusals_are_explained()
    {
        var fake = new Fake { ListBody = Items() };
        var (page, errors) = await OpenAsync(fake);

        // 409: Italian message and a fresh read; the hostile body is not shown as markup.
        fake.PostStatus = 409;
        fake.PostBody = "{\"error\":\"conflict\",\"message\":\"" + "<script>alert(1)</script>" + "\"}";
        var getsBefore = fake.Gets;
        await ConfirmAsync(page, 0, "approve");
        await page.Locator("#apAction[data-pk-state=error]").WaitForAsync();
        var text = (await page.Locator("#apAction").TextContentAsync())!;
        Assert.Contains("già", text, StringComparison.Ordinal);
        await page.WaitForFunctionAsync("() => !document.getElementById('apRefresh').disabled");
        Assert.True(fake.Gets > getsBefore, "a 409 reads the list again");

        // 428 and 503: the fixed text about the proof of identity, never the body.
        foreach (var status in new[] { 428, 503 })
        {
            fake.PostStatus = status;
            fake.PostBody = "{\"error\":\"proof\",\"message\":\"" + "corpo-<b>riservato</b>" + "\"}";
            await ConfirmAsync(page, 0, "approve");
            await page.WaitForFunctionAsync("() => !document.getElementById('apRefresh').disabled");
            text = (await page.Locator("#apAction").TextContentAsync())!;
            Assert.Equal("error", await page.Locator("#apAction").GetAttributeAsync("data-pk-state"));
            Assert.Contains("Serve la prova d'identità", text, StringComparison.Ordinal);
            Assert.DoesNotContain("riservato", text, StringComparison.Ordinal);
        }

        Assert.Equal(0, await page.Locator("#approvals script, #approvals b").CountAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Risk_comes_from_decisions_and_the_list_survives_without_it()
    {
        var fake = new Fake { ListBody = Items(), DecisionsStatus = 500, DecisionsBody = "{\"message\":\"corpo-riservato\"}" };
        var (page, errors) = await OpenAsync(fake);

        // /decisions failing: the list is still shown, risk not indicated, no body text.
        Assert.Equal(2, await page.Locator("#apList .ap-row").CountAsync());
        Assert.Equal("connected", await page.Locator("#apStatus").GetAttributeAsync("data-pk-state"));
        Assert.Contains("Rischio: non indicato", (await page.Locator("#apList .ap-row").Nth(0).TextContentAsync())!, StringComparison.Ordinal);
        Assert.DoesNotContain("riservato", await page.Locator("#approvals").TextContentAsync() ?? string.Empty, StringComparison.Ordinal);

        // /decisions unreachable: same.
        fake.DecisionsStatus = 0;
        await RefreshAsync(page, "connected");
        Assert.Contains("Rischio: non indicato", (await page.Locator("#apList .ap-row").Nth(0).TextContentAsync())!, StringComparison.Ordinal);

        // /decisions answers again, with an unknown risk value for ap-1: still not indicated; a known one is mapped.
        fake.DecisionsStatus = 200;
        fake.DecisionsBody = Decisions(("approval", "ap-1", "g3"), ("approval", "ap-2", "external"));
        await RefreshAsync(page, "connected");
        Assert.Contains("Rischio: non indicato", (await page.Locator("#apList .ap-row").Nth(0).TextContentAsync())!, StringComparison.Ordinal);
        Assert.Contains("Rischio: ESTERNO", (await page.Locator("#apList .ap-row").Nth(1).TextContentAsync())!, StringComparison.Ordinal);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Confirm_ignores_double_click_held_key_and_quick_second_click()
    {
        var fake = new Fake { ListBody = Items() };
        var (page, errors) = await OpenAsync(fake);
        var approve = page.Locator("#apList .ap-row").Nth(0).Locator("button[data-verb=approve]");

        // A double-click: the first click arms, the second (detail 2) is not a confirmation.
        await approve.DblClickAsync();
        await page.Clock.RunForAsync(1_000);
        Assert.Empty(fake.Posts);
        Assert.Equal("Conferma: approva", (await approve.TextContentAsync())!.Trim());

        // A second click sooner than the minimum delay after arming (a fresh arm after a refresh).
        await RefreshAsync(page, "connected");
        approve = page.Locator("#apList .ap-row").Nth(0).Locator("button[data-verb=approve]");
        await approve.ClickAsync();
        await page.Clock.RunForAsync(100);
        await approve.ClickAsync();
        Assert.Empty(fake.Posts);

        // A held Enter: the auto-repeated keydown arms nothing more and confirms nothing.
        await RefreshAsync(page, "connected");
        approve = page.Locator("#apList .ap-row").Nth(0).Locator("button[data-verb=approve]");
        await approve.FocusAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Clock.RunForAsync(1_000);
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        Assert.Empty(fake.Posts);

        // Two deliberate clicks at least the minimum delay apart send exactly one request.
        await page.Clock.RunForAsync(500);
        await approve.ClickAsync();
        var post = Assert.Single(fake.Posts);
        Assert.EndsWith("/v1/assistant/approvals/ap-1/approve", post.Url, StringComparison.Ordinal);
        Assert.Empty(errors);
    }

    /// <summary>The real GET /approvals answer: serialized <see cref="ApprovalItemDto"/> values (no risk field exists).</summary>
    private static string Items() => JsonSerializer.Serialize(
        new[]
        {
            Item("ap-1", "tool_call.execute", "hash-uno", "serve"),
            Item("ap-2", Hostile, string.Empty, Hostile),
        },
        RyzhukJson.Options);

    /// <summary>The real GET /decisions answer: serialized <see cref="DecisionListDto"/>; the risk of an approval is found there by source id.</summary>
    private static string Decisions(params (string Source, string SourceId, string Risk)[] entries) => JsonSerializer.Serialize(
        new DecisionListDto(
            entries.Select(e => new DecisionItemDto
            {
                Id = e.Source + ":" + e.SourceId,
                Source = e.Source,
                SourceId = e.SourceId,
                Area = "area",
                Kind = "approval",
                Title = "Approvi questa azione?",
                Subject = "r",
                Why = "serve",
                Effect = "effetto",
                Risk = e.Risk,
                DeadlineAt = DateTimeOffset.Parse(Expiry, System.Globalization.CultureInfo.InvariantCulture),
                DefaultIt = "default",
                GroupKey = "g",
                CreatedAt = DateTimeOffset.Parse("2030-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            }).ToList(),
            false),
        RyzhukJson.Options);

    private static ApprovalItemDto Item(string id, string actionKind, string hash, string reason) => new()
    {
        Id = id,
        Kind = ApprovalKind.Approval,
        ResourceRef = "r-" + id,
        ResourceHash = hash,
        State = ApprovalState.Pending,
        RequestedBy = "agent",
        Reason = reason,
        CreatedAt = "2030-01-01T00:00:00Z",
        ExpiresAt = Expiry,
        ActionKind = actionKind,
    };

    private static async Task ConfirmAsync(IPage page, int row, string verb)
    {
        var button = page.Locator("#apList .ap-row").Nth(row).Locator("button[data-verb=" + verb + "]");
        await button.ClickAsync();
        await page.Clock.RunForAsync(500);
        await button.ClickAsync();
    }

    private static async Task RefreshAsync(IPage page, string expectedState)
    {
        await page.Locator("#apRefresh").ClickAsync();
        await page.WaitForFunctionAsync("(s) => document.getElementById('apStatus').dataset.pkState === s", expectedState);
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

    private async Task<(IPage Page, List<string> Errors)> OpenAsync(Fake fake)
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        await page.Clock.InstallAsync();
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add("pageerror: " + message);
        await page.RouteAsync(ApprovalsGlob, route => fake.HandleAsync(route));
        await page.RouteAsync("**/v1/assistant/decisions**", route => fake.HandleDecisionsAsync(route));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        await page.Locator("#rail [data-lens=adesso]").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('lens-adesso').classList.contains('open')");
        await page.WaitForFunctionAsync("() => { const s = document.getElementById('apStatus'); return s !== null && s.dataset.pkState === 'connected'; }");
        return (page, errors);
    }

    private sealed record Post(string Url, IReadOnlyDictionary<string, string> Headers, string? Body);

    /// <summary>The fake approvals routes: a mutable list answer, a mutable POST answer, an optional gate that holds the POST, and a log of what was sent.</summary>
    private sealed class Fake
    {
        public int ListStatus { get; set; } = 200;

        public int DecisionsStatus { get; set; } = 200;

        public string DecisionsBody { get; set; } = Decisions(("approval", "ap-1", "high"), ("request", "ap-2", "external"), ("approval", "ap-3", "g3"));

        public string ListBody { get; set; } = "[]";

        public bool Abort { get; set; }

        public int PostStatus { get; set; } = 200;

        public string PostBody { get; set; } = "{\"item\":{}}";

        public TaskCompletionSource? Gate { get; set; }

        public int Gets { get; private set; }

        public List<Post> Posts { get; } = [];

        public Task HandleDecisionsAsync(IRoute route) => DecisionsStatus == 0
            ? route.AbortAsync("connectionreset")
            : route.FulfillAsync(new RouteFulfillOptions { Status = DecisionsStatus, ContentType = "application/json", Body = DecisionsBody });

        public async Task HandleAsync(IRoute route)
        {
            var request = route.Request;
            if (request.Method == "POST")
            {
                Posts.Add(new Post(request.Url, new Dictionary<string, string>(request.Headers), request.PostData));
                if (Gate is { } gate)
                {
                    await gate.Task;
                }

                await route.FulfillAsync(new RouteFulfillOptions { Status = PostStatus, ContentType = "application/json", Body = PostBody });
                return;
            }

            Gets++;
            if (Abort)
            {
                await route.AbortAsync("connectionreset");
                return;
            }

            await route.FulfillAsync(new RouteFulfillOptions { Status = ListStatus, ContentType = "application/json", Body = ListBody });
        }
    }
}
