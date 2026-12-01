using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047b: <c>/v1/assistant/opportunity-experiments/{id}/commercial</c> on an in-process Kestrel host built like production (production default options and real DI).</summary>
[Trait("Category", "Slow")]
public sealed class CommercialEndpointTests : IDisposable
{
    private const string Experiments = "/v1/assistant/opportunity-experiments";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-commercial-api-" + Guid.NewGuid().ToString("n"));

    public CommercialEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    /// <summary>An approved experiment with a contact step, built through the production services of the host.</summary>
    private static string ApprovedExperiment(OwnerApiHost host, bool approve = true)
    {
        var goal = host.Services.GetRequiredService<GoalService>().CreateGoal(new NewGoal("Mac Studio", 4000, 0, "EUR", "EUR"));
        var opp = host.Services.GetRequiredService<OpportunityService>().Create(new OpportunityInput(
            "digital_products", "Template di prova", ["https://a.example.com/x", "https://b.example.org/y"], 0, 500, 0.5, 1, 30, 0.5, 0.5));
        var service = host.Services.GetRequiredService<OpportunityExperimentService>();
        var proposed = service.Propose(new ExperimentInput(goal.Id, opp.Id, "Il template si vende", "EUR incassati", 500, 100, DateTimeOffset.UtcNow.AddDays(20), ["Nessuna vendita"],
            [new ExperimentStep(0, "Scrivere ai primi clienti", "gateway", 0, "Risposta", "contact")]), ExperimentActors.Assistant);
        return approve ? service.Approve(proposed.Id, ExperimentActors.Owner).Id : proposed.Id;
    }

    private static string Base(string experimentId) => $"{Experiments}/{experimentId}/commercial";

    private static object OfferBody(string title = "Mini-template gestionale") => new { title, description = "Un foglio pronto per gestire gli ordini.", price_eur = 49.90m, demo_url = "https://demo.example/t" };

    private static object ProspectBody(string address = "ordini@rossi-zzyzx.example") => new { name = "Rossi Forniture Zzyzx Srl", channel = "email", address, source = "https://registro.example/imprese/rossi" };

    private static string Id(JsonElement body) => body.GetProperty("id").GetString()!;

    [Fact]
    public async Task The_owner_runs_the_whole_cycle_and_the_summary_reads_the_collected_total_back()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var b = Base(exp);

