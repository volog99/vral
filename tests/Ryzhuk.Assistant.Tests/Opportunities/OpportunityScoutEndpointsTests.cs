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
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>
/// TASK-045e-b2: <c>POST /opportunities/scout</c> and <c>GET /opportunities/scout/status</c> on an in-process Kestrel host built like
/// production (shipped defaults, real runner, real ledger). Where a search provider is needed only that service is replaced by one that
/// never answers, so no run leaves the machine.
/// </summary>
[Trait("Category", "Slow")]
public sealed class OpportunityScoutEndpointsTests : IDisposable
{
    private const string Post = "/v1/assistant/opportunities/scout";
    private const string Status = "/v1/assistant/opportunities/scout/status";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-scout-api-" + Guid.NewGuid().ToString("n"));

    public OpportunityScoutEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task NonOwner_origin_is_refused_on_both_routes_before_any_work()
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path) in new[] { (HttpMethod.Post, Post), (HttpMethod.Get, Status) })
            {
                using var response = await host.SendAsync(host.Request(method, path, origin: origin));
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} as {origin}: {(int)response.StatusCode}");
            }
        }

        var denied = host.Audit("opportunity.denied");
        Assert.Equal(4, denied.Count);
        Assert.Contains(denied, r => r.Detail == "route=POST /opportunities/scout");
        Assert.Contains(denied, r => r.Detail == "route=GET /opportunities/scout/status");
        Assert.Empty(host.Audit("opportunity.scout_batch"));
        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Unauthenticated_requests_get_401(string? token)
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);

        foreach (var (method, path) in new[] { (HttpMethod.Post, Post), (HttpMethod.Get, Status) })
        {
            using var request = host.Request(method, path, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());
    }

    [Fact]
    public async Task Owner_post_starts_a_batch_and_status_lists_it()
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Post));
        var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.StartsWith("batch-", body.GetProperty("batch_id").GetString(), StringComparison.Ordinal);
        var started = body.GetProperty("started").EnumerateArray().ToList();
        Assert.Equal(["service", "digital_product", "content", "bounty"], started.Select(s => s.GetProperty("category").GetString()));
        Assert.All(started, s => Assert.StartsWith("res_", s.GetProperty("run_id").GetString(), StringComparison.Ordinal));
        Assert.Equal(0, body.GetProperty("skipped").GetArrayLength());
        AssertNoQuestionText(await response.Content.ReadAsStringAsync());

        using var status = await host.SendAsync(host.Request(HttpMethod.Get, Status));
        var state = await ReadAsync(status);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.True(state.GetProperty("research_web_enabled").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, state.GetProperty("last_batch_at").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, state.GetProperty("next_due_at").ValueKind);
        var pending = state.GetProperty("pending").EnumerateArray().ToList();
        Assert.Equal(4, pending.Count);
        Assert.All(pending, p =>
        {
            Assert.NotNull(p.GetProperty("category").GetString());
            Assert.NotNull(p.GetProperty("run_id").GetString());
            Assert.NotNull(p.GetProperty("created_at").GetString());
        });
        AssertNoQuestionText(await status.Content.ReadAsStringAsync());
        Assert.Single(host.Audit("opportunity.scout_batch"), r => r.Outcome == "ok");
    }

    [Fact]
    public async Task Post_with_web_off_is_409_capability_disabled_and_starts_nothing()
    {
        await using var host = await StartAsync(withProvider: true, webOn: false);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Post, json: new { }));
        var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("capability_disabled", body.GetProperty("error").GetString());
        AssertNoQuestionText(await response.Content.ReadAsStringAsync());
        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());

        using var status = await host.SendAsync(host.Request(HttpMethod.Get, Status));
        var state = await ReadAsync(status);
        Assert.False(state.GetProperty("research_web_enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("next_due_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("last_batch_at").ValueKind);
        Assert.Equal(0, state.GetProperty("pending").GetArrayLength());
    }

    [Fact]
    public async Task Second_post_while_pending_is_409_scout_busy()
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);
        using var first = await host.SendAsync(host.Request(HttpMethod.Post, Post));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        using var second = await host.SendAsync(host.Request(HttpMethod.Post, Post));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("scout_busy", (await ReadAsync(second)).GetProperty("error").GetString());
        Assert.Equal(4, host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs().Count);
    }

    [Fact]
    public async Task Search_provider_not_configured_is_409()
    {
        await using var host = await StartAsync(withProvider: false, webOn: true);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Post));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("search_provider_not_configured", (await ReadAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Broken_audit_is_503_never_500_and_leaves_nothing_pending()
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);
        host.BreakAuditLedger();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Post));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());
    }

    [Theory]
    [InlineData("{not json", "application/json")]
    [InlineData("{}", "text/plain")]
    [InlineData("{}", "application/json; charset=utf-7")]
    public async Task Malformed_body_is_400_and_starts_nothing(string json, string contentType)
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);
        using var request = host.Request(HttpMethod.Post, Post);
        request.Content = new StringContent(json, Encoding.UTF8);
        request.Content.Headers.Remove("Content-Type");
        request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        using var response = await host.SendAsync(request);

        // A non-JSON media type is refused up front with 415; malformed JSON or a bad charset stays 400.
        Assert.Equal(contentType == "text/plain" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());
    }

    [Fact]
    public async Task Oversize_body_is_413()
    {
        await using var host = await StartAsync(withProvider: true, webOn: true);
        using var request = host.Request(HttpMethod.Post, Post);
        request.Content = new StringContent("{\"x\":\"" + new string('a', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Production_defaults_refuse_when_web_off()
    {
        await using var host = await StartAsync(withProvider: false, webOn: false, replaceProvider: false);

        Assert.Contains(host.Services.GetServices<IHostedService>(), s => s is OpportunityScoutWorker);
        Assert.NotNull(host.Services.GetRequiredService<OpportunityScoutService>());

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Post));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("capability_disabled", (await ReadAsync(response)).GetProperty("error").GetString());
        Assert.Empty(host.Services.GetRequiredService<OpportunityStore>().ListPendingScoutJobs());
        Assert.Empty(host.Audit("research.run"));
    }

    private static void AssertNoQuestionText(string raw)
    {
        foreach (var question in OpportunityScoutService.Questions.Values)
        {
            Assert.DoesNotContain(question[..24], raw, StringComparison.Ordinal);
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<ScoutHost> StartAsync(bool withProvider, bool webOn, bool replaceProvider = true)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: replaceProvider ? services => services.AddSingleton<ISearchProvider>(new HangingProvider(withProvider)) : null);
        if (webOn)
        {
            // The weekly slot is "just taken", so the host's own worker cannot start a batch in the middle of a test.
            app.Services.GetRequiredService<OpportunityStore>().SetScoutMeta(OpportunityScoutService.LastBatchKey, DateTimeOffset.UtcNow.ToString("O"));
        }

        await app.StartAsync();
        if (webOn)
        {
            Assert.Equal(ResearchWebOutcome.Enabled, app.Services.GetRequiredService<ResearchWebSwitch>().Set(true).Outcome);
        }

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new ScoutHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    /// <summary>A configured provider that never answers (until the host stops), so the research worker cannot start any fetch.</summary>
    private sealed class HangingProvider(bool configured) : ISearchProvider
    {
        public string Name => "hanging";

        public bool IsConfigured => configured;

        public async Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }
    }

    private sealed class ScoutHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public ScoutHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IServiceProvider Services => _app.Services;

        public IReadOnlyList<AuditRecord> Audit(string prefix) =>
            _app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith(prefix, StringComparison.Ordinal)).ToList();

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
