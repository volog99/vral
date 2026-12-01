using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Research;

[Trait("Category", "Slow")]
public sealed class SafeWebFetcherTests : IDisposable
{
    private const string Actor = "research-test";
    private static readonly IPAddress PublicAddress = IPAddress.Parse("93.184.216.34");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly CapabilityEmergencyStop _emergencyStop = new();
    private FakeWebServer _server = null!;

    public SafeWebFetcherTests()
    {
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, ["Content-Type: text/html"], "<p>hello</p>"u8.ToArray(), ct));
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
            disposable.Dispose();
        try
        {
            if (Directory.Exists(_root))
                TestDirectories.DeleteRecursive(_root);
        }
        catch (IOException)
        {
            // Best effort: a lingering handle on a temp folder must not fail the test.
        }
    }

    private void Serve(Func<FakeRequest, Stream, CancellationToken, Task> handler)
    {
        _server?.Dispose();
        _server = new FakeWebServer(handler);
        _disposables.Add(_server);
    }

    private sealed record Harness(SafeWebFetcher Fetcher, ScriptedResolver Resolver, ForwardingConnector Connector);

    private Harness NewFetcher(WebFetchOptions? options = null, Func<string, int, IReadOnlyList<IPAddress>>? answer = null, bool approved = true, IWebConnector? connector = null, ILocalAddressProvider? localAddresses = null, CallCache? cache = null)
    {
        if (approved)
            Approve();

        var resolver = new ScriptedResolver(answer ?? ((_, _) => [PublicAddress]));
        var forwarding = new ForwardingConnector(() => _server.Port);
        var fetcher = new SafeWebFetcher(
            options ?? new WebFetchOptions(),
            new PersistentCapabilityPolicy(_approvals),
            _emergencyStop,
            new AuditLedger(_paths),
            _paths,
            resolver,
            localAddresses ?? new FakeLocalAddresses(_ => []),
            connector ?? forwarding,
            TimeProvider.System,
            cache);
        return new Harness(fetcher, resolver, forwarding);
    }

    private void Approve()
    {
        var approval = _approvals.Create(new CapabilityRequest(CapabilityIds.ResearchWeb, Actor, SafeWebFetcher.ApprovalReason));
        Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
    }

    private string QuarantineDirectory => Path.Combine(_root, "quarantine", "research");

    private string[] QuarantineFiles() => Directory.Exists(QuarantineDirectory) ? Directory.GetFiles(QuarantineDirectory) : [];

    private string AuditText() => File.Exists(_paths.AuditLogPath)
        ? TestDirectories.ReadSharedText(_paths.AuditLogPath)
        : string.Empty;

    private static async Task<WebFetchRefusedException> RefusedAsync(Task<WebFetchResult> fetch) =>
        await Assert.ThrowsAsync<WebFetchRefusedException>(() => fetch);

    private static Uri Url(string pathAndQuery = "/page") => new("http://research.test" + pathAndQuery);

    [Fact]
    public async Task CapabilityOffByDefault()
    {
        // Production defaults: real policy and approval store with no approval ever granted, real options.
        var h = NewFetcher(approved: false);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.Equal(0, h.Resolver.Calls);
        Assert.Empty(h.Connector.Endpoints);
        Assert.Equal(0, _server.AcceptedConnections);
        Assert.Empty(QuarantineFiles());
        Assert.Contains("research.fetch", AuditText());
        Assert.Contains("deny", AuditText());
        Assert.Contains(WebFetchReasons.CapabilityDisabled, AuditText());
    }

    [Fact]
    public async Task CapabilityApprovalOfAnotherActor_DoesNotEnableIt()
    {
        var h = NewFetcher(approved: false);
        Approve();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), "someone-else"));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.Equal(0, h.Resolver.Calls);
    }

    [Fact]
    public async Task EmergencyStop_RefusesBeforeAnyIo()
    {
        var h = NewFetcher();
        _emergencyStop.Engage();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.Equal(0, h.Resolver.Calls);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("ftp://research.test/x", WebFetchReasons.Scheme)]
    [InlineData("http://research.test:22/x", WebFetchReasons.Port)]
    [InlineData("http://127.0.0.1/x", WebFetchReasons.ForbiddenAddress)]
    [InlineData("http://localhost/x", WebFetchReasons.Host)]
    public async Task InvalidUrl_RefusedWithoutDnsOrConnection(string url, string reason)
    {
        var h = NewFetcher();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(new Uri(url), Actor));

        Assert.Equal(reason, ex.Reason);
        Assert.Equal(0, h.Resolver.Calls);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Fact]
    public async Task Cached_get_is_served_from_quarantine_without_a_second_connection()
    {
        var cache = new CallCache(_paths, new CacheOptions(TimeSpan.FromMinutes(10)), TimeProvider.System);
        var h = NewFetcher(cache: cache);

        var first = await h.Fetcher.FetchAsync(Url("/page?a=1"), Actor);
        var connections = h.Connector.Endpoints.Count;
        var second = await h.Fetcher.FetchAsync(new Uri("HTTP://Research.Test:80/page?a=1#frag"), Actor);
        await h.Fetcher.FetchAsync(Url("/page?a=2"), Actor);

        Assert.Equal(first, second);
        Assert.True(connections >= 1);
        Assert.Equal(connections + 1, h.Connector.Endpoints.Count); // only the other query hit the network
        Assert.Contains("cache_hit", AuditText(), StringComparison.Ordinal);
        Assert.Equal(CacheLabelOf(cache, Url("/page?a=1")), Ryzhuk.Assistant.Core.Policy.TrustLabel.Untrusted);
    }

    [Fact]
    public async Task Cache_off_or_capability_off_means_no_hit()
    {
        var on = new CallCache(_paths, new CacheOptions(TimeSpan.FromMinutes(10)), TimeProvider.System);
        var denied = NewFetcher(cache: on, approved: false);
        var ex = await RefusedAsync(denied.Fetcher.FetchAsync(Url("/never"), Actor));
        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);

        var off = new CallCache(_paths, new CacheOptions(null), TimeProvider.System);
        var h = NewFetcher(cache: off);
        await h.Fetcher.FetchAsync(Url(), Actor);
        var after = h.Connector.Endpoints.Count;
        await h.Fetcher.FetchAsync(Url(), Actor);
        Assert.True(h.Connector.Endpoints.Count > after);
    }

    private static Ryzhuk.Assistant.Core.Policy.TrustLabel? CacheLabelOf(CallCache cache, Uri url) =>
        cache.TryGet(CallCache.KeyFor("web_get", SafeWebFetcher.NormalizeForCache(url)), Ryzhuk.Assistant.Core.Policy.TrustLabel.Untrusted)?.Label;

    [Fact]
    public async Task Success_Quarantined()
    {
        var h = NewFetcher();
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData("<p>hello</p>"u8));

        var result = await h.Fetcher.FetchAsync(Url("/page"), Actor);

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("text/html", result.ContentType);
        Assert.Equal(12, result.Bytes);
        Assert.Equal(expectedSha, result.Sha256);
        Assert.Equal(new Uri("http://research.test/page"), result.FinalUri);
        var bin = Path.Combine(QuarantineDirectory, expectedSha + ".bin");
        Assert.Equal(bin, result.QuarantinePath);
        Assert.Equal(expectedSha, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(bin))));
        Assert.Equal(
            [expectedSha + ".bin", expectedSha + ".json"],
            QuarantineFiles().Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray());

        using var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(QuarantineDirectory, expectedSha + ".json")));
        var root = meta.RootElement;
        Assert.Equal("http://research.test/page", root.GetProperty("url").GetString());
        Assert.Equal("http://research.test/page", root.GetProperty("final_url").GetString());
        Assert.Equal("text/html", root.GetProperty("content_type").GetString());
        Assert.Equal(12, root.GetProperty("bytes").GetInt64());
        Assert.Equal(expectedSha, root.GetProperty("sha256").GetString());
        Assert.True(DateTimeOffset.TryParse(root.GetProperty("fetched_at").GetString(), out _));

        var audit = AuditText();
        Assert.Contains("research.fetch", audit);
        Assert.Contains("allow", audit);
        Assert.Contains("research.test", audit);
        Assert.DoesNotContain("<p>hello</p>", audit);
        Assert.Equal(1, h.Resolver.Calls);
        Assert.Equal([new IPEndPoint(PublicAddress, 80)], h.Connector.Endpoints);
    }

    [Fact]
    public async Task Success_RequestIsMinimal()
    {
        FakeRequest? seen = null;
        Serve((request, stream, ct) =>
        {
            seen = request;
            return FakeWebServer.RespondAsync(stream, 200, ["Content-Type: text/plain; charset=utf-8"], "ok"u8.ToArray(), ct);
        });
        var h = NewFetcher();

        var result = await h.Fetcher.FetchAsync(Url("/p?x=1"), Actor);

        Assert.Equal("text/plain", result.ContentType);
        Assert.NotNull(seen);
        Assert.Equal("GET", seen.Method);
        Assert.Equal("/p?x=1", seen.Target);
        Assert.Equal("research.test", seen.Host);
        Assert.DoesNotContain("Cookie:", seen.Raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Authorization:", seen.Raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Accept-Encoding: identity", seen.Raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MixedDnsAnswer_Refused()
    {
        var h = NewFetcher(answer: (_, _) => [PublicAddress, IPAddress.Loopback]);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
        Assert.Equal(0, _server.AcceptedConnections);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task DnsFailure_IsRefused()
    {
        var empty = NewFetcher(answer: (_, _) => []);
        Assert.Equal(WebFetchReasons.DnsFailed, (await RefusedAsync(empty.Fetcher.FetchAsync(Url(), Actor))).Reason);

        var throwing = NewFetcher(answer: (_, _) => throw new SocketException((int)SocketError.HostNotFound));
        Assert.Equal(WebFetchReasons.DnsFailed, (await RefusedAsync(throwing.Fetcher.FetchAsync(Url(), Actor))).Reason);
    }

    [Fact]
    public async Task Rebinding_UsesPinnedAddress()
    {
        // The second answer (and every later one) would be the loopback address: it must never be asked for or used.
        var h = NewFetcher(answer: (_, call) => call == 1 ? [PublicAddress] : [IPAddress.Loopback]);

        var result = await h.Fetcher.FetchAsync(Url(), Actor);

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(1, h.Resolver.Calls);
        Assert.Equal([new IPEndPoint(PublicAddress, 80)], h.Connector.Endpoints);
    }

    [Fact]
    public async Task Rebinding_EachHopResolvesOnceAndConnectsToItsOwnPinnedAddress()
    {
        var redirectTarget = IPAddress.Parse("93.184.216.35");
        Serve((request, stream, ct) => request.Target == "/start"
            ? FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct)
            : FakeWebServer.RespondAsync(stream, 200, ["Content-Type: text/plain"], "done"u8.ToArray(), ct));
        var h = NewFetcher(answer: (host, call) => host == "research.test" ? [PublicAddress] : call > 2 ? [IPAddress.Loopback] : [redirectTarget]);

        var result = await h.Fetcher.FetchAsync(Url("/start"), Actor);

        Assert.Equal(new Uri("http://other.test/final"), result.FinalUri);
        Assert.Equal(["research.test", "other.test"], h.Resolver.Hosts);
        Assert.Equal([new IPEndPoint(PublicAddress, 80), new IPEndPoint(redirectTarget, 80)], h.Connector.Endpoints);
    }

    [Fact]
    public async Task Redirect_ToMetadataAddress_Refused()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: http://169.254.169.254/latest/meta-data"], [], ct));
        var h = NewFetcher();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
        Assert.Equal(1, h.Resolver.Calls);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task Redirect_ToHostResolvingToPrivateAddress_Refused()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 301, ["Location: http://intranet.example/"], [], ct));
        var h = NewFetcher(answer: (host, _) => host == "intranet.example" ? [IPAddress.Parse("10.0.0.5")] : [PublicAddress]);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://localhost/")]
    [InlineData("http://research.test:22/")]
    public async Task Redirect_ToInvalidTarget_Refused(string location)
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 307, ["Location: " + location], [], ct));
        var h = NewFetcher();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
    }

    [Fact]
    public async Task Redirect_LimitExceeded()
    {
        Serve((request, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: /next" + request.Target.Length], [], ct));
        var h = NewFetcher(new WebFetchOptions { MaxRedirects = 2 });

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url("/a"), Actor));

        Assert.Equal(WebFetchReasons.RedirectLimit, ex.Reason);
        Assert.Equal(3, h.Connector.Endpoints.Count);
    }

    [Fact]
    public async Task Redirect_RelativeLocationFollowed()
    {
        Serve((request, stream, ct) => request.Target == "/old"
            ? FakeWebServer.RespondAsync(stream, 302, ["Location: /new?x=1"], [], ct)
            : FakeWebServer.RespondAsync(stream, 200, ["Content-Type: application/json"], "{}"u8.ToArray(), ct));
        var h = NewFetcher();

        var result = await h.Fetcher.FetchAsync(Url("/old"), Actor);

        Assert.Equal("application/json", result.ContentType);
        Assert.Equal(new Uri("http://research.test/new"), result.FinalUri);
    }

    [Fact]
    public async Task Redirect_WithoutLocation_IsAnHttpStatusRefusal()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, [], [], ct));
        var h = NewFetcher();

        Assert.Equal(WebFetchReasons.HttpStatus, (await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor))).Reason);
    }

    [Fact]
    public async Task HttpErrorStatus_Refused()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 404, ["Content-Type: text/html"], "nope"u8.ToArray(), ct));
        var h = NewFetcher();

        Assert.Equal(WebFetchReasons.HttpStatus, (await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor))).Reason);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task TooLarge_ContentLengthDeclared()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, ["Content-Type: text/html"], new byte[10], ct, contentLength: 5000));
        var h = NewFetcher(new WebFetchOptions { MaxBytes = 1000 });

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.TooLarge, ex.Reason);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task TooLarge_ChunkedBodyWithoutContentLength()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondChunkedAsync(stream, "text/html", chunkSize: 400, totalBytes: 100_000, ct));
        var h = NewFetcher(new WebFetchOptions { MaxBytes = 1000 });

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.TooLarge, ex.Reason);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task BodyOfExactlyMaxBytes_IsAccepted()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, ["Content-Type: text/plain"], new byte[1000], ct));
        var h = NewFetcher(new WebFetchOptions { MaxBytes = 1000 });

        var result = await h.Fetcher.FetchAsync(Url(), Actor);

        Assert.Equal(1000, result.Bytes);
        Assert.Equal(2, QuarantineFiles().Length);
    }

    [Fact]
    public async Task ContentType_Disallowed()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, ["Content-Type: application/x-msdownload"], "MZ"u8.ToArray(), ct));
        var h = NewFetcher();

        Assert.Equal(WebFetchReasons.ContentType, (await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor))).Reason);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task ContentType_Missing()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, [], "data"u8.ToArray(), ct));
        var h = NewFetcher();

        Assert.Equal(WebFetchReasons.ContentType, (await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor))).Reason);
        Assert.Empty(QuarantineFiles());
    }

    [Fact]
    public async Task Timeout_Refused()
    {
        Serve(async (_, _, ct) => await Task.Delay(Timeout.Infinite, ct));
        var h = NewFetcher(new WebFetchOptions { Timeout = TimeSpan.FromMilliseconds(400) });

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.Timeout, ex.Reason);
        Assert.Contains("timeout", AuditText());
    }

    [Fact]
    public async Task CallerCancellation_PropagatesAsCancellation()
    {
        Serve(async (_, _, ct) => await Task.Delay(Timeout.Infinite, ct));
        var h = NewFetcher();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Fetcher.FetchAsync(Url(), Actor, cts.Token));
    }

    [Fact]
    public async Task ConnectFailure_IsANetworkErrorRefusal()
    {
        var h = NewFetcher(connector: new ThrowingConnector());

        Assert.Equal(WebFetchReasons.NetworkError, (await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor))).Reason);
    }

    [Fact]
    public async Task QueryStringNotAudited()
    {
        const string secret = "SECRET123";
        var allowed = NewFetcher();

        var result = await allowed.Fetcher.FetchAsync(Url($"/page?token={secret}#{secret}"), Actor);

        Assert.DoesNotContain(secret, result.FinalUri.ToString());
        Assert.DoesNotContain(secret, File.ReadAllText(Path.Combine(QuarantineDirectory, result.Sha256 + ".json")));
        Assert.DoesNotContain(secret, AuditText());

        // Deny paths: wrong content type, forbidden redirect target carrying the secret, invalid URL, disabled capability.
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 200, ["Content-Type: application/x-msdownload"], "MZ"u8.ToArray(), ct));
        var typed = NewFetcher();
        var contentType = await RefusedAsync(typed.Fetcher.FetchAsync(Url($"/x?token={secret}"), Actor));
        Assert.DoesNotContain(secret, contentType.Message);

        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, [$"Location: http://169.254.169.254/?token={secret}"], [], ct));
        var redirect = await RefusedAsync(NewFetcher().Fetcher.FetchAsync(Url($"/x?token={secret}"), Actor));
        Assert.DoesNotContain(secret, redirect.Message);

        var invalid = await RefusedAsync(NewFetcher().Fetcher.FetchAsync(new Uri($"ftp://research.test/x?token={secret}"), Actor));
        Assert.DoesNotContain(secret, invalid.Message);

        var disabled = await RefusedAsync(NewFetcher().Fetcher.FetchAsync(Url($"/x?token={secret}"), "unapproved-actor"));
        Assert.Equal(WebFetchReasons.CapabilityDisabled, disabled.Reason);
        Assert.DoesNotContain(secret, disabled.Message);

        Assert.DoesNotContain(secret, AuditText());
        foreach (var file in QuarantineFiles().Where(f => f.EndsWith(".json", StringComparison.Ordinal)))
            Assert.DoesNotContain(secret, File.ReadAllText(file));
    }

    [Fact]
    public async Task EveryFetchWritesExactlyOneAuditEntry()
    {
        var h = NewFetcher();
        await h.Fetcher.FetchAsync(Url(), Actor);
        await Assert.ThrowsAsync<WebFetchRefusedException>(() => h.Fetcher.FetchAsync(new Uri("ftp://research.test/"), Actor));

        var lines = AuditText().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains("research.fetch")).ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"allow\"", lines[0]);
        Assert.Contains("\"deny\"", lines[1]);
        Assert.Contains(WebFetchReasons.Scheme, lines[1]);
    }

    // ---- M1: the machine's own addresses are never a valid target ----

    [Fact]
    public async Task LocalInterfaceAddress_Refused_BeforeAnyConnection()
    {
        var local = new FakeLocalAddresses(_ => [PublicAddress]);
        var h = NewFetcher(localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
        Assert.Equal(0, _server.AcceptedConnections);
        Assert.Empty(QuarantineFiles());
        Assert.Contains(WebFetchReasons.ForbiddenAddress, AuditText());
    }

    [Fact]
    public async Task LocalInterfaceAddress_AmongSeveralAnswers_RefusesTheWholeHost()
    {
        var local = new FakeLocalAddresses(_ => [PublicAddress]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse("8.8.8.8"), PublicAddress], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("::ffff:93.184.216.34", "93.184.216.34")]
    [InlineData("93.184.216.34", "::ffff:93.184.216.34")]
    [InlineData("2a00:1450:4001::1", "2a00:1450:4001::1")]
    public async Task LocalInterfaceAddress_MatchedAcrossMappedAndIpv6Forms(string answered, string assigned)
    {
        var local = new FakeLocalAddresses(_ => [IPAddress.Parse(assigned)]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse(answered)], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Fact]
    public async Task LocalInterfaceAddress_OnRedirectHop_IsRedirectForbidden()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct));
        var ownAddress = IPAddress.Parse("8.8.8.8");
        var local = new FakeLocalAddresses(_ => [ownAddress]);
        var h = NewFetcher(answer: (host, _) => host == "other.test" ? [ownAddress] : [PublicAddress], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
        Assert.Empty(QuarantineFiles());
        Assert.Contains(WebFetchReasons.RedirectForbidden, AuditText());
    }

    [Fact]
    public async Task LocalInterfaceAddresses_AreReadAgainOnEveryHop()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct));
        var otherAddress = IPAddress.Parse("8.8.8.8");
        // The machine acquires the redirect target's address between the two hops.
        var local = new FakeLocalAddresses(call => call == 1 ? [] : [otherAddress]);
        var h = NewFetcher(answer: (host, _) => host == "other.test" ? [otherAddress] : [PublicAddress], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Equal(2, local.Calls);
    }

    // ---- On-link prefixes: a neighbour in the machine's own subnet is as local as the machine itself ----

    [Fact]
    public async Task OnLinkPrefix_OtherAddressInOwnSubnet_Refused_BeforeAnyConnection()
    {
        var local = new FakeLocalAddresses(_ => [new LocalAddress(IPAddress.Parse("2a00:1450:4001::5"), 64)]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse("2a00:1450:4001::1")], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
        Assert.Equal(0, _server.AcceptedConnections);
    }

    [Fact]
    public async Task OnLinkPrefix_Ipv4MappedTargetInOwnIpv4Subnet_Refused()
    {
        var local = new FakeLocalAddresses(_ => [new LocalAddress(IPAddress.Parse("93.184.216.5"), 24)]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse("::ffff:93.184.216.34")], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Fact]
    public async Task OnLinkPrefix_OtherAddressInOwnSubnet_OnRedirectHop_IsRedirectForbidden()
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct));
        var local = new FakeLocalAddresses(_ => [new LocalAddress(IPAddress.Parse("2a00:1450:4001::5"), 64)]);
        var h = NewFetcher(answer: (host, _) => host == "other.test" ? [IPAddress.Parse("2a00:1450:4001::1")] : [PublicAddress], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
        Assert.Empty(QuarantineFiles());
        Assert.Contains(WebFetchReasons.RedirectForbidden, AuditText());
    }

    [Fact]
    public async Task OnLinkPrefix_AddressOutsideTheSubnet_IsAllowed()
    {
        var local = new FakeLocalAddresses(_ => [new LocalAddress(IPAddress.Parse("2a00:1450:4001::5"), 64), new LocalAddress(IPAddress.Parse("10.0.0.5"), 24)]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse("2a00:1450:4001:1::1")], localAddresses: local);

        var result = await h.Fetcher.FetchAsync(Url(), Actor);

        Assert.Equal(200, result.StatusCode);
        Assert.Single(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("93.184.216.5", 0)]
    [InlineData("93.184.216.5", 7)]
    [InlineData("2a00:1450:4001::5", 0)]
    [InlineData("2a00:1450:4001::5", 31)]
    public async Task OnLinkPrefix_AbsurdPrefix_MatchesOnlyTheExactAddress(string own, int prefix)
    {
        var local = new FakeLocalAddresses(_ => [new LocalAddress(IPAddress.Parse(own), prefix)]);
        var other = own.Contains(':') ? IPAddress.Parse("2a00:1450:4001::1") : IPAddress.Parse("93.184.216.34");
        var h = NewFetcher(answer: (_, _) => [other], localAddresses: local);

        var allowed = await h.Fetcher.FetchAsync(Url(), Actor);

        Assert.Equal(200, allowed.StatusCode);

        var sameAddress = new FakeLocalAddresses(_ => [new LocalAddress(other, prefix)]);
        var h2 = NewFetcher(answer: (_, _) => [other], localAddresses: sameAddress);
        var ex = await RefusedAsync(h2.Fetcher.FetchAsync(Url(), Actor));
        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
    }

    // Partial-byte prefixes: the mask of the last, incomplete byte decides the boundary.
    [Theory]
    [InlineData("93.184.216.5", 20, "93.184.223.1", true)]       // last address of 93.184.208.0/20 side
    [InlineData("93.184.216.5", 20, "93.184.208.0", true)]
    [InlineData("93.184.216.5", 20, "93.184.224.1", false)]      // first address past the /20
    [InlineData("93.184.216.5", 20, "93.184.207.255", false)]
    [InlineData("93.184.216.5", 8, "93.1.2.3", true)]            // /8 is the shortest prefix honoured
    [InlineData("93.184.216.5", 8, "94.184.216.5", false)]
    [InlineData("93.184.216.5", 8, "92.255.255.255", false)]
    [InlineData("2a00:1450:4001:80::5", 57, "2a00:1450:4001:ff::1", true)]   // inside the /57 (high bit of byte 7 set)
    [InlineData("2a00:1450:4001:80::5", 57, "2a00:1450:4001:7f::1", false)]  // just outside
    [InlineData("2a00:1450:4001:80::5", 57, "2a00:1450:4001:100::1", false)]
    [InlineData("2a00:1450:4001::5", 32, "2a00:1450:ffff::1", true)]         // /32 is the shortest prefix honoured
    [InlineData("2a00:1450:4001::5", 32, "2a00:1451::1", false)]
    [InlineData("2a00:1450:4001::5", 32, "2a01:1450:4001::5", false)]
    public void IsOnLink_PartialBytePrefix_RespectsTheBoundary(string own, int prefix, string candidate, bool expected)
    {
        var locals = new[] { new LocalAddress(IPAddress.Parse(own), prefix) };

        Assert.Equal(expected, SafeWebFetcher.IsOnLink(IPAddress.Parse(candidate), locals));
    }

    // NAT64 and 6to4 targets carry an IPv4 address that a gateway would connect to: it must be checked like a direct one.
    [Theory]
    [InlineData("64:ff9b::5db8:d822")]
    [InlineData("2002:5db8:d822::")]
    [InlineData("2002:5db8:d822:1::7")]
    public async Task OnLink_EmbeddedOwnIpv4_InNat64Or6to4_Refused(string embeddedTarget)
    {
        var local = new FakeLocalAddresses(_ => [new LocalAddress(PublicAddress, 32)]);
        var h = NewFetcher(answer: (_, _) => [IPAddress.Parse(embeddedTarget)], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.ForbiddenAddress, ex.Reason);
        Assert.Empty(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("64:ff9b::5db8:d822")]
    [InlineData("2002:5db8:d822::")]
    public async Task OnLink_EmbeddedOwnIpv4_InNat64Or6to4_OnRedirectHop_IsRedirectForbidden(string embeddedTarget)
    {
        Serve((_, stream, ct) => FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct));
        var local = new FakeLocalAddresses(_ => [new LocalAddress(PublicAddress, 32)]);
        var h = NewFetcher(answer: (host, _) => host == "other.test" ? [IPAddress.Parse(embeddedTarget)] : [IPAddress.Parse("8.8.4.4")], localAddresses: local);

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.RedirectForbidden, ex.Reason);
        Assert.Single(h.Connector.Endpoints);
    }

    [Theory]
    [InlineData("64:ff9b::0808:0808")]
    [InlineData("2002:0808:0808::")]
    public void IsOnLink_EmbeddedForeignIpv4_IsNotOnLink(string embeddedTarget)
    {
        Assert.False(SafeWebFetcher.IsOnLink(IPAddress.Parse(embeddedTarget), [new LocalAddress(PublicAddress, 24)]));
    }

    [Fact]
    public async Task LocalAddressProviderThrows_FailsClosed_AuditsInternalError_NoConnection()
    {
        var h = NewFetcher(localAddresses: new ThrowingLocalAddresses());

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Empty(h.Connector.Endpoints);
        Assert.Equal(0, _server.AcceptedConnections);
        Assert.Empty(QuarantineFiles());
        var line = Assert.Single(AuditText().Split('\n', StringSplitOptions.RemoveEmptyEntries), l => l.Contains("research.fetch"));
        Assert.Contains("\"deny\"", line);
        Assert.Contains("internal_error", line);
        Assert.DoesNotContain("provider-secret", line);
    }

    private sealed class ThrowingLocalAddresses : ILocalAddressProvider
    {
        public IReadOnlyCollection<LocalAddress> GetLocalAddresses() => throw new InvalidOperationException("provider-secret");
    }

    // ---- L1: an unexpected failure after the request started is still audited ----

    [Fact]
    public async Task UnexpectedFailure_WritesInternalErrorAudit_AndRethrows()
    {
        // A file where the quarantine folder must be: creating the folder fails with an IOException after the response arrived.
        Directory.CreateDirectory(Path.Combine(_root, "quarantine"));
        File.WriteAllText(QuarantineDirectory, "blocker");
        var h = NewFetcher();

        await Assert.ThrowsAnyAsync<IOException>(() => h.Fetcher.FetchAsync(Url("/p?token=SECRET123"), Actor));

        var line = Assert.Single(AuditText().Split('\n', StringSplitOptions.RemoveEmptyEntries), l => l.Contains("research.fetch"));
        Assert.Contains("\"deny\"", line);
        Assert.Contains("internal_error", line);
        Assert.DoesNotContain("SECRET123", line);
        Assert.DoesNotContain("blocker", line);
    }

    [Fact]
    public async Task UnexpectedFailureWhileMoving_DeletesThePartialFile_AndAudits()
    {
        var sha = Convert.ToHexStringLower(SHA256.HashData("<p>hello</p>"u8));
        Directory.CreateDirectory(Path.Combine(QuarantineDirectory, sha + ".bin"));
        var h = NewFetcher();

        var ex = await Record.ExceptionAsync(() => h.Fetcher.FetchAsync(Url(), Actor));

        Assert.NotNull(ex);
        Assert.IsNotType<WebFetchRefusedException>(ex);
        Assert.DoesNotContain(QuarantineFiles(), f => f.EndsWith(".part", StringComparison.Ordinal));
        var line = Assert.Single(AuditText().Split('\n', StringSplitOptions.RemoveEmptyEntries), l => l.Contains("research.fetch"));
        Assert.Contains("internal_error", line);
        Assert.Contains("\"deny\"", line);
    }

    // ---- L2: the emergency stop is honoured while a fetch is in flight ----

    [Fact]
    public async Task EmergencyStopEngagedDuringFetch_RefusesTheNextHop()
    {
        Serve((_, stream, ct) =>
        {
            _emergencyStop.Engage();
            return FakeWebServer.RespondAsync(stream, 302, ["Location: http://other.test/final"], [], ct);
        });
        var h = NewFetcher();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.Equal(1, h.Resolver.Calls);
        Assert.Single(h.Connector.Endpoints);
        Assert.Empty(QuarantineFiles());
        Assert.Contains(WebFetchReasons.CapabilityDisabled, AuditText());
    }

    [Fact]
    public async Task EmergencyStopEngagedWhileDownloading_NothingEntersQuarantine()
    {
        Serve(async (_, stream, ct) =>
        {
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 12\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
            await stream.FlushAsync(ct);
            _emergencyStop.Engage();
            await stream.WriteAsync("<p>hello</p>"u8.ToArray(), ct);
            await stream.FlushAsync(ct);
        });
        var h = NewFetcher();

        var ex = await RefusedAsync(h.Fetcher.FetchAsync(Url(), Actor));

        Assert.Equal(WebFetchReasons.CapabilityDisabled, ex.Reason);
        Assert.Empty(QuarantineFiles());
        Assert.Contains(WebFetchReasons.CapabilityDisabled, AuditText());
    }

    private sealed class ThrowingConnector : IWebConnector
    {
        public ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken cancellationToken) =>
            throw new SocketException((int)SocketError.ConnectionRefused);
    }
}