        var (offerStatus, offer) = await host.CallAsync(HttpMethod.Post, b + "/offers", OfferBody());
        var (prospectStatus, prospect) = await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody());
        Assert.Equal(201, offerStatus);
        Assert.Equal(201, prospectStatus);
        var (draftStatus, draft) = await host.CallAsync(HttpMethod.Post, b + "/drafts", new { prospect_id = Id(prospect), offer_id = Id(offer), subject = "Proposta", body = "Buongiorno, vi propongo un foglio per gli ordini." });
        Assert.Equal(201, draftStatus);
        var draftId = Id(draft);
        Assert.Equal("draft", draft.GetProperty("status").GetString());

        // Wrong state: nothing was asked, nothing was approved.
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{draftId}/sent")).Status);
        var (requestStatus, requested) = await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{draftId}/request-approval");
        Assert.Equal(201, requestStatus);
        Assert.Equal("pending_approval", requested.GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{draftId}/sent")).Status);
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{draftId}/request-approval")).Status);

        var actionId = requested.GetProperty("action_id").GetString();
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Post, $"{Experiments}/actions/{actionId}/approve")).Status);
        var (sentStatus, sent) = await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{draftId}/sent");
        Assert.Equal(200, sentStatus);
        Assert.Equal("sent", sent.GetProperty("status").GetString());

        var prospectId = Id(prospect);
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{prospectId}/replied")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{prospectId}/converted", new { amount_eur = 0 })).Status);
        var (convertedStatus, converted) = await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{prospectId}/converted", new { amount_eur = 120.5m, date = "2026-10-20" });
        Assert.Equal(200, convertedStatus);
        Assert.Equal("converted", converted.GetProperty("status").GetString());
        Assert.StartsWith("bud-", converted.GetProperty("budget_entry_id").GetString(), StringComparison.Ordinal);
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{prospectId}/converted", new { amount_eur = 120.5m })).Status); // idempotent

        var (summaryStatus, summary) = await host.CallAsync(HttpMethod.Get, b);
        Assert.Equal(200, summaryStatus);
        Assert.Equal(1, summary.GetProperty("offers").GetArrayLength());
        Assert.Equal("sent", summary.GetProperty("drafts")[0].GetProperty("status").GetString());
        var metrics = summary.GetProperty("metrics");
        Assert.Equal(1, metrics.GetProperty("converted").GetInt32());
        Assert.Equal(120.5m, metrics.GetProperty("collected_eur").GetDecimal());
        Assert.Equal(1m, metrics.GetProperty("conversion_rate").GetDecimal());
        Assert.Single(host.Audit("commercial.prospect_converted"));

        var (_, budget) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/budget");
        Assert.Equal(1, budget.GetProperty("entries").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "revenue_collected"));
    }

    [Fact]
    public async Task Requester_action_limit_is_429_with_the_italian_text_on_both_maps()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var b = Base(exp);
        var (_, offer) = await host.CallAsync(HttpMethod.Post, b + "/offers", OfferBody());
        var (_, prospect) = await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody());
        var (_, draft) = await host.CallAsync(HttpMethod.Post, b + "/drafts", new { prospect_id = Id(prospect), offer_id = Id(offer), subject = "Oggetto", body = "Testo del messaggio." });
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            var body = new { step_index = 0, action_kind = "contact", amount_eur = 0, reason = "Richiesta " + i, expected_benefit = "Beneficio" };
            Assert.Equal(201, (await host.CallAsync(HttpMethod.Post, $"{Experiments}/{exp}/actions", body, "self_initiative")).Status);
        }

        var extra = new { step_index = 0, action_kind = "contact", amount_eur = 0, reason = "Richiesta in piu", expected_benefit = "Beneficio" };
        var (directStatus, direct) = await host.CallAsync(HttpMethod.Post, $"{Experiments}/{exp}/actions", extra, "self_initiative");
        var (commercialStatus, commercial) = await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{Id(draft)}/request-approval");

        foreach (var (status, body) in new[] { (directStatus, direct), (commercialStatus, commercial) })
        {
            Assert.Equal(429, status);
            Assert.Equal("requester_action_limit", body.GetProperty("error").GetString());
            Assert.Contains("restano riservate ai passi del piano", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        Assert.Equal("draft", host.Services.GetRequiredService<CommercialService>().GetDraft(Id(draft))!.Status);
    }

    [Fact]
    public async Task Origins_and_auth_gate_every_route_and_nothing_changes()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var b = Base(exp);
        var (_, offer) = await host.CallAsync(HttpMethod.Post, b + "/offers", OfferBody());
        var (_, prospect) = await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody());
        var (_, draft) = await host.CallAsync(HttpMethod.Post, b + "/drafts", new { prospect_id = Id(prospect), offer_id = Id(offer), subject = "Oggetto", body = "Testo del messaggio." });
        var draftId = Id(draft);
        var prospectId = Id(prospect);

        var routes = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, b, null),
            (HttpMethod.Post, b + "/offers", OfferBody("Altro")),
            (HttpMethod.Post, b + "/prospects", ProspectBody("altro@contatto.example")),
            (HttpMethod.Post, b + "/drafts", new { prospect_id = prospectId, offer_id = Id(offer), subject = "S", body = "B" }),
            (HttpMethod.Post, $"{b}/drafts/{draftId}/request-approval", null),
            (HttpMethod.Post, $"{b}/drafts/{draftId}/sent", null),
            (HttpMethod.Post, $"{b}/prospects/{prospectId}/replied", null),
            (HttpMethod.Post, $"{b}/prospects/{prospectId}/lost", null),
            (HttpMethod.Post, $"{b}/prospects/{prospectId}/converted", new { amount_eur = 10 }),
        };

        var expectedDenied = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body) in routes)
            {
                var (code, _) = await host.CallAsync(method, path, body, origin);
                Assert.True(code == 403, $"{method} {path} as {origin}: {code}");
                expectedDenied++;
            }
        }

        foreach (var (method, path, body) in routes)
        {
            using var none = await host.SendAsync(host.Request(method, path, body, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            using var wrong = host.Request(method, path, body);
            wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-the-token");
            using var wrongResponse = await host.SendAsync(wrong);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongResponse.StatusCode);
        }

        Assert.Equal(expectedDenied, host.Audit("commercial.denied").Count);
        var (_, summary) = await host.CallAsync(HttpMethod.Get, b);
        Assert.Equal(1, summary.GetProperty("offers").GetArrayLength());
        Assert.Equal(1, summary.GetProperty("prospects").GetArrayLength());
        Assert.Equal("new", summary.GetProperty("prospects")[0].GetProperty("status").GetString());
        Assert.Equal("draft", summary.GetProperty("drafts")[0].GetProperty("status").GetString());
        Assert.Empty(host.Audit("commercial.draft_sent"));
    }

    [Fact]
    public async Task Bad_ids_are_400_unknown_ones_404_and_a_wrong_state_409()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var proposedOnly = ApprovedExperiment(host, approve: false);
        var b = Base(exp);
        const string unknown = "ffffffffffff";

        foreach (var badExperiment in new[] { "exp-xyz", "EXP-000000000000", "exp-00000000000g", "opp-000000000001", "..%2f" })
        {
            Assert.Equal(400, (await host.CallAsync(HttpMethod.Get, Base(badExperiment))).Status);
            Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, Base(badExperiment) + "/offers", OfferBody())).Status);
        }

        foreach (var badDraft in new[] { "x", "drf-123", "pro-" + unknown, "drf-" + unknown + "0" })
        {
            Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{badDraft}/sent")).Status);
            Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/{badDraft}/request-approval")).Status);
        }

        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/drf-{unknown}/lost")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, b + "/drafts", new { prospect_id = "no", offer_id = "no", subject = "S", body = "B" })).Status);

        Assert.Equal(404, (await host.CallAsync(HttpMethod.Get, Base("exp-" + unknown))).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, Base("exp-" + unknown) + "/offers", OfferBody())).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/drf-{unknown}/sent")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/drf-{unknown}/request-approval")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/pro-{unknown}/replied")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/pro-{unknown}/converted", new { amount_eur = 5 })).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, b + "/drafts", new { prospect_id = "pro-" + unknown, offer_id = "off-" + unknown, subject = "S", body = "B" })).Status);

        // An experiment that is only proposed takes nothing; an id of ANOTHER experiment's draft is unknown here.
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, Base(proposedOnly) + "/offers", OfferBody())).Status);
        var (_, prospect) = await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody("ORDINI@rossi-zzyzx.example"))).Status); // same contact
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{Id(prospect)}/replied")).Status); // new -> replied
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{Id(prospect)}/converted", new { amount_eur = 5 })).Status);
        Assert.Equal(200, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{Id(prospect)}/lost")).Status);
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{b}/prospects/{Id(prospect)}/lost")).Status);
    }

    [Fact]
    public async Task L1_a_prospect_of_another_experiment_is_unknown_under_this_one()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var a = ApprovedExperiment(host);
        var b = ApprovedExperiment(host);
        var (_, prospect) = await host.CallAsync(HttpMethod.Post, Base(b) + "/prospects", ProspectBody());
        var id = Id(prospect);

        foreach (var route in new[] { "replied", "lost" })
        {
            Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Base(a)}/prospects/{id}/{route}")).Status);
            Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Base("exp-000000000000")}/prospects/{id}/{route}")).Status);
        }

        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Base(a)}/prospects/{id}/converted", new { amount_eur = 5 })).Status);
        var (_, summary) = await host.CallAsync(HttpMethod.Get, Base(b));
        Assert.Equal("new", summary.GetProperty("prospects")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Legality_floor_refusals_carry_a_fixed_text_and_no_echo()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);

        var (status, body) = await host.CallAsync(HttpMethod.Post, Base(exp) + "/offers", OfferBody("Campagna di phishing"));

        Assert.Equal(400, status);
        Assert.Equal("legality_floor", body.GetProperty("error").GetString());
        Assert.DoesNotContain("phishing", body.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty((await host.CallAsync(HttpMethod.Get, Base(exp))).Body.GetProperty("offers").EnumerateArray());
    }

    [Fact]
    public async Task Propose_route_hostile_pass()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var b = Base(exp);
        var (_, offer) = await host.CallAsync(HttpMethod.Post, b + "/offers", OfferBody());
        var (_, prospect) = await host.CallAsync(HttpMethod.Post, b + "/prospects", ProspectBody());
        var propose = new { prospect_id = Id(prospect), offer_id = Id(offer) };
        var collect = $"{b}/drafts/proposals/appr-{new string('a', 32)}/collect";

        // Wrong auth or origin: 401 without or with a wrong token, 403 audited for an assistant origin; nothing runs.
        foreach (var (path, body) in new (string, object?)[] { (b + "/drafts/propose", propose), (collect, null) })
        {
            using var none = await host.SendAsync(host.Request(HttpMethod.Post, path, body, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            using var wrong = host.Request(HttpMethod.Post, path, body);
            wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-the-token");
            using var wrongResponse = await host.SendAsync(wrong);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongResponse.StatusCode);
            Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, path, body, "self_initiative")).Status);
        }

        Assert.Equal(2, host.Audit("commercial.denied").Count);

        // Malformed, duplicate-key, NUL and bad-id bodies: 400; oversize: 413; a bad approval id: 400; an unknown one: 404.
        foreach (var raw in new[] { "{nope", "[]", "{\"prospect_id\":\"" + Id(prospect) + "\"}", "{\"prospect_id\":1,\"offer_id\":\"x\"}",
            "{\"prospect_id\":\"a\",\"prospect_id\":\"b\",\"offer_id\":\"c\"}", "{\"prospect_id\":\"pro-\u0000\",\"offer_id\":\"" + Id(offer) + "\"}" })
        {
            var request = host.Request(HttpMethod.Post, b + "/drafts/propose");
            request.Content = new StringContent(raw, Encoding.UTF8, "application/json");
            using var response = await host.SendAsync(request);
            Assert.True((int)response.StatusCode == 400, $"{raw}: {(int)response.StatusCode}");
        }

        var oversize = host.Request(HttpMethod.Post, b + "/drafts/propose");
        oversize.Content = new StringContent("{\"prospect_id\":\"" + new string('p', 2_000_000) + "\",\"offer_id\":\"x\"}", Encoding.UTF8, "application/json");
        using (var response = await host.SendAsync(oversize))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{b}/drafts/proposals/appr-..%2Fx/collect")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, collect)).Status);

        // Production host: no executor is wired, so the paid writing run ends with a fixed 422 (no executor text, nothing stored);
        // a self-initiative origin is refused before anything runs.
        var (failedStatus, failed) = await host.CallAsync(HttpMethod.Post, b + "/drafts/propose", propose);
        Assert.True(failedStatus == 422, $"propose: {failedStatus} {failed}");
        Assert.Equal("executor_failed", failed.GetProperty("error").GetString());
        Assert.Contains("Nulla e stato salvato", failed.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Rossi", failed.ToString(), StringComparison.Ordinal);
        Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, b + "/drafts/propose", propose, "self_initiative")).Status);

        var (_, summary) = await host.CallAsync(HttpMethod.Get, b);
        Assert.Equal(0, summary.GetProperty("drafts").GetArrayLength());
        Assert.Equal(0, summary.GetProperty("proposals").GetArrayLength());
        Assert.Contains(host.Audit("commercial.draft_proposal_refused"), r => r.Outcome == "deny");
    }

    [Fact]
    public async Task Malformed_oversize_and_bogus_charset_bodies_are_4xx_never_500()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);
        var url = Base(exp) + "/offers";

        foreach (var body in new[] { "{nope", "[]", "{\"title\":\"x\"}", "{\"title\":1}", "{\"title\":\"a\",\"title\":\"b\",\"description\":\"d\",\"price_eur\":1}", "{\"title\":\"a\\u0000b\",\"description\":\"d\",\"price_eur\":1}", "{\"title\":\"t\",\"description\":\"d\",\"price_eur\":\"1e999\"}" })
        {
            var request = host.Request(HttpMethod.Post, url);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await host.SendAsync(request);
            Assert.True((int)response.StatusCode is >= 400 and < 500, $"{body}: {(int)response.StatusCode}");
            Assert.DoesNotContain("nope", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var utf7 = host.Request(HttpMethod.Post, url);
        utf7.Content = new ByteArrayContent(Encoding.ASCII.GetBytes("{\"title\":\"t\",\"description\":\"d\",\"price_eur\":1}"));
        utf7.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf-7");
        using (var response = await host.SendAsync(utf7))
        {
            Assert.True((int)response.StatusCode is >= 400 and < 500, "utf-7: " + (int)response.StatusCode);
        }

        var bogus = host.Request(HttpMethod.Post, url);
        bogus.Content = new ByteArrayContent(Encoding.ASCII.GetBytes("{\"title\":\"t\"}"));
        bogus.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=bogus-9");
        using (var response = await host.SendAsync(bogus))
        {
            Assert.True((int)response.StatusCode is >= 400 and < 500, "bogus charset: " + (int)response.StatusCode);
        }

        var notJson = host.Request(HttpMethod.Post, url);
        notJson.Content = new StringContent("title=x", Encoding.UTF8, "application/x-www-form-urlencoded");
        using (var response = await host.SendAsync(notJson))
        {
            Assert.True((int)response.StatusCode is >= 400 and < 500, "form body: " + (int)response.StatusCode);
        }

        var big = host.Request(HttpMethod.Post, url);
        big.Content = new StringContent("{\"title\":\"" + new string('a', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");
        using (var response = await host.SendAsync(big))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        var chunked = host.Request(HttpMethod.Post, url);
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"title\":\"" + new string('a', 70 * 1024) + "\"}")));
        chunked.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using (var response = await host.SendAsync(chunked))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        Assert.Empty((await host.CallAsync(HttpMethod.Get, Base(exp))).Body.GetProperty("offers").EnumerateArray());
    }

    [Fact]
    public async Task An_audit_that_cannot_be_written_stops_the_write_with_503_and_stores_nothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var exp = ApprovedExperiment(host);

        host.BreakAuditLedger();
        var (status, body) = await host.CallAsync(HttpMethod.Post, Base(exp) + "/offers", OfferBody());

        Assert.Equal(503, status);
        Assert.DoesNotContain("audit", body.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var store = host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Commercial.CommercialStore>();
        Assert.Empty(store.ListOffers(exp));
    }

    [Fact]
    public async Task The_retention_page_lists_the_commercial_category()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        var (status, body) = await host.CallAsync(HttpMethod.Get, "/v1/assistant/retention");

        Assert.Equal(200, status);
        Assert.Contains("commercial_prospects", body.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("Contatti commerciali", body.GetRawText(), StringComparison.Ordinal);
    }
}
