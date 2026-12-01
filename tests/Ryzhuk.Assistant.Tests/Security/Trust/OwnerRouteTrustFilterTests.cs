using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api.Trust;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Ryzhuk.Assistant.Tests.Tray;
using Ryzhuk.Assistant.Tray;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>TRUST11B2: the group filter on <c>/v1/assistant</c>, on an in-process host built like production (Enforce with fake signer, fake place evidence, fake factors).</summary>
[Trait("Category", "Slow")]
public sealed partial class OwnerRouteTrustFilterTests : IDisposable
{
    private const string Api = "/v1/assistant";
    private const string ProofHeader = "X-Ryzhuk-Trust-Challenge";
    private static readonly PlaceSignal[] Home = [PlaceSignal.ConsoleSession, PlaceSignal.PcDeviceKeyVerified, PlaceSignal.HomeNetworkMatched];
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    private sealed class FakeEvidence(PlaceSignal signal) : IPlaceEvidenceProvider
    {
        public PlaceSignal Signal { get; } = signal;

        public bool Attests(HttpContext http) => true;
    }

    private sealed class UpProbe(TrustComponent component) : ITrustComponentProbe
    {
        public TrustComponent Component { get; } = component;

        public bool IsAvailable() => true;
    }

    private sealed class PassthroughProtector : IDuressKeyProtector
    {
        public byte[] Protect(byte[] key) => [.. key];

        public byte[] Unprotect(byte[] stored) => [.. stored];
    }

