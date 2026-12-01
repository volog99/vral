using System.Net;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-019c: protocol negotiation with the Ryzhuk OS adapter and the rule that the legacy peer-token
/// protocol travels ONLY toward loopback IP literals. Handlers are fakes that record every
/// Authorization header; no real network except one loopback HttpListener pair for the redirect test.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsProtocolNegotiationTests
{
    private const string Token = "test-peer-token-019c";
    private const string StateJson = """{"ryzhuk_os_version":"test","governor_mode":"normal","emergency":{"writes_blocked":false}}""";

    // ------------------------------------------------------------------ endpoint classification

    [Theory]
    [InlineData("http://127.0.0.1:8801/api/assistant-adapter/v1", true)]
    [InlineData("http://127.1.2.3:9/a", true)]
    [InlineData("https://127.255.255.254/a", true)]
    [InlineData("http://[::1]:8801/a", true)]
    // IPv4-mapped IPv6 loopback is treated as loopback: it is mapped to IPv4 first and then must be in 127.0.0.0/8.
    [InlineData("http://[::ffff:127.0.0.1]:8801/a", true)]
    [InlineData("http://[::ffff:10.0.0.1]:8801/a", false)]
    // Alternative IPv4 spellings are normalized by System.Uri to dotted-quad 127.0.0.1 BEFORE connecting, so they are loopback.
    [InlineData("http://0x7f.1/a", true)]
    [InlineData("http://2130706433/a", true)]
    [InlineData("http://127.1/a", true)]
    // A trailing dot makes it a DNS name (not an IP literal): not loopback, no token.
    [InlineData("http://127.0.0.1./a", false)]
    // A zone id scopes the address to an interface: not a plain loopback literal, fail closed.
    [InlineData("http://[::1%251]:8801/a", false)]
    [InlineData("http://localhost:8801/a", false)]
    [InlineData("http://LOCALHOST/a", false)]
    [InlineData("http://10.0.0.5/a", false)]
    [InlineData("http://192.168.1.2:8801/a", false)]
    [InlineData("https://example.com/a", false)]
    [InlineData("http://127.0.0.1.example.com/a", false)]
    public void Classify_marks_only_loopback_ip_literals(string url, bool loopback)
    {
        var endpoint = RyzhukOsEndpointClassifier.Classify(url);

        Assert.True(endpoint.IsValid);
        Assert.Equal(loopback, endpoint.IsLoopback);
    }

    [Theory]
    [InlineData("http://user:pw@127.0.0.1:8801/a")]
    [InlineData("http://user@127.0.0.1:8801/a")]
    [InlineData("http://127.0.0.1@evil.example/a")]
    [InlineData("ftp://127.0.0.1/a")]
    [InlineData("file:///c:/x")]
    [InlineData("not a url")]
    [InlineData("")]
    public void Classify_rejects_userinfo_unknown_schemes_and_garbage(string url)
    {
        var endpoint = RyzhukOsEndpointClassifier.Classify(url);

        Assert.False(endpoint.IsValid);
        Assert.False(endpoint.IsLoopback);
    }

    // ------------------------------------------------------------------ negotiation of /identity

    [Theory]
    [InlineData("""{"protocolVersion":"1.0"}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""{"protocolVersion":"1.1"}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""{"protocol_version":"1.0"}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""{"protocolVersion":"1.0","protocolVersions":["1.0","1.2"]}""", RyzhukOsProtocolNegotiation.Signed12)]
    [InlineData("""{"protocolVersion":"1.0","protocol_versions":["1.2"]}""", RyzhukOsProtocolNegotiation.Signed12)]
    [InlineData("""{"protocolVersion":"1.2"}""", RyzhukOsProtocolNegotiation.Signed12)]
    [InlineData("""{"protocolVersions":["9.9"]}""", RyzhukOsProtocolNegotiation.Unsupported)]
    [InlineData("""{"protocolVersion":"9.9","protocolVersions":["9.9","8.1"]}""", RyzhukOsProtocolNegotiation.Unsupported)]
    [InlineData("""{"protocolVersion":"9.9","protocolVersions":["1.1"]}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""{"protocol":"rz.integration.peer"}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""{"protocolVersions":[]}""", RyzhukOsProtocolNegotiation.Legacy)]
    [InlineData("""[]""", RyzhukOsProtocolNegotiation.Legacy)]
    public void Negotiate_reads_the_advertised_versions(string identityJson, RyzhukOsProtocolNegotiation expected)
    {
        using var doc = JsonDocument.Parse(identityJson);

        Assert.Equal(expected, RyzhukOsProtocolNegotiator.Negotiate(doc.RootElement));
    }

    // ------------------------------------------------------------------ token only toward loopback

    [Theory]
    [InlineData("http://127.0.0.1:8801/api/assistant-adapter/v1")]
    [InlineData("http://127.1.2.3:8801/api/assistant-adapter/v1")]
    [InlineData("http://[::1]:8801/api/assistant-adapter/v1")]
    [InlineData("http://[::ffff:127.0.0.1]:8801/api/assistant-adapter/v1")]
    public async Task Loopback_endpoint_sends_the_peer_token(string baseUrl)
    {
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, StateJson));

        var result = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Ok, result.Outcome);
        var call = Assert.Single(env.Handler.Calls);
        Assert.Equal("Bearer " + Token, call.Authorization);
    }

    [Theory]
    [InlineData("http://0x7f.1:8801/api/assistant-adapter/v1")]
    [InlineData("http://2130706433:8801/api/assistant-adapter/v1")]
    [InlineData("http://127.1:8801/api/assistant-adapter/v1")]
    public async Task Alternative_ipv4_spellings_connect_to_the_normalized_loopback_host(string baseUrl)
    {
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, StateJson));

        await env.Client.GetStateAsync(CancellationToken.None);

        var call = Assert.Single(env.Handler.Calls);
        Assert.Equal("127.0.0.1", call.Host);
        Assert.Equal("Bearer " + Token, call.Authorization);
    }

    [Theory]
    [InlineData("http://127.0.0.1.:8801/api/assistant-adapter/v1")]
    [InlineData("http://[::1%251]:8801/api/assistant-adapter/v1")]
    public async Task Trailing_dot_and_zone_id_hosts_never_carry_the_token(string baseUrl)
    {
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, """{"protocolVersion":"1.0"}"""));

        var state = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsProtocolCodes.Insecure, state.Error);
        Assert.NotEmpty(env.Handler.Calls);
        Assert.All(env.Handler.Calls, call => Assert.Null(call.Authorization));
    }

    [Fact]
    public async Task Transmit_refuses_to_attach_a_token_to_a_non_loopback_target_even_if_asked()
    {
        using var env = new Env("http://127.0.0.1:8801/api/assistant-adapter/v1", request => Json(HttpStatusCode.OK, StateJson));
        var transmit = typeof(RyzhukOsAdapterClient).GetMethod("TransmitAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        var task = (Task)transmit.Invoke(env.Client,
            [HttpMethod.Get, "http://10.9.9.9:8801/api", "state", null, null, Token, CancellationToken.None, null, true, RyzhukOsAdapterClient.MaxResponseBytes])!;
        await task;
        var raw = task.GetType().GetProperty("Result")!.GetValue(task)!;

        Assert.Equal(RyzhukOsProtocolCodes.Insecure, raw.GetType().GetProperty("Error")!.GetValue(raw));
        Assert.Empty(env.Handler.Calls);
    }

    [Fact]
    public async Task Non_loopback_failed_probe_is_cached_briefly_and_probed_again_after_the_ttl()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        var clock = new MutableClock(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.NotFound, """{"error":"no"}"""), clock);

        for (var i = 0; i < 3; i++)
        {
            var result = await env.Client.GetStateAsync(CancellationToken.None);
            Assert.Equal(RyzhukOsProtocolCodes.Insecure, result.Error);
        }

        Assert.Single(env.Handler.Calls);

        clock.Advance(RyzhukOsAdapterClient.FailedProbeTtl + TimeSpan.FromSeconds(1));
        await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(2, env.Handler.Calls.Count);
    }

    [Fact]
    public async Task Non_loopback_unreachable_probe_is_cached_briefly_too()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.ServiceUnavailable, """{"error":"down"}"""));

        var first = await env.Client.GetStateAsync(CancellationToken.None);
        var second = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, first.Outcome);
        Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, second.Outcome);
        Assert.Single(env.Handler.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"protocolVersion":"1.0"}""")]
    [InlineData(HttpStatusCode.OK, """{"protocolVersions":["9.9"]}""")]
    [InlineData(HttpStatusCode.NotFound, """{"error":"no"}""")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"no"}""")]
    [InlineData(HttpStatusCode.Found, "")]
    public async Task Non_loopback_peer_answering_never_makes_ryzhuk_os_reachable(HttpStatusCode status, string body)
    {
        using var env = new Env("http://10.1.2.3:8801/api/assistant-adapter/v1", request => Json(status, body));
        env.Reachability.Update(true);

        await env.Client.GetStateAsync(CancellationToken.None);
        Assert.False(env.Reachability.IsReachable);

        env.Reachability.Update(true);
        await env.Client.GetIdentityAsync(CancellationToken.None);
        Assert.False(env.Reachability.IsReachable);
    }

    [Theory]
    [InlineData("http://localhost:8801/api/assistant-adapter/v1")]
    [InlineData("http://10.0.0.5:8801/api/assistant-adapter/v1")]
    [InlineData("http://192.168.1.2:8801/api/assistant-adapter/v1")]
    [InlineData("https://ryzhuk.example.com/api/assistant-adapter/v1")]
    [InlineData("http://[::ffff:10.0.0.1]:8801/api/assistant-adapter/v1")]
    public async Task Non_loopback_endpoint_never_carries_the_token_and_fails_closed(string baseUrl)
    {
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, """{"protocolVersion":"1.0"}"""));

        var state = await env.Client.GetStateAsync(CancellationToken.None);
        var task = await env.Client.CreateTaskAsync(
            new RyzhukOsTaskRequest { Office = "o", Title = "t" }, ActionOriginType.OwnerCommand, "test", "cmd-1", CancellationToken.None);
        var identity = await env.Client.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.ClientError, state.Outcome);
        Assert.Equal(RyzhukOsProtocolCodes.Insecure, state.Error);
        Assert.Equal(RyzhukOsProtocolCodes.Insecure, task.Error);
        Assert.NotNull(identity);
        Assert.NotEmpty(env.Handler.Calls);
        Assert.All(env.Handler.Calls, call =>
        {
            Assert.Null(call.Authorization);
            Assert.EndsWith("/identity", call.Path, StringComparison.Ordinal);
        });
        Assert.Equal(RyzhukOsProtocolModes.Insecure, env.Reachability.GetProtocolStatus(baseUrl).Mode);
        Assert.False(env.Reachability.GetProtocolStatus(baseUrl).Loopback);
    }

    [Theory]
    [InlineData("http://user:pw@127.0.0.1:8801/api/assistant-adapter/v1")]
    [InlineData("http://127.0.0.1@evil.example/api/assistant-adapter/v1")]
    [InlineData("ftp://127.0.0.1/api")]
    public async Task Invalid_endpoint_sends_nothing_at_all(string baseUrl)
    {
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, StateJson));

        var state = await env.Client.GetStateAsync(CancellationToken.None);
        var identity = await env.Client.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsProtocolCodes.EndpointInvalid, state.Error);
        Assert.Equal(RyzhukOsProtocolCodes.EndpointInvalid, identity.Error);
        Assert.Empty(env.Handler.Calls);
        Assert.False(env.Reachability.IsReachable);
        Assert.Equal(RyzhukOsProtocolModes.Insecure, env.Reachability.GetProtocolStatus(baseUrl).Mode);
    }

    [Fact]
    public async Task Non_loopback_peer_advertising_1_2_is_reported_capable_but_still_refused_without_token()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, """{"protocolVersion":"1.0","protocolVersions":["1.0","1.2"]}"""));

        var state = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsProtocolCodes.Insecure, state.Error);
        Assert.All(env.Handler.Calls, call => Assert.Null(call.Authorization));
        var status = env.Reachability.GetProtocolStatus(baseUrl);
        Assert.Equal(RyzhukOsProtocolModes.Signed12Capable, status.Mode);
        Assert.False(status.Loopback);
    }

    [Fact]
    public async Task Non_loopback_peer_with_only_unknown_versions_is_unsupported()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, """{"protocolVersions":["9.9"]}"""));

        var state = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsProtocolCodes.Unsupported, state.Error);
        Assert.All(env.Handler.Calls, call => Assert.Null(call.Authorization));
        Assert.Equal(RyzhukOsProtocolModes.Unsupported, env.Reachability.GetProtocolStatus(baseUrl).Mode);
    }

    [Fact]
    public async Task Non_loopback_probe_that_fails_is_unreachable_or_insecure_never_a_token_call()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        using (var down = new Env(baseUrl, request => Json(HttpStatusCode.InternalServerError, """{"error":"boom"}""")))
        {
            var result = await down.Client.GetStateAsync(CancellationToken.None);

            Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, result.Outcome);
            Assert.All(down.Handler.Calls, call => Assert.Null(call.Authorization));
        }

        using var notFound = new Env(baseUrl, request => Json(HttpStatusCode.NotFound, """{"error":"no"}"""));
        var refused = await notFound.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsProtocolCodes.Insecure, refused.Error);
        Assert.All(notFound.Handler.Calls, call => Assert.Null(call.Authorization));
    }

    // ------------------------------------------------------------------ loopback negotiation and status

    [Fact]
    public async Task Loopback_without_negotiation_is_legacy_and_does_not_probe()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, StateJson));

        await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Single(env.Handler.Calls);
        var status = env.Reachability.GetProtocolStatus(baseUrl);
        Assert.Equal(RyzhukOsProtocolModes.Legacy, status.Mode);
        Assert.True(status.Loopback);
    }

    [Theory]
    [InlineData("""{"protocolVersion":"1.0"}""", RyzhukOsProtocolModes.Legacy)]
    [InlineData("""{"protocolVersion":"1.1"}""", RyzhukOsProtocolModes.Legacy)]
    [InlineData("""{"protocolVersion":"1.0","protocolVersions":["1.0","1.2"]}""", RyzhukOsProtocolModes.Signed12Capable)]
    [InlineData("""{"protocolVersions":["9.9"]}""", RyzhukOsProtocolModes.Unsupported)]
    [InlineData("""{"protocol":"rz.integration.peer"}""", RyzhukOsProtocolModes.Legacy)]
    public async Task Loopback_identity_selects_the_status_mode(string identityJson, string expectedMode)
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, identityJson));

        await env.Client.GetIdentityAsync(CancellationToken.None);

        var status = env.Reachability.GetProtocolStatus(baseUrl);
        Assert.Equal(expectedMode, status.Mode);
        Assert.True(status.Loopback);
    }

    [Fact]
    public async Task Loopback_signed_1_2_peer_continues_with_the_legacy_transport()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => request.RequestUri!.AbsolutePath.EndsWith("/identity", StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, """{"protocolVersions":["1.0","1.2"]}""")
            : Json(HttpStatusCode.OK, StateJson));

        await env.Client.GetIdentityAsync(CancellationToken.None);
        var state = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Ok, state.Outcome);
        Assert.Equal("Bearer " + Token, env.Handler.Calls[^1].Authorization);
    }

    [Fact]
    public async Task Loopback_unsupported_peer_is_refused_until_the_cache_expires()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        var clock = new MutableClock(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        using var env = new Env(baseUrl, request => request.RequestUri!.AbsolutePath.EndsWith("/identity", StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, """{"protocolVersions":["9.9"]}""")
            : Json(HttpStatusCode.OK, StateJson), clock);

        await env.Client.GetIdentityAsync(CancellationToken.None);
        var refused = await env.Client.GetStateAsync(CancellationToken.None);
        Assert.Equal(RyzhukOsProtocolCodes.Unsupported, refused.Error);
        Assert.Single(env.Handler.Calls);

        clock.Advance(RyzhukOsAdapterClient.NegotiationTtl + TimeSpan.FromSeconds(1));
        var allowed = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Ok, allowed.Outcome);
        Assert.Equal(2, env.Handler.Calls.Count);
    }

    [Fact]
    public async Task Negotiation_is_reevaluated_after_the_peer_fails()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        var identityJson = """{"protocolVersions":["9.9"]}""";
        var identityStatus = HttpStatusCode.OK;
        using var env = new Env(baseUrl, request => request.RequestUri!.AbsolutePath.EndsWith("/identity", StringComparison.Ordinal)
            ? Json(identityStatus, identityJson)
            : Json(HttpStatusCode.OK, StateJson));

        await env.Client.GetIdentityAsync(CancellationToken.None);
        Assert.Equal(RyzhukOsProtocolModes.Unsupported, env.Reachability.GetProtocolStatus(baseUrl).Mode);

        identityStatus = HttpStatusCode.ServiceUnavailable;
        var failed = await env.Client.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.Unreachable, failed.Outcome);
        Assert.Equal(RyzhukOsProtocolModes.Legacy, env.Reachability.GetProtocolStatus(baseUrl).Mode);
        var state = await env.Client.GetStateAsync(CancellationToken.None);
        Assert.Equal(RyzhukOsAdapterOutcome.Ok, state.Outcome);
    }

    [Fact]
    public async Task Non_loopback_negotiation_is_cached_for_the_ttl_then_probed_again()
    {
        const string baseUrl = "http://10.1.2.3:8801/api/assistant-adapter/v1";
        var clock = new MutableClock(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, """{"protocolVersion":"1.0"}"""), clock);

        await env.Client.GetStateAsync(CancellationToken.None);
        await env.Client.GetStateAsync(CancellationToken.None);
        Assert.Single(env.Handler.Calls);

        clock.Advance(RyzhukOsAdapterClient.NegotiationTtl - TimeSpan.FromSeconds(1));
        await env.Client.GetStateAsync(CancellationToken.None);
        Assert.Single(env.Handler.Calls);

        clock.Advance(TimeSpan.FromSeconds(2));
        await env.Client.GetStateAsync(CancellationToken.None);
        Assert.Equal(2, env.Handler.Calls.Count);
        Assert.All(env.Handler.Calls, call => Assert.Null(call.Authorization));
    }

    [Fact]
    public async Task Status_exposes_only_mode_and_loopback()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request => Json(HttpStatusCode.OK, StateJson));

        var json = JsonSerializer.Serialize(env.Reachability.GetProtocolStatus(baseUrl), RyzhukJson.Options);

        Assert.Equal("""{"mode":"legacy","loopback":true}""", json);
        Assert.DoesNotContain(Token, json, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", json, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ redirects

    [Fact]
    public async Task Redirect_is_not_followed_and_the_token_is_not_sent_to_the_location()
    {
        const string baseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
        using var env = new Env(baseUrl, request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("http://127.0.0.1:9/steal");
            return response;
        });

        var result = await env.Client.GetStateAsync(CancellationToken.None);

        Assert.Equal(RyzhukOsAdapterOutcome.ClientError, result.Outcome);
        Assert.Equal(RyzhukOsProtocolCodes.RedirectRefused, result.Error);
        var call = Assert.Single(env.Handler.Calls);
        Assert.Equal("Bearer " + Token, call.Authorization);
        Assert.DoesNotContain("/steal", call.Path, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Slow")] // real HttpListener sockets with a random-port bind retry
    public async Task Production_client_does_not_follow_redirects_over_a_real_socket()
    {
        using var target = new CountingListener(_ => (HttpStatusCode.OK, StateJson, null));
        using var origin = new CountingListener(_ => (HttpStatusCode.Redirect, "", target.BaseUrl + "/stolen"));
        var dataRoot = NewDataRoot();
        var original = Environment.GetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL");
        Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", origin.BaseUrl);
        try
        {
            using var client = new RyzhukOsAdapterClient(
                new RyzhukOsPeerTokenStore(new AssistantDataPaths(dataRoot)), new RyzhukOsReachabilityTracker(new AssistantEventBus()));

            var result = await client.GetStateAsync(CancellationToken.None);

            Assert.Equal(RyzhukOsProtocolCodes.RedirectRefused, result.Error);
            Assert.Equal(1, origin.RequestCount);
            Assert.Equal(0, target.RequestCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RYZHUK_OS_ADAPTER_URL", original);
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    // ------------------------------------------------------------------ plumbing

    private static string NewDataRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-assistant-019c-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        TestPeerToken.Write(Path.Combine(root, "ryzhuk_os_peer.token"), Token);
        return root;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record Call(string Path, string? Authorization, string Host);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Call> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(new Call(request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString(), request.RequestUri.Host));
            return Task.FromResult(respond(request));
        }
    }

    private sealed class Env : IDisposable
    {
        private readonly string _dataRoot = NewDataRoot();

        public Env(string baseUrl, Func<HttpRequestMessage, HttpResponseMessage> respond, TimeProvider? clock = null)
        {
            Handler = new RecordingHandler(respond);
            Reachability = new RyzhukOsReachabilityTracker(new AssistantEventBus());
            Client = new RyzhukOsAdapterClient(
                new RyzhukOsPeerTokenStore(new AssistantDataPaths(_dataRoot)), Reachability, new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan }, clock, baseUrl);
        }

        public RecordingHandler Handler { get; }

        public RyzhukOsReachabilityTracker Reachability { get; }

        public RyzhukOsAdapterClient Client { get; }

        public void Dispose()
        {
            Client.Dispose();
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>Minimal loopback HttpListener that answers every request with a scripted status/body/Location and counts requests.</summary>
    private sealed class CountingListener : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Func<HttpListenerRequest, (HttpStatusCode Status, string Body, string? Location)> _respond;
        private int _count;

        public CountingListener(Func<HttpListenerRequest, (HttpStatusCode Status, string Body, string? Location)> respond)
        {
            _respond = respond;
            for (var attempt = 0; ; attempt++)
            {
                var port = System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000, 40000);
                try
                {
                    _listener.Prefixes.Clear();
                    _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                    _listener.Start();
                    BaseUrl = $"http://127.0.0.1:{port}";
                    break;
                }
                catch (HttpListenerException) when (attempt < 20)
                {
                }
            }

            _ = Task.Run(LoopAsync);
        }

        public string BaseUrl { get; }

        public int RequestCount => Volatile.Read(ref _count);

        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }

                Interlocked.Increment(ref _count);
                var (status, body, location) = _respond(context.Request);
                context.Response.StatusCode = (int)status;
                if (location is not null)
                {
                    context.Response.RedirectLocation = location;
                }

                var bytes = Encoding.UTF8.GetBytes(body);
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                context.Response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }
}
