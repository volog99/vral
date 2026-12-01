using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// USE1b: the real host end to end (ephemeral port, temp data root): login-code, the one-time login redirect with the
/// exact cookie flags, the cookie as owner auth, logout, audit and the absence of every secret from audit and logs.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PanelSessionEndpointsTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-panel-" + Guid.NewGuid().ToString("n"));
    private readonly PanelClock _clock = new();
    private readonly CapturingLoggerProvider _logs = new();

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private async Task<TestHost> StartAsync(bool fakeClock = false)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddLogging(logging => logging.AddProvider(_logs));
                if (fakeClock)
                {
                    services.AddSingleton(new PanelSessionStore(_clock));
                }
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    private static async Task<string> IssueCodeAsync(TestHost host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/panel/login-code");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString()!;
    }

    private static Task<HttpResponseMessage> LoginAsync(TestHost host, string code) =>
        host.Client.GetAsync("/assistant/login?code=" + Uri.EscapeDataString(code));

    private static async Task<string> LoginCookieAsync(TestHost host)
    {
        using var response = await LoginAsync(host, await IssueCodeAsync(host));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return CookieValue(response);
    }

    private static string CookieValue(HttpResponseMessage response)
    {
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        return header.Split(';')[0][(PanelSessionStore.CookieName.Length + 1)..];
    }

    private static HttpRequestMessage WithCookie(HttpMethod method, string path, string cookie, string? origin = null, string? host = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", PanelSessionStore.CookieName + "=" + cookie);
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (host is not null)
        {
            request.Headers.Host = host;
        }

        return request;
    }

    [Fact]
    public async Task PanelSession_login_sets_the_exact_cookie_and_redirects_to_the_dashboard_without_the_code()
    {
        await using var host = await StartAsync();
        var code = await IssueCodeAsync(host);

        using var response = await LoginAsync(host, code);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/assistant", response.Headers.Location!.OriginalString);
        Assert.DoesNotContain(code, response.Headers.Location.OriginalString, StringComparison.Ordinal);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        var parts = setCookie.Split(';', StringSplitOptions.TrimEntries);
        Assert.Matches("^ryzhuk_panel=[A-Za-z0-9_-]{43}$", parts[0]);
        Assert.Contains(parts, p => p.Equals("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("samesite=strict", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("path=/", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("max-age=43200", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(parts, p => p.Equals("secure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(parts, p => p.StartsWith("domain", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(code, CookieValue(response));
    }

    [Fact]
    public async Task PanelSession_a_login_code_works_once_and_the_second_use_is_403_without_a_cookie()
    {
        await using var host = await StartAsync();
        var code = await IssueCodeAsync(host);

        using var first = await LoginAsync(host, code);
        using var second = await LoginAsync(host, code);

        Assert.Equal(HttpStatusCode.Found, first.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.False(second.Headers.Contains("Set-Cookie"));
        Assert.Contains("text/html", second.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(code, await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PanelSession_a_login_code_expires_after_60_seconds_on_the_real_route()
    {
        await using var host = await StartAsync(fakeClock: true);
        var code = await IssueCodeAsync(host);
        _clock.Advance(TimeSpan.FromSeconds(60));

        using var response = await LoginAsync(host, code);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("%00%00%00")]
    [InlineData("%D0%BA%D0%BB%D1%8E%D1%87")]
    public async Task PanelSession_login_with_an_invalid_code_is_403_without_a_cookie(string rawCode)
    {
        await using var host = await StartAsync();

        using var response = await host.Client.GetAsync("/assistant/login?code=" + rawCode);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task PanelSession_login_without_a_code_parameter_or_with_an_oversized_one_is_403()
    {
        await using var host = await StartAsync();

        using var missing = await host.Client.GetAsync("/assistant/login");
        using var oversized = await host.Client.GetAsync("/assistant/login?code=" + new string('A', 6000));
        using var duplicated = await host.Client.GetAsync("/assistant/login?code=a&code=b");

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, oversized.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, duplicated.StatusCode);
    }

    [Fact]
    public async Task PanelSession_cookie_opens_the_status_and_a_foreign_host_does_not()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);

        using var ok = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie));
        using var rebound = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie, host: "evil.example"));

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rebound.StatusCode);
    }

    [Fact]
    public async Task PanelSession_cookie_post_needs_a_same_origin_proof()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);
        var origin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        using var none = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/logout", cookie));
        using var foreign = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/logout", cookie, origin: "http://evil.example"));
        using var same = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/logout", cookie, origin: origin));

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
    }

    [Fact]
    public async Task PanelSession_logout_revokes_the_session_and_clears_the_cookie()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);
        var origin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        using var logout = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/logout", cookie, origin: origin));
        using var after = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie));

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        var cleared = Assert.Single(logout.Headers.GetValues("Set-Cookie"));
        Assert.Contains("ryzhuk_panel=;", cleared, StringComparison.Ordinal);
        Assert.Contains("expires=Thu, 01 Jan 1970", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task PanelSession_logout_with_the_bearer_but_no_cookie_is_ok_and_revokes_nothing()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/panel/logout");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        using var logout = await host.Client.SendAsync(request);
        using var still = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie));

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
    }

    [Fact]
    public async Task PanelSession_session_expires_after_12_hours_on_the_real_route()
    {
        await using var host = await StartAsync(fakeClock: true);
        var cookie = await LoginCookieAsync(host);
        _clock.Advance(TimeSpan.FromHours(12));

        using var response = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PanelSession_login_code_endpoint_needs_the_bearer_and_ignores_the_cookie()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);
        var origin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        using var withCookie = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/login-code", cookie, origin: origin));
        using var nothing = await host.Client.PostAsync("/v1/assistant/panel/login-code", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, withCookie.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, nothing.StatusCode);
    }

    [Fact]
    public async Task PanelSession_peer_identity_route_rejects_the_cookie()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);

        using var response = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/peer/identity", cookie));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PanelSession_login_code_is_not_cacheable_and_the_login_response_is_hardened()
    {
        await using var host = await StartAsync();
        var code = await IssueCodeAsync(host);

        using var response = await LoginAsync(host, code);

        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task PanelSession_audit_has_ids_only_and_no_code_cookie_or_token_in_audit_or_logs()
    {
        await using var host = await StartAsync();
        var origin = host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);
        var code = await IssueCodeAsync(host);
        using var login = await LoginAsync(host, code);
        var cookie = CookieValue(login);
        using var reused = await LoginAsync(host, code);
        using var rebound = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie, host: "evil.example"));
        using var logout = await host.Client.SendAsync(WithCookie(HttpMethod.Post, "/v1/assistant/panel/logout", cookie, origin: origin));

        var ledger = host.App.Services.GetRequiredService<AuditLedger>();
        var panel = ledger.ReadAll().Where(r => r.Action.StartsWith("panel.", StringComparison.Ordinal)).ToList();
        Assert.Single(panel, r => r.Action == "panel.session_created");
        Assert.Single(panel, r => r.Action == "panel.session_revoked");
        Assert.Contains(panel, r => r.Action == "panel.session_rejected");
        Assert.True(ledger.Verify().Ok);
        var secrets = new[] { code, cookie, host.Token };
        var auditText = TestDirectories.ReadSharedText(host.App.Services.GetRequiredService<Ryzhuk.Assistant.Core.Storage.AssistantDataPaths>().AuditLogPath);
        var logText = string.Join('\n', _logs.Lines);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, auditText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, logText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(panel), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PanelSession_dashboard_offers_the_exit_button_and_uses_the_cookie_when_no_token_is_typed()
    {
        await using var host = await StartAsync();

        var page = await host.Client.GetStringAsync("/assistant");

        Assert.Contains("id=\"panelLogout\"", page, StringComparison.Ordinal);
        Assert.Contains("/v1/assistant/panel/logout", page, StringComparison.Ordinal);
        Assert.Contains("credentials", page, StringComparison.Ordinal);
        Assert.Contains("id=\"token\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PanelSession_loading_the_dashboard_does_not_extend_the_idle_window()
    {
        await using var host = await StartAsync(fakeClock: true);
        var cookie = await LoginCookieAsync(host);

        _clock.Advance(TimeSpan.FromMinutes(20));
        using (var page = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/assistant", cookie)))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        }

        _clock.Advance(TimeSpan.FromMinutes(20));
        using var status = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/v1/assistant/status", cookie));

        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode); // 40 minutes without a real API request
    }

    [Fact]
    public async Task PanelSession_dashboard_tells_the_script_whether_the_cookie_is_a_live_session()
    {
        await using var host = await StartAsync();
        var cookie = await LoginCookieAsync(host);
        using var revokedLater = await LoginAsync(host, await IssueCodeAsync(host));
        var revoked = CookieValue(revokedLater);
        host.App.Services.GetRequiredService<PanelSessionStore>().Revoke(revoked);

        var anonymous = await host.Client.GetStringAsync("/assistant");
        using var live = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/assistant", cookie));
        using var dead = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/assistant", revoked));
        using var forged = await host.Client.SendAsync(WithCookie(HttpMethod.Get, "/assistant", new string('A', 43)));

        Assert.Contains("data-panel-session=\"0\"", anonymous, StringComparison.Ordinal);
        Assert.Contains("data-panel-session=\"1\"", await live.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("data-panel-session=\"0\"", await dead.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("data-panel-session=\"0\"", await forged.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("{{PANEL_SESSION}}", anonymous, StringComparison.Ordinal);
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public string Token { get; } = token;
        public HttpClient Client { get; } = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true }) { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(30) };

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines;

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, _lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(category + " " + formatter(state, exception) + " " + exception);
        }
    }
}
