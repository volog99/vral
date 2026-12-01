using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Tests.Architecture;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>
/// TASK-047B2-panel: the "Commerciale" panel section. Content assertions on the rendered page and the script source (comments stripped with
/// the ARCH1 string-aware tokenizer), plus behaviour tests that run the real panel script under node against a tiny fake DOM and a stubbed
/// fetch (no browser, no network, no host).
/// </summary>
public sealed partial class CommercialPanelTests
{
    private const string Hostile = "<script>alert(1)</script>\"'</";

    /// <summary>The 047B2-core contract: built in the parallel task, the panel only calls it.</summary>
    private static readonly string[] CoreContractRoutes = ["/drafts/propose", "/drafts/proposals/{approvalId}/collect"];

    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineHandlerAttribute();

    [GeneratedRegex(@"\.on[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex HandlerProperty();

    [GeneratedRegex("\"(?:[^\"\\\\\\n]|\\\\.)*\"")]
    private static partial Regex StringLiteral();

    private static string RenderedPage() =>
        (string)typeof(DashboardEndpoints).GetField("Html", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private static string Norm(string route) => Regex.Replace(route, @"\{[^}]+\}", "{}");

    private static string Code() => ProcessStartSourceRuleTests.StripComments(CommercialPanel.Script);

    private static int Count(string text, string part)
    {
        ArgumentException.ThrowIfNullOrEmpty(part);
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    private static string EndpointSource(string file = "CommercialEndpoints.cs")
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.sln")) && !File.Exists(Path.Combine(dir.FullName, "Ryzhuk.Assistant.slnx")))
        {
            dir = dir.Parent;
        }

        var path = Path.Combine(dir?.FullName ?? throw new InvalidOperationException("solution root not found"), "src", "Ryzhuk.Assistant.Api", "Endpoints", file);
        return File.ReadAllText(path);
    }

    [Fact]
    public void Section_is_served_once_with_placeholders_replaced()
    {
        var html = RenderedPage();

        Assert.NotEmpty(CommercialPanel.SectionHtml);
        Assert.NotEmpty(CommercialPanel.Css);
        Assert.NotEmpty(CommercialPanel.Script);
        Assert.DoesNotContain("COMMERCIAL_", html, StringComparison.Ordinal);
        Assert.Equal(1, Count(html, CommercialPanel.SectionHtml));
        Assert.Equal(1, Count(html, CommercialPanel.Css));
        Assert.Equal(1, Count(html, CommercialPanel.Script));
        Assert.Equal(1, Count(html, "<section class=\"card\" id=\"commercial\">"));
        foreach (var id in new[] { "comExperiment", "comRefresh", "comMessage", "comMetrics", "comOffers", "comProspects", "comDrafts" })
        {
            Assert.Equal(1, Count(html, $"id=\"{id}\""));
        }

        Assert.Matches("<select[^>]*id=\"comExperiment\"", html);
        Assert.Contains("role=\"status\"", CommercialPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "commercial"));
        // Same lens as the opportunities section; the executors sit in another lens.
        Assert.Contains("id=\"opportunities\">", html, StringComparison.Ordinal);
        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "opportunities"));
        Assert.Equal("sistema", Panel.PanelHtml.LensOf(html, "executors"));
        // Loaded with the other sections on "Collega e aggiorna".
        Assert.Contains("oppLoad(),comLoad()", html, StringComparison.Ordinal);
        // The help text says the assistant never sends: the owner sends by hand and records it here.
        Assert.Contains("non invia mai nulla", CommercialPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("a mano", CommercialPanel.SectionHtml, StringComparison.Ordinal);
        Assert.Contains("registr", CommercialPanel.SectionHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Css_is_scoped()
    {
        var rules = CommercialPanel.Css.Split('}', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.True(rules.Length >= 5, "the section must ship its own styles");
        foreach (var rule in rules)
        {
            var selectors = rule[..rule.IndexOf('{', StringComparison.Ordinal)].Split(',', StringSplitOptions.TrimEntries);
            Assert.All(selectors, s => Assert.StartsWith("#commercial", s, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Script_never_renders_markup()
    {
        var own = CommercialPanel.Script + CommercialPanel.SectionHtml;

        Assert.NotEmpty(CommercialPanel.Script);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "setTimeout(\"", "alert(", "confirm(", "prompt(", "<script", "javascript:", "DOMParser", "createContextualFragment" })
        {
            Assert.DoesNotContain(forbidden, own, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(InlineHandlerAttribute(), CommercialPanel.SectionHtml);
        Assert.DoesNotMatch(HandlerProperty(), CommercialPanel.Script);
        Assert.Contains("document.createElement(tag)", CommercialPanel.Script, StringComparison.Ordinal);
        Assert.Contains(".textContent=text", CommercialPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Links_only_after_https_parse()
    {
        var code = Code();

        // One single place builds anchors, and it does so only after new URL(...) confirmed https.
        Assert.Equal(1, Count(code, "comEl(\"a\""));
        Assert.Equal(1, Count(code, "setAttribute(\"href\""));
        var parse = code.IndexOf("url=new URL(text)", StringComparison.Ordinal);
        var check = code.IndexOf("if(url&&url.protocol===\"https:\")", StringComparison.Ordinal);
        var anchor = code.IndexOf("comEl(\"a\"", StringComparison.Ordinal);
        var href = code.IndexOf("setAttribute(\"href\",url.href)", StringComparison.Ordinal);
        Assert.True(parse >= 0 && parse < check && check < anchor && anchor < href, $"parse {parse}, check {check}, anchor {anchor}, href {href}");
        Assert.Contains("setAttribute(\"rel\",\"noopener noreferrer\")", code, StringComparison.Ordinal);
        Assert.DoesNotContain("\"http:\"", code, StringComparison.Ordinal);
        // Both demo_url and source go through that helper.
        Assert.Contains("comLink(o.demo_url", code, StringComparison.Ordinal);
        Assert.Contains("comLink(p.source", code, StringComparison.Ordinal);
    }

    [Fact]
    public void No_button_sends_and_sent_only_when_approved()
    {
        var code = Code();

        Assert.Equal(1, Count(code, "\"Segna come inviata\""));
        Assert.Matches(@"if\(d\.status===""approved""\)meta\.append\(comBtn\(""Segna come inviata"",""[a-z]*"",\(\)=>comAskSent\(slot,d\)\)\);", code);
        // comAskSent is defined once and called only from the approved branch.
        Assert.Equal(2, Count(code, "comAskSent("));
        Assert.Equal(1, Count(code, "comRoute(\"sent\""));
        Assert.Matches(@"function comAskSent\(slot,d\)\{[^\n]*""L'hai inviata tu a mano\?""", code);
        foreach (var literal in StringLiteral().Matches(code).Select(m => m.Value))
        {
            if (literal.StartsWith("\"/", StringComparison.Ordinal))
            {
                foreach (var forbidden in new[] { "send", "mailto", "smtp", "telegram" })
                {
                    Assert.DoesNotContain(forbidden, literal, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Visible Italian text may name Telegram (the owner can approve there); code outside string literals may not.
        var codeOnly = StringLiteral().Replace(code, "\"\"");
        foreach (var forbidden in new[] { "smtp", "telegram", "sendBeacon", "XMLHttpRequest", "WebSocket", "EventSource", "window.open" })
        {
            Assert.DoesNotContain(forbidden, codeOnly, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var forbidden in new[] { "mailto:", "/send" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.OrdinalIgnoreCase);
        }

        // Every request goes through comCall, which always adds the owner-origin headers.
        Assert.Equal(1, Count(code, "fetch("));
        Assert.Matches(@"async function comCall\(method,path,body\)\{[^\n]*\nconst headers=\{\.\.\.comHeaders,\.\.\.authHeaders\(\)\};[^\n]*\nlet r;try\{r=await fetch\(""/v1/assistant""\+path,opts\);", code);
        Assert.Contains("const comHeaders={\"X-Ryzhuk-Origin-Type\":\"owner_command\",\"X-Ryzhuk-Origin-Channel\":\"assistant_owner_session\"};", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_called_route_exists()
    {
        var source = EndpointSource();
        var code = Code();

        Assert.Equal("/opportunity-experiments/{experimentId}/commercial", Regex.Match(source, "const string Base = \"([^\"]+)\"").Groups[1].Value);
        Assert.Matches(@"MapGet\(Base,", source);
        var mapped = Regex.Matches(source, "MapPost\\(Base \\+ \"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("/drafts/{draftId}/sent", mapped);
        var allowed = mapped.Concat(CoreContractRoutes).ToHashSet(StringComparer.Ordinal);

        var commercialTable = Regex.Match(code, @"const comRoutes=\{(.*?)\};", RegexOptions.Singleline);
        Assert.True(commercialTable.Success, "the route table comRoutes is missing");
        var routes = Regex.Matches(commercialTable.Groups[1].Value, "(\\w+):\"([^\"]+)\"").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        Assert.Equal(7, routes.Count);
        Assert.All(routes.Values, r => Assert.Contains(r, allowed));
        foreach (var expected in new[] { "/drafts/{draftId}/request-approval", "/drafts/{draftId}/sent", "/prospects/{prospectId}/replied", "/prospects/{prospectId}/lost", "/prospects/{prospectId}/converted", "/drafts/propose", "/drafts/proposals/{approvalId}/collect" })
        {
            Assert.Contains(expected, routes.Values);
        }

        // The two external route families (executor approvals, experiment contact actions) live in comExternal and must be mapped there.
        var externalTable = Regex.Match(code, @"const comExternal=\{(.*?)\};", RegexOptions.Singleline);
        Assert.True(externalTable.Success, "the route table comExternal is missing");
        var external = Regex.Matches(externalTable.Groups[1].Value, "(\\w+):\"([^\"]+)\"").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        var externalMapped = Regex.Matches(EndpointSource("ApprovalsEndpoints.cs"), "MapPost\\(\"(/approvals/[^\"]+)\"").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(EndpointSource("OpportunityExperimentsEndpoints.cs"), "MapPost\\(root \\+ \"(/actions/[^\"]+)\"").Select(m => "/opportunity-experiments" + m.Groups[1].Value))
            .Select(Norm).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["/approvals/{}/approve", "/approvals/{}/deny", "/opportunity-experiments/actions/{}/approve", "/opportunity-experiments/actions/{}/deny"], external.Values.Select(Norm).Order(StringComparer.Ordinal).ToArray());
        Assert.All(external.Values, r => Assert.Contains(Norm(r), externalMapped));

        // Every POST uses a named route of one table; GETs use the summary base or the approved-experiment list.
        var posts = Regex.Matches(code, "comCall\\(\"POST\",([^,)]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.True(posts.Count >= 11, "expected one POST per action, found " + posts.Count);
        foreach (var target in posts)
        {
            var name = Regex.Match(target, "^(comRoute|comExt)\\(\"(\\w+)\"$");
            var table = name.Groups[1].Value == "comExt" ? external : routes;
            Assert.True(name.Success && table.ContainsKey(name.Groups[2].Value), "POST target outside the route tables: " + target);
        }

        Assert.Contains("function comExt(name,id){return comExternal[name].replace(", code, StringComparison.Ordinal);

        var gets = Regex.Matches(code, "comCall\\(\"GET\",([^,)]+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["\"/opportunity-experiments?status=approved&limit=50\"", "comBase("], gets.Order(StringComparer.Ordinal).ToArray());
        Assert.Contains("function comBase(){return \"/opportunity-experiments/\"+encodeURIComponent(comExperiment)+\"/commercial\";}", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_and_failure_texts_present()
    {
        var code = Code();

        foreach (var text in new[] { "\"Nessun esperimento approvato\"", "\"Esperimenti non caricati.\"", "\"Dati commerciali non caricati.\"", "\"Servizio non raggiungibile.\"", "\"Nessuna offerta.\"", "\"Nessun contatto.\"", "\"Nessuna bozza.\"" })
        {
            Assert.Contains(text, code, StringComparison.Ordinal);
        }

        // A failed summary only replaces the view when nothing was shown yet.
        Assert.Matches(@"async function comLoadSummary\(\)\{[^\n]*\n[^\n]*catch\(e\)\{[^\n]*comSay\([^\n]*\);if\(!comShown", code);
    }

    [Fact]
    public void No_token_storage()
    {
        Assert.NotEmpty(CommercialPanel.Script);
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "location.", "history.", "indexedDB", "?token=", "&token=" })
        {
            Assert.DoesNotContain(forbidden, CommercialPanel.Script, StringComparison.Ordinal);
        }

        // The token only travels in the Authorization header built by the page's shared helper.
        Assert.Contains("authHeaders()", CommercialPanel.Script, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Hostile_and_non_ascii_data_stays_text()
    {
        var r = RunScenario("render");

        var tags = r.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.DoesNotContain("SCRIPT", tags);
        Assert.DoesNotContain("IMG", tags);
        Assert.DoesNotContain("B", tags);
        Assert.DoesNotContain(r.GetProperty("attrNames").EnumerateArray(), a => a.GetString()!.StartsWith("on", StringComparison.OrdinalIgnoreCase));
        var text = r.GetProperty("text").GetString()!;
        Assert.Contains(Hostile, text, StringComparison.Ordinal);
        Assert.Contains("<img src=x onerror=alert(1)>", text, StringComparison.Ordinal);
        Assert.Contains("Zoë Ünlü 李", text, StringComparison.Ordinal);
        Assert.Contains("Offerta «speciale» — caffè", text, StringComparison.Ordinal);
        Assert.Contains(Hostile, r.GetProperty("options").GetString(), StringComparison.Ordinal);
        Assert.Equal("exp_1", r.GetProperty("selected").GetString());
        // Metrics and Italian state labels.
        var metrics = r.GetProperty("metrics").GetString()!;
        foreach (var expected in new[] { "Contatti 5", "Contattati 3", "Hanno risposto 2", "Convertiti 1", "Bozze inviate 1", "Conversione 33%", "Incassato 120,5 €" })
        {
            Assert.Contains(expected, metrics, StringComparison.Ordinal);
        }

        Assert.Equal("/v1/assistant/opportunity-experiments?status=approved&limit=50", r.GetProperty("urls")[0].GetString());
        Assert.Equal("/v1/assistant/opportunity-experiments/exp_1/commercial", r.GetProperty("urls")[1].GetString());
        Assert.All(r.GetProperty("origins").EnumerateArray(), o => Assert.Equal("owner_command|assistant_owner_session|Bearer test", o.GetString()));
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Links_are_anchors_only_for_https()
    {
        var r = RunScenario("render");

        var anchors = r.GetProperty("anchors").EnumerateArray().ToList();
        Assert.Equal(["https://demo.example/x?q=%3Cscript%3E", "https://src.example/a"], anchors.Select(a => a.GetProperty("href").GetString()!).ToArray());
        Assert.All(anchors, a =>
        {
            Assert.Equal("noopener noreferrer", a.GetProperty("rel").GetString());
            Assert.Equal("_blank", a.GetProperty("target").GetString());
        });
        var text = r.GetProperty("text").GetString()!;
        // Non-https values stay visible as plain text.
        Assert.Contains("http://plain.example/", text, StringComparison.Ordinal);
        Assert.Contains("javascript:alert(1)", text, StringComparison.Ordinal);
        Assert.Contains("Fiera di Milano", text, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Buttons_follow_status_and_never_send()
    {
        var r = RunScenario("render");

        string[][] Labels(string name) => r.GetProperty(name).EnumerateArray().Select(i => i.EnumerateArray().Select(l => l.GetString()!).Order(StringComparer.Ordinal).ToArray()).ToArray();
        // Drafts in order: draft, pending_approval, approved, sent, rejected.
        Assert.Equal([["Chiedi approvazione"], ["Approva contatto", "Nega contatto"], ["Segna come inviata"], [], []], Labels("draftButtons"));
        // Prospects in order: new, contacted, replied, converted, lost.
        Assert.Equal(
            [["Perso", "Proponi bozza"], ["Convertito", "Ha risposto", "Perso", "Proponi bozza"], ["Convertito", "Perso", "Proponi bozza"], [], []],
            Labels("prospectButtons"));
        Assert.Equal(0, r.GetProperty("posts").GetInt32());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Actions_post_the_contract_once_with_inline_confirmation()
    {
        var r = RunScenario("actions");
        const string Base = "/v1/assistant/opportunity-experiments/exp%2F1/commercial";

        Assert.Equal([Base + "/drafts/d%2F1/request-approval|{}"], Strings(r, "approval"));
        Assert.Equal(0, r.GetProperty("sentBeforeConfirm").GetInt32());
        Assert.True(r.GetProperty("sentAsked").GetBoolean());
        Assert.Equal(0, r.GetProperty("sentAfterCancel").GetInt32());
        Assert.Equal([Base + "/drafts/d%2F2/sent|{}"], Strings(r, "sent"));
        Assert.Equal([Base + "/prospects/p%2F1/replied|{}"], Strings(r, "replied"));
        Assert.Equal(0, r.GetProperty("lostBeforeConfirm").GetInt32());
        Assert.Equal([Base + "/prospects/p%2F1/lost|{}"], Strings(r, "lost"));
        Assert.Equal("number|0.01|0.01|date", r.GetProperty("convertInputs").GetString());
        Assert.Equal(0, r.GetProperty("convertZero").GetInt32());
        Assert.Contains("0,01", r.GetProperty("convertZeroMessage").GetString(), StringComparison.Ordinal);
        Assert.Equal([Base + "/prospects/p%2F1/converted|{\"amount_eur\":12.5}", Base + "/prospects/p%2F1/converted|{\"amount_eur\":3,\"date\":\"2026-10-20\"}"], Strings(r, "converted"));
        Assert.Equal([Base + "/drafts/propose|{\"prospect_id\":\"p/1\",\"offer_id\":\"o/1\"}"], Strings(r, "propose201"));
        Assert.Equal("Bozza proposta: rileggila prima di chiedere l'approvazione.", r.GetProperty("propose201Message").GetString());
        Assert.Equal("Serve l'approvazione dell'esecutore esterno: premi “Approva esecuzione” qui sotto (o approvala da Telegram), poi “Raccogli”.", r.GetProperty("propose202Message").GetString());
        // The pending proposal comes from the server summary: it survives a full redraw and carries its own approve / deny / collect buttons.
        Assert.True(r.GetProperty("noProposalBefore").GetBoolean());
        Assert.True(r.GetProperty("proposalLine").GetBoolean());
        Assert.True(r.GetProperty("raccogliAfterRedraw").GetBoolean());
        Assert.Equal(["/v1/assistant/approvals/ap%2F9/approve|null"], Strings(r, "execApprove"));
        Assert.Equal(0, r.GetProperty("execDenyBeforeConfirm").GetInt32());
        Assert.Equal(["/v1/assistant/approvals/ap%2F9/deny|null"], Strings(r, "execDeny"));
        // Contact approval for a pending draft.
        Assert.Equal(["/v1/assistant/opportunity-experiments/actions/act%2F7/approve|null"], Strings(r, "actionApprove"));
        Assert.Equal(0, r.GetProperty("actionDenyBeforeConfirm").GetInt32());
        Assert.Equal(["/v1/assistant/opportunity-experiments/actions/act%2F7/deny|null"], Strings(r, "actionDeny"));
        Assert.Equal(0, r.GetProperty("convertDecimals").GetInt32());
        Assert.Contains("due decimali", r.GetProperty("convertDecimalsMessage").GetString(), StringComparison.Ordinal);
        Assert.Equal([Base + "/drafts/proposals/ap%2F9/collect|{}"], Strings(r, "collect"));
        Assert.Equal("Indirizzo mancante <b>x</b>", r.GetProperty("propose422Message").GetString());
        Assert.Equal(0, r.GetProperty("messageTags").GetInt32());
        Assert.Empty(r.GetProperty("otherPosts").EnumerateArray());
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Empty_and_failing_answers_keep_the_page()
    {
        var r = RunScenario("errors");

        Assert.Equal("Nessun esperimento approvato", r.GetProperty("empty").GetProperty("options").GetString());
        Assert.Contains("Nessun esperimento approvato", r.GetProperty("empty").GetProperty("metrics").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, r.GetProperty("empty").GetProperty("summaryCalls").GetInt32());
        Assert.Contains("HTTP 500", r.GetProperty("listFails").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("Esperimenti non caricati.", r.GetProperty("listFails").GetProperty("metrics").GetString(), StringComparison.Ordinal);
        // A failed refresh of the same experiment keeps the view and shows the error line (server text stays text).
        Assert.Contains("Offerta base", r.GetProperty("summaryFails").GetProperty("offers").GetString(), StringComparison.Ordinal);
        Assert.Equal("<img src=x onerror=alert(1)>", r.GetProperty("summaryFails").GetProperty("message").GetString());
        Assert.Equal(0, r.GetProperty("summaryFails").GetProperty("imgs").GetInt32());
        Assert.Contains("Offerta base", r.GetProperty("network").GetProperty("offers").GetString(), StringComparison.Ordinal);
        Assert.Equal("Servizio non raggiungibile.", r.GetProperty("network").GetProperty("message").GetString());
        Assert.Contains("Token non valido", r.GetProperty("unauthorized").GetString(), StringComparison.Ordinal);
        // Switching to another experiment never shows the previous experiment's data.
        Assert.Equal("/v1/assistant/opportunity-experiments/exp_2/commercial", r.GetProperty("switched").GetProperty("url").GetString());
        Assert.DoesNotContain("Offerta base", r.GetProperty("switched").GetProperty("offers").GetString(), StringComparison.Ordinal);
        Assert.Contains("Dati commerciali non caricati.", r.GetProperty("switched").GetProperty("metrics").GetString(), StringComparison.Ordinal);
    }

    [SkippableFact]
    [Trait("Category", "Slow")]
    public void Stale_summary_never_overwrites_a_newer_one()
    {
        var r = RunScenario("stale");

        Assert.Contains("Nuova", r.GetProperty("before").GetString(), StringComparison.Ordinal);
        Assert.Contains("Nuova", r.GetProperty("after").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Vecchia", r.GetProperty("after").GetString(), StringComparison.Ordinal);
    }

    private static string[] Strings(JsonElement r, string name) => r.GetProperty(name).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static JsonElement RunScenario(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rz-companel-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var scriptFile = Path.Combine(dir, "panel.js");
            var harnessFile = Path.Combine(dir, "harness.js");
            File.WriteAllText(scriptFile, CommercialPanel.Script);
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
                // Same bound as OpportunitiesPanelTests: node cold start on a loaded runner; the harness itself is deterministic.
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

    // A minimal fake DOM (elements, text, attributes, listeners) is all the panel script needs: it builds nodes with createElement and
    // textContent only. fire() ignores "disabled" on purpose so the tests prove the script's own double-submit guard.
    private const string Harness = """
const fs = require("fs");
const [, , scriptPath, scenario] = process.argv;
const src = fs.readFileSync(scriptPath, "utf8");
const HOSTILE = __HOSTILE__;
class Txt { constructor(t) { this.textContent = String(t); this.children = []; this.tagName = "#text"; this.attrs = {}; } }
class El {
  constructor(tag) { this.tagName = String(tag).toUpperCase(); this.children = []; this.attrs = {}; this.listeners = {}; this._text = ""; this.className = ""; this.value = ""; this.type = ""; this.disabled = false; this.hidden = false; this.style = {}; }
  get textContent() { return this._text + this.children.map(c => c.textContent).join(""); }
  set textContent(t) { this._text = String(t); this.children = []; }
  append(...n) { for (const x of n) this.children.push(typeof x === "string" ? new Txt(x) : x); }
  replaceChildren(...n) { this._text = ""; this.children = []; this.append(...n); }
  setAttribute(k, v) { this.attrs[k] = String(v); }
  getAttribute(k) { return Object.hasOwn(this.attrs, k) ? this.attrs[k] : null; }
  addEventListener(t, f) { (this.listeners[t] ??= []).push(f); }
  fire(t = "click") { for (const f of this.listeners[t] ?? []) f({}); }
}
function* walk(e) { yield e; for (const c of e.children ?? []) yield* walk(c); }
const all = e => [...walk(e)];
const byText = (root, tag, text) => all(root).find(e => e.tagName === tag && e._text === text);
const ids = {};
for (const [id, tag] of [["comExperiment", "select"], ["comRefresh", "button"], ["comMessage", "p"], ["comMetrics", "div"], ["comOffers", "div"], ["comProspects", "div"], ["comDrafts", "div"]]) ids[id] = new El(tag);
const view = () => [ids.comMetrics, ids.comOffers, ids.comProspects, ids.comDrafts];
const calls = [];
let handler = () => ({ status: 200, body: null });
const fetchStub = async (url, opts) => {
  calls.push({ method: opts.method, url, body: opts.body ?? null, headers: opts.headers });
  const r = await handler(opts.method, url, opts.body);
  if (r === "throw") throw new TypeError("network down");
  return { ok: r.status >= 200 && r.status < 300, status: r.status, text: async () => typeof r.body === "string" ? r.body : JSON.stringify(r.body) };
};
const factory = new Function("document", "$", "hasAuth", "authHeaders", "fetch", src + "\nreturn {comLoad};");
const panel = factory({ createElement: t => new El(t) }, id => ids[id], () => true, () => ({ Authorization: "Bearer test" }), fetchStub);
// The fetch stub resolves with microtasks only, so one macrotask turn lets every pending panel chain finish (no fixed sleep).
const settle = () => new Promise(r => setImmediate(r));
const out = o => console.log(JSON.stringify(o));
const route = (experiments, summary, post = () => ({ status: 200, body: {} })) => (m, u, b) =>
  m === "POST" ? post(u, b) : u.includes("/opportunity-experiments?status=approved&limit=50") ? experiments : u.endsWith("/commercial") ? (typeof summary === "function" ? summary(u) : summary) : { status: 404, body: {} };
const posts = () => calls.filter(c => c.method === "POST");
const postsTo = suffix => posts().filter(c => c.url.endsWith(suffix)).map(c => c.url + "|" + c.body);
const buttonsOf = item => all(item).filter(e => e.tagName === "BUTTON").map(e => e._text);
const renderSummary = {
  offers: [
    { id: "off_1", title: HOSTILE, description: "Offerta «speciale» — caffè", price_eur: 49.9, demo_url: "https://demo.example/x?q=<script>" },
    { id: "off_2", title: "Seconda", description: "<img src=x onerror=alert(1)>", price_eur: 10, demo_url: "http://plain.example/" }],
  prospects: [
    { id: "pro_1", name: HOSTILE, channel: "email", address: "a@example.com", source: "javascript:alert(1)", status: "new" },
    { id: "pro_2", name: "Zoë Ünlü 李", channel: "email", address: "z@example.com", source: "https://src.example/a", status: "contacted", contacted_at: "2026-10-20T10:00:00Z" },
    { id: "pro_3", name: "Terzo", channel: "telefono", address: "+39 000", source: "Fiera di Milano", status: "replied" },
    { id: "pro_4", name: "Quarto", channel: "email", address: "q@example.com", source: "", status: "converted", converted_at: "2026-10-21T10:00:00Z" },
    { id: "pro_5", name: "Quinto", channel: "email", address: "c@example.com", source: "", status: "lost" }],
  drafts: [
    { id: "dr_1", prospect_id: "pro_1", offer_id: "off_1", subject: HOSTILE, body: "<img src=x onerror=alert(1)>\nCiao", status: "draft", created_by: "assistant" },
    { id: "dr_2", prospect_id: "pro_2", offer_id: "off_1", subject: "Due", body: "b", status: "pending_approval", action_id: "a1", created_by: "assistant" },
    { id: "dr_3", prospect_id: "pro_2", offer_id: "off_2", subject: "Tre", body: "b", status: "approved", created_by: "owner" },
    { id: "dr_4", prospect_id: "pro_3", offer_id: "off_1", subject: "Quattro", body: "b", status: "sent", sent_at: "2026-10-20T10:00:00Z", created_by: "owner" },
    { id: "dr_5", prospect_id: "pro_5", offer_id: "off_1", subject: "Cinque", body: "b", status: "rejected", created_by: "assistant" }],
  proposals: "x",
  metrics: { prospects: 5, by_status: { new: 1, contacted: 1, replied: 1, converted: 1, lost: 1 }, contacted: 3, replied: 2, converted: 1, drafts_sent: 1, conversion_rate: 0.3333, collected_eur: 120.5 } };
const actionSummary = {
  offers: [{ id: "o/1", title: "Offerta base", description: "d", price_eur: 5, demo_url: null }],
  prospects: [{ id: "p/1", name: "Uno", channel: "email", address: "u@example.com", source: "", status: "contacted" }],
  drafts: [{ id: "d/1", prospect_id: "p/1", offer_id: "o/1", subject: "S", body: "B", status: "draft" }, { id: "d/2", prospect_id: "p/1", offer_id: "o/1", subject: "S2", body: "B2", status: "approved" },
    { id: "d/3", prospect_id: "p/1", offer_id: "o/1", subject: "S3", body: "B3", status: "pending_approval", action_id: "act/7" }],
  proposals: [],
  metrics: { prospects: 1, by_status: { contacted: 1 }, contacted: 1, replied: 0, converted: 0, drafts_sent: 0, conversion_rate: 0, collected_eur: 0 } };

(async () => {
  if (scenario === "render") {
    handler = route({ status: 200, body: [{ id: "exp_1", hypothesis: HOSTILE + " «perché»", status: "approved" }, { id: "exp_2", hypothesis: "Seconda", status: "approved" }] }, { status: 200, body: renderSummary });
    await panel.comLoad();
    const nodes = view().flatMap(all).concat(all(ids.comExperiment));
    out({ tags: [...new Set(nodes.map(e => e.tagName))], text: view().map(v => v.textContent).join("\n"), metrics: ids.comMetrics.textContent,
      options: ids.comExperiment.textContent, selected: ids.comExperiment.value,
      anchors: nodes.filter(e => e.tagName === "A").map(e => ({ href: e.getAttribute("href"), rel: e.getAttribute("rel"), target: e.getAttribute("target") })),
      attrNames: [...new Set(nodes.flatMap(e => Object.keys(e.attrs)))],
      draftButtons: ids.comDrafts.children.map(buttonsOf), prospectButtons: ids.comProspects.children.map(buttonsOf), posts: posts().length,
      urls: calls.map(c => c.url), origins: calls.map(c => [c.headers["X-Ryzhuk-Origin-Type"], c.headers["X-Ryzhuk-Origin-Channel"], c.headers.Authorization].join("|")) });
  } else if (scenario === "actions") {
    let proposeAnswer = { status: 201, body: actionSummary.drafts[0] };
    const summary = JSON.parse(JSON.stringify(actionSummary));
    const proposed = () => { if (proposeAnswer.status === 202) summary.proposals = [{ approval_id: "ap/9", prospect_id: "p/1", offer_id: "o/1", created_at: "2026-10-22T10:00:00Z" }]; return proposeAnswer; };
    handler = route({ status: 200, body: [{ id: "exp/1", hypothesis: "Prova", status: "approved" }] }, () => ({ status: 200, body: summary }),
      u => u.endsWith("/drafts/propose") ? proposed() : { status: 200, body: {} });
    await panel.comLoad();
    const btn = label => byText(ids.comDrafts, "BUTTON", label) ?? byText(ids.comProspects, "BUTTON", label);
    const r = {};
    btn("Chiedi approvazione").fire(); btn("Chiedi approvazione").fire();
    await settle();
    r.approval = postsTo("/request-approval");
    btn("Segna come inviata").fire();
    r.sentBeforeConfirm = postsTo("/sent").length;
    r.sentAsked = all(ids.comDrafts).some(e => e._text === "L'hai inviata tu a mano?");
    btn("Annulla").fire();
    r.sentAfterCancel = postsTo("/sent").length;
    btn("Segna come inviata").fire();
    const yes = btn("Sì, l'ho inviata");
    yes.fire(); yes.fire();
    await settle();
    r.sent = postsTo("/sent");
    btn("Ha risposto").fire();
    await settle();
    r.replied = postsTo("/replied");
    btn("Perso").fire();
    r.lostBeforeConfirm = postsTo("/lost").length;
    btn("Conferma: perso").fire();
    await settle();
    r.lost = postsTo("/lost");
    btn("Approva contatto").fire(); btn("Approva contatto").fire();
    await settle();
    r.actionApprove = postsTo("/actions/act%2F7/approve");
    btn("Nega contatto").fire();
    r.actionDenyBeforeConfirm = postsTo("/deny").length;
    btn("Conferma: nega contatto").fire();
    await settle();
    r.actionDeny = postsTo("/actions/act%2F7/deny");
    btn("Convertito").fire();
    let inputs = all(ids.comProspects).filter(e => e.tagName === "INPUT");
    r.convertInputs = [inputs[0].type, inputs[0].min, inputs[0].step, inputs[1].type].join("|");
    inputs[0].value = "0";
    btn("Registra conversione").fire();
    await settle();
    r.convertZero = postsTo("/converted").length;
    r.convertZeroMessage = ids.comMessage.textContent;
    inputs[0].value = "12.505";
    btn("Registra conversione").fire();
    await settle();
    r.convertDecimals = postsTo("/converted").length;
    r.convertDecimalsMessage = ids.comMessage.textContent;
    inputs[0].value = "12.50"; inputs[1].value = "";
    btn("Registra conversione").fire();
    await settle();
    btn("Convertito").fire();
    inputs = all(ids.comProspects).filter(e => e.tagName === "INPUT");
    inputs[0].value = "3"; inputs[1].value = "2026-10-20";
    btn("Registra conversione").fire();
    await settle();
    r.converted = postsTo("/converted");
    r.noProposalBefore = !btn("Raccogli");
    btn("Proponi bozza").fire();
    await settle();
    r.propose201 = postsTo("/drafts/propose");
    r.propose201Message = ids.comMessage.textContent;
    proposeAnswer = { status: 202, body: { outcome: "approval_required", approval_id: "ap/9" } };
    btn("Proponi bozza").fire();
    await settle();
    r.propose202Message = ids.comMessage.textContent;
    r.proposalLine = all(ids.comProspects).some(e => e._text === "Bozza in attesa dell'approvazione dell'esecutore esterno");
    await panel.comLoad();
    r.raccogliAfterRedraw = !!btn("Raccogli");
    btn("Approva esecuzione").fire(); btn("Approva esecuzione").fire();
    await settle();
    r.execApprove = postsTo("/approvals/ap%2F9/approve");
    btn("Nega").fire();
    r.execDenyBeforeConfirm = postsTo("/approvals/ap%2F9/deny").length;
    btn("Conferma: nega").fire();
    await settle();
    r.execDeny = postsTo("/approvals/ap%2F9/deny");
    btn("Raccogli").fire(); btn("Raccogli")?.fire();
    await settle();
    r.collect = postsTo("/collect");
    proposeAnswer = { status: 422, body: { error: "Indirizzo mancante <b>x</b>" } };
    btn("Proponi bozza").fire();
    await settle();
    r.propose422Message = ids.comMessage.textContent;
    r.messageTags = all(ids.comMessage).filter(e => e.tagName !== "P" && e.tagName !== "#text").length;
    const known = ["/request-approval", "/sent", "/replied", "/lost", "/converted", "/drafts/propose", "/collect", "/approve", "/deny"];
    r.otherPosts = posts().filter(c => !known.some(k => c.url.endsWith(k))).map(c => c.url);
    out(r);
  } else if (scenario === "errors") {
    const r = {};
    handler = route({ status: 200, body: [] }, { status: 200, body: actionSummary });
    await panel.comLoad();
    r.empty = { options: ids.comExperiment.textContent, metrics: ids.comMetrics.textContent, summaryCalls: calls.filter(c => c.url.endsWith("/commercial")).length };
    handler = route({ status: 500, body: "boom" }, { status: 200, body: actionSummary });
    await panel.comLoad();
    r.listFails = { message: ids.comMessage.textContent, metrics: ids.comMetrics.textContent };
    const experiments = { status: 200, body: [{ id: "exp_1", hypothesis: "Uno", status: "approved" }, { id: "exp_2", hypothesis: "Due", status: "approved" }] };
    handler = route(experiments, { status: 200, body: actionSummary });
    await panel.comLoad();
    handler = route(experiments, { status: 500, body: { error: "internal", message: "<img src=x onerror=alert(1)>" } });
    ids.comRefresh.fire();
    await settle();
    r.summaryFails = { offers: ids.comOffers.textContent, message: ids.comMessage.textContent, imgs: all(ids.comMessage).filter(e => e.tagName === "IMG").length };
    handler = () => "throw";
    await panel.comLoad();
    r.network = { offers: ids.comOffers.textContent, message: ids.comMessage.textContent };
    handler = route({ status: 401, body: {} }, { status: 401, body: {} });
    await panel.comLoad();
    r.unauthorized = ids.comMessage.textContent;
    handler = route(experiments, u => u.includes("exp_2") ? { status: 404, body: { error: "not_found" } } : { status: 200, body: actionSummary });
    ids.comExperiment.value = "exp_2";
    ids.comExperiment.fire("change");
    await settle();
    r.switched = { url: calls[calls.length - 1].url, offers: ids.comOffers.textContent, metrics: ids.comMetrics.textContent };
    out(r);
  } else if (scenario === "stale") {
    let calls = 0, release = null;
    const fresh = JSON.parse(JSON.stringify(actionSummary)), old = JSON.parse(JSON.stringify(actionSummary));
    fresh.offers[0].title = "Nuova"; old.offers[0].title = "Vecchia";
    handler = route({ status: 200, body: [{ id: "exp_1", hypothesis: "Uno", status: "approved" }] },
      () => ++calls === 1 ? new Promise(res => { release = () => res({ status: 200, body: old }); }) : { status: 200, body: fresh });
    panel.comLoad();
    await settle();
    ids.comRefresh.fire();
    await settle();
    const before = ids.comOffers.textContent;
    release();
    await settle();
    out({ before, after: ids.comOffers.textContent });
  }
})().catch(e => { console.error(e && e.stack || String(e)); process.exit(1); });
""";
}
