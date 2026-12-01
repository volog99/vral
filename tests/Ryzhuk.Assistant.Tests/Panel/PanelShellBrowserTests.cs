using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P1: browser tests of the Strumento shell on the real <c>/assistant</c> page (production host process from
/// <see cref="HostProcessFixture"/>: temp data dir, ephemeral port). Skips only when no Chrome/Edge is found; every wait is a
/// polled browser condition bounded by a named timeout.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PanelShellBrowserTests : IAsyncLifetime
{
    /// <summary>Upper bound for page load and for fonts to finish loading.</summary>
    private const float PageTimeoutMs = 20_000;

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

        _host = await HostProcessFixture.StartAsync("rz-assistant-panel-shell-");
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

    [SkippableFact]
    public async Task Page_renders_strumento_tokens_and_fonts()
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 900 } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var pageErrors = new List<string>();
        page.PageError += (_, message) => pageErrors.Add(message);

        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());

        // Computed styles, not substrings: a later legacy rule must not win the cascade.
        Assert.Equal("#08090b", (await page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).getPropertyValue('--bg')")).Trim());
        var bodyFamily = await page.EvaluateAsync<string>("() => getComputedStyle(document.body).fontFamily");
        Assert.StartsWith("Inter", bodyFamily.Replace("\"", string.Empty), StringComparison.Ordinal);
        Assert.Equal("6px", await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('.card')).borderRadius"));

        // A legacy base rule with the same specificity as ShellPanel's code,kbd,pre,.mono must not reset the mono token on a real <pre>.
        var pre = await page.EvaluateAsync<string[]>(
            "() => { const s = getComputedStyle(document.querySelector('pre')); return [s.fontFamily, s.fontVariantLigatures, s.fontSize, s.lineHeight]; }");
        Assert.True(pre[0].Replace("\"", string.Empty).StartsWith("JetBrains Mono", StringComparison.Ordinal), $"pre font-family: {pre[0]}");
        Assert.True(pre[1] == "none", $"pre font-variant-ligatures: {pre[1]}");
        Assert.True(pre[2] == "13px" && pre[3] == "19.5px", $"pre size/line-height: {pre[2]} / {pre[3]}");

        // Loading proves the inlined data: URLs decode (CSP font-src data:); check() alone is true for a face that never loaded.
        var loaded = await page.EvaluateAsync<int[]>(
            "async () => { const a = await document.fonts.load('14px Inter'); const b = await document.fonts.load('12px \"JetBrains Mono\"'); await document.fonts.ready; return [a.length, b.length]; }");
        Assert.True(loaded[0] > 0 && loaded[1] > 0, $"fonts loaded: Inter={loaded[0]}, JetBrains Mono={loaded[1]}");
        Assert.True(await page.EvaluateAsync<bool>("() => document.fonts.check('14px Inter')"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.fonts.check('12px \"JetBrains Mono\"')"));
        Assert.Empty(pageErrors);
    }

    private static readonly string[] LensIds = ["nucleo", "adesso", "lavori", "soldi", "sicurezza", "sistema", "memoria"];

    [SkippableFact]
    public async Task Page_has_no_script_errors()
    {
        var (page, errors) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        Assert.Empty(errors);

        foreach (var lens in LensIds)
        {
            await page.Locator($"#rail [data-lens={lens}]").ClickAsync();
            await WaitOpenAsync(page, lens);
            Assert.Empty(errors);
        }
    }

    [SkippableFact]
    public async Task Rail_opens_the_lens_and_moves_focus_to_its_title()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");

        Assert.False(await page.EvaluateAsync<bool>("() => document.getElementById('lens-soldi').inert"));
        Assert.Equal("lens-soldi-t", await page.EvaluateAsync<string>("() => document.activeElement.id"));
        Assert.Equal("#soldi", await page.EvaluateAsync<string>("() => location.hash"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('filo').inert"));
        Assert.Equal("true", await page.Locator("#rail [data-lens=soldi]").GetAttributeAsync("aria-current"));
    }

    [SkippableFact]
    public async Task Escape_closes_only_the_top_layer_and_returns_focus()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");

        await page.EvaluateAsync(
            "() => { const d = document.createElement('div'); d.id = 'probe'; const h = document.createElement('h2'); h.tabIndex = -1; h.textContent = 'probe'; d.append(h); document.body.append(d); Layers.open('probe', d, { under: [document.getElementById('lens-soldi')] }); }");
        Assert.True(await page.EvaluateAsync<bool>("() => Layers.has('probe')"));

        await page.Keyboard.PressAsync("Escape");
        await page.WaitForFunctionAsync("() => !Layers.has('probe')");
        Assert.True(await page.EvaluateAsync<bool>("() => Layers.has('lens') && document.getElementById('lens-soldi').classList.contains('open') && !document.getElementById('lens-soldi').inert"));

        await page.Keyboard.PressAsync("Escape");
        await page.WaitForFunctionAsync("() => !document.getElementById('lens-soldi').classList.contains('open')");
        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('lens-soldi').inert"));
        Assert.Equal("soldi", await page.EvaluateAsync<string>("() => document.activeElement.dataset.lens"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement.closest('#rail') !== null"));
        Assert.False(await page.EvaluateAsync<bool>("() => document.getElementById('filo').inert"));
        Assert.Equal(0, await page.EvaluateAsync<int>("() => document.getElementById('main').scrollTop"));

        // Esc with no layer open does nothing.
        await page.Keyboard.PressAsync("Escape");
        Assert.False(await page.EvaluateAsync<bool>("() => Layers.closeTop()"));
    }

    [SkippableFact]
    public async Task Switching_lens_leaves_one_open_sheet()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.Locator("#rail [data-lens=lavori]").ClickAsync();
        await WaitOpenAsync(page, "lavori");
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");

        Assert.Equal(1, await page.Locator(".sheet:not([inert])").CountAsync());
        Assert.Equal("lens-soldi", await page.Locator(".sheet:not([inert])").GetAttributeAsync("id"));
        Assert.Equal(1, await page.Locator(".sheet.open").CountAsync());
    }

    [SkippableFact]
    public async Task Closed_sheet_has_no_tab_stops()
    {
        const int Tabs = 40;
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.Locator("#rail [data-lens=nucleo]").FocusAsync();
        for (var i = 0; i < Tabs; i++)
        {
            await page.Keyboard.PressAsync("Tab");
            Assert.False(await page.EvaluateAsync<bool>("() => document.activeElement !== null && document.activeElement.closest('.sheet') !== null"), $"tab stop {i + 1} landed inside a closed sheet");
        }
    }

    [SkippableTheory]
    [InlineData("#budget", "soldi", "budget")]
    [InlineData("#health", "sistema", "health")]
    [InlineData("#budget/x?y=1", "soldi", "budget")]
    [InlineData("#profilo", "sistema", "profilo")]
    [InlineData("#voce", "sistema", "voce")]
    public async Task Deep_link_to_an_old_section_opens_its_lens(string hash, string lens, string section)
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant" + hash).ToString());

        await WaitOpenAsync(page, lens);
        var inside = await page.EvaluateAsync<bool>(
            "(id) => { const t = document.getElementById(id).getBoundingClientRect(); const b = document.querySelector('.sheet.open .sh-body').getBoundingClientRect(); return t.top >= b.top - 1 && t.top < b.bottom; }",
            section);
        Assert.True(inside, "the section top must lie inside the sheet body");
        Assert.Equal(0, await page.EvaluateAsync<int>("() => document.getElementById('main').scrollTop"));
        Assert.Equal(1, await page.Locator(".sheet:not([inert])").CountAsync());
    }

    [SkippableFact]
    public async Task Back_button_reopens_the_previous_lens()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.Locator("#rail [data-lens=lavori]").ClickAsync();
        await WaitOpenAsync(page, "lavori");
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");
        await page.GoBackAsync();

        await WaitOpenAsync(page, "lavori");
        Assert.Equal(1, await page.Locator(".sheet.open").CountAsync());
    }

    [SkippableFact]
    public async Task Connection_row_collapses_after_login_and_keeps_messages()
    {
        const int MaxConnHeight = 48;
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        Assert.True(await page.Locator("#token").IsVisibleAsync());

        await LoginAsync(page);

        Assert.False(await page.Locator("#token").IsVisibleAsync());
        Assert.Equal(1, await page.Locator("#token").CountAsync());
        Assert.True(await page.Locator("#message").IsVisibleAsync());
        Assert.True(await page.Locator("#connection").IsVisibleAsync());
        var height = await page.EvaluateAsync<double>("() => document.getElementById('conn').getBoundingClientRect().height");
        Assert.True(height <= MaxConnHeight, $"#conn height {height}");
    }

    /// <summary>Reviewer finding (Tasks 3-4): a hostile or malformed hash opens nothing, throws nothing and closes an open lens.</summary>
    [SkippableTheory]
    [InlineData("#nope")]
    [InlineData("#token")]
    [InlineData("#%E0%A4%A")]
    [InlineData("#x\"]")]
    public async Task Hostile_hash_opens_no_sheet_and_throws_no_error(string hash)
    {
        var (page, errors) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant" + hash).ToString());
        await page.WaitForFunctionAsync("() => shellRouted === true");

        Assert.Equal(0, await page.Locator(".sheet.open").CountAsync());
        Assert.Equal(7, await page.Locator(".sheet[inert]").CountAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Unknown_hash_closes_an_open_lens_and_makes_it_inert_again()
    {
        var (page, errors) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");

        await page.EvaluateAsync("() => { location.hash = '#nope'; }");
        await page.WaitForFunctionAsync("() => !document.getElementById('lens-soldi').classList.contains('open')");

        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('lens-soldi').inert"));
        Assert.Equal(0, await page.Locator(".sheet.open").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => document.getElementById('filo').inert"));
        Assert.Empty(errors);
    }

    /// <summary>Poll step of the C#-side waits (the ceiling is <see cref="PageTimeoutMs"/>).</summary>
    private const int PollStepMs = 25;

    private const string HealthPath = "/v1/assistant/health";
    private const string StopPath = "/v1/assistant/emergency-stop";
    private const string OwnerOrigin = "owner_command";

    /// <summary>A page with the fake clock installed BEFORE the first navigation; <paramref name="requests"/> records every request (method, path).</summary>
    private async Task<(IPage Page, List<string> Errors, System.Collections.Concurrent.ConcurrentQueue<(string Method, string Path)> Requests)> NewClockPageAsync(int width = 1280, int height = 900)
    {
        var (page, errors) = await NewPageAsync(width, height);
        await page.Clock.InstallAsync();
        var requests = new System.Collections.Concurrent.ConcurrentQueue<(string Method, string Path)>();
        page.Request += (_, request) => requests.Enqueue((request.Method, new Uri(request.Url).AbsolutePath));
        return (page, errors, requests);
    }

    private static int Count(System.Collections.Concurrent.ConcurrentQueue<(string Method, string Path)> requests, string method, string path) =>
        requests.Count(r => r.Method == method && r.Path == path);

    private HttpClient OwnerClient()
    {
        var client = new HttpClient { BaseAddress = _host!.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _host.Token);
        return client;
    }

    private async Task<bool> StopActiveAsync()
    {
        using var client = OwnerClient();
        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(StopPath));
        return doc.RootElement.GetProperty("active").GetBoolean();
    }

    /// <summary>Polls a C#-side condition (a request seen by the browser, the API state) up to a named ceiling; never a fixed sleep.</summary>
    private static async Task<bool> UntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(PageTimeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(PollStepMs);
        }

        return await condition();
    }

    private static Task WaitStateAsync(IPage page, string text) =>
        page.WaitForFunctionAsync("(t) => document.getElementById('stateT').textContent === t", text);

    /// <summary>Fires the production reconnect event: the Battito clears its loop and refreshes at once.</summary>
    private static Task ReconnectAsync(IPage page) =>
        page.EvaluateAsync("() => document.dispatchEvent(new Event('panel:connected'))");

    /// <summary>
    /// PERMREAL1D (spec 2026-11-27 sec 4.1, owner decision D4): while the emergency stop is active the owner cannot read memory, so the
    /// Memoria panel's three read calls on reconnect answer 403. The browser logs each as a console error; ONLY those three GET routes with
    /// status 403 are tolerated here, any other console line or status (and every pageerror) still fails the test.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex StoppedMemoryDenial = new(
        @"^console: Failed to load resource: the server responded with a status of 403 \(Forbidden\) @ http://127\.0\.0\.1:\d+/v1/assistant/(memories/status|memories/galaxy|working-memory)(:\d+:\d+)?$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static List<string> WithoutStoppedMemoryDenials(IEnumerable<string> errors) =>
        errors.Where(e => !StoppedMemoryDenial.IsMatch(e)).ToList();

    [SkippableFact]
    public async Task Battito_asks_for_access_before_login_and_makes_no_api_calls()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await page.WaitForFunctionAsync("() => shellRouted === true");

        await page.Clock.RunForAsync(120_000);

        Assert.Equal(0, requests.Count(r => r.Path == HealthPath || r.Path == StopPath));
        Assert.Equal("Accesso richiesto", await page.Locator("#stateT").TextContentAsync());
        Assert.Equal("disconnected", await page.Locator("#state").GetAttributeAsync("data-level"));
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Battito_reflects_the_real_health_report_after_login()
    {
        var (page, errors, _) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.WaitForFunctionAsync("() => !['Accesso richiesto', 'Controllo in corso…'].includes(document.getElementById('stateT').textContent)");

        using var client = OwnerClient();
        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync(HealthPath));
        var overall = doc.RootElement.GetProperty("overall").GetString();
        int ok = 0, total = 0;
        foreach (var check in doc.RootElement.GetProperty("checks").EnumerateArray())
        {
            var status = check.GetProperty("status").GetString();
            var id = check.GetProperty("id").GetString();
            if (status == "unknown" && (id == "backup" || id == "recovery"))
            {
                continue;
            }

            total++;
            ok += status == "ok" ? 1 : 0;
        }

        var expectedText = overall switch { "ok" => "Tutto tranquillo", "warn" => "Serve attenzione", "fail" => "Urgente", _ => "?" };
        Assert.Equal(expectedText, await page.Locator("#stateT").TextContentAsync());
        Assert.True(total > 0, "the real report has checks");
        Assert.Equal($"{ok}/{total}", await page.Locator("#vitals .vital b").First.TextContentAsync());
        Assert.Equal(1, await page.Locator("#vitals .vital").CountAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Battito_shows_hostile_titles_as_text_and_unknown_as_dash()
    {
        const string Hostile = "<img src=x onerror=alert(1)>\"</script>";
        var (page, errors, _) = await NewClockPageAsync();
        var dialogs = 0;
        page.Dialog += (_, dialog) =>
        {
            Interlocked.Increment(ref dialogs);
            _ = dialog.DismissAsync();
        };
        var body = "{\"overall\":\"warn\",\"checks\":[{\"id\":\"x\",\"status\":\"warn\",\"title_it\":" + System.Text.Json.JsonSerializer.Serialize(Hostile) + "}]}";
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.RouteAsync("**" + HealthPath, route => route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = body }));

        await ReconnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('stateT').textContent === 'Serve attenzione' && document.getElementById('stateW').textContent.includes('onerror')");

        Assert.Contains(Hostile, await page.Locator("#stateW").TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await page.Locator("#battito img").CountAsync());
        Assert.Equal(0, Volatile.Read(ref dialogs));

        body = "{\"overall\":\"ok\",\"checks\":[]}";
        await ReconnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('stateT').textContent === 'Tutto tranquillo'");
        Assert.Equal("—", await page.Locator("#vitals .vital b").First.TextContentAsync());
        Assert.DoesNotContain("0/0", await page.Locator("#battito").TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal(0, Volatile.Read(ref dialogs));
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Quick_click_on_stop_sends_nothing()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#stop").HoverAsync();
        // The 1 s hold must not elapse on wall time between the press and the 200 ms step.
        await PauseClockAsync(page);

        await page.Mouse.DownAsync();
        await page.Clock.RunForAsync(200);
        await page.Mouse.UpAsync();
        await page.Clock.RunForAsync(5_000);

        Assert.Equal(0, Count(requests, "POST", StopPath));
        Assert.False(await StopActiveAsync());
        Assert.False(await page.Locator("#stop").EvaluateAsync<bool>("el => el.classList.contains('holding')"));
        Assert.NotEqual("Fermato", await page.Locator("#stateT").TextContentAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Holding_stop_for_one_second_stops_and_riprendi_needs_two_clicks()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#stop").FocusAsync();

        await page.Keyboard.DownAsync("Space");
        await page.Clock.RunForAsync(1_200);
        await page.Keyboard.UpAsync("Space");

        Assert.True(await UntilAsync(() => Task.FromResult(Count(requests, "POST", StopPath) == 1)), "one POST expected");
        await WaitStateAsync(page, "Fermato");
        Assert.Equal(1, Count(requests, "POST", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.True(await page.Locator("#estopBanner").IsVisibleAsync());
        Assert.Contains("dalle", await page.Locator("#estopText").TextContentAsync(), StringComparison.Ordinal);
        var post = requests.Single(r => r.Method == "POST" && r.Path == StopPath);
        Assert.Equal(StopPath, post.Path);

        // The 4 s arm window and the 400 ms dwell are measured from the first click: pause before it (no arm timer exists yet).
        await PauseClockAsync(page);
        await page.Locator("#estopResume").ClickAsync();
        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.True(await StopActiveAsync());

        await page.Clock.RunForAsync(500);
        await page.Locator("#estopResume").ClickAsync();
        Assert.True(await UntilAsync(() => Task.FromResult(Count(requests, "DELETE", StopPath) == 1)), "one DELETE expected");
        Assert.True(await UntilAsync(async () => !await StopActiveAsync()), "the API must report active:false");
        await page.WaitForFunctionAsync("() => document.getElementById('estopBanner').hidden === true && document.getElementById('stateT').textContent !== 'Fermato'");
        Assert.Equal(1, Count(requests, "DELETE", StopPath));
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Stop_requests_carry_the_owner_origin_headers()
    {
        var (page, errors, _) = await NewClockPageAsync();
        var origins = new System.Collections.Concurrent.ConcurrentQueue<(string Method, string Type, string Channel)>();
        page.Request += (_, request) =>
        {
            if (request.Method != "GET" && new Uri(request.Url).AbsolutePath == StopPath)
            {
                origins.Enqueue((request.Method, request.Headers.GetValueOrDefault("x-ryzhuk-origin-type", string.Empty), request.Headers.GetValueOrDefault("x-ryzhuk-origin-channel", string.Empty)));
            }
        };
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#stop").FocusAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Clock.RunForAsync(1_200);
        await page.Keyboard.UpAsync("Enter");
        await WaitStateAsync(page, "Fermato");

        var sent = Assert.Single(origins);
        Assert.Equal(("POST", OwnerOrigin, "assistant_owner_session"), sent);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Riprendi_disarms_after_four_seconds()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        using (var client = OwnerClient())
        {
            using var post = await client.PostAsync(StopPath, null);
            Assert.True(post.IsSuccessStatusCode);
        }

        await ReconnectAsync(page);
        await WaitStateAsync(page, "Fermato");
        // Pause before arming: afterwards the arm window only moves through RunForAsync.
        await PauseClockAsync(page);

        await page.Locator("#estopResume").ClickAsync();
        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        await page.Clock.RunForAsync(4_500);
        Assert.Equal("Riprendi", await page.Locator("#estopResume").TextContentAsync());
        await page.Locator("#estopResume").ClickAsync();

        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.Empty(WithoutStoppedMemoryDenials(errors));
    }

    [SkippableFact]
    public async Task Riprendi_arm_window_moves_only_with_the_fake_clock()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        using (var client = OwnerClient())
        {
            using var post = await client.PostAsync(StopPath, null);
            Assert.True(post.IsSuccessStatusCode);
        }

        await ReconnectAsync(page);
        await WaitStateAsync(page, "Fermato");
        // Pause before arming: no measured timer exists yet, so the 500 ms jump of the pause fires none.
        await PauseClockAsync(page);

        await page.Locator("#estopResume").ClickAsync();
        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());

        // Fault injection, not an ordering: 1.5 s of REAL time stands for a loaded machine. The 4 s arm window must move only with RunForAsync.
        await Task.Delay(RealStallMs);
        await page.Clock.RunForAsync(3_000);
        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());

        await page.Clock.RunForAsync(2_000);
        Assert.Equal("Riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Stop_hold_moves_only_with_the_fake_clock()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#stop").HoverAsync();
        // Pause before pressing: no hold timer exists yet, so the 500 ms jump of the pause fires none.
        await PauseClockAsync(page);

        await page.Mouse.DownAsync();
        Assert.True(await page.Locator("#stop").EvaluateAsync<bool>("el => el.classList.contains('holding')"));

        // Fault injection, not an ordering: 1.5 s of REAL time stands for a loaded machine. The 1 s hold must move only with RunForAsync.
        await Task.Delay(RealStallMs);
        await page.Clock.RunForAsync(500);
        Assert.True(await page.Locator("#stop").EvaluateAsync<bool>("el => el.classList.contains('holding')"), "the 1 s hold ended after 500 ms of fake time");

        await page.Clock.RunForAsync(600);
        Assert.False(await page.Locator("#stop").EvaluateAsync<bool>("el => el.classList.contains('holding')"));
        await page.Mouse.UpAsync();
        await WaitStateAsync(page, "Fermato");
        Assert.Equal(1, Count(requests, "POST", StopPath));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableTheory]
    [InlineData("500")]
    [InlineData("abort")]
    public async Task A_failed_stop_says_so_and_never_shows_the_stopped_banner(string failure)
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.WaitForFunctionAsync("() => !['Accesso richiesto', 'Controllo in corso…'].includes(document.getElementById('stateT').textContent)");
        await page.RouteAsync("**" + StopPath, route =>
        {
            if (route.Request.Method != "POST")
            {
                return route.ContinueAsync();
            }

            return failure == "abort"
                ? route.AbortAsync()
                : route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{}" });
        });
        await page.Locator("#stop").FocusAsync();

        await page.Keyboard.DownAsync("Space");
        await page.Clock.RunForAsync(1_200);
        await page.Keyboard.UpAsync("Space");

        await WaitStateAsync(page, "Arresto non riuscito");
        Assert.Equal("urgent", await page.Locator("#state").GetAttributeAsync("data-level"));
        Assert.True(await page.Locator("#estopBanner").IsHiddenAsync());
        Assert.DoesNotContain("dalle", await page.Locator("#estopText").TextContentAsync() ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(1, Count(requests, "POST", StopPath));
        Assert.False(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task A_stop_answered_401_asks_for_access()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.WaitForFunctionAsync("() => !['Accesso richiesto', 'Controllo in corso…'].includes(document.getElementById('stateT').textContent)");
        await page.RouteAsync("**" + StopPath, route => route.Request.Method != "POST"
            ? route.ContinueAsync()
            : route.FulfillAsync(new RouteFulfillOptions { Status = 401, ContentType = "application/json", Body = "{}" }));
        await page.Locator("#stop").FocusAsync();

        await page.Keyboard.DownAsync("Space");
        await page.Clock.RunForAsync(1_200);
        await page.Keyboard.UpAsync("Space");

        await WaitStateAsync(page, "Accesso richiesto");
        Assert.True(await page.Locator("#estopBanner").IsHiddenAsync());
        Assert.Equal(1, Count(requests, "POST", StopPath));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    private async Task<(IPage Page, List<string> Errors, System.Collections.Concurrent.ConcurrentQueue<(string Method, string Path)> Requests)> StoppedPageAsync(int width = 1280, int height = 900)
    {
        var shell = await NewClockPageAsync(width, height);
        await shell.Page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(shell.Page);
        using (var client = OwnerClient())
        {
            using var post = await client.PostAsync(StopPath, null);
            Assert.True(post.IsSuccessStatusCode);
        }

        await ReconnectAsync(shell.Page);
        await WaitStateAsync(shell.Page, "Fermato");

        // From here the dwell only moves through RunForAsync, so a slow machine cannot turn a "within 400 ms" step into a real confirm.
        await PauseClockAsync(shell.Page);
        return shell;
    }

    /// <summary>Stops the fake clock from following wall time: afterwards a timer fires only inside <c>Clock.RunForAsync</c>, however slow the machine is.</summary>
    private static async Task PauseClockAsync(IPage page)
    {
        // The page clock keeps running between reading Date.now() and PauseAtAsync; on a loaded runner more than the
        // 500 ms margin can pass and Playwright refuses with "Cannot fast-forward to the past" (GitHub Ubuntu, 2026-12-01).
        // Read the time again and retry, so the pause always lands just ahead of the page's current time.
        for (var attempt = 1; ; attempt++)
        {
            var fakeNowMs = await page.EvaluateAsync<double>("() => Date.now()");
            try
            {
                await page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds((long)fakeNowMs + 500).UtcDateTime);
                return;
            }
            catch (PlaywrightException e) when (attempt < 5 && e.Message.Contains("fast-forward to the past", StringComparison.Ordinal))
            {
            }
        }
    }

    [SkippableFact]
    public async Task Stop_banner_does_not_cover_the_connection_buttons_on_a_phone()
    {
        var (page, errors, _) = await StoppedPageAsync(390, 844);

        Assert.True(await page.Locator("#estopBanner").IsVisibleAsync());
        // "Esci" is shown only in a program-opened session; the token login of this test leaves it hidden, so show it as that session does.
        await page.EvaluateAsync("() => { document.getElementById('panelLogout').hidden = false; }");
        foreach (var id in new[] { "connect", "panelLogout" })
        {
            var hit = await page.EvaluateAsync<string>(
                "(id) => { const el = document.getElementById(id); const r = el.getBoundingClientRect(); if (r.width === 0 || r.height === 0) return 'not rendered'; const top = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2); return top && el.contains(top) ? 'ok' : 'covered by ' + (top ? (top.id || top.tagName) : 'nothing'); }",
                id);
            Assert.True(hit == "ok", id + ": " + hit);
        }

        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Riprendi_ignores_a_double_click()
    {
        var (page, errors, requests) = await StoppedPageAsync();

        await page.Locator("#estopResume").DblClickAsync();

        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Riprendi_ignores_a_confirm_right_after_arming()
    {
        var (page, errors, requests) = await StoppedPageAsync();

        await page.Locator("#estopResume").ClickAsync();
        await page.Locator("#estopResume").ClickAsync();

        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Riprendi_ignores_a_held_enter_key()
    {
        var (page, errors, requests) = await StoppedPageAsync();
        await page.Locator("#estopResume").FocusAsync();

        await page.Keyboard.DownAsync("Enter");
        await page.Clock.RunForAsync(600);
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await page.Clock.RunForAsync(1_000);

        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Riprendi_ignores_a_slow_double_click_after_the_dwell()
    {
        var (page, errors, requests) = await StoppedPageAsync();

        await page.Locator("#estopResume").ClickAsync();
        await page.Clock.RunForAsync(500);
        // A second click of an OS double-click (detail 2) that lands after the dwell must still not confirm.
        await page.Locator("#estopResume").DispatchEventAsync("click", new { detail = 2 });
        await page.Clock.RunForAsync(500);

        Assert.Equal("Conferma: riprendi", await page.Locator("#estopResume").TextContentAsync());
        Assert.Equal(0, Count(requests, "DELETE", StopPath));
        Assert.True(await StopActiveAsync());
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Riprendi_accepts_a_fresh_enter_after_the_dwell()
    {
        var (page, errors, requests) = await StoppedPageAsync();
        await page.Locator("#estopResume").FocusAsync();

        await page.Keyboard.PressAsync("Enter");
        await page.Clock.RunForAsync(500);
        await page.Keyboard.PressAsync("Enter");

        Assert.True(await UntilAsync(() => Task.FromResult(Count(requests, "DELETE", StopPath) == 1)), "one DELETE expected");
        Assert.True(await UntilAsync(async () => !await StopActiveAsync()), "the API must report active:false");
        Assert.Equal(1, Count(requests, "DELETE", StopPath));
        Assert.Empty(WithoutStoppedMemoryDenials(errors));
    }

    [SkippableFact]
    public async Task Riprendi_accepts_a_deliberate_confirm_after_the_dwell()
    {
        var (page, errors, requests) = await StoppedPageAsync();

        await page.Locator("#estopResume").ClickAsync();
        await page.Clock.RunForAsync(500);
        await page.Locator("#estopResume").ClickAsync();

        Assert.True(await UntilAsync(() => Task.FromResult(Count(requests, "DELETE", StopPath) == 1)), "one DELETE expected");
        Assert.True(await UntilAsync(async () => !await StopActiveAsync()), "the API must report active:false");
        Assert.Equal(1, Count(requests, "DELETE", StopPath));
        Assert.Empty(WithoutStoppedMemoryDenials(errors));
    }

    [SkippableFact]
    public async Task Battito_backs_off_and_shows_unreachable_when_health_fails()
    {
        var (page, errors, requests) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        var healthCalls = 0;
        await page.RouteAsync("**" + HealthPath, route =>
        {
            Interlocked.Increment(ref healthCalls);
            return route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{\"error\":\"boom\"}" });
        });

        // The wait is measured from the first failure: pause the fake clock first, so a loaded machine cannot let it run on (see Battito_backoff_wait_moves_only_with_the_fake_clock).
        await PauseClockAsync(page);
        // Restart the loop so that "from the first failure" is exact: failure 1 is the immediate request.
        await ReconnectAsync(page);
        await WaitFailuresAsync(page, 1);
        await WaitStateAsync(page, "Non collegato");
        Assert.Contains("riprovo tra 30 s", await page.Locator("#stateW").TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal(1, Volatile.Read(ref healthCalls));

        // Wait 30 s, then 60 s, then the 120 s cap twice: just under the wait nothing is sent, just over it exactly one request is.
        var waits = new[] { 30_000, 60_000, 120_000, 120_000 };
        for (var i = 0; i < waits.Length; i++)
        {
            await page.Clock.RunForAsync(waits[i] - 1_000);
            Assert.Equal(i + 1, Volatile.Read(ref healthCalls));
            await page.Clock.RunForAsync(2_000);
            await WaitFailuresAsync(page, i + 2);
            Assert.Equal(i + 2, Volatile.Read(ref healthCalls));
        }

        Assert.Contains("riprovo tra 120 s", await page.Locator("#stateW").TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal("offline", await page.Locator("#state").GetAttributeAsync("data-level"));

        // The rest of the page keeps working: the rail still opens Soldi.
        await page.Locator("#rail [data-lens=soldi]").ClickAsync();
        await WaitOpenAsync(page, "soldi");
        Assert.True(requests.Count(r => r.Path == HealthPath) >= Volatile.Read(ref healthCalls));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Battito_backoff_wait_moves_only_with_the_fake_clock()
    {
        var (page, errors, _) = await NewClockPageAsync();
        // Count the health fetches inside the page, synchronously with the timer that issues them: a request seen from C# arrives later than RunForAsync returns.
        await page.AddInitScriptAsync("window.__healthFetches = 0; const realFetch = window.fetch; window.fetch = function (input, init) { if (String(input && input.url ? input.url : input).includes('/v1/assistant/health')) { window.__healthFetches++; } return realFetch.call(this, input, init); };");
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.RouteAsync("**" + HealthPath, route =>
            route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{\"error\":\"boom\"}" }));

        // The wait is measured from the first failure: pause before it, so the fake clock cannot run on while the browser is busy.
        await PauseClockAsync(page);
        await ReconnectAsync(page);
        await WaitFailuresAsync(page, 1);
        var first = await HealthFetchesAsync(page);

        // Fault injection, not an ordering: 1.5 s of REAL time stands for a loaded machine. The 30 s wait must move only with RunForAsync.
        await Task.Delay(RealStallMs);
        await page.Clock.RunForAsync(29_000);
        var beforeWait = await HealthFetchesAsync(page);
        Assert.True(beforeWait == first, "the 30 s back-off wait fired after 29 s of fake time; health fetches " + first + " -> " + beforeWait);

        await page.Clock.RunForAsync(2_000);
        await WaitFailuresAsync(page, 2);
        Assert.Equal(first + 1, await HealthFetchesAsync(page));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    private static Task<int> HealthFetchesAsync(IPage page) => page.EvaluateAsync<int>("() => window.__healthFetches");

    /// <summary>Real time that a loaded machine can burn between two steps of a clock test (fault injection for the paused-clock proof).</summary>
    private const int RealStallMs = 1_500;

    [SkippableFact]
    public async Task Battito_shows_access_required_and_stops_polling_on_401()
    {
        var (page, errors, _) = await NewClockPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        var healthCalls = 0;
        await page.RouteAsync("**" + HealthPath, route =>
        {
            Interlocked.Increment(ref healthCalls);
            return route.FulfillAsync(new RouteFulfillOptions { Status = 401, ContentType = "application/json", Body = "{}" });
        });

        await ReconnectAsync(page);
        await WaitStateAsync(page, "Accesso richiesto");
        await page.Clock.RunForAsync(300_000);

        Assert.Equal(1, Volatile.Read(ref healthCalls));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Battito_fits_a_phone()
    {
        var (page, errors, _) = await NewClockPageAsync(390, 844);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.WaitForFunctionAsync("() => !['Accesso richiesto', 'Controllo in corso…'].includes(document.getElementById('stateT').textContent)");

        Assert.True(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth") <= 390);
        Assert.True(await page.EvaluateAsync<bool>("() => { const b = document.getElementById('battito'); return b.scrollWidth <= b.clientWidth; }"));
        Assert.True(await page.Locator("#stop").IsVisibleAsync());
        Assert.True(await page.Locator("#vitals").IsHiddenAsync());
        Assert.True(await page.Locator("#stateW").IsHiddenAsync());
        Assert.True(await page.Locator("#stateT").IsVisibleAsync());
        Assert.Empty(errors);
    }

    private static Task WaitFailuresAsync(IPage page, int failures) =>
        page.WaitForFunctionAsync("(n) => document.getElementById('state').dataset.failures === String(n)", failures);

    // MEMLOCAL1D: the Memoria lens draws the galaxy from stubbed /memories routes (the real host has an empty memory).
    private const string HostileText = "<img src=x onerror=alert(1)>\"</script>";

    private sealed class GalaxyStub
    {
        public string Mode { get; set; } = "ok";

        public bool Truncated { get; set; }

        public string[] SearchHits { get; set; } = ["m2"];

        public bool SearchFellBack { get; set; }

        /// <summary>Kind of the stubbed card (the form of the record), to check the label of its detail.</summary>
        public string CardKind { get; set; } = "decision";

        /// <summary>MEMARCH1E: true while m1 sits in the stubbed archive (POST archive sets it, POST restore clears it).</summary>
        public bool Archived { get; set; }

        /// <summary>PANELFU1: the stubbed archive answers two pages; the first one carries <see cref="PageCursor"/> as next_cursor.</summary>
        public bool PagedArchive { get; set; }

        /// <summary>A cursor with characters that must be percent-encoded in the next request.</summary>
        public const string PageCursor = "c1/a b&=+";

        /// <summary>PANELFU1: when set, POST archive of m1 answers only after this gate is released (an operation in flight).</summary>
        public TaskCompletionSource? ArchiveGate { get; set; }

        /// <summary>Method, path and X-Confirm-Id header of every stubbed call, in order.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Calls { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();

        public static bool Matches(string url) => new Uri(url).AbsolutePath.StartsWith("/v1/assistant/memories", StringComparison.Ordinal);

        public Task HandleAsync(IRoute route)
        {
            var uri = new Uri(route.Request.Url);
            Requests.Enqueue(uri.PathAndQuery);
            Calls.Enqueue(route.Request.Method + " " + uri.AbsolutePath["/v1/assistant".Length..] + " " + (route.Request.Headers.TryGetValue("x-confirm-id", out var confirm) ? confirm : ""));
            var path = uri.AbsolutePath["/v1/assistant".Length..];
            var now = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            object body;
            var status = 200;
            if (path == "/memories/galaxy")
            {
                if (Mode == "down")
                {
                    return route.FulfillAsync(new RouteFulfillOptions { Status = 503, ContentType = "application/json", Body = "{}" });
                }

                var oldAt = DateTimeOffset.UtcNow.AddDays(-400).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
                var nodes = Mode == "empty"
                    ? Array.Empty<object>()
                    : Mode == "old"
                    ? new object[] { new { id = "old1", area = "projects", kind = "fact", preference_class = (string?)null, state = "active", updated_at = oldAt, preview = "Vecchio ricordo", author = "from-owner" } }
                    : new object[]
                    {
                        new { id = "m1", area = "projects", kind = "decision", preference_class = (string?)null, state = "active", updated_at = now, preview = "Scegliere SQLite", author = "from-owner" },
                        new { id = "m2", area = "owner", kind = "preference", preference_class = "regola", state = "active", updated_at = now, preview = "Risposte brevi", author = "from-owner" },
                        new { id = "m3", area = "security", kind = "fact", preference_class = (string?)null, state = "active", updated_at = now, preview = HostileText, author = "external" },
                    };
                body = new { areas = Array.Empty<object>(), nodes, truncated = Truncated };
            }
            else if (path == "/memories/status")
            {
                body = new { active = 3, dormant = 0, archived = 0, semantic_search = "text_only", last_sleep = (string?)null, shared_memory = "not_checked", integrity = "not_checked" };
            }
            else if (path == "/memories/search")
            {
                body = new { items = SearchHits.Select(id => new { record = new { id }, rank = 1.0 }).ToArray(), mode = "x", embedder = "ollama:test-embed", fell_back = SearchFellBack };
            }
            else if (path is "/memories/m1" or "/memories/m2" or "/memories/m3")
            {
                body = new { id = path["/memories/".Length..], area = "projects", kind = CardKind, preference_class = (string?)null, text = HostileText + " testo intero", detail = "Perché sì", author = "from-owner", state = "active", created_at = now, updated_at = now };
            }
            else if (path == "/memories/archive" && PagedArchive)
            {
                var second = uri.Query.Contains("cursor=", StringComparison.Ordinal);
                body = new { items = new object[] { new { id = second ? "p2" : "p1", area = "projects", kind = "decision", preference_class = (string?)null, text = second ? "Pagina due" : "Pagina uno", detail = (string?)null, author = "from-owner", state = "archived", created_at = now, updated_at = now } }, next_cursor = second ? null : PageCursor };
            }
            else if (path == "/memories/archive")
            {
                body = new { items = Archived ? new object[] { new { id = "m1", area = "projects", kind = "decision", preference_class = (string?)null, text = HostileText + " archiviato", detail = (string?)null, author = "from-owner", state = "archived", created_at = now, updated_at = now } } : Array.Empty<object>(), next_cursor = (string?)null };
            }
            else if (path == "/memories/m1/archive" && route.Request.Method == "POST")
            {
                Archived = true;
                body = new { id = "m1", state = "archived", snapshot_id = "s1" };
            }
            else if (path == "/memories/m1/restore" && route.Request.Method == "POST")
            {
                Archived = false;
                body = new { id = "m1", area = "projects", kind = "decision", preference_class = (string?)null, text = "Scegliere SQLite", detail = (string?)null, author = "from-owner", state = "active", created_at = now, updated_at = now };
            }
            else
            {
                body = new { error = "not found" };
                status = 404;
            }

            var fulfill = new RouteFulfillOptions { Status = status, ContentType = "application/json", Body = System.Text.Json.JsonSerializer.Serialize(body) };
            var gate = path == "/memories/m1/archive" && route.Request.Method == "POST" ? ArchiveGate : null;
            return gate is null ? route.FulfillAsync(fulfill) : gate.Task.ContinueWith(_ => route.FulfillAsync(fulfill), TaskScheduler.Default).Unwrap();
        }
    }

    private async Task<(IPage Page, List<string> Errors, GalaxyStub Stub)> OpenGalaxyAsync(bool reducedMotion, GalaxyStub? stub = null)
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        stub ??= new GalaxyStub();
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference,
        });
        await context.AddInitScriptAsync("window.__raf = 0; const r0 = window.requestAnimationFrame.bind(window); window.requestAnimationFrame = cb => { if (cb.name === 'memGalaxyFrame') { window.__raf++; } return r0(cb); };");
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add("pageerror: " + message);
        await page.RouteAsync(GalaxyStub.Matches, stub.HandleAsync);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#rail [data-lens=memoria]").ClickAsync();
        await WaitOpenAsync(page, "memoria");
        return (page, errors, stub);
    }

    private static Task<int[]> NodePixelAsync(IPage page, int index) =>
        page.EvaluateAsync<int[]>("(i) => { const p = memGalaxyPts[i]; const d = document.getElementById('memGalaxy').getContext('2d').getImageData(Math.round(p.x), Math.round(p.y), 1, 1).data; return [d[0], d[1], d[2], d[3]]; }", index);

    [SkippableFact]
    public async Task Galaxy_RendersNodesFromStubbedRoutes()
    {
        var (page, errors, stub) = await OpenGalaxyAsync(reducedMotion: true);
        var dialogs = 0;
        page.Dialog += (_, dialog) =>
        {
            Interlocked.Increment(ref dialogs);
            _ = dialog.DismissAsync();
        };
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memGalaxyList li').length === 3");

        Assert.Equal("Memoria locale: 3 · ricerca semantica: solo testo · memoria condivisa: non verificata", await page.Locator("#memStatus").TextContentAsync());
        Assert.Contains(HostileText, await page.Locator("#memGalaxyList li").Nth(2).TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await page.Locator("#memory img").CountAsync());
        Assert.True(await page.Locator("#memGalaxyEmpty").IsHiddenAsync());

        // The first node is a recent decision of the projects area: full opacity, the exact area colour (66,128,215 = #4280d7).
        Assert.Equal(new[] { 66, 128, 215, 255 }, await NodePixelAsync(page, 0));
        // Reduced motion: no rotation and no animation frame, and the list is the primary view (above the canvas).
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.__raf"));
        Assert.Equal(0d, await page.EvaluateAsync<double>("() => memGalaxyAngle"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('memGalaxyList').getBoundingClientRect().top < document.getElementById('memGalaxy').getBoundingClientRect().top"));

        // A click on a node of the canvas opens its card through /memories/{id}; the card takes the focus and Chiudi gives it back.
        await page.Locator("#memGalaxy").ScrollIntoViewIfNeededAsync();
        var spot = await page.EvaluateAsync<double[]>("() => { const b = document.getElementById('memGalaxy').getBoundingClientRect(), p = memGalaxyPts[1]; return [b.left + p.x * b.width / 640, b.top + p.y * b.height / 480]; }");
        await page.Mouse.ClickAsync((float)spot[0], (float)spot[1]);
        await page.WaitForFunctionAsync("() => !document.getElementById('memCard').hidden && document.querySelector('#memCard .mem-text') !== null");
        Assert.Contains("/v1/assistant/memories/m2", stub.Requests);
        Assert.Contains(HostileText + " testo intero", await page.Locator("#memCard .mem-text").TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal("memCard", await page.EvaluateAsync<string>("() => document.activeElement.id"));

        // A list button opens its card too (the keyboard path) and closing returns the focus to that button.
        var first = page.Locator("#memGalaxyList li button").First;
        await first.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => document.querySelector('#memCard .mem-text') !== null && document.activeElement.id === 'memCard'");
        await page.Locator("#memCard button").ClickAsync();
        Assert.True(await page.Locator("#memCard").IsHiddenAsync());
        Assert.True(await first.EvaluateAsync<bool>("b => document.activeElement === b"));

        Assert.Empty(errors);
        Assert.Equal(0, Volatile.Read(ref dialogs));
        Assert.DoesNotContain(stub.Requests, r => r.StartsWith("/v1/assistant/memory", StringComparison.Ordinal) && !r.StartsWith("/v1/assistant/memories", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Galaxy_EmptyAndUnreachableAlwaysShowTheReason()
    {
        var stub = new GalaxyStub { Mode = "empty" };
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, stub);
        await page.WaitForFunctionAsync("() => document.getElementById('memGalaxyEmpty').textContent === 'Nessun ricordo ancora'");
        Assert.False(await page.Locator("#memGalaxyEmpty").IsHiddenAsync());
        Assert.Equal(0, await page.Locator("#memGalaxyList li").CountAsync());

        stub.Mode = "down";
        await ReconnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('memGalaxyEmpty').textContent.startsWith('Memoria non raggiungibile: ')");
        Assert.StartsWith("Memoria non raggiungibile: ", await page.Locator("#memGalaxyEmpty").TextContentAsync(), StringComparison.Ordinal);
        Assert.False(await page.Locator("#memGalaxyEmpty").IsHiddenAsync());

        stub.Mode = "ok";
        stub.Truncated = true;
        await ReconnectAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('memStatus').textContent.endsWith('mostrati i 2000 più recenti')");
        Assert.True(await page.Locator("#memGalaxyEmpty").IsHiddenAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Galaxy_SearchDimsTheOthersAndUsesTheLimitOfTheMode()
    {
        var (page, errors, stub) = await OpenGalaxyAsync(reducedMotion: true);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memGalaxyList li').length === 3");

        await page.Locator("#memGalaxyQuery").FillAsync("sqlite");
        await page.Locator("#memGalaxySearch").ClickAsync();
        await page.WaitForFunctionAsync("() => memGalaxyMatch !== null");
        Assert.Contains(stub.Requests, r => r.StartsWith("/v1/assistant/memories/search?mode=text&limit=100&q=sqlite", StringComparison.Ordinal));
        var dimmed = await NodePixelAsync(page, 0);
        Assert.InRange(dimmed[3], 28, 34); // 12% of 255
        Assert.Equal(255, (await NodePixelAsync(page, 1))[3]);
        Assert.True(await page.Locator("#memGalaxyList li").First.IsHiddenAsync());
        Assert.True(await page.Locator("#memGalaxyList li").Nth(1).IsVisibleAsync());

        stub.SearchFellBack = true;
        await page.Locator("#memGalaxyMode").SelectOptionAsync("hybrid");
        await page.Locator("#memGalaxySearch").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('memGalaxyInfo').textContent.includes('deterministica')");
        Assert.Contains(stub.Requests, r => r.StartsWith("/v1/assistant/memories/search?mode=hybrid&limit=20&q=sqlite", StringComparison.Ordinal));

        await page.Locator("#memGalaxyQuery").FillAsync(string.Empty);
        await page.Locator("#memGalaxySearch").ClickAsync();
        await page.WaitForFunctionAsync("() => memGalaxyMatch === null");
        Assert.Equal(255, (await NodePixelAsync(page, 0))[3]);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Galaxy_RotatesWithAnimationFramesOnlyWhenMotionIsAllowed()
    {
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: false);
        await page.WaitForFunctionAsync("() => window.__raf > 0 && memGalaxyAngle > 0");
        Assert.False(await page.Locator("#memGalaxyBox").EvaluateAsync<bool>("e => e.classList.contains('mem-reduced')"));
        Assert.Empty(errors);
    }

    // MEMLOCAL1D review follow-up 1: a node last touched 400 days ago sits on the 40% opacity floor, keeps its radius and its place after a reload.
    private static Task<int> AlphaAtAsync(IPage page, double dx, double dy) =>
        page.EvaluateAsync<int>("([dx, dy]) => { const p = memGalaxyPts[0]; return document.getElementById('memGalaxy').getContext('2d').getImageData(Math.floor(p.x + dx), Math.floor(p.y + dy), 1, 1).data[3]; }", new[] { dx, dy });

    [SkippableFact]
    public async Task Galaxy_OldNodeKeepsTheOpacityFloorItsRadiusAndItsPlaceAfterReload()
    {
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, new GalaxyStub { Mode = "old" });
        await page.WaitForFunctionAsync("() => memGalaxyPts.length === 1");
        var before = await page.EvaluateAsync<double[]>("() => { const p = memGalaxyPts[0]; return [p.x, p.y, p.r, p.alpha]; }");

        Assert.Equal(0.4, before[3], 6);                    // 400 days old: the floor, not lower
        Assert.Equal(3.5, before[2], 6);                    // a plain fact: the small radius
        Assert.InRange((await NodePixelAsync(page, 0))[3], 100, 104); // 40% of 255, painted at the centre
        // Constants, not p.r: a node painted larger than 3.5 would still pass a sample taken at its own radius + 1.
        foreach (var (dx, dy) in new[] { (4.5, 0d), (-4.5, 0d), (0d, 4.5), (0d, -4.5) })
        {
            Assert.True(await AlphaAtAsync(page, dx, dy) == 0, $"pixel at offset ({dx}, {dy}) from the node centre is painted");
        }

        Assert.True(await AlphaAtAsync(page, 2.5, 0) > 0, "pixel inside the radius is not painted");

        await page.ReloadAsync();
        await LoginAsync(page);
        await page.Locator("#rail [data-lens=memoria]").ClickAsync();
        await WaitOpenAsync(page, "memoria");
        await page.WaitForFunctionAsync("() => memGalaxyPts.length === 1");
        var after = await page.EvaluateAsync<double[]>("() => { const p = memGalaxyPts[0]; return [p.x, p.y, p.r, p.alpha]; }");

        Assert.Equal(before[0], after[0]);
        Assert.Equal(before[1], after[1]);
        Assert.Equal(0.4, after[3], 6);
        Assert.Empty(errors);
    }

    // MEMLOCAL1D review follow-up 2: two overlapping status loads, the older answer arriving last must not overwrite the newer header.
    [SkippableFact]
    public async Task Galaxy_StatusHeaderIgnoresAStaleAnswer()
    {
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true);
        await page.WaitForFunctionAsync("() => document.getElementById('memStatus').textContent.startsWith('Memoria locale: 3')");
        var text = await page.EvaluateAsync<string>(@"async () => {
            const pending = [], orig = memCall;
            window.memCall = (m, p, b, h) => p === '/memories/status' ? new Promise(res => pending.push(res)) : orig(m, p, b, h);
            const first = memStatusLoad(), second = memStatusLoad();
            const view = n => ({ active: n, semantic_search: 'text_only', shared_memory: 'not_checked' });
            pending[1](view(2)); await second;
            pending[0](view(99)); await first;
            window.memCall = orig;
            return document.getElementById('memStatus').textContent;
        }");

        Assert.StartsWith("Memoria locale: 2 ", text, StringComparison.Ordinal);
        Assert.Empty(errors);
    }

    // MEMLOCAL1D review follow-up 3: the card of a summary labels its detail as the resume point, any other record as the reason.
    [SkippableFact]
    public async Task Galaxy_CardLabelsTheDetailOfASummaryAsResumePoint()
    {
        var stub = new GalaxyStub { CardKind = "summary" };
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, stub);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memGalaxyList li').length === 3");
        await page.Locator("#memGalaxyList li button").First.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('#memCard .mem-detail') !== null");
        Assert.Equal("Punto di ripresa: Perché sì", await page.Locator("#memCard .mem-detail").TextContentAsync());

        stub.CardKind = "decision";
        await page.Locator("#memCard button").ClickAsync();
        await page.Locator("#memGalaxyList li button").First.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('#memCard .mem-detail') !== null");
        Assert.Equal("Motivo: Perché sì", await page.Locator("#memCard .mem-detail").TextContentAsync());
        Assert.Empty(errors);
    }

    // MEMARCH1E: Forget archives (POST with X-Confirm-Id, never DELETE), the Archive view lists the item as text and Ripristina brings it back.
    [SkippableFact]
    public async Task Archive_ForgetArchivesWithTheConfirmHeaderAndRestoreBringsItBack()
    {
        var stub = new GalaxyStub();
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, stub);
        // The connect handler also loads the working memory from the real host; its answer must have landed before the stub is
        // installed, or that older empty list can overwrite the stubbed one after memLoad rendered it.
        await page.WaitForFunctionAsync("() => document.getElementById('message').textContent.startsWith('Connessione riuscita')");
        await page.RouteAsync("**/v1/assistant/working-memory**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body = "{\"items\":[{\"id\":\"m1\",\"kind\":\"decision\",\"text\":\"Scegliere SQLite\",\"updated_at\":\"2026-11-01T10:00:00.0000000+00:00\"}]}",
        }));
        await page.EvaluateAsync("() => memLoad()");
        var item = page.Locator("#memList .mem-item").First;
        await item.WaitForAsync();

        Assert.Equal(0, await item.GetByText("Elimina").CountAsync());
        await item.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Dimentica", Exact = true }).ClickAsync();
        Assert.Equal("Dimentica: il ricordo esce dalla memoria attiva ma resta nell'Archivio, da cui puoi ripristinarlo. Sì, dimentica No", await item.Locator(".mem-ask").TextContentAsync());
        await item.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Sì, dimentica", Exact = true }).ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('memNote').textContent === 'Archiviato.'");
        Assert.Contains("POST /memories/m1/archive m1", stub.Calls);
        Assert.DoesNotContain(stub.Calls, c => c.StartsWith("DELETE", StringComparison.Ordinal));

        await page.Locator("#memArchiveToggle").ClickAsync();
        Assert.Equal("true", await page.Locator("#memArchiveToggle").GetAttributeAsync("aria-expanded"));
        var restore = page.Locator("#memArchiveList li button");
        await restore.First.WaitForAsync();
        Assert.Equal("Ripristina", await restore.First.TextContentAsync());
        Assert.Contains(HostileText + " archiviato", await page.Locator("#memArchiveList li").First.TextContentAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await page.Locator("#memory img").CountAsync());

        var galaxyBefore = stub.Requests.Count(r => r.StartsWith("/v1/assistant/memories/galaxy", StringComparison.Ordinal));
        await restore.First.ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('memNote').textContent === 'Ripristinato.'");
        Assert.Contains("POST /memories/m1/restore ", stub.Calls);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memArchiveList li').length === 0");
        Assert.True(SpinWait.SpinUntil(() => stub.Requests.Count(r => r.StartsWith("/v1/assistant/memories/galaxy", StringComparison.Ordinal)) > galaxyBefore, TimeSpan.FromSeconds(10)), "the galaxy was not refreshed after the restore");
        Assert.DoesNotContain(stub.Calls, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Empty(errors);
    }

    // PANELFU1 (a): «Mostra altri» sends the encoded next_cursor and appends the next page below the first one.
    [SkippableFact]
    public async Task Archive_ShowMoreSendsTheEncodedCursorAndAppendsTheNextPage()
    {
        var stub = new GalaxyStub { PagedArchive = true };
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, stub);
        await page.WaitForFunctionAsync("() => document.getElementById('message').textContent.startsWith('Connessione riuscita')");
        await page.Locator("#memArchiveToggle").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memArchiveList li').length === 1");
        Assert.False(await page.Locator("#memArchiveMore").IsHiddenAsync());
        Assert.DoesNotContain(stub.Requests, r => r.Contains("cursor=", StringComparison.Ordinal));

        await page.Locator("#memArchiveMore").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memArchiveList li').length === 2");

        var cursorRequests = stub.Requests.Where(r => r.Contains("cursor=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["/v1/assistant/memories/archive?cursor=" + Uri.EscapeDataString(GalaxyStub.PageCursor)], cursorRequests);
        var texts = await page.Locator("#memArchiveList li .mem-text").AllTextContentsAsync();
        Assert.Equal(["Pagina uno", "Pagina due"], texts);
        Assert.True(await page.Locator("#memArchiveMore").IsHiddenAsync());
        Assert.Empty(errors);
    }

    // PANELFU1 (a): confirming a second item while the first is still being archived says so and sends nothing.
    [SkippableFact]
    public async Task Archive_ConfirmWhileAnotherOperationRunsShowsTheBusyMessageAndSendsNoSecondPost()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new GalaxyStub { ArchiveGate = gate };
        var (page, errors, _) = await OpenGalaxyAsync(reducedMotion: true, stub);
        await page.WaitForFunctionAsync("() => document.getElementById('message').textContent.startsWith('Connessione riuscita')");
        await page.RouteAsync("**/v1/assistant/working-memory**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body = "{\"items\":[{\"id\":\"m1\",\"kind\":\"decision\",\"text\":\"Scegliere SQLite\",\"updated_at\":\"2026-11-01T10:00:00.0000000+00:00\"},{\"id\":\"m2\",\"kind\":\"decision\",\"text\":\"Risposte brevi\",\"updated_at\":\"2026-11-01T10:00:00.0000000+00:00\"}]}",
        }));
        await page.EvaluateAsync("() => memLoad()");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#memList .mem-item').length === 2");
        var first = page.Locator("#memList .mem-item").Nth(0);
        var second = page.Locator("#memList .mem-item").Nth(1);
        var forget = new LocatorGetByRoleOptions { Name = "Dimentica", Exact = true };
        var confirm = new LocatorGetByRoleOptions { Name = "Sì, dimentica", Exact = true };
        await first.GetByRole(AriaRole.Button, forget).ClickAsync();
        await second.GetByRole(AriaRole.Button, forget).ClickAsync();

        await first.GetByRole(AriaRole.Button, confirm).ClickAsync();
        Assert.True(SpinWait.SpinUntil(() => stub.Calls.Contains("POST /memories/m1/archive m1"), TimeSpan.FromSeconds(10)), "the first archive request never arrived");
        await second.GetByRole(AriaRole.Button, confirm).ClickAsync();

        try
        {
            await page.WaitForFunctionAsync("() => document.getElementById('memNote').textContent === 'Attendi: operazione in corso.'");
            Assert.DoesNotContain(stub.Calls, c => c.StartsWith("POST /memories/m2/archive", StringComparison.Ordinal));
        }
        finally
        {
            gate.TrySetResult();
        }

        await page.WaitForFunctionAsync("() => document.getElementById('memNote').textContent === 'Archiviato.'");
        Assert.DoesNotContain(stub.Calls, c => c.StartsWith("POST /memories/m2/archive", StringComparison.Ordinal));
        Assert.Empty(errors);
    }

    private async Task<(IPage Page, List<string> Errors)> NewPageAsync(int width = 1280, int height = 900)
    {
        Skip.If(_browserPath is null, "no Chrome/Edge found; tried: " + string.Join(", ", PanelBrowser.Candidates(Environment.GetEnvironmentVariable, OperatingSystem.IsLinux())));
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(PageTimeoutMs);
        var errors = new List<string>();
        page.PageError += (_, message) => errors.Add("pageerror: " + message);
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors.Add("console: " + message.Text + " @ " + message.Location);
            }
        };
        return (page, errors);
    }

    /// <summary>Logs in with the owner token and waits until the legacy connect handler reports the connection (the connection row collapses).</summary>
    private async Task LoginAsync(IPage page)
    {
        await PanelBrowser.LoginWithTokenAsync(page, _host!.Token);
        await page.WaitForFunctionAsync("() => document.getElementById('conn').classList.contains('is-connected')");
    }

    private static Task WaitOpenAsync(IPage page, string lens) =>
        page.WaitForFunctionAsync("(id) => document.getElementById('lens-' + id).classList.contains('open')", lens);
}
