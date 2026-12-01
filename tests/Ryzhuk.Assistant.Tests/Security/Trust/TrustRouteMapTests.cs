using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST11A: every route of the owner group has an explicit trust rule and the closed lists are exact.</summary>
[Trait("Category", "Slow")]
public sealed class TrustRouteMapTests : IDisposable
{
    private const string Prefix = "/v1/assistant/";
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private async Task<OwnerApiHost> StartAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-routemap-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        _roots.Add(root + "-work");
        return await OwnerApiHost.StartAsync(root);
    }

    /// <summary>Every endpoint of the host, one entry per HTTP method; an endpoint that names no method counts for every method of <see cref="AllMethods"/>.</summary>
    private static readonly string[] AllMethods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    private static List<(string Method, string Pattern)> Endpoints(OwnerApiHost host) =>
        host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? (IReadOnlyList<string>)AllMethods)
                .Select(m => (Method: m.ToUpperInvariant(), Pattern: e.RoutePattern.RawText ?? string.Empty)))
            .Distinct().ToList();

    private static List<(string Method, string Pattern)> GroupEndpoints(OwnerApiHost host) =>
        Endpoints(host).Where(e => e.Pattern.StartsWith(Prefix, StringComparison.Ordinal) && !TrustRouteMap.OutsideGroup.Contains(e)).ToList();

    private static string[] Keys(IEnumerable<KeyValuePair<(string Method, string Pattern), TrustRouteRule>> rules) =>
        [.. rules.Select(r => r.Key.Method + " " + r.Key.Pattern).Order(StringComparer.Ordinal)];

    private static string[] Sorted(params string[] routes) => [.. routes.Order(StringComparer.Ordinal)];

    private static string[] WithPrefix(params string[] routes) =>
        Sorted([.. routes.Select(r => { var parts = r.Split(' ', 2); return parts[0] + " " + Prefix[..^1] + parts[1]; })]);

    [Fact]
    public async Task EveryRoute_IsMapped()
    {
        await using var host = await StartAsync();
        var missing = GroupEndpoints(host).Where(e => !TrustRouteMap.Routes.ContainsKey(e)).Select(e => e.Method + " " + e.Pattern).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "Routes without a TrustRouteMap entry:\n" + string.Join("\n", missing));
    }

    [Fact]
    public async Task MapHasNoStaleEntries()
    {
        await using var host = await StartAsync();
        var real = Endpoints(host).ToHashSet();
        var stale = TrustRouteMap.Routes.Keys.Where(k => !real.Contains(k)).Select(e => e.Method + " " + e.Pattern).Order(StringComparer.Ordinal).ToList();
        Assert.True(stale.Count == 0, "TrustRouteMap entries without an endpoint:\n" + string.Join("\n", stale));
        Assert.DoesNotContain(TrustRouteMap.Routes.Keys, TrustRouteMap.OutsideGroup.Contains);
        Assert.DoesNotContain(TrustRouteMap.Streams, s => !real.Contains(s));
        Assert.DoesNotContain(TrustRouteMap.OutsideGroup, o => !real.Contains(o));
    }

    [Fact]
    public void ExemptGets_AreExactlyHealthAndTrustStatus() =>
        Assert.Equal(WithPrefix("GET /health", "GET /trust/status"),
            Keys(TrustRouteMap.Routes.Where(r => r.Key.Method == "GET" && r.Value is TrustRouteRule.Exempt)));

    [Fact]
    public void ExemptRoutes_AreExactlyTheClosedList() =>
        Assert.Equal(WithPrefix("GET /health", "GET /trust/status", "POST /emergency-stop", "POST /trust/challenges", "POST /trust/challenges/{id}/proofs", "POST /trust/suspect"),
            Keys(TrustRouteMap.Routes.Where(r => r.Value is TrustRouteRule.Exempt)));

    [Fact]
    public void SelfAuthorizedRoutes_AreExactlyTheClosedList() =>
        Assert.Equal(WithPrefix("POST /approvals/{id}/approve", "POST /missions/{id}/approve", "POST /opportunity-experiments/{id}/approve",
                "POST /opportunity-experiments/actions/{actionId}/approve", "POST /trust/rules/changes", "POST /trust/pending/{id}/cancel",
                "POST /trust/duress-phrase", "POST /trust/factors/{id}/revoke"),
            Keys(TrustRouteMap.Routes.Where(r => r.Value is TrustRouteRule.SelfAuthorized)));

    [Fact]
    public void ChatReadGets_AreExactlyTheStatusList() =>
        Assert.Equal(WithPrefix("GET /status", "GET /config", "GET /capabilities", "GET /emergency-stop", "GET /permissions"),
            Keys(TrustRouteMap.Routes.Where(r => r.Key.Method == "GET" && r.Value is TrustRouteRule.Zone { ZoneId: ZoneIds.Chat })));

    [Fact]
    public async Task StreamRoutes_AreExactlyTheEventsGets()
    {
        await using var host = await StartAsync();
        var events = GroupEndpoints(host).Where(e => e.Method == "GET" && e.Pattern.EndsWith("/events", StringComparison.Ordinal)).Order().ToList();
        Assert.Equal(events, TrustRouteMap.Streams.Order().ToList());
        Assert.Equal(WithPrefix("GET /events", "GET /graph/events", "GET /research/{id}/events", "GET /voice/events"),
            Sorted([.. TrustRouteMap.Streams.Select(s => s.Method + " " + s.Pattern)]));
        Assert.All(TrustRouteMap.Streams, s => Assert.True(TrustRouteMap.Routes.ContainsKey(s), "stream without a rule: " + s));
    }

    [Fact]
    public async Task OutsideGroup_EveryMethod_OnlyPanelPagesLoginAndLogout()
    {
        await using var host = await StartAsync();
        var outside = Endpoints(host).Where(e => !e.Pattern.StartsWith(Prefix, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(outside, e => !TrustRouteMap.OutsideGroup.Contains(e));
        Assert.Equal(Sorted("GET /assistant", "GET /assistant/login", "POST /v1/assistant/panel/login-code", "POST /v1/assistant/panel/logout"),
            Sorted([.. TrustRouteMap.OutsideGroup.Select(o => o.Method + " " + o.Pattern)]));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    [InlineData("OPTIONS")]
    [InlineData("TRACE")]
    public void Unmapped_ResolvesToStrongest(string method)
    {
        var rule = TrustRouteMap.For(method, "/v1/assistant/not-a-real-route/{id}");
        Assert.Equal(new TrustRouteRule.Zone(ZoneIds.Control, ZoneOperation.Write), rule);
    }

    [Fact]
    public void Head_FollowsTheGetEntry() =>
        Assert.Equal(TrustRouteMap.For("GET", "/v1/assistant/status"), TrustRouteMap.For("HEAD", "/v1/assistant/status"));

    // The closed list of routes that widen what the assistant can do or loosen a rule (reviewed by the owner).
    // EVERY NEW widening route must be added here: a route mapped weaker than control Write fails this test.
    // Reviewed and kept weaker, with the reason: POST /tools and POST /models (a new row is created Off / Experimental, never primary),
    // POST /mcp/servers/{id}/refresh (the server was registered under control Write, its tools come in Off), POST /models/discover
    // (uses the key the caller sends), POST /owner-rules and /owner-rules/proposals (a proposal is not in force), narrowing routes (delete, pause, stop).
    public static TheoryData<string> WideningRoutes() => new()
    {
        "DELETE /emergency-stop", "POST /start", "POST /resume", "PATCH /config", "PUT /capabilities/research-web", "PUT /capabilities/voice-microphone",
        "PUT /perception/capabilities/{kind}", "PATCH /permissions", "PATCH /policies/{id}", "PUT /executors/rules", "PUT /autonomy/limits",
        "PUT /missions/{id}/limits", "PUT /budget/settings", "PUT /budget/usage-caps", "PUT /budget/model-caps", "POST /owner-rules/{id}/activate",
        "POST /owner-rules/{id}/revoke", "PUT /mcp/servers/{id}/allowlist", "PUT /opportunities/analysis-switch",
        // Aliases of the routes above (TRUST11A fix round): same state change through a generic or neighbouring route.
        "POST /nodes/{id}/actions/{action}", "PATCH /nodes/{id}/config", "PATCH /tools/{id}", "PATCH /owner-rules/{id}", "PATCH /models/{id}",
        "POST /tools/import", "POST /mcp/servers", "POST /rollback/{id}", "PUT /orchestrator/settings",
    };

    // TRUST11B3 (O1): the entry must exist (a missing row is a KeyNotFound, red), never the strongest-rule fallback of For().
    [Theory]
    [MemberData(nameof(WideningRoutes))]
    public void Widening_Routes_AreControlWrite(string route)
    {
        var parts = route.Split(' ', 2);
        Assert.Equal(new TrustRouteRule.Zone(ZoneIds.Control, ZoneOperation.Write), TrustRouteMap.Routes[(parts[0], Prefix[..^1] + parts[1])]);
    }

    [Fact]
    public async Task EveryGroupEndpoint_HasFilterMarker()
    {
        await using var host = await StartAsync();
        var group = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } raw && raw.StartsWith(Prefix, StringComparison.Ordinal) && !TrustRouteMap.OutsideGroup.Any(o => o.Pattern == raw)).ToList();
        var outside = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Except(group).ToList();

        Assert.True(group.Count > 100, $"only {group.Count} group endpoints found");
        Assert.DoesNotContain(group, e => e.Metadata.GetMetadata<OwnerRouteTrustFilterMarker>() is null);
        Assert.DoesNotContain(outside, e => e.Metadata.GetMetadata<OwnerRouteTrustFilterMarker>() is not null);
    }

    [Fact]
    public void GateCovered_IsTheVettedClosedSet() =>
        Assert.Equal(
            WithPrefix("GET /memory", "PATCH /models/{id}", "PATCH /tools/{id}", "POST /mcp/servers", "POST /memory/propose", "POST /rollback/{id}", "POST /tools/import"),
            Sorted([.. TrustRouteMap.GateCovered.Select(g => g.Method + " " + g.Pattern)]));

    [Fact]
    public void GateCovered_RoutesAreZoneRules_AndTheChatConfirmIsExcluded()
    {
        Assert.All(TrustRouteMap.GateCovered, g => Assert.True(TrustRouteMap.Routes.GetValueOrDefault(g) is TrustRouteRule.Zone, "GateCovered route without a Zone rule: " + g));
        Assert.DoesNotContain(TrustRouteMap.GateCovered, g => g.Pattern.Contains("/chat/proposals/", StringComparison.Ordinal));
        Assert.All(TrustRouteTable.GateCovered, g => Assert.False(string.IsNullOrWhiteSpace(g.Reason), "GateCovered route without a reason: " + g.Route));
    }
}
