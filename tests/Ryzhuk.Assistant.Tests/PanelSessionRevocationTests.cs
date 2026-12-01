using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Shared real-host plumbing (ephemeral port, temp data root, real clock) of the SECFIX-USE1 revocation tests.</summary>
internal sealed class PanelRevocationHost : IAsyncDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-panel-rev-" + Guid.NewGuid().ToString("n"));
    private HttpClient? _client;

    public WebApplication App { get; private set; } = null!;
    public string Token { get; private set; } = "";
    public HttpClient Client => _client!;
    public IReadOnlyList<AuditRecord> PanelAudit => App.Services.GetRequiredService<AuditLedger>().ReadAll()
        .Where(r => r.Action.StartsWith("panel.", StringComparison.Ordinal)).ToList();

    public static async Task<PanelRevocationHost> StartAsync()
    {
        var host = new PanelRevocationHost();
        host.App = AssistantApiHost.Build(args: [], dataRootOverride: host._dataRoot, portOverride: 0, configureServices: _ => { });
        await host.App.StartAsync();
        var address = host.App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        host._client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true })
        {
            BaseAddress = new Uri(address),
            Timeout = TimeSpan.FromSeconds(30),
        };
        host.Token = host.App.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return host;
    }

    public async Task<string> LoginAsync(string? bearer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/panel/login-code");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer ?? Token);
        using var codeResponse = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, codeResponse.StatusCode);
        using var json = JsonDocument.Parse(await codeResponse.Content.ReadAsStringAsync());
        var code = json.RootElement.GetProperty("code").GetString()!;
        using var login = await Client.GetAsync("/assistant/login?code=" + Uri.EscapeDataString(code));
        Assert.Equal(HttpStatusCode.Found, login.StatusCode);
        return Assert.Single(login.Headers.GetValues("Set-Cookie")).Split(';')[0][(PanelSessionStore.CookieName.Length + 1)..];
    }

    public async Task<HttpStatusCode> StatusWithCookieAsync(string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/status");
        request.Headers.TryAddWithoutValidation("Cookie", PanelSessionStore.CookieName + "=" + cookie);
        using var response = await Client.SendAsync(request);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> SendWithBearerAsync(HttpMethod method, string path, string? bearer = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer ?? Token);
        using var response = await Client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>Opens GET /v1/assistant/events with the cookie and returns once the response headers (and the first bytes) arrived.</summary>
    public async Task<(HttpResponseMessage Response, Stream Body)> OpenEventsAsync(string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        request.Headers.TryAddWithoutValidation("Cookie", PanelSessionStore.CookieName + "=" + cookie);
        var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[64];
        Assert.True(await body.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10)) > 0); // ": connected"
        return (response, body);
    }

    /// <summary>True when the stream reaches its end (or the connection drops) within the timeout.</summary>
    public static async Task<bool> EndsAsync(Stream body)
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var read = await body.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
                if (read == 0) return true;
            }
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (HttpRequestException)
        {
            return true;
        }
    }

    public string AuditText() => TestDirectories.ReadSharedText(App.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath);

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>SECFIX-USE1 (review USE1b finding 1): a panel session must die when the owner token rotates.</summary>
[Trait("Category", "Slow")]
public sealed class PanelSessionRotationTests
{
    [Fact]
    public async Task CookieDiesAfterTokenRotation()
    {
        await using var host = await PanelRevocationHost.StartAsync();
        var cookie = await host.LoginAsync();
        var pendingCode = await IssueCodeAsync(host);
        Assert.Equal(HttpStatusCode.OK, await host.StatusWithCookieAsync(cookie));

        var oldToken = host.Token;
        var newToken = host.App.Services.GetRequiredService<OwnerTokenStore>().Rotate(); // the store's real rotation path

        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusWithCookieAsync(cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusWithCookieAsync(cookie));
        using var pending = await host.Client.GetAsync("/assistant/login?code=" + Uri.EscapeDataString(pendingCode));
        Assert.Equal(HttpStatusCode.Forbidden, pending.StatusCode);
        var revoked = Assert.Single(host.PanelAudit, r => r.Action == "panel.session_revoked");
        Assert.Equal("token_rotated", revoked.Reason);
        Assert.Equal("allow", revoked.Outcome);
        Assert.Equal(HttpStatusCode.OK, await host.SendWithBearerAsync(HttpMethod.Get, "/v1/assistant/status", newToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.SendWithBearerAsync(HttpMethod.Get, "/v1/assistant/status", oldToken));
        var newCookie = await host.LoginAsync(newToken);
        Assert.Equal(HttpStatusCode.OK, await host.StatusWithCookieAsync(newCookie));
        Assert.Single(host.PanelAudit, r => r.Action == "panel.session_revoked");
        foreach (var secret in new[] { oldToken, newToken, cookie, newCookie, pendingCode })
        {
            Assert.DoesNotContain(secret, host.AuditText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenCookieEventStreamEndsAfterTokenRotation()
    {
        await using var host = await PanelRevocationHost.StartAsync();
        var cookie = await host.LoginAsync();
        var (response, body) = await host.OpenEventsAsync(cookie);
        using var _ = response;

        host.App.Services.GetRequiredService<OwnerTokenStore>().Rotate();

        Assert.True(await PanelRevocationHost.EndsAsync(body));
    }

    [Fact]
    public async Task RotationWithoutAnySessionWritesNoRevocationAudit()
    {
        await using var host = await PanelRevocationHost.StartAsync();

        var newToken = host.App.Services.GetRequiredService<OwnerTokenStore>().Rotate();

        Assert.Equal(HttpStatusCode.OK, await host.SendWithBearerAsync(HttpMethod.Get, "/v1/assistant/status", newToken));
        Assert.DoesNotContain(host.PanelAudit, r => r.Action == "panel.session_revoked");
    }

    private static async Task<string> IssueCodeAsync(PanelRevocationHost host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/panel/login-code");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var response = await host.Client.SendAsync(request);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString()!;
    }
}

/// <summary>SECFIX-USE1 (review USE1b finding 2): engaging the emergency stop ends every panel session.</summary>
[Trait("Category", "Slow")]
public sealed class PanelSessionEmergencyStopTests
{
    [Fact]
    public async Task StopRevokesSessions()
    {
        await using var host = await PanelRevocationHost.StartAsync();
        var cookie = await host.LoginAsync();
        var second = await host.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, await host.StatusWithCookieAsync(cookie));

        Assert.Equal(HttpStatusCode.OK, await host.SendWithBearerAsync(HttpMethod.Post, "/v1/assistant/emergency-stop"));

        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusWithCookieAsync(cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusWithCookieAsync(second));
        var revoked = Assert.Single(host.PanelAudit, r => r.Action == "panel.session_revoked");
        Assert.Equal("emergency_stop", revoked.Reason);
        Assert.Equal(HttpStatusCode.OK, await host.SendWithBearerAsync(HttpMethod.Get, "/v1/assistant/status")); // the bearer still works
        var again = await host.LoginAsync(); // and a later login with it works
        Assert.Equal(HttpStatusCode.OK, await host.StatusWithCookieAsync(again));
        Assert.DoesNotContain(cookie, host.AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenCookieEventStreamEndsWhenTheStopEngages()
    {
        await using var host = await PanelRevocationHost.StartAsync();
        var cookie = await host.LoginAsync();
        var (response, body) = await host.OpenEventsAsync(cookie);
        using var _ = response;

        Assert.Equal(HttpStatusCode.OK, await host.SendWithBearerAsync(HttpMethod.Post, "/v1/assistant/emergency-stop"));

        Assert.True(await PanelRevocationHost.EndsAsync(body));
    }

    [Fact]
    public async Task ASecondStopWithoutSessionsWritesNoSecondRevocation()
    {
        await using var host = await PanelRevocationHost.StartAsync();
        await host.LoginAsync();

        await host.SendWithBearerAsync(HttpMethod.Post, "/v1/assistant/emergency-stop");
        await host.SendWithBearerAsync(HttpMethod.Post, "/v1/assistant/emergency-stop");

        Assert.Single(host.PanelAudit, r => r.Action == "panel.session_revoked");
    }
}
