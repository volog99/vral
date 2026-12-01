using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST11B3: the proof binds the whole request, one proof serves a vetted gated route, and the hostile pass of the group filter.</summary>
public sealed partial class OwnerRouteTrustFilterTests
{
    private sealed class UnavailableAuthorizer : IZoneAuthorizer
    {
        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx) => new ZoneAuthorization.Unavailable(TrustComponent.Engine, TrustEnforcement.Enforce);
    }

    /// <summary>A 428 from the filter for this exact request, then the factors proven for its text; returns the challenge id.</summary>
    private async Task<string> ChallengeForAsync(OwnerApiHost host, HttpMethod method, string path, object? body, string? cookie = null)
    {
        var (status, text) = await SendAsync(host, method, path, body, cookie);
        Assert.True(status == 428, $"{method} {path} gave {status} without a proof: {text}");
        return await ProveAsync(host, cookie, TextOf(text), "A", "B", "C");
    }

    private static bool Refused(int status, string text) => status == 428 || text.Contains("trust_unavailable", StringComparison.Ordinal);

    public static TheoryData<string> GateCoveredRoutes()
    {
        var data = new TheoryData<string>();
        foreach (var (route, _) in TrustRouteTable.GateCovered)
        {
            data.Add(route);
        }

        return data;
    }

    private static async Task<(HttpMethod Method, string Path, object? Body)> PrepareGatedAsync(OwnerApiHost host, string route)
    {
        var tools = host.Services.GetRequiredService<ToolRegistry>();
        switch (route)
        {
            case "POST /memory/propose":
                return (HttpMethod.Post, "/memory/propose", new { candidates = new[] { new { level = "L1", scopeId = "s1", text = "a fact" } } });
            case "GET /memory":
                return (HttpMethod.Get, "/memory?q=a", null);
            case "PATCH /tools/{id}":
                return (HttpMethod.Patch, "/tools/" + tools.List()[0].Id, new { confirmation_required = true });
            case "PATCH /models/{id}":
                host.Services.GetRequiredService<ModelRegistry>().ApplyCreate(new ModelCreateRequest { Id = "m-probe", Provider = ModelProvider.Ollama, Role = ModelRole.Coder, BaseUrl = "http://127.0.0.1:1" });
                return (HttpMethod.Patch, "/models/m-probe", new { temperature = 0.5 });
            case "POST /tools/import":
                return (HttpMethod.Post, "/tools/import", JsonSerializer.SerializeToElement(tools.List(), RyzhukJson.Options));
            case "POST /mcp/servers":
                return (HttpMethod.Post, "/mcp/servers", new { id = "probe-srv", name = "Probe", transport = "http", url = "http://127.0.0.1:1/mcp" });
            case "POST /rollback/{id}":
                var snapshot = await host.Services.GetRequiredService<SnapshotService>().CreateAsync("config", automatic: true);
                return (HttpMethod.Post, "/rollback/" + snapshot.Id, null);
            default:
                throw new InvalidOperationException("no setup for the gated route " + route);
        }
    }

    [Theory]
    [MemberData(nameof(GateCoveredRoutes))]
    public async Task GatedRoute_OneProof_ConsumedOnce(string route)
    {
        await using var host = await StartAsync(home: true);
        var (method, path, body) = await PrepareGatedAsync(host, route);
        var challenge = await ChallengeForAsync(host, method, path, body);

        var proven = await SendAsync(host, method, path, body, challenge: challenge);
        var again = await SendAsync(host, method, path, body, challenge: challenge);

        Assert.False(Refused(proven.Status, proven.Text), $"{route} with one valid proof gave {proven.Status}: {proven.Text}");
        Assert.NotEmpty(host.Audit("trust.zone.reused"));
        Assert.Equal(428, again.Status);
    }

    private static void ProbeGated(RouteGroupBuilder group) =>
        group.MapPost("/probe-gated", async (HttpRequest request, AssistantService assistant, ControlPlaneGate gate) =>
        {
            if (!ApiHelpers.TryParseOrigin(request, assistant.GetConfig().Authority.AsrMinConfidence, out var origin, out var err))
            {
                return err!;
            }

            // The gate text carries a value of the server (like the stored goal of a chat proposal), not of the request.
            var result = await gate.ExecuteAsync(new GateRequest
            {
                Origin = origin,
                Capability = "memory_propose",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "probe.server-state",
                CorrelationId = "probe",
                ResourceRef = "probe:stored-goal-777",
                PendingActionKind = "probe.server-state",
                PayloadJson = "{}",
            }, () => Task.FromResult<object?>(new { ran = true }));
            return ApiHelpers.ToHttpResult(result);
        });

    [Fact]
    public async Task GatedRoute_ServerStateText_NotCovered()
    {
        await using var host = await StartAsync(home: true, extra: ProbeGated);
        var challenge = await ChallengeForAsync(host, HttpMethod.Post, "/probe-gated", new { a = 1 });
        var filterText = TextOf((await SendAsync(host, HttpMethod.Post, "/probe-gated", new { a = 1 })).Text);

        var gated = await SendAsync(host, HttpMethod.Post, "/probe-gated", new { a = 1 }, challenge: challenge);

        Assert.True(gated.Status == 428, $"the gate must ask its own proof, gave {gated.Status}: {gated.Text}");
        Assert.Contains("stored-goal-777", TextOf(gated.Text), StringComparison.Ordinal);
        Assert.NotEqual(filterText, TextOf(gated.Text));
    }

    public static TheoryData<string> QueryReadPaths() => new() { "/memory", "/working-memory/search" };

    [Theory]
    [MemberData(nameof(QueryReadPaths))]
    public async Task ReadProofForOtherQuery_IsRejected(string path)
    {
        await using var host = await StartAsync();
        var challenge = await ChallengeForAsync(host, HttpMethod.Get, path + "?q=a", null);

        var other = await SendAsync(host, HttpMethod.Get, path + "?q=b", challenge: challenge);
        var right = await SendAsync(host, HttpMethod.Get, path + "?q=a", challenge: challenge);
        var again = await SendAsync(host, HttpMethod.Get, path + "?q=a", challenge: challenge);

        Assert.Equal(428, other.Status);
        Assert.DoesNotContain("\"result\"", other.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"items\"", other.Text, StringComparison.Ordinal);
        // /memory reaches the gate and then the Ryzhuk OS adapter, which a test host does not have: its own 503 means the handler ran after the proof.
        var ran = right.Status == 200 || (path == "/memory" && right.Status == 503 && right.Text.Contains("ryzhuk_os_unavailable", StringComparison.Ordinal));
        Assert.True(ran, $"GET {path}?q=a with its proof gave {right.Status}: {right.Text}");
        Assert.Equal(428, again.Status);
    }

    [Theory]
    [InlineData("%E2%84%AAind=fact")]
    [InlineData("%C5%BFind=fact")]
    public async Task NonAsciiQueryKey_Enforce_Is400(string query)
    {
        await using var enforce = await StartAsync();
        var challenge = await ChallengeForAsync(enforce, HttpMethod.Get, "/working-memory?kind=decision", null);

        var refused = await SendAsync(enforce, HttpMethod.Get, "/working-memory?" + query, challenge: challenge);
        var served = await SendAsync(enforce, HttpMethod.Get, "/working-memory?kind=decision", challenge: challenge);

        Assert.Equal(400, refused.Status);
        Assert.Equal(TrustRequestText.QueryKeyNotAsciiCode, Json(refused.Text).GetProperty("error").GetString());
        Assert.DoesNotContain("\"items\"", refused.Text, StringComparison.Ordinal);
        Assert.True(served.Status == 200, $"the proof must not be burned by the refused request: {served.Status} {served.Text}");

        await using var shadow = await StartAsync(enforce: false);
        var allowed = await SendAsync(shadow, HttpMethod.Get, "/working-memory?" + query);
        Assert.NotEqual(400, allowed.Status);
        Assert.Contains(shadow.Audit("trust.shadow"), r => r.Detail.Contains(TrustRequestText.QueryKeyNotAsciiCode, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProofForOtherBody_IsRejected()
    {
        await using var host = await StartAsync(home: true);
        var before = Presence(host);
        var challenge = await ChallengeForAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" });

        var other = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "work" }, challenge: challenge);
        var unchanged = Presence(host);
        var right = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" }, challenge: challenge);

        Assert.Equal(428, other.Status);
        Assert.Equal(before, unchanged);
        Assert.True(right.Status == 200, $"the proof of the right body must survive the refused one: {right.Status} {right.Text}");
        Assert.Equal("focus", Presence(host));
    }

    [Theory]
    [InlineData("PATCH", "/v1/assistant//config")]
    [InlineData("PATCH", "/V1/Assistant/CONFIG")]
    [InlineData("PATCH", "/v1/assistant%2Fconfig")]
    [InlineData("PATCH", "/v1/assistant/config/")]
    [InlineData("HEAD", "/v1/assistant/config")]
    [InlineData("OPTIONS", "/v1/assistant/config")]
    public async Task RoutePatternFromEndpoint_NotFromRawUrl(string method, string rawPath)
    {
        await using var host = await StartAsync();
        var before = Presence(host);
        using var response = await host.SendAsync(host.Request(new HttpMethod(method), rawPath, method == "PATCH" ? new { presence_mode = "focus" } : null));
        var status = (int)response.StatusCode;

        Assert.Equal(before, Presence(host));
        Assert.DoesNotContain(host.Audit("trust.route.exempt"), r => r.Detail.Contains("config", StringComparison.OrdinalIgnoreCase));
        if (method == "PATCH")
        {
            Assert.True(status is 404 or 405 or 428, $"PATCH {rawPath} gave {status}: it must be refused or not found, never run without a proof");
        }
        else
        {
            Assert.True(status is 200 or 404 or 405 or 204 or 400 or 401 or 403, $"{method} {rawPath} gave {status}");
        }
    }

    [Fact]
    public async Task EveryZoneRoute_PassesThroughFilter()
    {
        await using var host = await StartAsync(configure: services =>
        {
            services.RemoveAll<IZoneAuthorizer>();
            services.AddSingleton<IZoneAuthorizer>(new UnavailableAuthorizer());
        });
        var routeValue = new System.Text.RegularExpressions.Regex(@"\{(\*?[^}:]+)(:[^}]*)?\}");
        var failures = new List<string>();
        var checkedCount = 0;

        foreach (var endpoint in host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? string.Empty;
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
            {
                if (method is "HEAD" or "OPTIONS" || TrustRouteMap.Routes.GetValueOrDefault((method, pattern)) is not TrustRouteRule.Zone)
                {
                    continue;
                }

                var path = routeValue.Replace(pattern, m => m.Groups[2].Value == ":int" ? "1" : "x1");
                var (status, text) = await SendAsync(host, new HttpMethod(method), path["/v1/assistant".Length..], method == "GET" ? null : new { });
                checkedCount++;
                if (status != 503 || !text.Contains("trust_unavailable", StringComparison.Ordinal))
                {
                    failures.Add($"{method} {path} gave {status}: {text[..Math.Min(text.Length, 80)]}");
                }
            }
        }

        Assert.True(checkedCount > 100, $"only {checkedCount} zone routes were probed");
        Assert.True(failures.Count == 0, "Routes the filter did not stop:\n" + string.Join("\n", failures));
    }

    [Fact]
    public async Task HostilePass_ProofOfOtherSession_IsRejected()
    {
        await using var host = await StartAsync(home: true);
        var sessions = host.Services.GetRequiredService<PanelSessionStore>();
        var first = sessions.TryRedeemCode(sessions.IssueLoginCode())!;
        var second = sessions.TryRedeemCode(sessions.IssueLoginCode())!;
        var body = new { presence_mode = "focus" };
        var challenge = await ChallengeForAsync(host, HttpMethod.Patch, "/config", body, first);

        var viaSecond = await SendAsync(host, HttpMethod.Patch, "/config", body, second, challenge);
        var viaBearer = await SendAsync(host, HttpMethod.Patch, "/config", body, challenge: challenge);
        var viaFirst = await SendAsync(host, HttpMethod.Patch, "/config", body, first, challenge);

        Assert.Equal(428, viaSecond.Status);
        Assert.Equal(428, viaBearer.Status);
        Assert.True(viaFirst.Status == 200, $"the owner session of the proof gave {viaFirst.Status}: {viaFirst.Text}");
    }

    [Fact]
    public async Task HostilePass_ExpiredChallenge_IsRejected()
    {
        var clock = new MutableClock();
        await using var host = await StartAsync(home: true, clock: clock);
        var before = Presence(host);
        var challenge = await ChallengeForAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" });

        clock.Advance(TrustDefaults.ChallengeLifetime + TimeSpan.FromSeconds(1));
        var late = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" }, challenge: challenge);

        Assert.Equal(428, late.Status);
        Assert.Equal(before, Presence(host));
    }

    [Theory]
    [InlineData(256, 428)]
    [InlineData(257, 400)]
    public async Task HostilePass_ChallengeHeaderLength_Boundary(int length, int expected)
    {
        await using var host = await StartAsync();
        var request = host.Request(HttpMethod.Patch, Api + "/config", new { presence_mode = "focus" });
        request.Headers.TryAddWithoutValidation(ProofHeader, new string('a', length));

        using var response = await host.SendAsync(request);

        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HostilePass_BodyNotUtf8_IsRefusedWhenEnforced(bool enforce)
    {
        await using var host = await StartAsync(enforce: enforce);
        var before = Presence(host);
        var request = host.Request(HttpMethod.Patch, Api + "/config");
        request.Content = new ByteArrayContent([0xC3, 0x28, 0x7B, 0x7D]);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        using var response = await host.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(before, Presence(host));
        if (enforce)
        {
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.BadRequest, $"gave {(int)response.StatusCode}: {text}");
            Assert.Equal("trust_body_not_utf8", Json(text).GetProperty("error").GetString());
        }
        else
        {
            // Shadow: the handler answers as today (it rejects the bytes itself) and the filter leaves its audit entry.
            Assert.True((int)response.StatusCode is 400 or 422, $"gave {(int)response.StatusCode}: {text}");
            Assert.Contains(host.Audit("trust.shadow"), r => r.Detail.Contains("trust_body_not_utf8", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task HostilePass_ChunkedBodyOverOneMiB_Is413()
    {
        await using var host = await StartAsync();
        var before = Presence(host);
        var request = host.Request(HttpMethod.Patch, Api + "/config");
        request.Content = new ChunkedJson("{\"pad\":\"" + new string('a', OwnerRouteTrustFilter.MaxBodyBytes + 1) + "\",\"presence_mode\":\"focus\"}");
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        request.Headers.TransferEncodingChunked = true;

        using var response = await host.SendAsync(request);

        Assert.Equal(413, (int)response.StatusCode);
        Assert.Equal(before, Presence(host));
    }

    [Fact]
    public async Task HostilePass_RouteValueWithAmpersand_DoesNotBindToQuery()
    {
        await using var host = await StartAsync();
        var challenge = await ChallengeForAsync(host, HttpMethod.Get, "/working-memory/a%26b%3Dc/history", null);

        var asQuery = await SendAsync(host, HttpMethod.Get, "/working-memory/a/history?b=c", challenge: challenge);
        var exact = await SendAsync(host, HttpMethod.Get, "/working-memory/a%26b%3Dc/history", challenge: challenge);

        Assert.Equal(428, asQuery.Status);
        Assert.False(Refused(exact.Status, exact.Text), $"the exact request must keep its proof: {exact.Status} {exact.Text}");
    }

    [Fact]
    public async Task HostilePass_RepeatedQueryKeyWithOtherCase_IsBoundToBothValues()
    {
        await using var host = await StartAsync();
        var challenge = await ChallengeForAsync(host, HttpMethod.Get, "/working-memory/search?q=a&Q=b", null);

        var first = await SendAsync(host, HttpMethod.Get, "/working-memory/search?q=a", challenge: challenge);
        var second = await SendAsync(host, HttpMethod.Get, "/working-memory/search?q=b", challenge: challenge);
        var exact = await SendAsync(host, HttpMethod.Get, "/working-memory/search?q=a&Q=b", challenge: challenge);

        Assert.Equal(428, first.Status);
        Assert.Equal(428, second.Status);
        Assert.False(Refused(exact.Status, exact.Text), $"the exact request must keep its proof: {exact.Status} {exact.Text}");
    }

    private const string DuplicateKeyCode = "trust_body_duplicate_key";

    /// <summary>A raw JSON body: the bytes are sent as written, so a duplicate key reaches the filter.</summary>
    private static async Task<(int Status, string Text)> SendRawAsync(OwnerApiHost host, HttpMethod method, string path, string raw, string? challenge = null)
    {
        var request = host.Request(method, Api + path);
        request.Content = new StringContent(raw, System.Text.Encoding.UTF8, "application/json");
        if (challenge is not null)
        {
            request.Headers.Add(ProofHeader, challenge);
        }

        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The PATCH route under test with its clean body, a duplicate body for it and a reader of the state the handler would change.</summary>
    private static (string Path, object Clean, string Duplicate, Func<string> State) DuplicateTarget(OwnerApiHost host, string route, string duplicate)
    {
        var tool = host.Services.GetRequiredService<ToolRegistry>().List()[0];
        return route == "config"
            ? ("/config", new { presence_mode = "focus" }, duplicate, () => Presence(host))
            : ("/tools/" + tool.Id, new { confirmation_required = true }, duplicate.Replace("{FLIP}", (!tool.ConfirmationRequired).ToString().ToLowerInvariant(), StringComparison.Ordinal),
                () => JsonSerializer.Serialize(host.Services.GetRequiredService<ToolRegistry>().List(), RyzhukJson.Options));
    }

    public static TheoryData<string, string> DuplicateKeyBodies() => new()
    {
        { "config", """{"presence_mode":"work","presence_mode":"focus"}""" },
        { "config", """{"presence_mode":"focus","nested":{"a":1,"a":2}}""" },
        { "config", """{"presence_mode":"focus","list":[{"k":1},{"x":{"y":1,"y":2}}]}""" },
        { "config", """{"presence_mode":"work","Presence_Mode":"focus"}""" },
        { "config", """{"a":0,"presence\u005fmode":"work","presence_mode":"focus"}""" },
        { "config", "\uFEFF{\"presence_mode\":\"work\",\"presence_mode\":\"focus\"}" },
        { "tools", """{"confirmation_required":true,"confirmation_required":{FLIP}}""" },
        { "tools", """{"confirmation_required":true,"Confirmation_Required":{FLIP}}""" },
    };

    [Theory]
    [MemberData(nameof(DuplicateKeyBodies))]
    public async Task HostilePass_DuplicateJsonKey_Enforce_Is400(string route, string duplicateBody)
    {
        await using var host = await StartAsync(home: true);
        var (path, clean, duplicate, state) = DuplicateTarget(host, route, duplicateBody);
        var challenge = await ChallengeForAsync(host, HttpMethod.Patch, path, clean);
        var before = state();

        var refused = await SendRawAsync(host, HttpMethod.Patch, path, duplicate, challenge);
        var unchanged = state();
        var served = await SendAsync(host, HttpMethod.Patch, path, clean, challenge: challenge);

        Assert.True(refused.Status == 400, $"gave {refused.Status}: {refused.Text}");
        Assert.Equal(DuplicateKeyCode, Json(refused.Text).GetProperty("error").GetString());
        Assert.Equal(before, unchanged);
        Assert.False(Refused(served.Status, served.Text), $"the proof must not be burned by the refused request: {served.Status} {served.Text}");
    }

    [Theory]
    [MemberData(nameof(DuplicateKeyBodies))]
    public async Task HostilePass_DuplicateJsonKey_Shadow_PassesWithAudit(string route, string duplicateBody)
    {
        await using var host = await StartAsync(enforce: false, home: true);
        var (path, _, duplicate, state) = DuplicateTarget(host, route, duplicateBody);
        var before = state();

        var passed = await SendRawAsync(host, HttpMethod.Patch, path, duplicate);

        Assert.NotEqual(400, passed.Status);
        Assert.DoesNotContain(DuplicateKeyCode, passed.Text, StringComparison.Ordinal);
        Assert.NotEqual(before, state());
        Assert.Contains(host.Audit("trust.shadow"), r => r.Detail.Contains(DuplicateKeyCode, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DistinctObjects_SameKey_NotRefused()
    {
        await using var host = await StartAsync(home: true);
        var body = JsonDocument.Parse("""{"presence_mode":"focus","a":{"x":1},"b":{"x":2},"list":[{"k":1},{"k":2}],"deep":[{"k":[{"z":1},{"z":2}]}]}""").RootElement.Clone();
        var challenge = await ChallengeForAsync(host, HttpMethod.Patch, "/config", body);

        var served = await SendAsync(host, HttpMethod.Patch, "/config", body, challenge: challenge);

        Assert.DoesNotContain(DuplicateKeyCode, served.Text, StringComparison.Ordinal);
        Assert.True(served.Status == 200, $"distinct objects with the same key names gave {served.Status}: {served.Text}");
        Assert.Equal("focus", Presence(host));
    }

    [Theory]
    [InlineData("""{"presence_mode":""")]
    [InlineData("""{"a":{"b":1,"c":[{"d":""")]
    [InlineData("""{"a":1,,"a":2}""")]
    public async Task MalformedJson_LeftToHandler(string raw)
    {
        await using var enforce = await StartAsync();
        var before = Presence(enforce);

        var refused = await SendRawAsync(enforce, HttpMethod.Patch, "/config", raw);

        Assert.DoesNotContain(DuplicateKeyCode, refused.Text, StringComparison.Ordinal);
        Assert.Equal(428, refused.Status);
        Assert.Equal(before, Presence(enforce));

        await using var shadow = await StartAsync(enforce: false);
        var handled = await SendRawAsync(shadow, HttpMethod.Patch, "/config", raw);

        Assert.DoesNotContain(DuplicateKeyCode, handled.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(shadow.Audit("trust.shadow"), r => r.Detail.Contains(DuplicateKeyCode, StringComparison.Ordinal));
    }

    private const string CharsetCode = "trust_body_charset";

    /// <summary>Raw bytes with an explicit Content-Type, so a charset parameter reaches the filter exactly as written.</summary>
    private static async Task<(int Status, string Text)> SendBytesAsync(OwnerApiHost host, string path, byte[] bytes, string contentType)
    {
        var request = host.Request(HttpMethod.Patch, Api + path);
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private const string ToolsDuplicate = """{"confirmation_required":true,"confirmation_required":{FLIP}}""";

    [Theory]
    [InlineData("utf-16")]
    [InlineData("latin1")]
    public async Task HostilePass_NonUtf8Charset_Enforce_Is400(string charset)
    {
        await using var host = await StartAsync(home: true);
        var (path, _, duplicate, state) = DuplicateTarget(host, "tools", ToolsDuplicate);
        var bytes = charset == "utf-16" ? System.Text.Encoding.Unicode.GetBytes(duplicate) : System.Text.Encoding.Latin1.GetBytes(duplicate);
        var before = state();

        var refused = await SendBytesAsync(host, path, bytes, $"application/json; charset={charset}");

        Assert.True(refused.Status == 400, $"gave {refused.Status}: {refused.Text}");
        Assert.Equal(CharsetCode, Json(refused.Text).GetProperty("error").GetString());
        Assert.Equal(before, state());
    }

    [Fact]
    public async Task HostilePass_NonUtf8Charset_Shadow_PassesWithAudit()
    {
        await using var host = await StartAsync(enforce: false, home: true);
        var (path, _, duplicate, state) = DuplicateTarget(host, "tools", ToolsDuplicate);
        var before = state();

        var passed = await SendBytesAsync(host, path, System.Text.Encoding.Unicode.GetBytes(duplicate), "application/json; charset=utf-16");

        Assert.NotEqual(400, passed.Status);
        Assert.DoesNotContain(CharsetCode, passed.Text, StringComparison.Ordinal);
        Assert.NotEqual(before, state());
        Assert.Contains(host.Audit("trust.shadow"), r => r.Detail.Contains(CharsetCode, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/json; charset=\"UTF-8\"")]
    [InlineData("application/json; charset=utf8")]
    [InlineData("application/json")]
    public async Task Utf8Charset_Variants_Accepted(string contentType)
    {
        await using var host = await StartAsync(home: true);
        var bytes = System.Text.Encoding.UTF8.GetBytes("""{"presence_mode":"focus"}""");

        var served = await SendBytesAsync(host, "/config", bytes, contentType);

        Assert.DoesNotContain(CharsetCode, served.Text, StringComparison.Ordinal);
        Assert.Equal(428, served.Status);
    }

    [Fact]
    public async Task LoneSurrogateKey_LeftToHandler()
    {
        await using var host = await StartAsync(enforce: false);

        var handled = await SendRawAsync(host, HttpMethod.Patch, "/config", """{"\uD800":1}""");

        Assert.NotEqual(503, handled.Status);
        Assert.DoesNotContain("trust_unavailable", handled.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostilePass_DuplicateAfterLoneSurrogate_Enforce_Is400()
    {
        await using var host = await StartAsync(home: true);
        var padding = new string('p', 600);
        var body = """{"confirmation_required":true,"zz":{"\uD800":0,"p":"PAD"},"confirmation_required":{FLIP}}""".Replace("PAD", padding, StringComparison.Ordinal);
        var (path, _, duplicate, state) = DuplicateTarget(host, "tools", body);
        var before = state();

        var refused = await SendRawAsync(host, HttpMethod.Patch, path, duplicate);

        Assert.True(refused.Status == 400, $"gave {refused.Status}: {refused.Text}");
        Assert.Equal(DuplicateKeyCode, Json(refused.Text).GetProperty("error").GetString());
        Assert.Equal(before, state());
    }

    [Theory]
    [InlineData("""{"\uD800":1,"\uD800":2}""", true)]
    [InlineData("""{"\uD800":1,"\uDC00":2}""", false)]
    public async Task LoneSurrogateKeys_ComparedByRawBytes(string raw, bool duplicate)
    {
        await using var host = await StartAsync();

        var result = await SendRawAsync(host, HttpMethod.Patch, "/config", raw);

        Assert.Equal(duplicate, result.Text.Contains(DuplicateKeyCode, StringComparison.Ordinal));
        Assert.Equal(duplicate ? 400 : 428, result.Status);
    }
}
