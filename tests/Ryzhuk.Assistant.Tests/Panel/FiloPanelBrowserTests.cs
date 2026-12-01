using Microsoft.Playwright;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Panel;

/// <summary>
/// PANEL-P2A: browser tests of the Filo (the chat as the centre of the panel) on the real <c>/assistant</c> page
/// (production host process from <see cref="HostProcessFixture"/>: temp data dir, ephemeral port). Layout is asserted
/// through bounding rects and computed state in a browser, never through substrings of the HTML.
/// </summary>
[Trait("Category", "Slow")]
public sealed class FiloPanelBrowserTests : IAsyncLifetime
{
    /// <summary>Upper bound for page load and for polled browser conditions.</summary>
    private const float PageTimeoutMs = 20_000;

    private const string StatusPath = "/v1/assistant/status";
    private const string HostileModel = "<img src=x onerror=alert(1)>";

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

        _host = await HostProcessFixture.StartAsync("rz-assistant-panel-filo-");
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
    public async Task Composer_is_pinned_at_the_bottom_on_desktop()
    {
        var (page, errors) = await NewPageAsync(1280, 800);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        var m = await page.EvaluateAsync<double[]>(
            "() => { const i = document.getElementById('chInput').getBoundingClientRect(); const l = document.getElementById('chList').getBoundingClientRect(); const s = document.scrollingElement; return [i.top, i.bottom, l.bottom, l.height, s.scrollHeight, innerHeight]; }");
        Assert.True(m[0] >= 0 && m[1] <= m[5], $"chInput must lie in the viewport: top={m[0]} bottom={m[1]} innerHeight={m[5]}");
        Assert.True(m[2] <= m[0] + 1, $"chList must end above the composer: list.bottom={m[2]} input.top={m[0]}");
        Assert.True(m[3] >= 300, $"chList height must be at least 300: {m[3]}");
        Assert.True(m[4] <= m[5], $"the page must not scroll: scrollHeight={m[4]} innerHeight={m[5]}");
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Composer_is_visible_above_the_rail_on_a_phone()
    {
        var (page, errors) = await NewPageAsync(390, 844);
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        var m = await page.EvaluateAsync<double[]>(
            "() => { const i = document.getElementById('chInput').getBoundingClientRect(); const r = document.getElementById('rail').getBoundingClientRect(); return [i.top, i.bottom, r.top, innerHeight, document.scrollingElement.scrollHeight]; }");
        Assert.True(m[0] >= 0 && m[1] <= m[3], $"chInput must lie in the viewport: top={m[0]} bottom={m[1]} innerHeight={m[3]}");
        Assert.True(m[1] <= m[2] + 1, $"the composer must end above the rail: input.bottom={m[1]} rail.top={m[2]}");
        Assert.True(m[4] <= m[3], $"the page must not scroll on a phone: scrollHeight={m[4]} innerHeight={m[3]}");
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Voice_switch_and_profile_live_in_the_sistema_lens()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());

        var inside = await page.EvaluateAsync<bool[]>(
            "() => [!!document.querySelector('#lens-sistema #vcMic'), !!document.querySelector('#lens-sistema #prfBox'), !!document.querySelector('#filo #vcTalk'), !!document.querySelector('#chat #prfBox'), !!document.querySelector('#chat #vcMic'), !!document.querySelector('#lens-sistema #voce'), !!document.querySelector('#lens-sistema #profilo')]");
        Assert.True(inside[0], "#vcMic must be inside #lens-sistema");
        Assert.True(inside[1], "#prfBox must be inside #lens-sistema");
        Assert.True(inside[2], "#vcTalk must be inside #filo");
        Assert.False(inside[3], "#chat must not contain #prfBox");
        Assert.False(inside[4], "#chat must not contain #vcMic");
        Assert.True(inside[5], "#voce must be a section of #lens-sistema");
        Assert.True(inside[6], "#profilo must be a section of #lens-sistema");
    }

