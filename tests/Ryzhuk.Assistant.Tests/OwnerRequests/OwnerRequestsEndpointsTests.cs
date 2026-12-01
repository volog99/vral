using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRequests;

/// <summary>TASK-047a2: <c>/v1/assistant/owner-requests*</c> on an in-process Kestrel host built like production (real memory store and mission service).</summary>
[Trait("Category", "Slow")]
public sealed class OwnerRequestsEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/owner-requests";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-owner-requests-api-" + Guid.NewGuid().ToString("n"));

    public OwnerRequestsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static object Ask(string what = "Serve un account", string kind = "access", string? evidence = null, double cost = 0) => new
    {
        kind,
        what,
        why = "Per l'esperimento",
        steps = new[] { "Apri il sito" },
        cost_eur = cost,
        expected_benefit = "Primi incassi",
        deadline = DateTimeOffset.UtcNow.AddDays(2),
        fallback = "Si usa l'alternativa gratuita",
        evidence,
    };

    [Fact]
    public async Task Origins_and_auth_gate_every_route_and_nothing_changes()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Ask(), "self_initiative");
        var id = created.GetProperty("id").GetString();
        var routes = new (HttpMethod Method, string Path, object? Body, bool AssistantAllowed)[]
        {
            (HttpMethod.Get, Route, null, false),
            (HttpMethod.Get, $"{Route}/{id}", null, false),
            (HttpMethod.Get, $"{Route}/{id}/history", null, false),
            (HttpMethod.Post, Route, Ask("Altro"), true),
            (HttpMethod.Post, $"{Route}/{id}/answer", new { answer = "yes" }, false),
            (HttpMethod.Post, $"{Route}/{id}/done", null, false),
        };

        var expectedDenied = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body, assistantAllowed) in routes)
            {
                if (origin == "self_initiative" && assistantAllowed)
                {
                    continue;
                }

                var (status, _) = await host.CallAsync(method, path, body, origin);
                Assert.True(status == 403, $"{method} {path} as {origin}: {status}");
                expectedDenied++;
            }
        }

        foreach (var (method, path, body, _) in routes)
        {
            using var none = await host.SendAsync(host.Request(method, path, body, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        }

        Assert.Equal(expectedDenied, host.Audit("owner_request.denied").Count);
        Assert.Equal(0, host.Audit("owner_request.answered").Count + host.Audit("owner_request.done").Count);
        Assert.Equal("open", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}")).Body.GetProperty("status").GetString());
        Assert.Equal(1, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
    }

    [Fact]
    public async Task One_tap_answer_is_saved_in_the_working_memory_and_replay_is_409()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (status, created) = await host.CallAsync(HttpMethod.Post, Route, Ask(evidence: "prima volta"), "self_initiative");
        Assert.Equal(201, status);
        Assert.Equal("assistant", created.GetProperty("created_by").GetString());
        var id = created.GetProperty("id").GetString();

        var (answerStatus, answered) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/answer", new { answer = "partial", note = "solo meta" });
        Assert.Equal(200, answerStatus);
        Assert.Equal("partial", answered.GetProperty("status").GetString());
        Assert.True(answered.GetProperty("budget_zero").GetBoolean());

        var decisions = host.Services.GetRequiredService<MemoryStore>().List("decision");
        var item = Assert.Single(decisions);
        Assert.Contains(id!, item.Text, StringComparison.Ordinal);
        Assert.True(MemoryTrust.IsUntrusted(item.Source));

        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/answer", new { answer = "yes" })).Status);
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/done")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/answer", new { answer = "maybe" })).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Route}/req-ffffffffffff/answer", new { answer = "yes" })).Status);
        Assert.Single(host.Audit("owner_request.answered"));

        // Asked again without new evidence: 409; with new evidence: 201.
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, Route, Ask(evidence: "prima volta"), "self_initiative")).Status);
        Assert.Equal(201, (await host.CallAsync(HttpMethod.Post, Route, Ask(evidence: "novita"), "self_initiative")).Status);
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, Route, Ask(evidence: "altra"), "self_initiative")).Status);
    }

    [Fact]
    public async Task Blocker_for_an_unknown_mission_is_refused_with_nothing_stored()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var body = new
        {
            kind = "human_action",
            what = "Risolvi il captcha",
            why = "Blocca la registrazione",
            steps = new[] { "Apri la pagina", "Risolvi il captcha" },
            cost_eur = 0,
            expected_benefit = "Procede la missione",
            fallback = "Si salta la piattaforma",
            blocker = "captcha",
            mission_id = "mission-doesnotexist",
        };
        var (status, error) = await host.CallAsync(HttpMethod.Post, Route, body, "self_initiative");
        Assert.Equal(400, status);
        Assert.Equal("invalid_mission", error.GetProperty("error").GetString());
        Assert.DoesNotContain("captcha", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
    }

    [Fact]
    public async Task Malformed_oversize_and_wrong_content_are_400_or_413()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        foreach (var body in new[] { "{nope", "[]", "{\"kind\":\"access\"}", "{\"kind\":5,\"what\":\"x\",\"why\":\"y\",\"cost_eur\":0,\"expected_benefit\":\"b\",\"fallback\":\"f\"}", "{\"kind\":\"bogus\",\"what\":\"x\",\"why\":\"y\",\"cost_eur\":0,\"expected_benefit\":\"b\",\"fallback\":\"f\"}" })
        {
            var request = host.Request(HttpMethod.Post, Route);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain("nope", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var big = host.Request(HttpMethod.Post, Route);
        big.Content = new StringContent("{\"kind\":\"access\",\"what\":\"" + new string('a', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");
        using (var response = await host.SendAsync(big))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        var chunked = host.Request(HttpMethod.Post, Route);
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"what\":\"" + new string('a', 70 * 1024) + "\"}")));
        chunked.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using (var response = await host.SendAsync(chunked))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        Assert.Equal(0, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
    }

    [Fact]
    public async Task Failing_audit_is_503_and_the_request_stays_open()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Ask(), "self_initiative");
        var id = created.GetProperty("id").GetString();
        host.BreakAuditLedger();

        Assert.Equal(503, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/answer", new { answer = "yes" })).Status);
        Assert.Equal(503, (await host.CallAsync(HttpMethod.Post, Route, Ask("Altra"), "self_initiative")).Status);

        Assert.Equal("open", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}")).Body.GetProperty("status").GetString());
        Assert.Equal(1, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
        Assert.Empty(host.Services.GetRequiredService<MemoryStore>().List("decision"));
    }
}
