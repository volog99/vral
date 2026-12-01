using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P4A: browser tests of the command palette (spec §4.7, first slice: open, search, ask) on the real <c>/assistant</c> page
/// (production host process from <see cref="HostProcessFixture"/>: temp data dir, ephemeral port). State is asserted through computed
/// state and bounding rects in a browser, never through substrings of the HTML.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PaletteBrowserTests : IAsyncLifetime
{
    private const float PageTimeoutMs = 20_000;
    private const string Options = "#palList [role=option]";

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

        _host = await HostProcessFixture.StartAsync("rz-assistant-panel-palette-");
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
            await (_browser?.CloseAsync() ?? Task.CompletedTask);
        }
        finally
        {
            _playwright?.Dispose();
            await (_host?.DisposeAsync().AsTask() ?? Task.CompletedTask);
        }
    }

    [SkippableFact]
    public async Task CtrlK_opens_the_palette_and_Esc_closes_it_returning_focus()
    {
        var (page, errors) = await OpenPageAsync();
        await page.Locator("#chInput").FocusAsync();
        await page.Keyboard.PressAsync("Control+k");
        var open = await StateAsync(page);
        Assert.Contains("visible", open);
        Assert.Contains("active", open);
        Assert.Contains("palIn-focused", open);
        Assert.Contains("cols-inert", open);
        Assert.Contains("battito-inert", open);

        await page.Keyboard.PressAsync("Escape");
        var closed = await StateAsync(page);
        Assert.Contains("hidden", closed);
        Assert.Contains("inert", closed);
        Assert.Contains("chInput-focused", closed);
        Assert.DoesNotContain("cols-inert", closed);
        Assert.DoesNotContain("battito-inert", closed);

        await page.Keyboard.PressAsync("Control+k");
        await page.Keyboard.PressAsync("Control+k");
        Assert.Contains("hidden", await StateAsync(page));
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Typing_filters_and_Enter_opens_the_lens()
    {
        var (page, _) = await OpenPageAsync();
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync("sicurezza");
        Assert.Equal("Lente Sicurezza", (await page.Locator(Options).First.TextContentAsync())?.Trim());

        await page.Keyboard.PressAsync("Enter");
        Assert.Equal("#sicurezza", await page.EvaluateAsync<string>("() => location.hash"));
        await page.WaitForFunctionAsync("() => document.getElementById('lens-sicurezza').classList.contains('open')");
        Assert.Contains("hidden", await StateAsync(page));
    }

    [SkippableTheory]
    [InlineData("pulizia ricordi")]
    [InlineData("PULIZIA RICÒRDI")]
    public async Task Filter_ignores_case_and_accents_and_matches_all_words(string query)
    {
        var (page, _) = await OpenPageAsync();
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync(query);
        var targets = await page.Locator(Options).EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.target || '')");
        Assert.Contains("puliziaricordi", targets);
        var other = await page.Locator(Options).EvaluateAllAsync<string[]>("els => els.map(e => e.textContent)");
        Assert.All(other.Where(t => !t.StartsWith("Chiedi", StringComparison.Ordinal)), t => Assert.Contains("ricordi", t, StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public async Task Arrows_move_the_active_option()
    {
        var (page, _) = await OpenPageAsync();
        await OpenPaletteAsync(page);
        await page.Keyboard.PressAsync("ArrowDown");
        await page.Keyboard.PressAsync("ArrowDown");
        var thirdId = await page.Locator(Options).Nth(2).GetAttributeAsync("id");
        Assert.Equal("palOpt2", thirdId);
        Assert.Equal(thirdId, await page.Locator("#palIn").GetAttributeAsync("aria-activedescendant"));
        Assert.Equal("true", await page.Locator(Options).Nth(2).GetAttributeAsync("aria-selected"));
        Assert.Equal(1, await page.Locator(Options + "[aria-selected=true]").CountAsync());
    }

    [SkippableFact]
    public async Task Ask_fills_the_composer_without_sending()
    {
        var (page, _) = await OpenPageAsync();
        var posts = new System.Collections.Concurrent.ConcurrentBag<string>();
        page.Request += (_, r) => { if (r.Method == "POST" && r.Url.Contains("/v1/assistant/chat", StringComparison.Ordinal)) { posts.Add(r.Url); } };
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync("quanto ho speso");
        var last = page.Locator(Options).Last;
        Assert.Equal("Chiedi all'assistente: «quanto ho speso»", (await last.TextContentAsync())?.Trim());
        await last.ClickAsync();

        Assert.Contains("hidden", await StateAsync(page));
        Assert.Equal("quanto ho speso", await page.Locator("#chInput").InputValueAsync());
        Assert.Contains("chInput-focused", await StateAsync(page));
        await page.WaitForTimeoutAsync(200); // negative check: give a wrongly sent request time to appear
        Assert.Empty(posts);
    }

    [SkippableFact]
    public async Task Slash_in_an_empty_composer_opens_the_palette()
    {
        var (page, _) = await OpenPageAsync();
        await page.Locator("#chInput").FocusAsync();
        await page.Keyboard.PressAsync("/");
        Assert.Contains("visible", await StateAsync(page));
        Assert.Equal(string.Empty, await page.Locator("#chInput").InputValueAsync());
        await page.Keyboard.PressAsync("Escape");

        await page.Locator("#chInput").FillAsync("a");
        await page.Keyboard.PressAsync("End");
        await page.Keyboard.PressAsync("/");
        Assert.Contains("hidden", await StateAsync(page));
        Assert.Equal("a/", await page.Locator("#chInput").InputValueAsync());
    }

    [SkippableFact]
    public async Task Focus_stays_in_the_palette_and_backdrop_click_closes_it()
    {
        var (page, _) = await OpenPageAsync();
        await OpenPaletteAsync(page);
        await page.Keyboard.PressAsync("Tab");
        Assert.Contains("palIn-focused", await StateAsync(page));

        await page.Mouse.ClickAsync(4, 4);
        Assert.Contains("hidden", await StateAsync(page));
    }

    [SkippableFact]
    public async Task No_results_and_hostile_titles_are_text()
    {
        var (page, errors) = await OpenPageAsync();
        await page.EvaluateAsync("() => { document.querySelector('#lens-sistema section.card[id] h2').textContent = '<img src=x onerror=alert(1)>'; }");
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync("zzzz");
        Assert.Contains("Nessun risultato.", await page.Locator("#palList").InnerTextAsync());
        Assert.Contains("Chiedi all", await page.Locator(Options).Last.TextContentAsync());

        await page.Locator("#palIn").FillAsync("onerror");
        Assert.Contains("<img src=x onerror=alert(1)>", await page.Locator(Options).First.TextContentAsync());
        Assert.Equal(0, await page.Locator("#pal img").CountAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Held_Enter_on_Ask_does_not_send()
    {
        var (page, _) = await OpenPageAsync();
        var posts = new System.Collections.Concurrent.ConcurrentBag<string>();
        page.Request += (_, r) => { if (r.Method == "POST" && r.Url.Contains("/v1/assistant/chat", StringComparison.Ordinal)) { posts.Add(r.Url); } };
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync("quanto ho speso");
        await page.Keyboard.PressAsync("ArrowUp"); // wraps to the last entry, «Chiedi»
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.DownAsync("Enter"); // a key already down is an auto-repeat keydown (repeat = true)
        await page.Keyboard.UpAsync("Enter");
        Assert.Equal("quanto ho speso", await page.Locator("#chInput").InputValueAsync());
        await page.WaitForTimeoutAsync(200); // negative check: give a wrongly sent request time to appear
        Assert.Empty(posts);
    }

    [SkippableFact]
    public async Task Touch_tap_on_the_backdrop_closes_without_pressing_what_is_underneath()
    {
        var (page, _) = await OpenPageAsync(390, 844, touch: true);
        var confirms = new System.Collections.Concurrent.ConcurrentBag<string>();
        page.Request += (_, r) => { if (r.Url.Contains("/confirm", StringComparison.Ordinal)) { confirms.Add(r.Url); } };
        const string view = "{\"conversation_id\":\"c\",\"turns\":[{\"role\":\"assistant\",\"text\":\"Piano\",\"intent\":\"obiettivo\",\"proposal_id\":\"p-1\"}],\"proposals\":[{\"id\":\"p-1\",\"status\":\"awaiting_owner_confirmation\",\"steps\":[\"Uno\"]}]}";
        await page.RouteAsync("**/v1/assistant/chat/*", route => route.Request.Method == "GET" ? route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = view }) : route.ContinueAsync());
        await page.EvaluateAsync("() => chReload()");
        await page.WaitForFunctionAsync("() => !!document.querySelector('#chList .ch-prop button')");
        await OpenPaletteAsync(page);
        await page.Keyboard.TypeAsync("zzzz"); // a short palette: the card button lies outside it, under the backdrop
        var (button, dialog) = (await page.Locator("#chList .ch-prop button").BoundingBoxAsync()!, await page.Locator("#pal .pal").BoundingBoxAsync()!);
        var (x, y) = (button!.X + button.Width / 2, button.Y + button.Height / 2);
        Assert.True(y > dialog!.Y + dialog.Height || y < dialog.Y, $"the tap point must be on the backdrop: y={y} dialog={dialog.Y}..{dialog.Y + dialog.Height}");
        await page.Touchscreen.TapAsync(x, y);
        Assert.Contains("hidden", await StateAsync(page));
        await page.WaitForTimeoutAsync(200); // negative check: give a wrongly pressed Conferma time to post
        Assert.Empty(confirms);
    }

    [SkippableFact]
    public async Task Palette_fits_a_phone()
    {
        var (page, _) = await OpenPageAsync(390, 844);
        await OpenPaletteAsync(page);
        var r = await page.EvaluateAsync<double[]>(
            "() => { const b = document.querySelector('#pal .pal').getBoundingClientRect(); return [b.left, b.top, b.right, b.bottom, innerWidth, innerHeight]; }");
        Assert.True(r[0] >= 0 && r[1] >= 0 && r[2] <= r[4] && r[3] <= r[5], $"the palette must lie in the viewport: l={r[0]} t={r[1]} r={r[2]} b={r[3]} viewport={r[4]}x{r[5]}");
        Assert.True(r[2] - r[0] >= 300, $"the palette must be nearly full width on a phone: {r[2] - r[0]}");
    }

    /// <summary>Palette and focus state as words: visible/hidden, active/inert, the focus owner, «cols-inert» and «battito-inert» when those shell parts are inert.</summary>
    private static async Task<string[]> StateAsync(IPage page) => await page.EvaluateAsync<string[]>(
        @"() => { const p = document.getElementById('pal'), a = document.activeElement;
          return [p.hidden ? 'hidden' : 'visible', p.inert ? 'inert' : 'active', a === document.getElementById('palIn') ? 'palIn-focused' : a === document.getElementById('chInput') ? 'chInput-focused' : 'elsewhere',
            ...(document.querySelector('.cols').inert ? ['cols-inert'] : []), ...(document.getElementById('battito').inert ? ['battito-inert'] : [])]; }");

    private static async Task OpenPaletteAsync(IPage page)
    {
        await page.Locator("#chInput").FocusAsync();
        await page.Keyboard.PressAsync("Control+k");
        await page.WaitForFunctionAsync("() => !document.getElementById('pal').hidden && document.activeElement === document.getElementById('palIn')");
    }

    private async Task<(IPage Page, List<string> Errors)> OpenPageAsync(int width = 1280, int height = 900, bool touch = false)
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var page = await (await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height }, HasTouch = touch })).NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var errors = new List<string>();
        page.PageError += (_, m) => errors.Add("pageerror: " + m);
        page.Console += (_, m) => { if (m.Type == "error") { errors.Add("console: " + m.Text); } };
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await PanelBrowser.LoginWithTokenAsync(page, _host.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
        return (page, errors);
    }
}