    [SkippableTheory]
    [InlineData("#profilo", "sistema")]
    [InlineData("#voce", "sistema")]
    public async Task Deep_link_opens_the_sistema_lens_and_chat_hash_closes_it(string hash, string lens)
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant" + hash).ToString());
        await page.WaitForFunctionAsync("(id) => document.getElementById('lens-' + id).classList.contains('open')", lens);
        Assert.True(await page.EvaluateAsync<bool>("() => !!document.querySelector('#filo #chat')"), "#chat must stay in the Filo");

        await page.EvaluateAsync("() => { location.hash = '#chat'; }");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('.sheet.open').length === 0");
    }

    [SkippableFact]
    public async Task Model_line_shows_the_status_model_as_text()
    {
        var (page, errors) = await NewPageAsync();
        await page.RouteAsync("**" + StatusPath, route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body = System.Text.Json.JsonSerializer.Serialize(new { state = "idle", primaryModel = HostileModel }),
        }));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.WaitForFunctionAsync("(t) => document.getElementById('chModel').textContent === t", HostileModel);
        Assert.Equal(0, await page.Locator("#chat img").CountAsync());
        Assert.Empty(errors);
    }

    [SkippableTheory]
    [InlineData("{\"state\":\"idle\"}")]
    [InlineData("{\"state\":\"idle\",\"primaryModel\":\"\"}")]
    [InlineData("{\"state\":\"idle\",\"primaryModel\":\"   \"}")]
    public async Task Model_line_says_non_rilevato_when_the_status_has_no_model(string body)
    {
        var (page, _) = await NewPageAsync();
        await page.RouteAsync("**" + StatusPath, route => route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = body }));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        Assert.Equal("non rilevato", await page.Locator("#chModel").TextContentAsync());

        await LoginAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('serviceState').textContent === 'Connesso'");
        Assert.Equal("non rilevato", await page.Locator("#chModel").TextContentAsync());
    }

    [SkippableFact]
    public async Task Talk_button_is_disabled_until_the_microphone_is_on()
    {
        var (page, _) = await NewPageAsync();
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        Assert.False(await page.Locator("#vcMic").IsCheckedAsync(), "the microphone starts off");
        Assert.True(await page.Locator("#vcTalk").IsDisabledAsync(), "#vcTalk must be disabled while the microphone is off");
        Assert.True(await page.Locator("#chat").GetByText("Accendi il microfono in Sistema · Voce").IsVisibleAsync(), "the help text must be visible in the composer");
    }

    [SkippableFact]
    public async Task Talk_hint_names_the_real_reason_when_the_emergency_stop_blocks_the_microphone()
    {
        var (page, _) = await NewPageAsync();
        await page.RouteAsync("**/v1/assistant/capabilities/voice-microphone", route => FulfillJsonAsync(route, 200, "{\"enabled\":true,\"emergency_stop\":true}"));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.WaitForFunctionAsync("() => document.getElementById('vcMic').checked");
        Assert.True(await page.Locator("#vcTalk").IsDisabledAsync(), "#vcTalk must stay disabled during an emergency stop");
        var hint = await page.EvaluateAsync<string>("() => { const h = document.querySelector('#chat .ch-hint'); return h.textContent + ' | ' + getComputedStyle(h).display + ' | ' + document.getElementById('vcTalk').title; }");
        Assert.Equal("Arresto di emergenza attivo. | block | Arresto di emergenza attivo.", hint);
    }

    [SkippableFact]
    public async Task Talk_button_works_across_lenses_when_the_microphone_is_on()
    {
        var (page, _) = await NewPageAsync();
        var calls = new List<string>();
        await page.RouteAsync("**/v1/assistant/capabilities/voice-microphone", route => FulfillJsonAsync(route, 200, "{\"enabled\":true,\"emergency_stop\":false}"));
        await page.RouteAsync("**/v1/assistant/voice/press", route => { lock (calls) { calls.Add("press"); } return FulfillJsonAsync(route, 200, "{\"accepted\":true,\"state\":\"listening\"}"); });
        await page.RouteAsync("**/v1/assistant/voice/release", route => { lock (calls) { calls.Add("release"); } return FulfillJsonAsync(route, 200, "{\"accepted\":true,\"state\":\"idle\"}"); });
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.WaitForFunctionAsync("() => !document.getElementById('vcTalk').disabled");
        Assert.True(await page.Locator("#vcTalk").IsEnabledAsync(), "#vcTalk must be enabled while the microphone is on");
        Assert.False(await page.Locator("#chat .ch-hint").IsVisibleAsync(), "the hint must be hidden while talking is possible");

        var box = await page.Locator("#vcTalk").BoundingBoxAsync();
        Assert.NotNull(box);
        await page.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.UpAsync();

        await WaitUntilAsync(() => { lock (calls) { return calls.Count >= 2; } }, () => string.Join(",", calls));
        lock (calls)
        {
            Assert.Equal(new[] { "press", "release" }, calls.ToArray());
        }
    }

    [SkippableFact]
    public async Task Morning_card_appears_first_with_mapped_chips()
    {
        var (page, errors) = await NewPageAsync();
        var body = SummaryBody("Stanotte ho lavorato su due cose.", "2026-11-28T06:30:00+00:00",
            Card("approvals", "Hai 2 approvazioni in attesa", "/v1/assistant/approvals"),
            Card("budget-month", "Spesa del mese: 80%", "/v1/assistant/budget"),
            Card("x-other", "Una scheda senza sezione", "/v1/assistant/altro"),
            Card("goal-g1", "Un obiettivo si è fermato", "/v1/assistant/goals/g1"));
        await OpenWithSummaryAsync(page, 200, body);

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "ready");
        Assert.True(await page.Locator("#chMorning").IsVisibleAsync(), "the morning card must be visible");
        var order = await page.EvaluateAsync<bool>("() => !!(document.getElementById('chMorning').compareDocumentPosition(document.getElementById('chList')) & Node.DOCUMENT_POSITION_FOLLOWING) && !document.getElementById('chList').contains(document.getElementById('chMorning'))");
        Assert.True(order, "#chMorning must come before #chList and outside it");
        var card = page.Locator("#chMorning");
        Assert.True(await card.GetByText("Mentre dormivi").IsVisibleAsync(), "title");
        Assert.True(await card.GetByText("Stanotte ho lavorato su due cose.").IsVisibleAsync(), "text");

        var chips = await page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('#chMorning button')).map(b => b.textContent)");
        Assert.Equal(new[] { "Hai 2 approvazioni in attesa", "Spesa del mese: 80%", "Tutte le schede", "Aggiorna", "Nascondi" }, chips);
        Assert.True(await card.GetByText("Una scheda senza sezione").IsVisibleAsync(), "the unmapped card stays as plain text");
        Assert.Equal(0, await card.Locator("button", new LocatorLocatorOptions { HasText = "Una scheda senza sezione" }).CountAsync());
        Assert.Equal(0, await card.GetByText("Un obiettivo si è fermato").CountAsync());
        Assert.True(await card.GetByText("Fonte: riepilogo del mattino (sola lettura)").IsVisibleAsync(), "source line");

        await card.Locator("button", new LocatorLocatorOptions { HasText = "Hai 2 approvazioni in attesa" }).ClickAsync();
        await page.WaitForFunctionAsync("() => location.hash === '#permessi' && document.getElementById('lens-sicurezza').classList.contains('open')");
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Morning_card_renders_hostile_text_as_text()
    {
        var (page, errors) = await NewPageAsync();
        var body = SummaryBody(HostileModel, "2026-11-28T06:30:00+00:00", Card("approvals", HostileModel, "/v1/assistant/approvals"));
        await OpenWithSummaryAsync(page, 200, body);

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "ready");
        Assert.Equal(0, await page.Locator("#chat img").CountAsync());
        Assert.Equal(HostileModel, await page.Locator("#chMoText").TextContentAsync());
        Assert.Equal(HostileModel, await page.Locator("#chMorning button").First.TextContentAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Morning_card_errors_are_plain_and_401_stops()
    {
        var (page, _) = await NewPageAsync();
        var requests = TrackSummaryRequests(page);
        await OpenWithSummaryAsync(page, 401, "{\"error\":\"unauthorized\",\"detail\":\"SECRET-RAW-BODY\"}");

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "error");
        Assert.Contains("Accesso scaduto: inserisci di nuovo il token del proprietario.", await page.Locator("#chMorning").InnerTextAsync());
        Assert.DoesNotContain("SECRET-RAW-BODY", await page.Locator("#chMorning").InnerTextAsync());
        await WaitUntilAsync(() => requests.Count == 1, () => requests.Count.ToString());

        await page.EvaluateAsync("() => document.dispatchEvent(new Event('panel:connected'))");
        await page.EvaluateAsync("() => fetch('/assistant').then(r => r.text())");
        Assert.Single(requests);

        await page.Locator("#chMorning button", new PageLocatorOptions { HasText = "Aggiorna" }).ClickAsync();
        await WaitUntilAsync(() => requests.Count == 2, () => requests.Count.ToString());

        var (page2, _) = await NewPageAsync();
        await OpenWithSummaryAsync(page2, 500, "{\"detail\":\"System.Exception: boom\"}");
        Assert.Equal(1, await page2.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page2, "error");
        var text = await page2.Locator("#chMorning").InnerTextAsync();
        Assert.Contains("Riepilogo del mattino non disponibile ora.", text);
        Assert.DoesNotContain("boom", text);
    }

    [SkippableFact]
    public async Task Morning_card_empty_says_nothing_to_report()
    {
        var (page, _) = await NewPageAsync();
        await OpenWithSummaryAsync(page, 200, SummaryBody("", "2026-11-28T06:30:00+00:00"));

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "ready");
        Assert.True(await page.Locator("#chMorning").GetByText("Niente da segnalare da ieri sera.").IsVisibleAsync(), "empty message");
    }

    [SkippableFact]
    public async Task Morning_card_never_posts_the_summary()
    {
        var (page, _) = await NewPageAsync();
        var requests = TrackSummaryRequests(page);
        await OpenWithSummaryAsync(page, 200, SummaryBody("Tutto calmo.", "2026-11-28T06:30:00+00:00"));

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "ready");
        await page.Locator("#chMorning button", new PageLocatorOptions { HasText = "Aggiorna" }).ClickAsync();
        await WaitUntilAsync(() => requests.Count == 2, () => requests.Count.ToString());
        Assert.All(requests, m => Assert.Equal("GET", m));
    }

    [SkippableFact]
    public async Task Morning_card_survives_a_new_conversation()
    {
        var (page, _) = await NewPageAsync();
        await page.RouteAsync("**/v1/assistant/chat", route => route.Request.Method == "POST"
            ? FulfillJsonAsync(route, 200, "{\"conversation_id\":\"chat-test\",\"reply\":\"Fatto.\",\"intent\":\"domanda\"}")
            : route.ContinueAsync());
        await OpenWithSummaryAsync(page, 200, SummaryBody("Tutto calmo.", "2026-11-28T06:30:00+00:00"));

        Assert.Equal(1, await page.Locator("#chMorning").CountAsync());
        await WaitMorningStateAsync(page, "ready");
        await page.Locator("#chNew").ClickAsync();
        Assert.True(await page.Locator("#chMorning").IsVisibleAsync(), "the card must survive Nuova conversazione");
        await page.Locator("#chInput").FillAsync("ciao");
        await page.Locator("#chSend").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#chList .ch-msg.assistant').length === 1");
        Assert.True(await page.Locator("#chMorning").IsVisibleAsync(), "the card must survive a new message");
        Assert.Equal("Tutto calmo.", await page.Locator("#chMoText").TextContentAsync());
    }

    [SkippableTheory]
    [InlineData("#orchestrator", "/v1/assistant/missions", "Missioni attive", 0)]
    [InlineData("#budget", "/v1/assistant/budget", "Spesa del mese", 0)]
    [InlineData("#traces", "/v1/assistant/traces", "Tracce recenti", 0)]
    [InlineData("#goals", "/v1/assistant/goals/g1", "Un obiettivo", 0)]
    [InlineData("#mattino", "/v1/assistant/altro", "Tutte le schede", 1)]
    public async Task Morning_chip_click_opens_the_mapped_lens(string hash, string path, string label, int altre)
    {
        var (page, errors) = await NewPageAsync();
        var cardText = altre == 0 ? label : "Una scheda";
        await OpenWithSummaryAsync(page, 200, SummaryBody("Tutto calmo.", "2026-11-28T06:30:00+00:00", altre, Card("c1", cardText, path)));
        await WaitMorningStateAsync(page, "ready");

        await page.Locator("#chMorning button", new PageLocatorOptions { HasText = label }).First.ClickAsync();
        await page.WaitForFunctionAsync("(h) => location.hash === h && !!document.querySelector(h).closest('.sheet').classList.contains('open')", hash);
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Morning_time_is_a_dash_when_generated_at_is_not_a_date()
    {
        var (page, _) = await NewPageAsync();
        await OpenWithSummaryAsync(page, 200, SummaryBody("Tutto calmo.", "ieri"));

        await WaitMorningStateAsync(page, "ready");
        Assert.Equal("—", await page.Locator("#chMoTime").TextContentAsync());
    }

    [SkippableTheory]
    [InlineData(500, "{\"detail\":\"boom\"}", "Riepilogo del mattino non disponibile ora.")]
    [InlineData(401, "{\"error\":\"unauthorized\"}", "Accesso scaduto: inserisci di nuovo il token del proprietario.")]
    public async Task Failed_refresh_keeps_the_last_good_card_and_adds_the_error_line(int status, string body, string expected)
    {
        var (page, _) = await NewPageAsync();
        await OpenWithSummaryAsync(page, 200, SummaryBody("Stanotte ho lavorato.", "2026-11-28T06:30:00+00:00", 0, Card("approvals", "Hai 2 approvazioni", "/v1/assistant/approvals")));
        await WaitMorningStateAsync(page, "ready");
        await page.RouteAsync("**/v1/assistant/summary/morning", route => FulfillJsonAsync(route, status, body));

        await page.Locator("#chMorning button", new PageLocatorOptions { HasText = "Aggiorna" }).ClickAsync();
        await page.WaitForFunctionAsync("(t) => document.getElementById('chMorning').innerText.includes(t)", expected);
        var text = await page.Locator("#chMorning").InnerTextAsync();
        Assert.Contains("Stanotte ho lavorato.", text);
        Assert.Contains("Hai 2 approvazioni", text);
        Assert.DoesNotContain("boom", text);
        Assert.Equal("ready", await page.EvalOnSelectorAsync<string>("#chMorning", "e => e.dataset.state"));

        await page.RouteAsync("**/v1/assistant/summary/morning", route => FulfillJsonAsync(route, 200, SummaryBody("Di nuovo bene.", "2026-11-28T07:30:00+00:00")));
        await page.Locator("#chMorning button", new PageLocatorOptions { HasText = "Aggiorna" }).ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('chMoText').textContent === 'Di nuovo bene.'");
        Assert.DoesNotContain(expected, await page.Locator("#chMorning").InnerTextAsync());
    }

    [SkippableFact]
    public async Task Proposal_appears_as_a_card_with_steps_and_confirm()
    {
        var (page, errors) = await NewPageAsync();
        await OpenChatWithProposalAsync(page, new[] { "Leggi il codice", "Scrivi i test", "Apri la richiesta" }, "acme/demo");

        Assert.Equal(1, await page.Locator("#chList .ch-msg.assistant .ch-prop").CountAsync());
        var card = page.Locator("#chList .ch-prop");
        Assert.True(await card.GetByText("Piano da confermare").IsVisibleAsync(), "title");
        Assert.Equal("aspetta te", await card.Locator(".ch-prop-state").TextContentAsync());
        Assert.Equal(new[] { "Leggi il codice", "Scrivi i test", "Apri la richiesta" }, await card.Locator("li").AllTextContentsAsync());
        Assert.True(await card.GetByText("Repository: acme/demo").IsVisibleAsync(), "repository line");
        Assert.True(await card.GetByText("Conferma crea una missione con questi passi. Nulla parte prima.").IsVisibleAsync(), "help line");
        Assert.Equal(1, await card.Locator("button", new LocatorLocatorOptions { HasText = "Conferma" }).CountAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Confirm_sends_one_request_and_marks_the_card_confirmed()
    {
        var (page, errors) = await NewPageAsync();
        var confirms = 0;
        var release = new TaskCompletionSource();
        await page.RouteAsync("**/v1/assistant/chat/*", route => route.Request.Method == "GET"
            ? FulfillJsonAsync(route, 500, "{\"message\":\"giù\"}")
            : route.ContinueAsync());
        await page.RouteAsync("**/v1/assistant/chat/proposals/*/confirm", async route =>
        {
            Interlocked.Increment(ref confirms);
            await release.Task;
            await FulfillJsonAsync(route, 200, "{\"conversation_id\":\"chat-test\",\"reply\":\"Missione creata.\",\"intent\":\"obiettivo\",\"mission_id\":\"m-1\"}");
        });
        await OpenChatWithProposalAsync(page, new[] { "Uno", "Due" }, "acme/demo");

        var button = page.Locator("#chList .ch-prop button");
        await button.DblClickAsync();
        await WaitUntilAsync(() => Volatile.Read(ref confirms) >= 1, () => confirms.ToString());
        Assert.Equal("Confermo…", await button.TextContentAsync());
        Assert.True(await button.IsDisabledAsync(), "the button must be disabled while confirming");
        release.SetResult();

        await page.WaitForFunctionAsync("() => document.querySelector('#chList .ch-prop .ch-prop-state').textContent === 'confermato'");
        var card = page.Locator("#chList .ch-prop");
        Assert.True(await card.GetByText("Missione m-1").IsVisibleAsync(), "mission line");
        Assert.Equal(0, await card.Locator("button").CountAsync());
        Assert.Equal(1, Volatile.Read(ref confirms));
        Assert.DoesNotContain(errors, e => e.StartsWith("pageerror", StringComparison.Ordinal)); // the faked 500 on the reload is a console error by design
    }

    [SkippableFact]
    public async Task Confirm_conflict_shows_the_message_and_the_real_state()
    {
        var (page, _) = await NewPageAsync();
        var reload = new TaskCompletionSource();
        await page.RouteAsync("**/v1/assistant/chat/*", async route =>
        {
            if (route.Request.Method != "GET")
            {
                await route.ContinueAsync();
                return;
            }

            await reload.Task;
            await FulfillJsonAsync(route, 200, ChatView(
                new object[] { new { role = "user", text = "Fai il piano", proposal_id = (string?)null }, new { role = "assistant", text = "Ho preparato un piano.", intent = "obiettivo", proposal_id = "p-1", mission_id = "m-9" } },
                new object[] { new { id = "p-1", status = "confirmed", steps = new[] { "Uno", "Due" }, repository = "acme/demo", mission_id = "m-9" } }));
        });
        await page.RouteAsync("**/v1/assistant/chat/proposals/*/confirm", route => FulfillJsonAsync(route, 409, "{\"error\":\"conflict\",\"message\":\"Questo piano è già stato confermato (missione m-9).\"}"));
        await OpenChatWithProposalAsync(page, new[] { "Uno", "Due" }, "acme/demo");

        await page.Locator("#chList .ch-prop button").ClickAsync();
        reload.SetResult();
        await page.WaitForFunctionAsync("() => document.querySelector('#chList .ch-prop .ch-prop-state').textContent === 'confermato'");
        Assert.Contains("Questo piano è già stato confermato (missione m-9).", await page.Locator("#chList .ch-msg.system").InnerTextAsync());
        var card = page.Locator("#chList .ch-prop");
        Assert.Equal(0, await card.Locator("button").CountAsync());
        Assert.True(await card.GetByText("Missione m-9").IsVisibleAsync(), "mission line");
    }

    [SkippableFact]
    public async Task Proposal_cards_without_a_waiting_state_have_no_confirm()
    {
        var (page, _) = await NewPageAsync();
        await page.RouteAsync("**/v1/assistant/chat/*", route => FulfillJsonAsync(route, 200, ChatView(
            new object[]
            {
                new { role = "assistant", text = "Primo", intent = "obiettivo", proposal_id = "p-1", mission_id = (string?)null },
                new { role = "assistant", text = "Secondo", intent = "obiettivo", proposal_id = "p-2", mission_id = (string?)null },
            },
            new object[]
            {
                new { id = "p-1", status = "confirming", steps = new[] { "Uno" }, repository = (string?)null, mission_id = (string?)null },
                new { id = "p-2", status = "boh", steps = new[] { "Due" }, repository = (string?)null, mission_id = (string?)null },
            })));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.EvaluateAsync("() => chReload()");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#chList .ch-prop').length === 2");
        Assert.Equal(new[] { "in conferma", "stato sconosciuto" }, await page.Locator("#chList .ch-prop-state").AllTextContentsAsync());
        Assert.Equal(0, await page.Locator("#chList .ch-prop button").CountAsync());
    }

    [SkippableFact]
    public async Task Proposal_card_renders_hostile_steps_as_text_and_caps_them()
    {
        var (page, errors) = await NewPageAsync();
        var steps = new List<string> { HostileModel };
        steps.AddRange(Enumerable.Range(2, 14).Select(i => "Passo " + i));
        await OpenChatWithProposalAsync(page, steps.ToArray(), HostileModel);

        Assert.Equal(0, await page.Locator("#chat img").CountAsync());
        var shown = await page.Locator("#chList .ch-prop li").AllTextContentsAsync();
        Assert.Equal(12, shown.Count);
        Assert.Equal(HostileModel, shown[0]);
        Assert.True(await page.Locator("#chList .ch-prop").GetByText("e altri 3 passi").IsVisibleAsync(), "overflow line");
        Assert.Equal("Repository: " + HostileModel, await page.Locator("#chList .ch-prop-repo").TextContentAsync());
        Assert.Empty(errors);
    }

    [SkippableFact]
    public async Task Confirmed_plan_is_drawn_once_after_reload()
    {
        var (page, _) = await NewPageAsync();
        await page.RouteAsync("**/v1/assistant/chat/*", route => route.Request.Method == "GET"
            ? FulfillJsonAsync(route, 200, ChatView(
                new object[]
                {
                    new { role = "assistant", text = "Ho preparato un piano.", intent = "obiettivo", proposal_id = "p-1", mission_id = (string?)null },
                    new { role = "assistant", text = "Missione creata.", intent = "obiettivo", proposal_id = "p-1", mission_id = "m-1" },
                },
                new object[] { new { id = "p-1", status = "confirmed", steps = new[] { "Uno", "Due" }, repository = "acme/demo", mission_id = "m-1" } }))
            : route.ContinueAsync());
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);

        await page.EvaluateAsync("() => chReload()");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#chList .ch-msg.assistant').length === 2");
        Assert.Equal(1, await page.Locator("#chList .ch-prop").CountAsync());
        Assert.True(await page.Locator("#chList .ch-msg.assistant").Nth(1).GetByText("Missione m-1").IsVisibleAsync(), "the later turn keeps the mission pill");
    }

    [SkippableFact]
    public async Task Proposal_card_fits_a_phone()
    {
        var (page, errors) = await NewPageAsync(390, 844);
        await page.RouteAsync("**/v1/assistant/summary/morning", route => FulfillJsonAsync(route, 200, SummaryBody("Notte tranquilla: nessuna novità da segnalare.", "2026-11-28T07:30:00+00:00", Card("c-1", "Due approvazioni in attesa", "/v1/assistant/approvals"))));
        await OpenChatWithProposalAsync(page, new[] { "Leggi il codice esistente", "Scrivi i test che falliscono", "Implementa il cambiamento", "Esegui la verifica compatta", "Apri la richiesta di revisione" }, "acme/demo-repository-con-un-nome-lungo");

        await WaitMorningStateAsync(page, "ready"); // the worst case: the morning card takes its room above the list
        var m = await page.EvaluateAsync<double[]>("() => { const l = document.getElementById('chList'); return [l.scrollWidth, l.clientWidth, l.getBoundingClientRect().height]; }");
        Assert.True(m[2] >= 120, $"the list must keep room next to the morning card: height={m[2]}");
        Assert.True(m[0] <= m[1], $"chList must not scroll horizontally: scrollWidth={m[0]} clientWidth={m[1]}");
        var button = page.Locator("#chList .ch-prop button");
        await button.ScrollIntoViewIfNeededAsync();
        var r = await page.EvaluateAsync<double[]>(
            "() => { const b = document.querySelector('#chList .ch-prop button').getBoundingClientRect(); const l = document.getElementById('chList').getBoundingClientRect(); return [b.top, b.bottom, b.left, b.right, l.top, l.bottom, l.left, l.right, innerHeight]; }");
        Assert.True(r[0] >= r[4] - 1 && r[1] <= r[5] + 1 && r[2] >= r[6] - 1 && r[3] <= r[7] + 1, $"Conferma must be reachable inside the list: button={r[0]}..{r[1]}/{r[2]}..{r[3]} list={r[4]}..{r[5]}/{r[6]}..{r[7]}");
        Assert.Empty(errors);
    }

    private static string ChatView(object[] turns, object[] proposals) =>
        System.Text.Json.JsonSerializer.Serialize(new { conversation_id = "chat-test", turns, proposals });

    /// <summary>Opens the page, fakes POST /chat with a goal that carries a proposal and sends one message; returns once the card is there.</summary>
    private async Task OpenChatWithProposalAsync(IPage page, string[] steps, string repository)
    {
        var reply = System.Text.Json.JsonSerializer.Serialize(new { conversation_id = "chat-test", reply = "Ho preparato un piano.", intent = "obiettivo", proposal_id = "p-1", repository, steps });
        await page.RouteAsync("**/v1/assistant/chat", route => route.Request.Method == "POST"
            ? FulfillJsonAsync(route, 200, reply)
            : route.ContinueAsync());
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
        await page.Locator("#chInput").FillAsync("Fai il piano");
        await page.Locator("#chSend").ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelectorAll('#chList .ch-msg.assistant').length === 1");
    }

    private static Task FulfillJsonAsync(IRoute route, int status, string body) =>
        route.FulfillAsync(new RouteFulfillOptions { Status = status, ContentType = "application/json", Body = body });

    private static object Card(string id, string text, string path) =>
        new { id, type = "approvals_waiting", priority = 1, text, goal_title = (string?)null, action = new { method = "GET", path } };

    private static string SummaryBody(string text, string generatedAt, params object[] cards) =>
        SummaryBody(text, generatedAt, 0, cards);

    private static string SummaryBody(string text, string generatedAt, int altre, params object[] cards) =>
        System.Text.Json.JsonSerializer.Serialize(new { text, generated_at = generatedAt, cards, altre });

    private static List<string> TrackSummaryRequests(IPage page)
    {
        var methods = new List<string>();
        page.Request += (_, request) =>
        {
            if (request.Url.Contains("/summary/morning", StringComparison.Ordinal))
            {
                lock (methods)
                {
                    methods.Add(request.Method);
                }
            }
        };
        return methods;
    }

    private async Task OpenWithSummaryAsync(IPage page, int status, string body)
    {
        await page.RouteAsync("**/v1/assistant/summary/morning", route => FulfillJsonAsync(route, status, body));
        await page.GotoAsync(new Uri(_host!.BaseAddress, "/assistant").ToString());
        await LoginAsync(page);
    }

    private static async Task WaitMorningStateAsync(IPage page, string state)
    {
        await page.WaitForFunctionAsync("(s) => document.getElementById('chMorning').dataset.state === s", state);
    }

    /// <summary>Polls a condition up to <see cref="PageTimeoutMs"/>; the failure message carries the last observed state.</summary>
    private static async Task WaitUntilAsync(Func<bool> condition, Func<string> observed)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(PageTimeoutMs);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not reached; observed: " + observed());
            await Task.Delay(25);
        }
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
                errors.Add("console: " + message.Text);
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
}
