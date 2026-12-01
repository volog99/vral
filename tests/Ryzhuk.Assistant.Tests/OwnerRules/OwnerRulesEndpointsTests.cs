using System.Net;
using System.Text;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>TASK-047a1: <c>/v1/assistant/owner-rules*</c> on an in-process Kestrel host built like production.</summary>
[Trait("Category", "Slow")]
public sealed class OwnerRulesEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/owner-rules";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-owner-rules-api-" + Guid.NewGuid().ToString("n"));

    public OwnerRulesEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static object Rule(string scope = "action:spend", string effect = "allow", double? max = null) => new { text = "Regola di prova", scope, effect, max_amount_eur = max };

    [Fact]
    public async Task Non_owner_origins_are_refused_on_every_write_and_read_route_and_nothing_changes()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Rule());
        var id = created.GetProperty("id").GetString();

        var routes = new (HttpMethod Method, string Path, object? Body, string Pattern)[]
        {
            (HttpMethod.Get, Route, null, "GET /owner-rules"),
            (HttpMethod.Get, $"{Route}/{id}", null, "GET /owner-rules/{id}"),
            (HttpMethod.Get, $"{Route}/{id}/history", null, "GET /owner-rules/{id}/history"),
            (HttpMethod.Post, Route, Rule(), "POST /owner-rules"),
            (HttpMethod.Post, $"{Route}/proposals", Rule(), "POST /owner-rules/proposals"),
            (HttpMethod.Patch, $"{Route}/{id}", Rule(effect: "deny"), "PATCH /owner-rules/{id}"),
            (HttpMethod.Post, $"{Route}/{id}/activate", null, "POST /owner-rules/{id}/activate"),
            (HttpMethod.Post, $"{Route}/{id}/revoke", null, "POST /owner-rules/{id}/revoke"),
        };

        var expectedDenied = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body, _) in routes)
            {
                var proposalByAssistant = origin == "self_initiative" && path.EndsWith("/proposals", StringComparison.Ordinal);
                if (proposalByAssistant)
                {
                    continue;
                }

                var (status, _) = await host.CallAsync(method, path, body, origin);
                Assert.True(status == 403, $"{method} {path} as {origin}: {status}");
                expectedDenied++;
            }
        }

        var denied = host.Audit("owner_rule.denied");
        Assert.Equal(expectedDenied, denied.Count);
        Assert.All(denied, r => Assert.Equal("deny", r.Outcome));
        Assert.DoesNotContain(denied, r => r.Detail.Contains(id!, StringComparison.Ordinal));
        Assert.Equal(0, host.Audit("owner_rule.amended").Count + host.Audit("owner_rule.activated").Count + host.Audit("owner_rule.revoked").Count);

        var (_, rows) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Equal("proposed", Assert.Single(rows.EnumerateArray()).GetProperty("status").GetString());
        var (_, history) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/history");
        Assert.Single(history.EnumerateArray());

        using var noOrigin = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));
        Assert.Equal(HttpStatusCode.BadRequest, noOrigin.StatusCode);
    }

    [Fact]
    public async Task Missing_or_wrong_bearer_is_401()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        foreach (var (method, path) in new[] { (HttpMethod.Get, Route), (HttpMethod.Post, Route), (HttpMethod.Post, $"{Route}/proposals"), (HttpMethod.Post, $"{Route}/R-001/activate") })
        {
            using var none = await host.SendAsync(host.Request(method, path, Rule(), bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            using var wrong = host.Request(method, path, Rule());
            wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "wrong-" + Guid.NewGuid().ToString("n"));
            using var response = await host.SendAsync(wrong);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(host.Audit("owner_rule."));
    }

    [Fact]
    public async Task Assistant_proposal_is_stored_proposed_and_the_assistant_cannot_confirm_it()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (status, body) = await host.CallAsync(HttpMethod.Post, $"{Route}/proposals", Rule("action:publish", "allow"), "self_initiative");
        Assert.Equal(201, status);
        Assert.Equal("proposed", body.GetProperty("status").GetString());
        Assert.Equal("assistant", body.GetProperty("proposed_by").GetString());
        var id = body.GetProperty("id").GetString();

        Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/activate", null, "self_initiative")).Status);
        Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, Route, Rule(), "self_initiative")).Status);
        Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, $"{Route}/proposals", Rule(), "untrusted_content")).Status);

        var (_, after) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}");
        Assert.Equal("proposed", after.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Owner_flow_create_activate_amend_revoke_with_audit_and_history()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (status, created) = await host.CallAsync(HttpMethod.Post, Route, Rule(max: 25));
        Assert.Equal(201, status);
        var id = created.GetProperty("id").GetString();
        Assert.Equal("R-001", id);

        var (activateStatus, active) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/activate");
        Assert.Equal(200, activateStatus);
        Assert.Equal("active", active.GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/activate")).Status);

        var (_, amended) = await host.CallAsync(HttpMethod.Patch, $"{Route}/{id}", Rule("action:spend", "ask"));
        Assert.Equal("proposed", amended.GetProperty("status").GetString());

        var (revokeStatus, revoked) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/revoke");
        Assert.Equal(200, revokeStatus);
        Assert.Equal("revoked", revoked.GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/revoke")).Status);

        var (_, history) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/history");
        Assert.Equal(["proposed", "activated", "amended", "revoked"], history.EnumerateArray().Select(h => h.GetProperty("event").GetString()!).ToArray());
        Assert.Equal(4, host.Audit("owner_rule.").Count);

        var (_, revokedList) = await host.CallAsync(HttpMethod.Get, Route + "?status=revoked");
        Assert.Single(revokedList.EnumerateArray());
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Get, Route + "?status=bogus")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Get, $"{Route}/R-999")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Route}/R-999/activate")).Status);
    }

    [Fact]
    public async Task Malformed_oversize_and_wrong_content_are_400_or_413_and_store_nothing()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        foreach (var body in new[] { "{not json", "[]", "{\"text\":\"x\"}", "{\"text\":1,\"scope\":\"scoring\",\"effect\":\"ask\"}", "{\"text\":\"x\",\"scope\":\"nope\",\"effect\":\"ask\"}", "{\"text\":\"x\",\"scope\":\"scoring\",\"effect\":\"deny\",\"max_amount_eur\":5}" })
        {
            var request = host.Request(HttpMethod.Post, Route);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain("not json", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var wrongType = host.Request(HttpMethod.Post, Route);
        wrongType.Content = new StringContent("{}", Encoding.UTF8, "text/plain");
        using (var response = await host.SendAsync(wrongType))
        {
            // A non-JSON media type is refused up front with 415 by the /v1/assistant group filter; malformed JSON stays 400.
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        }

        var big = host.Request(HttpMethod.Post, Route);
        big.Content = new StringContent("{\"text\":\"" + new string('a', 70 * 1024) + "\",\"scope\":\"scoring\",\"effect\":\"ask\"}", Encoding.UTF8, "application/json");
        using (var response = await host.SendAsync(big))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        var chunked = host.Request(HttpMethod.Post, Route);
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"text\":\"" + new string('a', 70 * 1024) + "\",\"scope\":\"scoring\",\"effect\":\"ask\"}")));
        chunked.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using (var response = await host.SendAsync(chunked))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        var (_, rows) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Empty(rows.EnumerateArray());
    }

    [Fact]
    public async Task Failing_audit_is_503_and_nothing_is_stored()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Rule());
        var id = created.GetProperty("id").GetString();
        host.BreakAuditLedger();

        Assert.Equal(503, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/activate")).Status);
        Assert.Equal(503, (await host.CallAsync(HttpMethod.Post, Route, Rule())).Status);

        var (_, after) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}");
        Assert.Equal("proposed", after.GetProperty("status").GetString());
        var (_, rows) = await host.CallAsync(HttpMethod.Get, Route);
        Assert.Single(rows.EnumerateArray());
    }
}
