using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /assistant on an in-process Kestrel host (ephemeral port): P10 security headers with a
/// per-response CSP nonce, and the status card / lifecycle controls added by TASK-005a.
/// </summary>
[Trait("Category", "Slow")]
public sealed partial class DashboardEndpointsTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-dashboard-" + Guid.NewGuid().ToString("n"));

    public DashboardEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [GeneratedRegex("nonce-([A-Za-z0-9+/=]+)")]
    private static partial Regex CspNonce();

    [GeneratedRegex("<(?:script|style)(?<attrs>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex InlineTag();

    [GeneratedRegex("\\son[a-z]+\\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineEventHandler();

    [Fact]
    public async Task Panel_sends_csp_with_nonce_that_matches_every_inline_script_and_style()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var response = await client.GetAsync("/assistant");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        var nonce = CspNonce().Match(csp).Groups[1].Value;
        Assert.NotEmpty(nonce);
        Assert.Equal(16, Convert.FromBase64String(nonce).Length);
        Assert.Contains($"script-src 'nonce-{nonce}';", csp, StringComparison.Ordinal);
        Assert.Contains($"style-src 'nonce-{nonce}';", csp, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("connect-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("img-src 'self' data:", csp, StringComparison.Ordinal);
        Assert.Contains("base-uri 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("form-action 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", csp, StringComparison.Ordinal);

        var html = await response.Content.ReadAsStringAsync();
        var tags = InlineTag().Matches(html);
        Assert.NotEmpty(tags);
        foreach (Match tag in tags)
        {
            Assert.Contains($"nonce=\"{nonce}\"", tag.Groups["attrs"].Value, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("{{CSP_NONCE}}", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_sends_hardening_headers_and_a_fresh_nonce_per_response()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var first = await client.GetAsync("/assistant");
        using var second = await client.GetAsync("/assistant");

        Assert.Equal("nosniff", Assert.Single(first.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(first.Headers.GetValues("Referrer-Policy")));
        Assert.True(first.Headers.CacheControl?.NoStore);

        var firstNonce = CspNonce().Match(Assert.Single(first.Headers.GetValues("Content-Security-Policy"))).Groups[1].Value;
        var secondNonce = CspNonce().Match(Assert.Single(second.Headers.GetValues("Content-Security-Policy"))).Groups[1].Value;
        Assert.NotEqual(firstNonce, secondNonce);
        Assert.DoesNotContain(firstNonce, await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_translates_the_presence_changed_event()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("\"rz.assistant.presence_changed\":\"Modalità di presenza modificata\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_html_has_no_inline_event_handlers_or_style_attributes()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.DoesNotMatch(InlineEventHandler(), html);
        Assert.DoesNotContain("style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Panel_has_the_orchestrator_section_with_nav_and_start_after_the_goals()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "orchestrator"));
        Assert.Contains("<section class=\"card\" id=\"orchestrator\">", html, StringComparison.Ordinal);
        Assert.Contains("goalLoad(),orcStart(),permLoad()", html, StringComparison.Ordinal);
        Assert.Contains(OrchestratorPanel.Script, html, StringComparison.Ordinal);
        Assert.DoesNotContain("ORCHESTRATOR_", html, StringComparison.Ordinal);
        // The section script runs after the legacy core that defines $, hasAuth and authHeaders (one <script>, TDZ).
        Assert.True(html.IndexOf("function authHeaders()", StringComparison.Ordinal) < html.IndexOf("const orcHeaders=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Panel_has_the_budget_page_with_nav_form_and_no_markup_sink()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Equal("soldi", Panel.PanelHtml.LensOf(html, "budget"));
        Assert.Contains("<section class=\"card\" id=\"budget\">", html, StringComparison.Ordinal);
        foreach (var id in new[] { "budTiles", "budTarget", "budList", "budKind", "budAmount", "budDescription", "budAdd", "budMode", "budPerOp", "budPerDay", "budPerMonth", "budProjects", "budTargetAmount", "budSave", "budCheck" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("budCall(\"GET\",\"/budget\")", html, StringComparison.Ordinal);
        Assert.Contains("memLoad(),budLoad()", html, StringComparison.Ordinal);
        Assert.DoesNotContain("BUDGET_", html, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(" })
        {
            Assert.DoesNotContain(forbidden, BudgetPanel.Script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Panel_budget_usage_has_a_per_model_cost_table_rendered_as_text_only()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("Costo per modello (mese corrente)", html, StringComparison.Ordinal);
        Assert.Contains("id=\"budByModel\"", html, StringComparison.Ordinal);
        foreach (var header in new[] { "Modello", "Chiamate", "Token in", "Token out", "Costo €" })
        {
            Assert.Contains($"<th>{header}</th>", html, StringComparison.Ordinal);
        }

        Assert.Contains("function budModelsRender(", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("r.by_model", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.Contains("Nessun utilizzo", BudgetPanel.Script, StringComparison.Ordinal);
        // Every model id and number goes through the textContent helper (budEl), never a markup sink.
        Assert.Contains("budEl(\"td\",null,String(m.source??\"\"))", BudgetPanel.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", BudgetPanel.Script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_has_the_research_switch_with_nav_acknowledgement_and_no_markup_sink_or_dialog()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Equal("lavori", Panel.PanelHtml.LensOf(html, "research"));
        Assert.Contains("<section class=\"card\" id=\"research\">", html, StringComparison.Ordinal);
        foreach (var id in new[] { "rwState", "rwStatus", "rwAck", "rwToggle" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("Ho capito: accendo la ricerca web", html, StringComparison.Ordinal);
        Assert.Contains("contenuto non fidato", html, StringComparison.Ordinal);
        Assert.Contains("rwCall(\"GET\")", html, StringComparison.Ordinal);
        Assert.Contains("budLoad(),rwLoad()", html, StringComparison.Ordinal);
        Assert.DoesNotContain("RESEARCH_", html, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "alert(", "confirm(", "prompt(" })
        {
            Assert.DoesNotContain(forbidden, ResearchPanel.Script + ResearchPanel.SectionHtml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Panel_translates_lowercase_states_and_offers_lifecycle_buttons()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("\"online\":\"Attivo\",\"offline\":\"Spento\",\"starting\":\"In avvio\",\"paused\":\"In pausa\",\"error\":\"Errore\"", html, StringComparison.Ordinal);
        Assert.Contains("Connessione al servizio", html, StringComparison.Ordinal);
        Assert.Contains("Stato assistente", html, StringComparison.Ordinal);
        Assert.Contains("Il servizio risponde; l'assistente è spento finché non premi Avvia.", html, StringComparison.Ordinal);
        foreach (var (id, label) in new[] { ("lifecycleStart", "Avvia"), ("lifecyclePause", "Pausa"), ("lifecycleResume", "Riprendi"), ("lifecycleStop", "Arresta") })
        {
            Assert.Contains($"id=\"{id}\" disabled>{label}</button>", html, StringComparison.Ordinal);
        }

        Assert.Contains("Conferma arresto", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_shows_event_log_health_hidden_until_degraded_or_events_were_lost()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"eventLogTile\" hidden", html, StringComparison.Ordinal);
        Assert.Contains("Registro eventi degradato", html, StringComparison.Ordinal);
        Assert.Contains("Eventi non salvati: ", html, StringComparison.Ordinal);
        // The counters come from the API: only ever written with textContent.
        var start = html.IndexOf("async function refreshStatus", StringComparison.Ordinal);
        var end = html.IndexOf("async function lifecycle", StringComparison.Ordinal);
        Assert.InRange(start, 0, end);
        Assert.DoesNotContain("innerHTML", html[start..end], StringComparison.Ordinal);
        Assert.Contains("$(\"eventLogDropped\").textContent=", html[start..end], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Panel_stays_reachable_without_bearer_while_the_api_stays_protected()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var panel = await client.GetAsync("/assistant");
        using var status = await client.GetAsync("/v1/assistant/status");
        using var start = await client.PostAsync("/v1/assistant/start", content: null);

        Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, start.StatusCode);
    }

    [Fact]
    public async Task Panel_lists_observations_from_the_api_instead_of_a_static_table()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.DoesNotContain("capabilityRows", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Da implementare", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Da collegare", html, StringComparison.Ordinal);
        Assert.Contains("api(\"/observations\")", html, StringComparison.Ordinal);
        Assert.Contains("id=\"refreshObservations\"", html, StringComparison.Ordinal);
        Assert.Contains("Ultima osservazione: ", html, StringComparison.Ordinal);
        foreach (var label in new[] { "Attivo", "Parziale", "Non collegato", "Non attivo", "Degradato", "Sconosciuto" })
        {
            Assert.Contains($"[\"{label}\"", html, StringComparison.Ordinal);
        }

        // Observation text comes from the API: it is only ever written with textContent, never parsed as markup.
        var start = html.IndexOf("function observationRow", StringComparison.Ordinal);
        var end = html.IndexOf("async function loadObservations", StringComparison.Ordinal);
        Assert.InRange(start, 0, end);
        Assert.DoesNotContain("innerHTML", html[start..end], StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", html[start..end], StringComparison.Ordinal);
        Assert.Empty(InlineEventHandler().Matches(html));
    }

    [Fact]
    public async Task Panel_contains_the_graph_section_nav_link_and_spliced_script()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains(GraphPanel.SectionHtml, html, StringComparison.Ordinal);
        Assert.Contains(GraphPanel.Css, html, StringComparison.Ordinal);
        Assert.Contains(GraphPanel.Script, html, StringComparison.Ordinal);
        Assert.Equal("nucleo", Panel.PanelHtml.LensOf(html, "graph"));
        Assert.Contains("id=\"graph\"", html, StringComparison.Ordinal);
        Assert.Contains("/v1/assistant/graph/events", html, StringComparison.Ordinal);
        Assert.DoesNotContain("GRAPH_CSS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("GRAPH_SECTION", html, StringComparison.Ordinal);
        Assert.DoesNotContain("GRAPH_SCRIPT", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Graph_script_builds_the_svg_without_any_markup_sink()
    {
        var script = GraphPanel.Script;

        Assert.Contains("createElementNS", script, StringComparison.Ordinal);
        Assert.Contains("textContent", script, StringComparison.Ordinal);
        foreach (var forbidden in new[]
                 {
                     "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "srcdoc",
                     "createContextualFragment", "DOMParser", ".href=", ".src=", "onerror", "setAttribute(\"style\"", ".style.", "style=",
                 })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("<script", script + GraphPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", GraphPanel.SectionHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("innerHTML", GraphPanel.SectionHtml + GraphPanel.Css, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Panel_csp_is_exactly_the_strumento_policy()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var response = await client.GetAsync("/assistant");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        var nonce = CspNonce().Match(csp).Groups[1].Value;
        Assert.Equal(
            $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; img-src 'self' data:; font-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
            csp);
    }

    private async Task<DashboardHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new DashboardHost(app, new Uri(address));
    }

    private sealed class DashboardHost(WebApplication app, Uri baseAddress) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = baseAddress;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
