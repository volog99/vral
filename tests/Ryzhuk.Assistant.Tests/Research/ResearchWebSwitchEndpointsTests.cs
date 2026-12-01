using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Security;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>
/// TASK-045c slice 1: <c>/v1/assistant/capabilities/research-web</c> on an in-process Kestrel host (ephemeral port, temp data root).
/// The real approval store and the real <c>research.web</c> policy decide; only the page download is replaced by a fake.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ResearchWebSwitchEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/capabilities/research-web";
    private const string Audited = "capability.research_web.";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-research-switch-" + Guid.NewGuid().ToString("n"));

    public ResearchWebSwitchEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private sealed class HostFetcher(SafeWebFetcher real, string quarantineDirectory) : IWebFetcher
    {
        public bool IsResearchAllowed(string actor) => real.IsResearchAllowed(actor);

        public async Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
        {
            var bytes = Encoding.UTF8.GetBytes($"<html><title>Titolo</title><body><p>Testo di {url.AbsolutePath}</p></body></html>");
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Directory.CreateDirectory(quarantineDirectory);
            var path = Path.Combine(quarantineDirectory, sha + ".bin");
            await File.WriteAllBytesAsync(path, bytes, cancellationToken);
            return new WebFetchResult(new Uri(url.GetLeftPart(UriPartial.Path)), 200, "text/html", bytes.Length, sha, path);
        }
    }

    private async Task<TestHost> StartAsync()
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IWebFetcher>(sp =>
                new HostFetcher(sp.GetRequiredService<SafeWebFetcher>(), Path.Combine(_dataRoot, "fake-quarantine")))));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address));
    }

    private string ApprovalsFile => Path.Combine(_dataRoot, "capability-approvals.json");

    private byte[]? ApprovalsBytes() => File.Exists(ApprovalsFile) ? File.ReadAllBytes(ApprovalsFile) : null;

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, bool enabled) =>
        client.PutAsync(Route, Json(enabled ? """{"enabled":true}""" : """{"enabled":false}"""));

    private static AuditRecord[] SwitchAudit(TestHost host) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith(Audited, StringComparison.Ordinal)).ToArray();

    private int ApprovalRows() =>
        ApprovalsBytes() is { } bytes ? JsonDocument.Parse(bytes).RootElement.GetArrayLength() : 0;

    [Fact]
    public async Task FreshDataDirIsOffAndTheFetcherRefuses()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.False(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.GetProperty("emergency_stop").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("enabled_at").ValueKind);
        Assert.False(host.Services.GetRequiredService<SafeWebFetcher>().IsResearchAllowed("owner"));
        Assert.Null(ApprovalsBytes());
    }

    [Fact]
    public async Task EnableTurnsResearchOnAndAuditsOnce()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        using var before = await client.PostAsync("/v1/assistant/research", Json("""{"question":"Che cosa dice la pagina?","urls":["https://example.com/"]}"""));
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);

        using var response = await PutAsync(client, true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("enabled_at").ValueKind);
        Assert.True(host.Services.GetRequiredService<SafeWebFetcher>().IsResearchAllowed("owner"));
        using var after = await client.PostAsync("/v1/assistant/research", Json("""{"question":"Che cosa dice la pagina?","urls":["https://example.com/"]}"""));
        Assert.Equal(HttpStatusCode.Accepted, after.StatusCode);
        var entry = Assert.Single(SwitchAudit(host));
        Assert.Equal("capability.research_web.enabled", entry.Action);
        using var get = await client.GetAsync(Route);
        Assert.True((await ReadJsonAsync(get)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task SecondEnableCreatesNoApprovalAndNoAudit()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        (await PutAsync(client, true)).Dispose();
        var bytes = ApprovalsBytes();

        using var response = await PutAsync(client, true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadJsonAsync(response)).GetProperty("enabled").GetBoolean());
        Assert.Equal(bytes, ApprovalsBytes());
        Assert.Equal(1, ApprovalRows());
        Assert.Single(SwitchAudit(host));
    }

    [Fact]
    public async Task DisableRevokesEverythingAndAuditsOnlyTheChange()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        (await PutAsync(client, true)).Dispose();
        var extra = host.Services.GetRequiredService<ICapabilityApprovalStore>()
            .Create(new CapabilityRequest(CapabilityIds.ResearchWeb,"ryzhuk-assistant", SafeWebFetcher.ApprovalReason));
        Assert.True(host.Services.GetRequiredService<ICapabilityApprovalStore>().Approve(extra.ApprovalId, "owner"));

        using var response = await PutAsync(client, false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJsonAsync(response)).GetProperty("enabled").GetBoolean());
        var fetcher = host.Services.GetRequiredService<SafeWebFetcher>();
        Assert.False(fetcher.IsResearchAllowed("owner"));
        Assert.False(fetcher.IsResearchAllowed("ryzhuk-assistant"));
        Assert.Equal(["capability.research_web.enabled", "capability.research_web.disabled"], SwitchAudit(host).Select(r => r.Action));
        var bytes = ApprovalsBytes();

        using var again = await PutAsync(client, false);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(bytes, ApprovalsBytes());
        Assert.Equal(2, SwitchAudit(host).Length);
    }

    public static TheoryData<string?, string?, string?, int> NonOwnerOrigins => new()
    {
        { null, null, null, 400 },
        { "self_initiative", "local_cli", null, 403 },
        { "untrusted_content", "local_cli", null, 403 },
        { "owner_command", "voice", "0.0", 403 },
    };

    [Theory]
    [MemberData(nameof(NonOwnerOrigins))]
    public async Task NonOwnerChangesNothing(string? origin, string? channel, string? asr, int expected)
    {
        await using var host = await StartAsync();
        using var client = host.Client(origin: origin, channel: channel, asr: asr);
        // The host's background loops (permission sync, the replication first round) write on their own schedule: baseline after the first round,
        // then every record the three requests add (permission_sync aside) must be absent (STAB12).
        var baseline = await AuditBaseline.TakeAsync(host.Services);

        using var get = await client.GetAsync(Route);
        using var enable = await PutAsync(client, true);
        using var disable = await PutAsync(client, false);

        Assert.Equal((HttpStatusCode)expected, get.StatusCode);
        Assert.Equal((HttpStatusCode)expected, enable.StatusCode);
        Assert.Equal((HttpStatusCode)expected, disable.StatusCode);
        Assert.Null(ApprovalsBytes());
        Assert.Empty(SwitchAudit(host));
        Assert.True(baseline.HandlerRecords().Count == 0, "the refused requests wrote audit records: " + string.Join("; ", baseline.DescribeHandler()));
        Assert.False(host.Services.GetRequiredService<SafeWebFetcher>().IsResearchAllowed("owner"));
    }

    [Fact]
    public async Task NonOwnerCannotRevokeAnEnabledSwitch()
    {
        await using var host = await StartAsync();
        using var owner = host.Client();
        (await PutAsync(owner, true)).Dispose();
        var bytes = ApprovalsBytes();
        using var intruder = host.Client(origin: "untrusted_content");

        using var response = await PutAsync(intruder, false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(bytes, ApprovalsBytes());
        Assert.True(host.Services.GetRequiredService<SafeWebFetcher>().IsResearchAllowed("owner"));
    }

    [Fact]
    public async Task WithoutBearerIs401()
    {
        await using var host = await StartAsync();
        using var client = host.Client(bearer: false);

        using var get = await client.GetAsync(Route);
        using var put = await PutAsync(client, true);

        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        Assert.Null(ApprovalsBytes());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"enabled":"yes"}""")]
    [InlineData("""{"enabled":null}""")]
    [InlineData("""{"enabled":1}""")]
    [InlineData("""{"enabled":""")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task BadBodiesAre400AndChangeNothing(string body)
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.PutAsync(Route, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_body", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Null(ApprovalsBytes());
        Assert.Empty(SwitchAudit(host));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task WrongContentTypeIs415(string contentType)
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        using var content = new StringContent("""{"enabled":true}""", Encoding.UTF8, contentType);

        using var response = await client.PutAsync(Route, content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("unsupported_media_type", (await ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Null(ApprovalsBytes());
    }

    [Fact]
    public async Task OversizedBodyIs400()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.PutAsync(Route, Json(JsonSerializer.Serialize(new { enabled = true, pad = new string('x', 70 * 1024) })));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(ApprovalsBytes());
    }

    [Fact]
    public async Task EmergencyStopRefusesEnableButAllowsDisable()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        host.Services.GetRequiredService<CapabilityEmergencyStop>().Engage();

        using var refused = await PutAsync(client, true);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("emergency_stop", (await ReadJsonAsync(refused)).GetProperty("error").GetString());
        Assert.Null(ApprovalsBytes());
        Assert.Empty(SwitchAudit(host));
        using var state = await client.GetAsync(Route);
        var body = await ReadJsonAsync(state);
        Assert.True(body.GetProperty("emergency_stop").GetBoolean());
        Assert.False(body.GetProperty("enabled").GetBoolean());

        using var disable = await PutAsync(client, false);

        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
    }

    [Fact]
    public async Task EnableDoesNotApproveAnotherActor()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        (await PutAsync(client, true)).Dispose();

        var fetcher = host.Services.GetRequiredService<SafeWebFetcher>();
        Assert.True(fetcher.IsResearchAllowed("owner"));
        Assert.False(fetcher.IsResearchAllowed("ryzhuk-assistant"));
        var row = JsonDocument.Parse(ApprovalsBytes()!).RootElement.EnumerateArray().Single();
        Assert.Equal("owner", row.GetProperty("RequestedBy").GetString());
    }

    [Fact]
    public async Task ResponsesAndAuditHoldNoSecret()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        var texts = new List<string>();

        using var get = await client.GetAsync(Route);
        texts.Add(await get.Content.ReadAsStringAsync());
        using var enable = await PutAsync(client, true);
        texts.Add(await enable.Content.ReadAsStringAsync());
        using var bad = await client.PutAsync(Route, Json("""{"enabled":"segreto-XYZ"}"""));
        texts.Add(await bad.Content.ReadAsStringAsync());
        using var disable = await PutAsync(client, false);
        texts.Add(await disable.Content.ReadAsStringAsync());
        texts.AddRange(SwitchAudit(host).Select(r => JsonSerializer.Serialize(r)));

        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(host.Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("segreto-XYZ", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Bearer", text, StringComparison.OrdinalIgnoreCase);
        });
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress) : IAsyncDisposable
    {
        public IServiceProvider Services => app.Services;

        public string Token => app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        public HttpClient Client(bool bearer = true, string? origin = "owner_command", string? channel = "local_cli", string? asr = null)
        {
            var client = new HttpClient { BaseAddress = baseAddress };
            if (bearer)
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);

            if (origin is not null)
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            if (channel is not null)
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, channel);
            if (asr is not null)
                client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.AsrConfidenceHeader, asr);

            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
