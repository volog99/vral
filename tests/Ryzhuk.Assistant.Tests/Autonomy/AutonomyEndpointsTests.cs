using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044a: the read-only <c>/v1/assistant/autonomy*</c> routes on an in-process Kestrel host (ephemeral port, temp data root) built
/// exactly like production: real DI container, shipped defaults, real audit ledger.
/// </summary>
[Trait("Category", "Slow")]
public sealed class AutonomyEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/autonomy";
    private const string HistoryRoute = Route + "/history";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-autonomy-api-" + Guid.NewGuid().ToString("n"));

    public AutonomyEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    [Fact]
    public async Task ReturnsCurrent()
    {
        await using var host = await StartAsync();
        var config = host.Service.GetConfig();

        var body = await GetAsync(host, Route);

        Assert.Equal(RyzhukJson.EnumLabel(config.AutonomyMode), body.GetProperty("mode").GetString());
        var level = body.GetProperty("level");
        Assert.InRange(level.GetProperty("number").GetInt32(), 1, 4);
        Assert.False(string.IsNullOrWhiteSpace(level.GetProperty("label").GetString()));
        Assert.Equal(config.AutonomyMode == AutonomyMode.EmergencyStop, body.GetProperty("stopped").GetBoolean());
        var levels = body.GetProperty("levels").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3, 4], levels.Select(l => l.GetProperty("number").GetInt32()));
        Assert.Equal(
            Enum.GetValues<AutonomyMode>().Select(RyzhukJson.EnumLabel).Order(StringComparer.Ordinal),
            levels.SelectMany(l => l.GetProperty("modes").EnumerateArray().Select(m => m.GetString()!)).Order(StringComparer.Ordinal));
        Assert.Empty((await GetAsync(host, HistoryRoute)).GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task ReflectsModeChangedThroughPatchConfig_AndGetsNeverWrite()
    {
        await using var host = await StartAsync();
        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/config", """{"autonomy_mode":"mission"}"""));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var permissionsBefore = JsonSerializer.Serialize(host.Service.GetConfig().Permissions, RyzhukJson.Options);
        var auditBefore = AuditAssert.CountByAction(host.Audit, "autonomy.mode_change");

        for (var i = 0; i < 3; i++)
        {
            var body = await GetAsync(host, Route);
            Assert.Equal("mission", body.GetProperty("mode").GetString());
            Assert.Equal(4, body.GetProperty("level").GetProperty("number").GetInt32());
            Assert.Equal("recurring", body.GetProperty("level").GetProperty("id").GetString());
            await GetAsync(host, HistoryRoute);
        }

        Assert.Equal(AutonomyMode.Mission, host.Service.GetConfig().AutonomyMode);
        Assert.Equal(permissionsBefore, JsonSerializer.Serialize(host.Service.GetConfig().Permissions, RyzhukJson.Options));
        Assert.Equal(auditBefore, AuditAssert.CountByAction(host.Audit, "autonomy.mode_change"));
        var entry = Assert.Single((await GetAsync(host, HistoryRoute)).GetProperty("entries").EnumerateArray());
        Assert.Equal("mission", entry.GetProperty("to_mode").GetString());
        Assert.Equal(4, entry.GetProperty("to_level").GetInt32());
        Assert.Equal("applied", entry.GetProperty("outcome").GetString());
        Assert.Equal("owner", entry.GetProperty("actor").GetString());
    }

    [Fact]
    public async Task RequiresOwner()
    {
        await using var host = await StartAsync();

        foreach (var path in new[] { Route, HistoryRoute })
        {
            using var noToken = await host.SendAsync(host.Request(HttpMethod.Get, path, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);

            using var wrongToken = host.Request(HttpMethod.Get, path, bearer: false);
            wrongToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            using var wrong = await host.SendAsync(wrongToken);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

            foreach (var origin in new[] { "untrusted_content", "self_initiative" })
            {
                using var response = await host.SendAsync(host.Request(HttpMethod.Get, path, origin: origin));
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                var text = await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain("\"mode\"", text, StringComparison.Ordinal);
            }

            using var missingOrigin = await host.SendAsync(host.Request(HttpMethod.Get, path, origin: null));
            Assert.Equal(HttpStatusCode.BadRequest, missingOrigin.StatusCode);
        }

        Assert.Equal(4, host.Audit.Count(r => r.Action == "autonomy.denied" && r.Outcome == "deny"));
    }

    [Fact]
    public async Task RequiresOwner_BeforeTheQueryIsParsed()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute + "?limit=abc", origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task NoWriteRoutes()
    {
        await using var host = await StartAsync();
        var modeBefore = host.Service.GetConfig().AutonomyMode;

        foreach (var path in new[] { Route, HistoryRoute, Route + "/level", Route + "/mission" })
        {
            foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            {
                using var response = await host.SendAsync(host.Request(method, path, """{"mode":"mission","level":4}"""));
                Assert.True(
                    response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                    $"{method} {path}: {(int)response.StatusCode}");
            }
        }

        Assert.Equal(modeBefore, host.Service.GetConfig().AutonomyMode);
        Assert.Equal(0, AuditAssert.CountByAction(host.Audit, "autonomy.mode_change"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1.5")]
    [InlineData("99999999999999999999")]
    [InlineData("%00")]
    [InlineData("1&limit=2")]
    public async Task LimitValidation(string limit)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{HistoryRoute}?limit={limit}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("bad_request", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("50")]
    [InlineData("100")]
    public async Task LimitInRange_IsAccepted(string limit)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, $"{HistoryRoute}?limit={limit}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task LimitOmitted_DefaultsAndCapsTheEntries()
    {
        await using var host = await StartAsync();
        var ledger = host.AuditLedger;
        for (var i = 0; i < 30; i++)
        {
            ledger.Write("owner", "autonomy.mode_change", "applied", detail: "from=locked to=sandbox");
        }

        Assert.Equal(20, (await GetAsync(host, HistoryRoute)).GetProperty("entries").GetArrayLength());
        Assert.Equal(3, (await GetAsync(host, HistoryRoute + "?limit=3")).GetProperty("entries").GetArrayLength());
        Assert.Equal(30, (await GetAsync(host, HistoryRoute + "?limit=100")).GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task History_includes_fatigue_counts()
    {
        await using var host = await StartAsync();
        host.AuditLedger.Write("owner", "approval_approve", "approved", riskClass: "g3", detail: "id=appr-0123456789abcdef0123456789abcdef decide_ms=100 resource=SECRET-RESOURCE");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute));
        var text = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("entries").ValueKind);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("limits").ValueKind);
        var fatigue = body.GetProperty("fatigue");
        Assert.True(fatigue.GetProperty("available").GetBoolean(), text);
        Assert.Equal(1, fatigue.GetProperty("decisions").GetInt32());
        Assert.Equal(1, fatigue.GetProperty("quick_decisions").GetInt32());
        Assert.Equal(0, fatigue.GetProperty("quick_approval_streaks").GetInt32());
        Assert.Equal(1, fatigue.GetProperty("high_risk_approvals").GetInt32());
        Assert.Equal(1, fatigue.GetProperty("high_risk_quick_approvals").GetInt32());
        Assert.Equal(100, fatigue.GetProperty("high_risk_quick_share_percent").GetInt32());
        Assert.DoesNotContain("SECRET-RESOURCE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("appr-0123456789abcdef0123456789abcdef", text, StringComparison.Ordinal);
        Assert.False(fatigue.GetProperty("partial").GetBoolean());
        using var hostile = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute + "?limit=abc"));
        Assert.Equal(HttpStatusCode.BadRequest, hostile.StatusCode);
    }

    [Fact]
    public async Task History_fatigue_requires_owner_bearer()
    {
        await using var host = await StartAsync();
        host.AuditLedger.Write("owner", "approval_approve", "approved", detail: "id=appr-0123456789abcdef0123456789abcdef decide_ms=100 resource=r");

        using var noToken = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute, bearer: false));
        using var wrongRequest = host.Request(HttpMethod.Get, HistoryRoute, bearer: false);
        wrongRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        using var wrong = await host.SendAsync(wrongRequest);

        foreach (var response in new[] { noToken, wrong })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.DoesNotContain("fatigue", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task History_WithATornLedgerLine_IsAnEmptyList_Not500()
    {
        await using var host = await StartAsync();
        host.AuditLedger.Write("owner", "autonomy.mode_change", "applied", detail: "from=locked to=sandbox");
        File.AppendAllText(new AssistantDataPaths(_dataRoot).AuditLogPath, "{\"seq\":99,\"action\":\"autonomy.mod");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(JsonDocument.Parse(text).RootElement.GetProperty("entries").EnumerateArray());
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoryBody_HasNoTokenOrFreeText()
    {
        await using var host = await StartAsync();
        using var patched = await host.SendAsync(host.Request(HttpMethod.Patch, "/v1/assistant/config", $$"""{"autonomy_mode":"sandbox","reason":"SECRET-MARKER-123","detail":"{{host.Token}}"}"""));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, HistoryRoute));
        var text = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("SECRET-MARKER-123", text, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dashboard_ContainsPermessiSection_WithNoUnreplacedPlaceholder()
    {
        await using var host = await StartAsync();

        var page = await host.AnonymousGetStringAsync("/assistant");

        Assert.Contains("id=\"permessi\"", page, StringComparison.Ordinal);
        Assert.Equal("sicurezza", Panel.PanelHtml.LensOf(page, "permessi"));
        Assert.Contains("Per cambiare livello usa la configurazione (modalità)", page, StringComparison.Ordinal);
        Assert.DoesNotContain("PERMESSI_", page, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> GetAsync(AutonomyHost host, string path)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<AutonomyHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new AutonomyHost(app, new Uri(address), token);
    }

    private sealed class AutonomyHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public AutonomyHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public AssistantService Service => _app.Services.GetRequiredService<AssistantService>();

        public AuditLedger AuditLedger => _app.Services.GetRequiredService<AuditLedger>();

        public IReadOnlyList<AuditRecord> Audit => AuditLedger.ReadAll();

        public HttpRequestMessage Request(HttpMethod method, string path, string? json = null, string? origin = "owner_command", bool bearer = true)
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
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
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

        public Task<string> AnonymousGetStringAsync(string path) => _client.GetStringAsync(path);

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
