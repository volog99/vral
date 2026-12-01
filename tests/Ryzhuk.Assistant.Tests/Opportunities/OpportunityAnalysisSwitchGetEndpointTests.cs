using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// OPPUI1: the read-only <c>GET /v1/assistant/opportunities/analysis-switch</c> on an in-process Kestrel host built like production
/// (real DI container, shipped defaults, real audit ledger). The literal segment must never reach the <c>{id}</c> route.
/// </summary>
[Trait("Category", "Slow")]
public sealed class OpportunityAnalysisSwitchGetEndpointTests : IDisposable
{
    private const string Switch = "/v1/assistant/opportunities/analysis-switch";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-opp-switch-" + Guid.NewGuid().ToString("n"));

    public OpportunityAnalysisSwitchGetEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task Default_is_off_and_follows_the_switch()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        Assert.False(await EnabledAsync(app, token));
        await PutAsync(app, token, true);
        Assert.True(await EnabledAsync(app, token));
        await PutAsync(app, token, false);
        Assert.False(await EnabledAsync(app, token));
    }

    [Fact]
    public async Task Literal_segment_is_not_routed_as_an_id()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        using var response = await SendAsync(app, Get(Switch, token));
        var body = await response.Content.ReadAsStringAsync();

        // The {id} route would answer 404 {"error":"not_found"} for an unknown id.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("not_found", body, StringComparison.Ordinal);
        Assert.Equal("{\"enabled\":false}", body);
    }

    [Fact]
    public async Task Wrong_auth_is_401_without_a_token_in_the_body()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        foreach (var bearer in new string?[] { null, "wrong-" + Guid.NewGuid().ToString("n") })
        {
            using var response = await SendAsync(app, Get(Switch, bearer));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(token, body, StringComparison.Ordinal);
            Assert.DoesNotContain("enabled", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Wrong_origin_is_refused_and_audited_state_unchanged()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var response = await SendAsync(app, Get(Switch, token, origin));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.DoesNotContain("enabled", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var denied = Audit(app, "opportunity.denied");
        Assert.Contains(denied, r => r.Detail == "route=GET /opportunities/analysis-switch" && r.Outcome == "deny");
        Assert.Empty(Audit(app, "capability.opportunity_analysis."));
        Assert.False(await EnabledAsync(app, token));
    }

    [Fact]
    public async Task Query_and_encoding_abuse_is_ignored()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        foreach (var query in new[] { "?enabled=true", "?enabled=%00true", "?x=%00%01%7F", "?q=" + new string('a', 4000) })
        {
            using var response = await SendAsync(app, Get(Switch + query, token));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("{\"enabled\":false}", await response.Content.ReadAsStringAsync());
        }

        Assert.Empty(Audit(app, "capability.opportunity_analysis."));
        Assert.False(await EnabledAsync(app, token));
    }

    [Fact]
    public async Task Replay_gives_the_same_answer_without_side_effect()
    {
        await using var app = await StartAsync();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        await PutAsync(app, token, true);
        var switchRecords = Audit(app, "capability.opportunity_analysis.").Count;

        Assert.True(await EnabledAsync(app, token));
        Assert.True(await EnabledAsync(app, token));
        Assert.Equal(switchRecords, Audit(app, "capability.opportunity_analysis.").Count);
    }

    private async Task<Microsoft.AspNetCore.Builder.WebApplication> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        return app;
    }

    private static IReadOnlyList<AuditRecord> Audit(Microsoft.AspNetCore.Builder.WebApplication app, string prefix) =>
        app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    private static async Task<bool> EnabledAsync(Microsoft.AspNetCore.Builder.WebApplication app, string token)
    {
        using var response = await SendAsync(app, Get(Switch, token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("enabled").GetBoolean();
    }

    private static async Task PutAsync(Microsoft.AspNetCore.Builder.WebApplication app, string token, bool enabled)
    {
        var request = Get(Switch, token);
        request.Method = HttpMethod.Put;
        request.Content = new StringContent(JsonSerializer.Serialize(new { enabled }), Encoding.UTF8, "application/json");
        using var response = await SendAsync(app, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage Get(string path, string? token, string origin = "owner_command")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private static async Task<HttpResponseMessage> SendAsync(Microsoft.AspNetCore.Builder.WebApplication app, HttpRequestMessage request)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using (request)
        {
            return await client.SendAsync(request, cts.Token);
        }
    }
}
