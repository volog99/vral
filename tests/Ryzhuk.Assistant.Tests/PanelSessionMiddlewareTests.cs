using Microsoft.AspNetCore.Http;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// USE1b: what <see cref="OwnerBearerAuthMiddleware"/> accepts as a browser session (cookie) and what it must never accept:
/// DNS rebinding (Host), CSRF (Origin / Sec-Fetch-Site), the login-code route, the peer routes, revoked and expired sessions.
/// </summary>
public sealed class PanelSessionMiddlewareTests : IDisposable
{
    private const int Port = 8802;
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-panel-mw-" + Guid.NewGuid().ToString("n"));
    private readonly PanelClock _clock = new();
    private readonly PanelSessionStore _sessions;
    private readonly OwnerTokenStore _tokens;
    private readonly AuditLedger _audit;
    private readonly string _session;

    public PanelSessionMiddlewareTests()
    {
        Directory.CreateDirectory(_dataRoot);
        var paths = new AssistantDataPaths(_dataRoot);
        _sessions = new PanelSessionStore(_clock);
        _tokens = new OwnerTokenStore(paths);
        _audit = new AuditLedger(paths);
        _session = _sessions.TryRedeemCode(_sessions.IssueLoginCode())!;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private async Task<(bool Passed, int Status)> SendAsync(
        string method,
        string path,
        string? host = "127.0.0.1:8802",
        string? cookie = null,
        string? origin = null,
        string? secFetchSite = null,
        string? bearer = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Connection.LocalPort = Port;
        if (host is not null)
        {
            context.Request.Host = HostString.FromUriComponent(host);
        }

        if (cookie is not null)
        {
            context.Request.Headers.Cookie = PanelSessionStore.CookieName + "=" + cookie;
        }

        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        if (secFetchSite is not null)
        {
            context.Request.Headers["Sec-Fetch-Site"] = secFetchSite;
        }

        if (bearer is not null)
        {
            context.Request.Headers.Authorization = "Bearer " + bearer;
        }

        var passed = false;
        var middleware = new OwnerBearerAuthMiddleware(_ =>
        {
            passed = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, _tokens, _sessions, _audit);

        return (passed, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1:8802")]
    [InlineData("localhost:8802")]
    [InlineData("LOCALHOST:8802")]
    [InlineData("[::1]:8802")]
    public async Task PanelSession_cookie_authorizes_a_get_on_the_loopback_host_and_port(string host)
    {
        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", host: host, cookie: _session);

        Assert.True(passed);
        Assert.Equal(StatusCodes.Status200OK, status);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:8802")]
    [InlineData("127.0.0.1:9999")]
    [InlineData("127.0.0.1")]
    [InlineData("localhost.evil.com:8802")]
    [InlineData("127.0.0.1.evil.com:8802")]
    [InlineData("192.168.1.10:8802")]
    [InlineData("0.0.0.0:8802")]
    [InlineData("")]
    public async Task PanelSession_cookie_is_ignored_when_the_host_is_not_the_loopback_host_and_port(string host)
    {
        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", host: host, cookie: _session);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_cookie_is_ignored_when_the_host_header_is_missing()
    {
        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", host: null, cookie: _session);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Theory]
    [InlineData("POST", null, null)]
    [InlineData("POST", "http://evil.example", null)]
    [InlineData("POST", "http://127.0.0.1:9999", null)]
    [InlineData("POST", "https://127.0.0.1:8802", null)]
    [InlineData("POST", "null", null)]
    [InlineData("POST", null, "cross-site")]
    [InlineData("POST", null, "same-site")]
    [InlineData("POST", null, "none")]
    [InlineData("POST", "http://127.0.0.1:8802", "cross-site")]
    [InlineData("PATCH", null, null)]
    [InlineData("DELETE", "http://evil.example", null)]
    [InlineData("PUT", null, null)]
    [InlineData("OPTIONS", null, null)]
    public async Task PanelSession_cookie_on_a_state_changing_request_without_same_origin_proof_is_rejected(string method, string? origin, string? secFetchSite)
    {
        var (passed, status) = await SendAsync(method, "/v1/assistant/start", cookie: _session, origin: origin, secFetchSite: secFetchSite);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Theory]
    [InlineData("POST", "http://127.0.0.1:8802", null)]
    [InlineData("PATCH", "http://127.0.0.1:8802", "same-origin")]
    [InlineData("POST", null, "same-origin")]
    [InlineData("POST", "http://localhost:8802", null)]
    public async Task PanelSession_cookie_on_a_state_changing_request_with_same_origin_proof_is_allowed(string method, string? origin, string? secFetchSite)
    {
        var host = origin is not null && origin.Contains("localhost", StringComparison.Ordinal) ? "localhost:8802" : "127.0.0.1:8802";

        var (passed, status) = await SendAsync(method, "/v1/assistant/start", host: host, cookie: _session, origin: origin, secFetchSite: secFetchSite);

        Assert.True(passed);
        Assert.Equal(StatusCodes.Status200OK, status);
    }

    [Theory]
    [InlineData("GET", "cross-site")]
    [InlineData("GET", "same-site")]
    [InlineData("HEAD", "same-site")]
    [InlineData("GET", "bogus")]
    public async Task PanelSession_cookie_on_a_get_from_another_site_or_port_is_rejected(string method, string secFetchSite)
    {
        var (passed, status) = await SendAsync(method, "/v1/assistant/status", cookie: _session, secFetchSite: secFetchSite);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("same-origin")]
    [InlineData("none")]
    public async Task PanelSession_cookie_on_a_get_without_a_foreign_fetch_site_is_allowed(string? secFetchSite)
    {
        var (passed, _) = await SendAsync("GET", "/v1/assistant/status", cookie: _session, secFetchSite: secFetchSite);

        Assert.True(passed);
    }

    [Fact]
    public async Task PanelSession_same_site_get_with_the_owner_bearer_is_unaffected()
    {
        var (passed, _) = await SendAsync("GET", "/v1/assistant/status", secFetchSite: "same-site", bearer: _tokens.EnsureToken());

        Assert.True(passed);
    }

    [Theory]
    [InlineData("/v1/assistant/panel/login-code/")]
    [InlineData("/v1/assistant/panel/LOGIN-CODE")]
    [InlineData("/v1/assistant/panel/LOGIN-CODE/")]
    [InlineData("/v1/assistant/panel/login-code/x")]
    public async Task PanelSession_login_code_route_variants_never_accept_the_cookie(string path)
    {
        var (passed, status) = await SendAsync("POST", path, cookie: _session, origin: "http://127.0.0.1:8802", secFetchSite: "same-origin");

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_a_flood_of_login_rejections_does_not_hide_a_host_mismatch_audit()
    {
        for (var i = 0; i < 5; i++)
        {
            var allowed = _sessions.ShouldAuditRejection("invalid_code", out _);
            Assert.Equal(i == 0, allowed);
        }

        await SendAsync("GET", "/v1/assistant/status", host: "evil.example", cookie: _session);

        Assert.Single(_audit.ReadAll(), r => r.Action == "panel.session_rejected" && r.Reason == "host");
    }

    [Fact]
    public async Task PanelSession_the_next_audit_line_carries_the_count_of_suppressed_rejections()
    {
        for (var i = 0; i < 4; i++)
        {
            await SendAsync("GET", "/v1/assistant/status", host: "evil.example", cookie: _session);
        }

        _clock.Advance(TimeSpan.FromSeconds(10));
        await SendAsync("GET", "/v1/assistant/status", host: "evil.example", cookie: _session);

        var lines = _audit.ReadAll().Where(r => r.Action == "panel.session_rejected").ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains("suppressed=0", lines[0].Detail, StringComparison.Ordinal);
        Assert.Contains("suppressed=3", lines[1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PanelSession_revoked_session_gets_401()
    {
        _sessions.Revoke(_session);

        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", cookie: _session);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_session_older_than_12_hours_gets_401()
    {
        _clock.Advance(TimeSpan.FromHours(12));

        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", cookie: _session);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-session")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task PanelSession_unknown_or_malformed_cookie_gets_401(string cookie)
    {
        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", cookie: cookie);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task PanelSession_login_code_route_never_accepts_the_cookie(string method)
    {
        var (passed, status) = await SendAsync(method, "/v1/assistant/panel/login-code", cookie: _session, origin: "http://127.0.0.1:8802", secFetchSite: "same-origin");

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_login_code_route_without_any_credential_gets_401()
    {
        var (passed, status) = await SendAsync("POST", "/v1/assistant/panel/login-code", origin: "http://127.0.0.1:8802");

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_login_code_route_accepts_the_owner_bearer()
    {
        var (passed, _) = await SendAsync("POST", "/v1/assistant/panel/login-code", bearer: _tokens.EnsureToken());

        Assert.True(passed);
    }

    [Theory]
    [InlineData("/v1/assistant/peer/identity")]
    [InlineData("/v1/assistant/PEER/identity")]
    [InlineData("/v1/assistant/peer")]
    [InlineData("/v1/assistant/ryzhuk-os/anything")]
    [InlineData("/v1/assistant/adapter/anything")]
    public async Task PanelSession_peer_and_adapter_routes_reject_the_cookie(string path)
    {
        var (passed, status) = await SendAsync("GET", path, cookie: _session);

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_peer_route_still_accepts_the_owner_bearer()
    {
        var (passed, _) = await SendAsync("GET", "/v1/assistant/peer/identity", bearer: _tokens.EnsureToken());

        Assert.True(passed);
    }

    [Fact]
    public async Task PanelSession_a_wrong_bearer_is_not_rescued_by_a_valid_cookie()
    {
        var (passed, status) = await SendAsync("GET", "/v1/assistant/status", cookie: _session, bearer: "wrong");

        Assert.False(passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
    }

    [Fact]
    public async Task PanelSession_bearer_still_works_from_any_host_and_without_origin()
    {
        var (passed, _) = await SendAsync("POST", "/v1/assistant/start", host: "evil.example", bearer: _tokens.EnsureToken());

        Assert.True(passed);
    }

    [Fact]
    public async Task PanelSession_login_route_is_reachable_without_credentials_only_for_get()
    {
        var get = await SendAsync("GET", "/assistant/login");
        var post = await SendAsync("POST", "/assistant/login");

        Assert.True(get.Passed);
        Assert.False(post.Passed);
        Assert.Equal(StatusCodes.Status401Unauthorized, post.Status);
    }

    [Fact]
    public async Task PanelSession_rejected_cookie_is_audited_with_ids_only_and_never_the_cookie_value()
    {
        await SendAsync("GET", "/v1/assistant/status", host: "evil.example", cookie: _session);

        var rejected = _audit.ReadAll().Where(r => r.Action == "panel.session_rejected").ToList();
        Assert.Single(rejected);
        Assert.Equal("deny", rejected[0].Outcome);
        Assert.Contains("host", rejected[0].Reason, StringComparison.Ordinal);
        var everything = System.Text.Json.JsonSerializer.Serialize(_audit.ReadAll());
        Assert.DoesNotContain(_session, everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PanelSession_a_flood_of_rejected_cookies_writes_one_audit_entry_per_window()
    {
        for (var i = 0; i < 25; i++)
        {
            await SendAsync("GET", "/v1/assistant/status", host: "evil.example", cookie: _session);
        }

        Assert.Single(_audit.ReadAll(), r => r.Action == "panel.session_rejected");
    }

    [Fact]
    public async Task PanelSession_a_request_without_a_cookie_or_bearer_writes_no_rejection_audit()
    {
        await SendAsync("GET", "/v1/assistant/status");

        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action.StartsWith("panel.", StringComparison.Ordinal));
    }
}
