using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// TASK-045e-b3p: the "Opportunità" panel section. Content assertions on the rendered page, plus behaviour tests that run the
/// real panel script under node against a tiny fake DOM and a stubbed fetch (no browser, no network, no host).
/// </summary>
public sealed partial class OpportunitiesPanelTests
{
    private const string Hostile = "<script>alert(1)</script>\"'</";

    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineHandlerAttribute();

    [GeneratedRegex(@"\.on[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex HandlerProperty();

    private static string RenderedPage() =>
        (string)typeof(DashboardEndpoints).GetField("Html", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void Help_text_says_the_scout_also_runs_weekly_on_its_own()
    {
        var html = RenderedPage();

        Assert.Contains("ogni settimana", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("Ricerca web accesa", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("ogni settimana", html, StringComparison.Ordinal);
        Assert.DoesNotContain("solo quando la premi", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("non avvia nulla da solo", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Dashboard_contains_section()
    {
        var html = RenderedPage();

        Assert.DoesNotContain("OPPORTUNITIES_", html, StringComparison.Ordinal);
        Assert.Contains(OpportunitiesPanel.SectionHtml, html, StringComparison.Ordinal);
        Assert.Contains(OpportunitiesPanel.Css, html, StringComparison.Ordinal);
        Assert.Contains(OpportunitiesPanel.Script, html, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "opportunities"));
        Assert.Contains("<section class=\"card\" id=\"opportunities\">", html, StringComparison.Ordinal);
        foreach (var id in new[] { "oppList", "oppMessage", "oppScoutLine", "oppRefresh" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Matches("<button[^>]*id=\"oppScout\"[^>]*>Cerca opportunità</button>", html);
        Assert.Contains("class=\"help\"", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("role=\"status\"", OpportunitiesPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("qaLoad(),oppLoad()", html, StringComparison.Ordinal);
        foreach (var route in new[] { "/opportunities?limit=5", "/opportunities/scout", "/opportunities/scout/status", "/reject", "/status", "X-Ryzhuk-Origin-Type" })
        {
            Assert.Contains(route, OpportunitiesPanel.Script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Script_never_uses_markup_sinks()
    {
        var own = OpportunitiesPanel.Script + OpportunitiesPanel.SectionHtml;

        Assert.NotEmpty(OpportunitiesPanel.Script);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(", "prompt(", "<script", "javascript:" })
        {
            Assert.DoesNotContain(forbidden, own, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(InlineHandlerAttribute(), OpportunitiesPanel.SectionHtml);
        Assert.DoesNotMatch(HandlerProperty(), OpportunitiesPanel.Script);
        Assert.Contains("textContent", OpportunitiesPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void No_token_in_storage()
    {
        Assert.NotEmpty(OpportunitiesPanel.Script);
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "location.", "history.", "indexedDB" })
        {
            Assert.DoesNotContain(forbidden, OpportunitiesPanel.Script, StringComparison.Ordinal);
        }

        // The token only travels in the Authorization header built by the page's shared helper.
        Assert.Contains("authHeaders()", OpportunitiesPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("?token=", OpportunitiesPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Css_is_scoped()
    {
        var rules = OpportunitiesPanel.Css.Split('}', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.True(rules.Length >= 5, "the section must ship its own styles");
        foreach (var rule in rules)
        {
            var selectors = rule[..rule.IndexOf('{', StringComparison.Ordinal)].Split(',', StringSplitOptions.TrimEntries);
            Assert.All(selectors, s => Assert.StartsWith("#opportunities", s, StringComparison.Ordinal));
        }
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Hostile_title_stays_inert()
    {
        var r = RunScenario("render");

        var tags = r.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.DoesNotContain("SCRIPT", tags);
        Assert.DoesNotContain("IMG", tags);
        Assert.Contains(Hostile, r.GetProperty("listText").GetString(), StringComparison.Ordinal);
        Assert.Contains("<img src=x onerror=alert(1)>", r.GetProperty("listText").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(r.GetProperty("attrNames").EnumerateArray(), a => a.GetString()!.StartsWith("on", StringComparison.OrdinalIgnoreCase));
        // Labelled numbers and chips are there for a normal card.
        var text = r.GetProperty("listText").GetString()!;
        foreach (var expected in new[] { "rapporto", "base", "tempo", "fit", "rischio", "costo", "ricavo 90g", "probabilità", "ore", "giorni", "Candidata" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        Assert.Equal("/v1/assistant/opportunities?limit=5", r.GetProperty("firstUrl").GetString());
        Assert.Equal("owner_command", r.GetProperty("originType").GetString());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Only_http_links_are_anchors()
    {
        var render = RunScenario("render");
        var anchors = render.GetProperty("anchors").EnumerateArray().ToList();

        Assert.Equal(2, anchors.Count);
        Assert.All(anchors, a =>
        {
            Assert.Matches("^https?://", a.GetProperty("href").GetString());
            Assert.Equal("noopener noreferrer", a.GetProperty("rel").GetString());
            Assert.Equal("_blank", a.GetProperty("target").GetString());
        });
        // The visible text is the host only, never the full URL.
        Assert.Equal(["ok.example", "second.example"], anchors.Select(a => a.GetProperty("text").GetString()!).ToArray());
        Assert.Empty(render.GetProperty("badHrefs").EnumerateArray());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Errors_do_not_blank_page()
    {
        var r = RunScenario("errors");

        // List endpoint 500 and scout status ok: readable message, empty state in the list, scout line still filled.
        Assert.Contains("Errore", r.GetProperty("listFails").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("non caricate", r.GetProperty("listFails").GetProperty("list").GetString(), StringComparison.Ordinal);
        Assert.Contains("Ultima ricerca", r.GetProperty("listFails").GetProperty("scoutLine").GetString(), StringComparison.Ordinal);
        // Scout status 500 and list ok: the list stays.
        Assert.Contains("Titolo", r.GetProperty("statusFails").GetProperty("list").GetString(), StringComparison.Ordinal);
        Assert.Contains("non disponibile", r.GetProperty("statusFails").GetProperty("scoutLine").GetString(), StringComparison.Ordinal);
        // Network failure on both.
        Assert.Contains("raggiungibile", r.GetProperty("network").GetProperty("message").GetString(), StringComparison.Ordinal);
        // A later failing refresh keeps the cards already shown.
        Assert.Contains("Titolo", r.GetProperty("refreshFails").GetProperty("list").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(r.GetProperty("refreshFails").GetProperty("message").GetString()!);
        // Empty list.
        Assert.Contains("Nessuna opportunità", r.GetProperty("empty").GetProperty("list").GetString(), StringComparison.Ordinal);
        // Scout 409s are readable Italian, hostile server text stays text and does not leak as markup.
        var scout = r.GetProperty("scout409");
        Assert.Equal("Ricerca web spenta: accendila in Ricerca web.", scout.GetProperty("capability_disabled").GetString());
        Assert.Equal("Una ricerca è già in corso.", scout.GetProperty("scout_busy").GetString());
        Assert.Contains("motore di ricerca", scout.GetProperty("search_provider_not_configured").GetString(), StringComparison.Ordinal);
        Assert.Contains("coda", scout.GetProperty("queue_full").GetString(), StringComparison.Ordinal);
        Assert.Contains("<img src=x onerror=alert(1)>", scout.GetProperty("unknown_code").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, scout.GetProperty("imgs").GetInt32());
        Assert.Equal("Il pannello continua a funzionare", r.GetProperty("alive").GetString());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Reject_confirms_inline_and_posts_once()
    {
        var r = RunScenario("reject");

        Assert.Equal(0, r.GetProperty("postsBeforeConfirm").GetInt32());
        Assert.True(r.GetProperty("confirmShown").GetBoolean());
        Assert.Equal(1, r.GetProperty("rejectPosts").GetInt32());
        Assert.Equal("/v1/assistant/opportunities/op%2F1/reject", r.GetProperty("rejectUrl").GetString());
        Assert.Equal("{\"reason\":\"Troppo rischiosa\"}", r.GetProperty("rejectBody").GetString());
        Assert.Equal(0, r.GetProperty("postsAfterCancel").GetInt32());
        Assert.Equal(1, r.GetProperty("statusPosts").GetInt32());
        Assert.Equal("{\"status\":\"shortlisted\"}", r.GetProperty("statusBody").GetString());
        Assert.Equal(1, r.GetProperty("scoutPosts").GetInt32());
        Assert.Contains("2 categorie", r.GetProperty("scoutMessage").GetString(), StringComparison.Ordinal);
        Assert.Contains("In corso: 2", r.GetProperty("scoutLine").GetString(), StringComparison.Ordinal);
    }

    private static JsonElement RunScenario(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rz-oppanel-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var scriptFile = Path.Combine(dir, "panel.js");
            var harnessFile = Path.Combine(dir, "harness.js");
            File.WriteAllText(scriptFile, OpportunitiesPanel.Script);
            File.WriteAllText(harnessFile, Harness.Replace("__HOSTILE__", JsonSerializer.Serialize(Hostile), StringComparison.Ordinal));

            var info = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
            info.ArgumentList.Add(harnessFile);
            info.ArgumentList.Add(scriptFile);
            info.ArgumentList.Add(name);
            Process process;
            try
            {
                process = Process.Start(info)!;
            }
            catch (Win32Exception)
            {
                Skip.If(true, "node is not installed in this environment");
                throw;
            }

            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                // Generous bound: it covers node's cold start on a loaded 2-vCPU runner (Windows Defender scanning node.exe, other Slow
                // classes spawning processes in parallel). The harness itself is deterministic; this only catches a real hang.
                if (!process.WaitForExit(120_000))
                {
                    try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    Assert.Fail("node harness timed out");
                }

                process.WaitForExit(); // flushes the redirected stdout/stderr readers
                Assert.True(process.ExitCode == 0, "node harness failed: " + stderr.Result);
                return JsonDocument.Parse(stdout.Result).RootElement.Clone();
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    // A minimal fake DOM (elements, text, attributes, click listeners) is all the panel script needs: it builds nodes with createElement and
    // textContent only. fire() ignores "disabled" on purpose so the tests prove the script's own double-submit guard.
    private const string Harness = """
const fs = require("fs");
const [, , scriptPath, scenario] = process.argv;
const src = fs.readFileSync(scriptPath, "utf8");
const HOSTILE = __HOSTILE__;
class Txt { constructor(t) { this.textContent = String(t); this.children = []; } }
class El {
  constructor(tag) { this.tagName = String(tag).toUpperCase(); this.children = []; this.attrs = {}; this.listeners = {}; this._text = ""; this.className = ""; this.value = ""; this.disabled = false; this.hidden = false; this.style = {}; }
  get textContent() { return this._text + this.children.map(c => c.textContent).join(""); }
  set textContent(t) { this._text = String(t); this.children = []; }
  append(...n) { for (const x of n) this.children.push(typeof x === "string" ? new Txt(x) : x); }
  replaceChildren(...n) { this._text = ""; this.children = []; this.append(...n); }
  setAttribute(k, v) { this.attrs[k] = String(v); }
  getAttribute(k) { return Object.hasOwn(this.attrs, k) ? this.attrs[k] : null; }
  addEventListener(t, f) { (this.listeners[t] ??= []).push(f); }
  fire() { for (const f of this.listeners.click ?? []) f({}); }
}
function* walk(e) { yield e; for (const c of e.children) yield* walk(c); }
const all = e => [...walk(e)];
const byText = (root, tag, text) => all(root).find(e => e.tagName === tag && e._text === text);
const ids = {};
for (const id of ["oppList", "oppMessage", "oppScoutLine", "oppScout", "oppRefresh", "oppAnaState", "oppAnaAckRow", "oppAnaAck", "oppAnaToggle"]) ids[id] = new El(id.endsWith("Scout") || id === "oppRefresh" ? "button" : "div");
const calls = [];
let handler = () => ({ status: 200, body: null });
const fetchStub = async (url, opts) => {
  calls.push({ method: opts.method, url, body: opts.body ?? null, headers: opts.headers });
  const r = await handler(opts.method, url);
  if (r === "throw") throw new TypeError("network down");
  return { ok: r.status >= 200 && r.status < 300, status: r.status, text: async () => typeof r.body === "string" ? r.body : JSON.stringify(r.body) };
};
const factory = new Function("document", "$", "hasAuth", "authHeaders", "fetch", src + "\nreturn {oppLoad, oppRefreshScout};");
const panel = factory({ createElement: t => new El(t) }, id => ids[id], () => true, () => ({ Authorization: "Bearer test" }), fetchStub);
// The fetch stub resolves with microtasks only (no timers, no I/O), so one macrotask turn lets every pending panel chain run to
// completion: deterministic, unlike a fixed sleep that a slow runner can outrun.
const settle = () => new Promise(r => setImmediate(r));
const item = (o = {}) => ({ id: "op/1", category: "digital-products", title: "Titolo", evidence: ["https://a.example/x", "https://b.example/y"], cost_eur: 10, expected_revenue_90d_eur: 500, probability: 0.4, owner_hours: 5, time_to_first_euro_days: 30, risk: 0.2, fit: 0.8, status: "candidate", score: 1.5, breakdown: { ratio: 1, base: 2, time_factor: 0.9, fit_factor: 0.8, risk_factor: 0.8, score: 1.5 }, created_at: "2026-10-17T00:00:00Z", updated_at: "2026-10-17T00:00:00Z", ...o });
const scoutStatus = (pending = 0) => ({ last_batch_at: null, next_due_at: "2026-10-24T08:00:00Z", pending: Array.from({ length: pending }, (_, i) => ({ category: "c" + i, run_id: "r" + i, created_at: "2026-10-17T00:00:00Z" })), research_web_enabled: true });
const route = (list, status, extra = () => null) => (m, u) => extra(m, u) ?? (u.includes("/scout/status") ? status : u.includes("/opportunities?limit=5") ? list : { status: 404, body: {} });
const out = o => console.log(JSON.stringify(o));

(async () => {
  if (scenario === "render") {
    handler = route({ status: 200, body: [item({ title: HOSTILE, category: HOSTILE, evidence: ["https://ok.example/p?q=<script>", "https://second.example/z", "javascript:alert(1)", "data:text/html,<b>x</b>", "file:///etc/passwd", "not a url", "<img src=x onerror=alert(1)>"] })] }, { status: 200, body: scoutStatus() });
    await panel.oppLoad();
    const nodes = all(ids.oppList);
    const anchors = nodes.filter(e => e.tagName === "A").map(e => ({ href: e.getAttribute("href"), rel: e.getAttribute("rel"), target: e.getAttribute("target"), text: e.textContent }));
    out({ tags: [...new Set(nodes.map(e => e.tagName))], listText: ids.oppList.textContent, anchors,
      badHrefs: nodes.filter(e => e.getAttribute("href") !== null && !/^https?:\/\//.test(e.getAttribute("href"))).map(e => e.getAttribute("href")),
      attrNames: [...new Set(nodes.flatMap(e => Object.keys(e.attrs)))], firstUrl: calls[0].url, originType: calls[0].headers["X-Ryzhuk-Origin-Type"] });
  } else if (scenario === "errors") {
    const r = {};
    handler = route({ status: 500, body: "boom" }, { status: 200, body: scoutStatus() });
    await panel.oppLoad();
    r.listFails = { message: ids.oppMessage.textContent, list: ids.oppList.textContent, scoutLine: ids.oppScoutLine.textContent };
    handler = route({ status: 200, body: [item()] }, { status: 500, body: "boom" });
    await panel.oppLoad();
    r.statusFails = { list: ids.oppList.textContent, scoutLine: ids.oppScoutLine.textContent };
    handler = () => "throw";
    await panel.oppLoad();
    r.network = { message: ids.oppMessage.textContent };
    handler = route({ status: 200, body: [item()] }, { status: 200, body: scoutStatus() });
    await panel.oppLoad();
    handler = route({ status: 503, body: "" }, { status: 200, body: scoutStatus() });
    await panel.oppLoad();
    r.refreshFails = { list: ids.oppList.textContent, message: ids.oppMessage.textContent };
    handler = route({ status: 200, body: [] }, { status: 200, body: scoutStatus() });
    await panel.oppLoad();
    r.empty = { list: ids.oppList.textContent };
    r.scout409 = {};
    for (const code of ["capability_disabled", "scout_busy", "search_provider_not_configured", "queue_full", "unknown_code"]) {
      handler = (m, u) => m === "POST" ? { status: 409, body: { error: code, message: code === "unknown_code" ? "<img src=x onerror=alert(1)>" : "x" } } : route({ status: 200, body: [] }, { status: 200, body: scoutStatus() })(m, u);
      ids.oppScout.fire();
      await settle();
      r.scout409[code] = ids.oppMessage.textContent;
    }
    r.scout409.imgs = all(ids.oppMessage).filter(e => e.tagName === "IMG").length;
    r.alive = "Il pannello continua a funzionare";
    out(r);
  } else if (scenario === "reject") {
    handler = route({ status: 200, body: [item()] }, { status: 200, body: scoutStatus(2) }, (m, u) => {
      if (m !== "POST") return null;
      return u.endsWith("/scout") ? { status: 202, body: { batch_id: "b", started: [{ category: "a", run_id: "1" }, { category: "b", run_id: "2" }], skipped: [] } } : { status: 200, body: item() };
    });
    await panel.oppLoad();
    const posts = suffix => calls.filter(c => c.method === "POST" && c.url.endsWith(suffix));
    const cardButton = label => byText(ids.oppList, "BUTTON", label);
    const r = {};
    cardButton("Scarta").fire();
    r.postsBeforeConfirm = calls.filter(c => c.method === "POST").length;
    r.confirmShown = !!cardButton("Conferma scarto") && !!cardButton("Annulla");
    cardButton("Annulla").fire();
    cardButton("Scarta").fire();
    r.postsAfterCancel = calls.filter(c => c.method === "POST").length;
    const reason = all(ids.oppList).find(e => e.tagName === "INPUT");
    reason.value = "Troppo rischiosa";
    const confirm = cardButton("Conferma scarto");
    confirm.fire(); confirm.fire(); confirm.fire();
    await settle();
    r.rejectPosts = posts("/reject").length;
    r.rejectUrl = posts("/reject")[0]?.url;
    r.rejectBody = posts("/reject")[0]?.body;
    cardButton("Metti in lista").fire(); cardButton("Metti in lista").fire();
    await settle();
    r.statusPosts = posts("/status").length;
    r.statusBody = posts("/status")[0]?.body;
    ids.oppScout.fire(); ids.oppScout.fire();
    await settle();
    r.scoutPosts = posts("/scout").length;
    r.scoutMessage = ids.oppMessage.textContent;
    r.scoutLine = ids.oppScoutLine.textContent;
    out(r);
  }
})().catch(e => { console.error(e && e.stack || String(e)); process.exit(1); });
""";
}