    private sealed class ThrowingAuthorizer : IZoneAuthorizer
    {
        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx) => throw new InvalidOperationException("boom");
    }

    private async Task<OwnerApiHost> StartAsync(bool enforce = true, bool home = false, MutableClock? clock = null, bool componentsUp = true, Action<IServiceCollection>? configure = null, Action<RouteGroupBuilder>? extra = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-routefilter-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        _roots.Add(root + "-work");
        var host = await OwnerApiHost.StartAsync(root, services =>
        {
            services.RemoveAll<ITrustSettingsSource>();
            services.AddSingleton<ITrustSettingsSource>(new FakeTrustSettings());
            services.RemoveAll<IFactorVerifier>();
            foreach (var factor in new[] { FactorId.A, FactorId.B, FactorId.C })
            {
                services.AddSingleton<IFactorVerifier>(new FakeFactorVerifier(factor));
            }

            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }

            if (componentsUp)
            {
                services.RemoveAll<ITrustComponentProbe>();
                services.AddSingleton<ITrustComponentProbe>(sp => new EngineTrustProbe(sp.GetRequiredService<ITrustEngine>()));
                services.AddSingleton<ITrustComponentProbe>(new UpProbe(TrustComponent.Tpm));
                services.AddSingleton<ITrustComponentProbe>(new UpProbe(TrustComponent.Vault));
            }

            services.RemoveAll<ISilentAlarmSender>();
            services.AddSingleton<ISilentAlarmSender>(new RecordingSilentSender());
            services.RemoveAll<IDuressKeyProtector>();
            services.AddSingleton<IDuressKeyProtector>(new PassthroughProtector());
            services.AddSingleton<IRuleSetSigner>(new FakeRuleSetSigner(SignerAssurance.UserPresence, "up-key"));
            services.RemoveAll<IRuleVersionAnchor>();
            services.AddSingleton<IRuleVersionAnchor>(new FakeRuleVersionAnchor());
            if (home)
            {
                foreach (var place in Home)
                {
                    services.AddSingleton<IPlaceEvidenceProvider>(new FakeEvidence(place));
                }
            }

            configure?.Invoke(services);
        }, extra);
        if (enforce)
        {
            var rules = host.Services.GetRequiredService<ZoneRuleSetProvider>();
            rules.Save(rules.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Enforcement = TrustEnforcement.Enforce }, null);
            rules.Reload();
        }

        return host;
    }

    private static async Task<(int Status, string Text)> SendAsync(OwnerApiHost host, HttpMethod method, string path, object? body = null, string? cookie = null, string? challenge = null)
    {
        var request = host.Request(method, Api + path, body, bearer: cookie is null);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", PanelSessionStore.CookieName + "=" + cookie);
            request.Headers.Add("Sec-Fetch-Site", "same-origin");
        }

        if (challenge is not null)
        {
            request.Headers.Add(ProofHeader, challenge);
        }

        using var response = await host.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static string TextOf(string body) => Json(body).GetProperty("trust").GetProperty("transaction_text").GetString()!;

    /// <summary>A panel session raised to L2 with factor A (Casa: A alone gives L2).</summary>
    private static async Task<string> PanelL2Async(OwnerApiHost host)
    {
        var sessions = host.Services.GetRequiredService<PanelSessionStore>();
        var cookie = sessions.TryRedeemCode(sessions.IssueLoginCode())!;
        await ProveAsync(host, cookie, "Open the session", "A");
        return cookie;
    }

    /// <summary>Issues a challenge for <paramref name="text"/> and proves the factors; returns the challenge id.</summary>
    private static async Task<string> ProveAsync(OwnerApiHost host, string? cookie, string text, params string[] factors)
    {
        var issued = await SendAsync(host, HttpMethod.Post, "/trust/challenges", new { zone = "rules", op = "loosen", transaction_text = text }, cookie);
        Assert.Equal(200, issued.Status);
        var id = Json(issued.Text).GetProperty("challenge_id").GetString()!;
        foreach (var factor in factors)
        {
            var proof = await SendAsync(host, HttpMethod.Post, "/trust/challenges/" + id + "/proofs", new { factor, payload = "918273" }, cookie);
            Assert.Equal("verified", Json(proof.Text).GetProperty("outcome").GetString());
        }

        return id;
    }

    // Read through the services, not HTTP: a read over HTTP goes through the filter under test.
    private static string Presence(OwnerApiHost host) => host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantService>().GetConfig().PresenceMode;

    private static bool StopActive(OwnerApiHost host) => host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Capabilities.CapabilityEmergencyStop>().IsActive;

    public static TheoryData<string, string, string, object?> OwnerWrites => new()
    {
        { "DELETE", "/emergency-stop", "stop", null },
        { "POST", "/resume", "resume", null },
        { "PATCH", "/config", "config", new { presence_mode = "focus" } },
        { "PUT", "/capabilities/research-web", "research-web", new { enabled = true } },
        { "PUT", "/perception/capabilities/screen", "perception", new { enabled = true } },
        { "PUT", "/capabilities/voice-microphone", "microphone", new { enabled = true } },
        { "POST", "/research", "research", new { question = "what is a test" } },
        { "POST", "/opportunity-experiments/exp-1/run", "experiment-run", null },
    };

    [Theory]
    [MemberData(nameof(OwnerWrites))]
    public async Task OwnerRoute_EnforceWithoutProof_Is428AndNotExecuted(string method, string path, string kind, object? body)
    {
        await using var host = await StartAsync();
        if (kind == "stop")
        {
            Assert.Equal(200, (await SendAsync(host, HttpMethod.Post, "/emergency-stop", null)).Status);
            Assert.True(StopActive(host));
        }

        var presenceBefore = Presence(host);
        var (status, text) = await SendAsync(host, new HttpMethod(method), path, body);

        Assert.True(status == 428, $"{method} {path} gave {status}: {text}");
        Assert.StartsWith(method + " " + Api + path.Split('?')[0].Replace("exp-1", "{id}", StringComparison.Ordinal).Replace("/screen", "/{kind}", StringComparison.Ordinal), TextOf(text), StringComparison.Ordinal);
        Assert.Equal(presenceBefore, Presence(host));
        if (kind == "stop")
        {
            Assert.True(StopActive(host));
        }

        if (kind == "research-web")
        {
            Assert.False(host.Services.GetRequiredService<Ryzhuk.Assistant.Core.Research.ResearchWebSwitch>().GetState().Enabled);
        }
    }

    public static TheoryData<string> ReadPaths => new()
    {
        "/working-memory/search?q=alpha",
        "/working-memory/abc/history",
        "/working-memory/snapshots",
        "/memory",
        "/research/r1",
        "/missions",
        "/opportunities",
        "/opportunity-experiments/e1",
    };

    [Theory]
    [MemberData(nameof(ReadPaths))]
    public async Task Read_EnforceWithoutProof_Is428(string path)
    {
        await using var host = await StartAsync();

        var (status, text) = await SendAsync(host, HttpMethod.Get, path);

        Assert.True(status == 428, $"GET {path} gave {status}: {text}");
        Assert.DoesNotContain("\"items\"", text, StringComparison.Ordinal);
        Assert.Contains(host.Audit("trust.zone."), r => r.Outcome == "denied" && r.Detail.Contains("op=Read", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(ReadPaths))]
    public async Task Reads_AtHomeWithLevel2_Are200(string path)
    {
        await using var host = await StartAsync(home: true);
        var cookie = await PanelL2Async(host);

        var (status, text) = await SendAsync(host, HttpMethod.Get, path, cookie: cookie);

        Assert.True(status != 428 && !text.Contains("trust_unavailable", StringComparison.Ordinal), $"GET {path} gave {status}: {text}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BearerOnlyTrayPolls_Enforce_Are200(bool home)
    {
        await using var host = await StartAsync(home: home);

        foreach (var path in new[] { "/status", "/config", "/capabilities", "/emergency-stop", "/permissions" })
        {
            var (status, text) = await SendAsync(host, HttpMethod.Get, path);
            Assert.True(status == 200, $"GET {path} gave {status}: {text}");
        }

        Assert.Equal(428, (await SendAsync(host, HttpMethod.Get, "/events")).Status);
    }

    [Fact]
    public async Task ProofHeader_ValidProof_ExecutesOnce()
    {
        await using var host = await StartAsync(home: true);
        var body = new { presence_mode = "focus" };
        var (first, firstText) = await SendAsync(host, HttpMethod.Patch, "/config", body);
        Assert.Equal(428, first);
        var challenge = await ProveAsync(host, null, TextOf(firstText), "A", "B");

        var proven = await SendAsync(host, HttpMethod.Patch, "/config", body, challenge: challenge);
        var again = await SendAsync(host, HttpMethod.Patch, "/config", body, challenge: challenge);

        Assert.True(proven.Status == 200, $"proven call gave {proven.Status}: {proven.Text}");
        Assert.Equal("focus", Presence(host));
        Assert.Equal(428, again.Status);
    }

    [Theory]
    [InlineData("a\tb")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123012345678901234567890123456789012345678901234567890123456789012301234567890123456789012345678901234567890123456789012345678901230123456789012345678901234567890123456789012345678901234567890123x")]
    public async Task ProofHeader_Hostile_Is400InvalidRequest(string challenge)
    {
        await using var host = await StartAsync();
        var request = host.Request(HttpMethod.Patch, Api + "/config", new { presence_mode = "focus" });
        request.Headers.TryAddWithoutValidation(ProofHeader, challenge);
        using var response = await host.SendAsync(request);

        Assert.Equal(400, (int)response.StatusCode);
        Assert.Equal("invalid_request", Json(await response.Content.ReadAsStringAsync()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task OversizeBody_Is413PayloadTooLarge_AndNotExecuted()
    {
        await using var host = await StartAsync();

        var (status, text) = await SendAsync(host, HttpMethod.Post, "/research", new { question = new string('x', 1024 * 1024 + 16) });

        Assert.Equal(413, status);
        Assert.Equal("payload_too_large", Json(text).GetProperty("error").GetString());
    }

    [Fact]
    public async Task QueryKeyNotAscii_EnforceIs400_AndShadowRunsWithAnAuditEntry()
    {
        await using var enforce = await StartAsync();
        var refused = await SendAsync(enforce, HttpMethod.Get, "/working-memory/search?%E2%84%AA=1");
        Assert.Equal(400, refused.Status);
        Assert.Equal(TrustRequestText.QueryKeyNotAsciiCode, Json(refused.Text).GetProperty("error").GetString());
        Assert.Empty(enforce.Audit("trust.zone."));

        await using var shadow = await StartAsync(enforce: false);
        var allowed = await SendAsync(shadow, HttpMethod.Get, "/working-memory/search?%E2%84%AA=1");
        Assert.NotEqual(400, allowed.Status);
        Assert.Contains(shadow.Audit("trust.shadow"), r => r.Detail.Contains(TrustRequestText.QueryKeyNotAsciiCode, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmergencyStopPost_WorksWithoutProofAndWithEngineDown()
    {
        await using var host = await StartAsync();
        TestDirectories.ReplaceFileWithDirectory(host.Services.GetRequiredService<AssistantDataPaths>().TrustDatabasePath);

        var (status, text) = await SendAsync(host, HttpMethod.Post, "/emergency-stop", null);

        Assert.True(status == 200, $"POST /emergency-stop gave {status}: {text}");
        Assert.True(StopActive(host));
    }

    [Fact]
    public async Task Exempt_AuditsAtMostOncePerMinutePerRoute()
    {
        var clock = new MutableClock();
        await using var host = await StartAsync(clock: clock);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(200, (await SendAsync(host, HttpMethod.Get, "/health")).Status);
        }

        Assert.Single(host.Audit("trust.route.exempt"));
        clock.Advance(TimeSpan.FromSeconds(61));
        await SendAsync(host, HttpMethod.Get, "/health");
        Assert.Equal(2, host.Audit("trust.route.exempt").Count);
    }

    [Theory]
    [MemberData(nameof(OwnerWrites))]
    public async Task Shadow_OwnerRoutesBehaveAsToday(string method, string path, string kind, object? body)
    {
        var clock = new MutableClock();
        await using var host = await StartAsync(enforce: false, clock: clock);
        if (kind == "stop")
        {
            Assert.Equal(200, (await SendAsync(host, HttpMethod.Post, "/emergency-stop", null)).Status);
        }

        var (status, text) = await SendAsync(host, new HttpMethod(method), path, body);

        Assert.NotEqual(428, status);
        Assert.NotEqual(503, status);
        Assert.True(host.Audit("trust.shadow").Count >= 1, $"no trust.shadow entry after {method} {path} ({status}): {text}");
    }

    [Fact]
    public async Task Shadow_TenEqualRequests_AuditOnce()
    {
        var clock = new MutableClock();
        await using var host = await StartAsync(enforce: false, clock: clock);

        for (var i = 0; i < 10; i++)
        {
            await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "work" });
        }

        Assert.Single(host.Audit("trust.shadow"));
        // The zone authorizer's own entries are throttled too: at most one per kind for ten equal requests.
        Assert.All(host.Audit("trust.zone.").GroupBy(r => r.Action), g => Assert.True(g.Count() == 1, $"{g.Key} was written {g.Count()} times for 10 equal requests"));
        clock.Advance(TimeSpan.FromSeconds(61));
        await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "work" });
        Assert.Equal(2, host.Audit("trust.shadow").Count);
    }

    [Fact]
    public async Task Shadow_AllowedRead_WritesNoShadowEntry()
    {
        await using var host = await StartAsync(enforce: false);

        Assert.Equal(200, (await SendAsync(host, HttpMethod.Get, "/status")).Status);

        Assert.Empty(host.Audit("trust.shadow"));
    }

    /// <summary>A body with no length (sent chunked), so the route cap can only be enforced while reading or on the buffered copy.</summary>
    private sealed class ChunkedJson(string json) : HttpContent
    {
        private readonly byte[] _bytes = System.Text.Encoding.UTF8.GetBytes(json);

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    // Route, handler cap, body fields, status over the cap (413 or the 400 some handlers always gave), status under it.
    public static TheoryData<string, string, int, string, int, int> ChunkedRoutes => new()
    {
        { "PUT", "/missions/m-1/limits", 8 * 1024, "\"max_steps\":1", 413, 422 },
        { "PUT", "/capabilities/research-web", 1024, "\"enabled\":false", 400, 200 },
        { "PUT", "/capabilities/voice-microphone", 1024, "\"enabled\":false", 400, 200 },
        { "PATCH", "/owner-rules/r-1", 64 * 1024, "\"text\":\"x\"", 413, 400 },
    };

    [Theory]
    [MemberData(nameof(ChunkedRoutes))]
    public async Task ChunkedBody_OverRouteCap_StillRefusedAfterFilterRead(string method, string path, int cap, string fields, int expectedOver, int expectedUnder)
    {
        await using var host = await StartAsync(enforce: false);

        async Task<int> SendChunkedAsync(string pad)
        {
            var request = host.Request(new HttpMethod(method), Api + path);
            request.Content = new ChunkedJson("{\"pad\":\"" + pad + "\"," + fields + "}");
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            request.Headers.TransferEncodingChunked = true;
            using var response = await host.SendAsync(request);
            return (int)response.StatusCode;
        }

        // Valid bodies apart from the cap: past it the handler must refuse, below it the same body is handled as without the filter.
        var over = await SendChunkedAsync(new string('a', cap + 1));
        var under = await SendChunkedAsync("a");

        Assert.True(over == expectedOver, $"{method} {path} chunked over the {cap} byte cap gave {over}, expected {expectedOver}");
        Assert.True(under == expectedUnder, $"{method} {path} chunked under the cap gave {under}, expected {expectedUnder}");
    }

    [Fact]
    public async Task TrustUnavailable_Enforce_Is503()
    {
        await using var host = await StartAsync(componentsUp: false);

        var (status, text) = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" });

        Assert.Equal(503, status);
        Assert.Equal("trust_unavailable", Json(text).GetProperty("error").GetString());
        Assert.NotEqual("focus", Presence(host));
    }

    [Fact]
    public async Task FilterException_Is503NotExecuted()
    {
        await using var host = await StartAsync(configure: services =>
        {
            services.RemoveAll<IZoneAuthorizer>();
            services.AddSingleton<IZoneAuthorizer>(new ThrowingAuthorizer());
        });
        var before = Presence(host);

        var (status, text) = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" });

        Assert.Equal(503, status);
        Assert.Equal("trust_unavailable", Json(text).GetProperty("error").GetString());
        Assert.Equal(before, Presence(host));
    }

    [Fact]
    public async Task FilterOwnCatch_Is503NotExecuted()
    {
        // The fault is in the filter itself, before ApproveRouteGuard.Authorize (which has its own catch) is reached.
        await using var host = await StartAsync(configure: services =>
        {
            services.RemoveAll<OperationProofStash>();
            services.AddSingleton<OperationProofStash>(_ => throw new InvalidOperationException("stash down"));
        });
        var before = Presence(host);

        var (status, text) = await SendAsync(host, HttpMethod.Patch, "/config", new { presence_mode = "focus" });

        Assert.Equal(503, status);
        Assert.Equal("trust_unavailable", Json(text).GetProperty("error").GetString());
        Assert.Equal(before, Presence(host));
    }

    [Fact]
    public async Task TrayStop_EnforceAndTrustDown_EngagesStop()
    {
        await using var host = await StartAsync();
        TestDirectories.ReplaceFileWithDirectory(host.Services.GetRequiredService<AssistantDataPaths>().TrustDatabasePath);
        var address = new Uri(host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var http = new HttpClient();
        var controller = new TrayController(http, new Uri($"http://127.0.0.1:{address.Port}/v1/assistant"), new FixedTokenSource(host.Token), FakeHostListenerVerifier.Ours());

        // A real tray polls the status before the owner can press stop: that first poll pays the cold-start cost (connection, first
        // request of the host), so the stop itself is held to the tray's real 5 s deadline on a warm host. Its outcome does not matter here.
        _ = await controller.RefreshAsync();
        var result = await controller.StopAsync();

        Assert.True(result.Success, $"tray stop failed: {result.Message}");
        Assert.True(StopActive(host));
    }

    private static void ProbeRoutes(RouteGroupBuilder group)
    {
        group.MapGet("/unmapped-probe", () => Results.Ok(new { ran = true }));
        group.MapPost("/unmapped-probe", () => Results.Ok(new { ran = true }));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task UnmappedRoute_GetsStrongest(string method)
    {
        await using var host = await StartAsync(home: true, extra: ProbeRoutes);
        var cookie = await PanelL2Async(host);

        var (status, text) = await SendAsync(host, new HttpMethod(method), "/unmapped-probe", method == "POST" ? new { a = 1 } : null, cookie);

        var strongest = ZoneRuleSet.Strongest(Place.Casa);
        Assert.Equal(428, status);
        Assert.Equal(strongest.AnyOf.Select(set => set.ToString()).ToArray(), Json(text).GetProperty("trust").GetProperty("any_of").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Contains(host.Audit("trust.route.unmapped"), r => r.Detail.Contains("/unmapped-probe", StringComparison.Ordinal));
    }
}
