using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// TASK-045e-a2: the owner-only <c>/v1/assistant/opportunities*</c> routes on an in-process Kestrel host (ephemeral port, temp data root)
/// built exactly like production (real DI container, shipped defaults, real audit ledger and legality floor).
/// </summary>
[Trait("Category", "Slow")]
public sealed class OpportunitiesEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/opportunities";
    private const string Unknown = "opp-ffffffffffff";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-opps-api-" + Guid.NewGuid().ToString("n"));

    public OpportunitiesEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task NonOwner_origin_is_refused_on_every_route()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Originale"));

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body, _) in AllRoutes(id))
            {
                using var response = await host.SendAsync(host.Request(method, path, body, origin: origin));
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} as {origin}: {(int)response.StatusCode}");
            }
        }

        using var missingOrigin = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));
        Assert.Equal(HttpStatusCode.BadRequest, missingOrigin.StatusCode);

        var denied = host.Audit("opportunity.denied");
        Assert.Equal(2 * AllRoutes(id).Length, denied.Count);
        Assert.All(denied, r => Assert.Equal("deny", r.Outcome));
        foreach (var (_, _, _, pattern) in AllRoutes(id))
        {
            Assert.Contains(denied, r => r.Detail == "route=" + pattern);
        }

        Assert.DoesNotContain(JsonSerializer.Serialize(denied), id, StringComparison.Ordinal);

        // Store untouched: still the single original row, unchanged, with its single history row, and no mutation was audited.
        var rows = await GetAsync(host, Route);
        Assert.Equal("Originale", Assert.Single(rows.EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal("candidate", rows[0].GetProperty("status").GetString());
        Assert.Single((await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray());
        Assert.Equal(0, host.Audit("opportunity.rescored").Count + host.Audit("opportunity.status_changed").Count + host.Audit("opportunity.rejected").Count);
        Assert.Single(host.Audit("opportunity.created"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Unauthenticated_requests_get_401_on_every_route_and_nothing_is_created(string? token)
    {
        await using var host = await StartAsync();

        foreach (var (method, path, body, _) in AllRoutes("opp-0123456789ab"))
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path}: {(int)response.StatusCode}");
        }

        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
        Assert.Empty(host.Audit("opportunity."));
    }

    [Fact]
    public async Task Create_returns_score_and_history()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, Valid("Vendere template", cost: 20, revenue: 900, probability: 0.4, hours: 10, days: 30, risk: 0.2, fit: 0.8)));
        var row = await ReadJsonAsync(response);
        var expected = OpportunityScore.Compute(20, 10, 900, 0.4, 30, 0.8, 0.2);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(expected.Score, row.GetProperty("score").GetDouble());
        var breakdown = row.GetProperty("breakdown");
        Assert.Equal(expected.Ratio, breakdown.GetProperty("ratio").GetDouble());
        Assert.Equal(expected.Base, breakdown.GetProperty("base").GetDouble());
        Assert.Equal(expected.TimeFactor, breakdown.GetProperty("time_factor").GetDouble());
        Assert.Equal(expected.FitFactor, breakdown.GetProperty("fit_factor").GetDouble());
        Assert.Equal(expected.RiskFactor, breakdown.GetProperty("risk_factor").GetDouble());
        Assert.Equal(expected.Score, breakdown.GetProperty("score").GetDouble());
        Assert.Equal("candidate", row.GetProperty("status").GetString());
        Assert.False(row.TryGetProperty("rejected_reason", out _)); // the API-wide serializer omits nulls
        Assert.Equal(2, row.GetProperty("evidence").GetArrayLength());
        Assert.Equal(30, row.GetProperty("time_to_first_euro_days").GetInt32());

        var id = row.GetProperty("id").GetString()!;
        var history = (await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray().ToList();
        var created = Assert.Single(history);
        Assert.Equal("created", created.GetProperty("event").GetString());
        Assert.Equal(expected.Score, created.GetProperty("score").GetDouble());
        Assert.Equal("owner", created.GetProperty("actor").GetString());
        Assert.Equal("candidate", created.GetProperty("status").GetString());

        // PATCH is a full replace: rescored, history grows, the status is kept; GET shows the same row.
        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, $"{Route}/{id}", Valid("Vendere template v2", revenue: 100)));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var fetched = await GetAsync(host, $"{Route}/{id}");
        Assert.Equal("Vendere template v2", fetched.GetProperty("title").GetString());
        Assert.Equal(OpportunityScore.Compute(0, 1, 100, 0.5, 30, 0.5, 0.5).Score, fetched.GetProperty("score").GetDouble());
        Assert.Equal(new[] { "created", "rescored" }, (await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray().Select(h => h.GetProperty("event").GetString()).ToArray());
    }

    [Fact]
    public async Task Response_has_no_inputs_json_and_history_has_only_the_public_fields()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Pubblico"));

        var history = await GetAsync(host, $"{Route}/{id}/history");
        var keys = history[0].EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(new[] { "actor", "at", "event", "score", "status" }, keys);
        using var listed = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        Assert.DoesNotContain("inputs", await listed.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{ not json SECRETX", "invalid_body", "SECRETX")]
    [InlineData("[1,2,3]", "invalid_body", "")]
    [InlineData("null", "invalid_body", "")]
    [InlineData("", "invalid_body", "")]
    [InlineData("""{"category":"c","title":"MISSINGSECRET","evidence":["https://a.example.com/x","https://b.example.org/y"],"cost_eur":0,"expected_revenue_90d_eur":1,"probability":0.5,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5}""", "invalid_body", "MISSINGSECRET")]
    [InlineData("""{"category":"c","title":"TYPESECRET","evidence":["https://a.example.com/x","https://b.example.org/y"],"cost_eur":"ten","expected_revenue_90d_eur":1,"probability":0.5,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5,"fit":0.5}""", "invalid_body", "TYPESECRET")]
    [InlineData("""{"category":"c","title":"NULSECRET\u0000x","evidence":["https://a.example.com/x","https://b.example.org/y"],"cost_eur":0,"expected_revenue_90d_eur":1,"probability":0.5,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5,"fit":0.5}""", "invalid_title", "NULSECRET")]
    [InlineData("""{"category":"c","title":"ONEDOMAINSECRET","evidence":["https://only.example.net/a","https://only.example.net/b"],"cost_eur":0,"expected_revenue_90d_eur":1,"probability":0.5,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5,"fit":0.5}""", "insufficient_evidence", "only.example.net")]
    [InlineData("""{"category":"c","title":"Fake reviews FLOORSECRET","evidence":["https://a.example.com/x","https://b.example.org/y"],"cost_eur":0,"expected_revenue_90d_eur":1,"probability":0.5,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5,"fit":0.5}""", "legality_floor", "FLOORSECRET")]
    [InlineData("""{"category":"c","title":"x","evidence":["https://a.example.com/x","https://b.example.org/y"],"cost_eur":0,"expected_revenue_90d_eur":1,"probability":7,"owner_hours":1,"time_to_first_euro_days":1,"risk":0.5,"fit":0.5}""", "invalid_number", "")]
    public async Task Bad_bodies_give_4xx_without_echo(string json, string code, string forbidden)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route, json));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("error").GetString());
        Assert.False(string.IsNullOrEmpty(JsonDocument.Parse(text).RootElement.GetProperty("message").GetString()));
        if (forbidden.Length > 0)
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
        Assert.Empty(host.Audit("opportunity.created"));
    }

    [Fact]
    public async Task Bad_bodies_very_long_title_is_refused_without_echo()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route, JsonSerializer.Serialize(Valid(new string('t', 20_000)))));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_title", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tttttttttt", text, StringComparison.Ordinal);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task Bad_bodies_oversize_declared_and_chunked_are_refused_never_500()
    {
        await using var host = await StartAsync();
        var json = JsonSerializer.Serialize(Valid("x")).TrimEnd('}') + ",\"pad\":\"" + new string('a', 64 * 1024 + 1) + "\"}";

        using var declared = await host.SendAsync(Raw(host, HttpMethod.Post, Route, json));
        var chunked = host.Request(HttpMethod.Post, Route);
        chunked.Content = new UnknownLengthJsonContent(json);
        chunked.Headers.TransferEncodingChunked = true;
        using var chunkedResponse = await host.SendAsync(chunked);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, declared.StatusCode);
        Assert.True(chunkedResponse.StatusCode is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, $"chunked: {(int)chunkedResponse.StatusCode}");
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Theory]
    [InlineData("application/json; charset=utf-7")]
    [InlineData("application/json; charset=bogus")]
    [InlineData("text/plain")]
    public async Task Bad_bodies_wrong_content_type_or_charset_give_400_without_echo(string contentType)
    {
        await using var host = await StartAsync();

        var request = host.Request(HttpMethod.Post, Route);
        request.Content = new StringContent(JsonSerializer.Serialize(Valid("CHARSETSECRET")), Encoding.UTF8);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        using var response = await host.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        // A non-JSON media type is refused up front with 415; a JSON media type with a bad charset stays 400.
        Assert.Equal(contentType == "text/plain" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("CHARSETSECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("utf-7", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bogus", text, StringComparison.Ordinal);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
    }

    [Fact]
    public async Task Odd_text_round_trips_and_a_utf8_bom_body_is_never_a_500()
    {
        await using var host = await StartAsync();
        const string title = "Caffè ☕ 日本語\r\nsecond line";

        var id = await CreateAsync(host, Valid(title));
        Assert.Equal(title, (await GetAsync(host, $"{Route}/{id}")).GetProperty("title").GetString());

        var bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Valid("Con BOM")))).ToArray();
        var request = host.Request(HttpMethod.Post, Route);
        request.Content = new ByteArrayContent(bom);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await host.SendAsync(request);

        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.BadRequest, $"BOM body: {(int)response.StatusCode}");
    }

    [Fact]
    public async Task Status_route_rules()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Da valutare"));

        foreach (var forbidden in new[] { "experimenting", "rejected", "nonsense", "" })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/status", new { status = forbidden }));
            var body = await ReadJsonAsync(response);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_status", body.GetProperty("error").GetString());
        }

        using var missing = await host.SendAsync(Raw(host, HttpMethod.Post, $"{Route}/{id}/status", "{}"));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("candidate", (await GetAsync(host, $"{Route}/{id}")).GetProperty("status").GetString());
        Assert.Single((await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray());

        using var ok = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/status", new { status = "shortlisted" }));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("shortlisted", (await ReadJsonAsync(ok)).GetProperty("status").GetString());
        var history = (await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("status_changed", history[1].GetProperty("event").GetString());
        Assert.Equal("shortlisted", history[1].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Analysis_with_the_capability_off_is_403_and_audited()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Da analizzare"));

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/analysis"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("capability_disabled", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Single(host.Audit("opportunity.analysis_denied"));
        Assert.Empty((await GetAsync(host, $"{Route}/{id}/analyses")).EnumerateArray());
    }

    [Fact]
    public async Task Analysis_during_an_emergency_stop_is_409_audited_and_never_reaches_the_model()
    {
        var model = new CollectModel();
        await using var host = await StartAsync(services => services.AddSingleton<IOpportunityAnalysisModel>(model));
        var id = await CreateAsync(host, Valid("Da analizzare"));
        using var on = await host.SendAsync(host.Request(HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = true }));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop>().Engage();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/analysis"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("emergency_stop", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, model.Runs);
        Assert.Contains(host.Audit("opportunity.analysis_denied"), r => r.Reason == "emergency_stop");
    }

    private async Task<(OppHost Host, CollectModel Model, string Id)> ParkedAsync()
    {
        var model = new CollectModel();
        var host = await StartAsync(services => services.AddSingleton<IOpportunityAnalysisModel>(model));
        var id = await CreateAsync(host, Valid("Da analizzare"));
        using var on = await host.SendAsync(host.Request(HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = true }));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        using var parked = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/analysis"));
        Assert.Equal(HttpStatusCode.Accepted, parked.StatusCode);
        return (host, model, id);
    }

    [Fact]
    public async Task Collect_answers_202_then_201_and_404_for_a_closed_or_unknown_request()
    {
        var (host, model, id) = await ParkedAsync();
        await using var _ = host;
        var path = $"{Route}/{id}/analysis/appr-1/collect";

        using var undecided = await host.SendAsync(host.Request(HttpMethod.Post, path));
        Assert.Equal(HttpStatusCode.Accepted, undecided.StatusCode);
        model.Poll = new AnalysisPoll(AnalysisPollState.Settled, new AnalysisModelResult("Analisi pagata.", "run-w", "ok"));
        using var stored = await host.SendAsync(host.Request(HttpMethod.Post, path));
        Assert.Equal(HttpStatusCode.Created, stored.StatusCode);
        using var again = await host.SendAsync(host.Request(HttpMethod.Post, path));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        using var unknown = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/analysis/appr-zzz/collect"));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Collect_with_the_capability_revoked_is_403_and_the_approval_is_denied()
    {
        var (host, model, id) = await ParkedAsync();
        await using var _ = host;
        host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.ICapabilityApprovalStore>().RevokeAll(OpportunityAnalysisService.CapabilityName, "owner");

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/analysis/appr-1/collect"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("appr-1", model.Denied);
        Assert.Contains(host.Audit("opportunity.analysis_denied"), r => r.Reason == "revoked_before_collect");
    }

    [Fact]
    public async Task Switching_off_through_the_route_denies_the_parked_approval()
    {
        var (host, model, _) = await ParkedAsync();
        await using var _ = host;

        using var off = await host.SendAsync(host.Request(HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = false }));

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Contains("appr-1", model.Denied);
    }

    private sealed class CollectModel : IOpportunityAnalysisModel
    {
        public AnalysisPoll Poll { get; set; } = new(AnalysisPollState.Pending, null);

        public List<string> Denied { get; } = [];

        public int Runs { get; private set; }

        public Task<AnalysisModelResult> RunAsync(TaskPackage package, string correlationId, CancellationToken ct)
        {
            Runs++;
            return Task.FromResult(new AnalysisModelResult(null, "run-w", "approval_required", "appr-1"));
        }

        AnalysisPoll IOpportunityAnalysisModel.Poll(string approvalId) => Poll;

        public bool DenyThrows { get; set; }

        public bool Deny(string approvalId)
        {
            if (DenyThrows)
            {
                throw new InvalidOperationException("deny failed");
            }

            Denied.Add(approvalId);
            return true;
        }

        public IReadOnlyList<string> DenyOrphans(IReadOnlyCollection<string> parked) => [];
    }

    [Fact]
    public async Task Switching_off_with_a_failed_deny_is_not_a_200_and_a_second_switch_off_retries_it()
    {
        var (host, model, _) = await ParkedAsync();
        await using var _ = host;
        model.DenyThrows = true;

        using var failed = await host.SendAsync(host.Request(HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = false }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal("deny_failed", (await ReadJsonAsync(failed)).GetProperty("error").GetString());
        Assert.DoesNotContain("appr-1", model.Denied);
        model.DenyThrows = false;

        using var retried = await host.SendAsync(host.Request(HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = false }));

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Contains("appr-1", model.Denied);
    }

    [Fact]
    public async Task Reject_route()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Da scartare"));
        var other = await CreateAsync(host, Valid("Da tenere"));

        using var rejected = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/reject", new { reason = "troppo rischiosa" }));

        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Equal("rejected", (await ReadJsonAsync(rejected)).GetProperty("status").GetString());
        Assert.Equal(other, Assert.Single((await GetAsync(host, Route)).EnumerateArray()).GetProperty("id").GetString());
        var onlyRejected = await GetAsync(host, Route + "?status=rejected");
        Assert.Equal(id, Assert.Single(onlyRejected.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("troppo rischiosa", onlyRejected[0].GetProperty("rejected_reason").GetString());

        // An empty body rejects without a reason; an invalid reason is a 400 and changes nothing.
        using var bare = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{other}/reject"));
        Assert.Equal(HttpStatusCode.OK, bare.StatusCode);
        Assert.False((await ReadJsonAsync(bare)).TryGetProperty("rejected_reason", out _));
        var third = await CreateAsync(host, Valid("Terza"));
        using var badReason = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{third}/reject", new { reason = new string('r', 501) }));
        Assert.Equal(HttpStatusCode.BadRequest, badReason.StatusCode);
        Assert.Equal("candidate", (await GetAsync(host, $"{Route}/{third}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Query_filter_limit_cap_and_invalid_values()
    {
        await using var host = await StartAsync();
        for (var i = 0; i < 3; i++)
        {
            await CreateAsync(host, Valid("Idea " + i, revenue: 100 + i));
        }

        Assert.Equal(2, (await GetAsync(host, Route + "?limit=2")).GetArrayLength());
        Assert.Equal(3, (await GetAsync(host, Route + "?limit=100000")).GetArrayLength());
        Assert.Equal(3, (await GetAsync(host, Route)).GetArrayLength());
        Assert.Equal(0, (await GetAsync(host, Route + "?status=shortlisted")).GetArrayLength());
        foreach (var bad in new[] { "?limit=0", "?limit=-1", "?limit=abc", "?limit=1.5", "?limit=99999999999", "?status=nonsense", "?status=%00" })
        {
            using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route + bad));
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{bad}: {(int)response.StatusCode}");
            Assert.Contains("invalid_query", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nonsense", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Unknown_id_is_404()
    {
        await using var host = await StartAsync();

        foreach (var (method, path, body, _) in AllRoutes(Unknown).Where(r => r.Path.Contains(Unknown, StringComparison.Ordinal)))
        {
            using var response = await host.SendAsync(host.Request(method, path, body));
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {(int)response.StatusCode}");
            Assert.Contains("\"not_found\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain(Unknown, text, StringComparison.Ordinal);
        }

        using var traversal = await host.SendAsync(host.Request(HttpMethod.Get, $"{Route}/..%2F..%2Fetc"));
        Assert.Equal(HttpStatusCode.NotFound, traversal.StatusCode);
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
        Assert.Empty(host.Audit("opportunity.created"));
    }

    [Fact]
    public async Task Production_wiring_registers_the_analysis_startup_sweep()
    {
        await using var host = await StartAsync();

        Assert.Contains(host.Services.GetServices<IHostedService>(), s => s is OpportunityAnalysisStartupSweep);
        Assert.Contains(host.Services.GetServices<IHostedService>(), s => s is OpportunityAnalysisStopSweep);
    }

    [Fact]
    public async Task Production_wiring_applies_legality_floor()
    {
        await using var host = await StartAsync();

        var service = host.Services.GetRequiredService<OpportunityService>();
        Assert.Contains(host.Services.GetServices<IOpportunityRuleCheck>(), c => c is OpportunityLegalityFloor);
        Assert.Throws<OpportunityValidationException>(() => service.Create(new OpportunityInput("c", "phishing kit", ["https://a.example.com/x", "https://b.example.org/y"], 0, 1, 0.5, 1, 1, 0.5, 0.5)));

        using var refused = await host.SendAsync(host.Request(HttpMethod.Post, Route, Valid("Vendita di recensioni false su Amazon")));
        var body = await ReadJsonAsync(refused);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("legality_floor", body.GetProperty("error").GetString());
        Assert.Equal(0, (await GetAsync(host, Route)).GetArrayLength());
        Assert.NotEmpty(host.Audit("opportunity.refused"));
    }

    [Fact]
    public async Task Concurrent_status_calls()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Concorrente"));

        var calls = Enumerable.Range(0, 2).Select(i => host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/status", new { status = i == 0 ? "shortlisted" : "candidate" }))).ToArray();
        var responses = await Task.WhenAll(calls);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(2, host.Audit("opportunity.status_changed").Count);
        Assert.Equal(3, (await GetAsync(host, $"{Route}/{id}/history")).GetArrayLength());
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [Fact]
    public async Task Audit_failure_fails_closed()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("Esistente"));
        host.BreakAuditLedger();

        using var create = await host.SendAsync(host.Request(HttpMethod.Post, Route, Valid("Mai salvata")));
        using var status = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/status", new { status = "shortlisted" }));
        var text = await create.Content.ReadAsStringAsync();

        Assert.False(create.IsSuccessStatusCode, $"create: {(int)create.StatusCode}");
        Assert.False(status.IsSuccessStatusCode, $"status: {(int)status.StatusCode}");
        Assert.DoesNotContain("Mai salvata", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        var rows = await GetAsync(host, Route);
        Assert.Equal(id, Assert.Single(rows.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("candidate", rows[0].GetProperty("status").GetString());
        Assert.Single((await GetAsync(host, $"{Route}/{id}/history")).EnumerateArray());
    }

    [Fact]
    public async Task Audit_carries_no_free_text()
    {
        await using var host = await StartAsync();
        var id = await CreateAsync(host, Valid("TITOLO-SEGRETO-7731"));
        using var rejected = await host.SendAsync(host.Request(HttpMethod.Post, $"{Route}/{id}/reject", new { reason = "MOTIVO-SEGRETO-5518" }));
        using var denied = await host.SendAsync(Raw(host, HttpMethod.Post, Route, JsonSerializer.Serialize(Valid("TITOLO-SEGRETO-8800")), origin: "untrusted_content"));
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var serialized = JsonSerializer.Serialize(host.Audit("opportunity."));

        Assert.DoesNotContain("SEGRETO", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("example.com", serialized, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ helpers

    private static (HttpMethod Method, string Path, object? Body, string Pattern)[] AllRoutes(string id) =>
    [
        (HttpMethod.Get, Route, null, "GET /opportunities"),
        (HttpMethod.Get, $"{Route}/{id}", null, "GET /opportunities/{id}"),
        (HttpMethod.Get, $"{Route}/{id}/history", null, "GET /opportunities/{id}/history"),
        (HttpMethod.Post, Route, Valid("Intruso"), "POST /opportunities"),
        (HttpMethod.Patch, $"{Route}/{id}", Valid("Manomesso"), "PATCH /opportunities/{id}"),
        (HttpMethod.Post, $"{Route}/{id}/status", new { status = "shortlisted" }, "POST /opportunities/{id}/status"),
        (HttpMethod.Post, $"{Route}/{id}/reject", new { reason = "intruso" }, "POST /opportunities/{id}/reject"),
        (HttpMethod.Post, $"{Route}/{id}/analysis", null, "POST /opportunities/{id}/analysis"),
        (HttpMethod.Post, $"{Route}/{id}/analysis/appr-x/collect", null, "POST /opportunities/{id}/analysis/{approvalId}/collect"),
        (HttpMethod.Get, $"{Route}/{id}/analyses", null, "GET /opportunities/{id}/analyses"),
        (HttpMethod.Put, $"{Route}/analysis-switch", new { enabled = true }, "PUT /opportunities/analysis-switch"),
    ];

    private static object Valid(string title, double cost = 0, double revenue = 500, double probability = 0.5, double hours = 1, int days = 30, double risk = 0.5, double fit = 0.5) => new
    {
        category = "digital_products",
        title,
        evidence = new[] { "https://a.example.com/x", "https://b.example.org/y" },
        cost_eur = cost,
        expected_revenue_90d_eur = revenue,
        probability,
        owner_hours = hours,
        time_to_first_euro_days = days,
        risk,
        fit,
    };

    private static async Task<string> CreateAsync(OppHost host, object body)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route, body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> GetAsync(OppHost host, string path)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static HttpRequestMessage Raw(OppHost host, HttpMethod method, string path, string json, string? origin = "owner_command")
    {
        var request = host.Request(method, path, origin: origin);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<OppHost> StartAsync(Action<IServiceCollection>? configure = null)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: configure);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new OppHost(app, new Uri(address), token);
    }

    /// <summary>A JSON body that reports no length, so HttpClient sends it chunked without a Content-Length.</summary>
    private sealed class UnknownLengthJsonContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UnknownLengthJsonContent(string json)
        {
            _bytes = Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            for (var offset = 0; offset < _bytes.Length; offset += 8192)
            {
                await stream.WriteAsync(_bytes.AsMemory(offset, Math.Min(8192, _bytes.Length - offset)));
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class OppHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public OppHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IServiceProvider Services => _app.Services;

        /// <summary>Audit records whose action starts with <paramref name="prefix"/> (never a raw count: the ledger also holds periodic records).</summary>
        public IReadOnlyList<AuditRecord> Audit(string prefix) =>
            _app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        /// <summary>Replaces the audit file with a directory, so that every later append fails.</summary>
        public void BreakAuditLedger()
        {
            var auditLog = _app.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
            TestDirectories.ReplaceFileWithDirectory(auditLog);
        }

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
