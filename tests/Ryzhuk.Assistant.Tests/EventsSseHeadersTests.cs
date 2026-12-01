using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /v1/assistant/events on an in-process Kestrel host (ephemeral port): the owner
/// panel reads it with fetch + body.getReader(), so response headers must reach the
/// client immediately, before any event is produced.
/// </summary>
[Trait("Category", "Slow")]
public sealed class EventsSseHeadersTests : IDisposable
{
    // Upper bounds on a hung step, not expected durations: the first request to a fresh host pays JIT and thread-pool ramp-up, which on a
    // loaded 2-core runner (other Slow classes starting hosts in parallel) can exceed a single 10 s budget shared by all steps.
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(60);

    // Budget for the 401 requests only (auth path, routing already warm).
    private static readonly TimeSpan AuthBudget = TimeSpan.FromSeconds(10);

    private const string WarmupPath = "/assistant";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-sse-headers-" + Guid.NewGuid().ToString("n"));

    public EventsSseHeadersTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Events_stream_flushes_headers_immediately_and_delivers_published_events()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        // No event has been produced yet: headers must still arrive.
        // The server subscribes BEFORE it sends the headers, so receiving them proves the stream is registered and the start below cannot be missed.
        using var headersCts = new CancellationTokenSource(StepTimeout);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headersCts.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        await using var stream = await response.Content.ReadAsStreamAsync(headersCts.Token);

        using var startRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/start");
        startRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        startRequest.Headers.Add("X-Ryzhuk-Origin-Type", "owner_command");
        startRequest.Headers.Add("X-Ryzhuk-Origin-Channel", "local_cli");
        using var startCts = new CancellationTokenSource(StepTimeout);
        using var startResponse = await client.SendAsync(startRequest, startCts.Token);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        var received = await ReadUntilAsync(stream, "event: rz.assistant.status_changed", StepTimeout);
        Assert.Contains("event: rz.assistant.status_changed", received, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Events_stream_rejects_missing_or_invalid_bearer_with_401(string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        // Tight budget on purpose: StartAsync already warmed routing, so this measures only the auth path.
        using var cts = new CancellationTokenSource(AuthBudget);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        // A 401 is a finished JSON body, not an open stream: reading to the end must complete within the same budget.
        var body = await response.Content.ReadAsStringAsync(cts.Token);
        using var json = System.Text.Json.JsonDocument.Parse(body);
        Assert.Equal("unauthorized", json.RootElement.GetProperty("error").GetString());
        Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        if (token is not null)
        {
            Assert.DoesNotContain(token, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Panel_declares_an_inline_icon_so_the_browser_never_requests_the_protected_favicon()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        var html = await client.GetStringAsync("/assistant");
        Assert.Contains("<link rel=\"icon\" href=\"data:,\">", html, StringComparison.Ordinal);

        // The auth exemption is NOT widened: /favicon.ico stays behind the bearer.
        using var favicon = await client.GetAsync("/favicon.ico");
        Assert.Equal(HttpStatusCode.Unauthorized, favicon.StatusCode);
    }

    private async Task<SseHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

        // The first request to a fresh host builds the routing table (measured 6-9 s under load): warm it on the auth-exempt page.
        var host = new SseHost(app, new Uri(address), token);
        try
        {
            using var warmup = new HttpClient { BaseAddress = host.BaseAddress };
            using var warmupCts = new CancellationTokenSource(StepTimeout);
            using var warmupResponse = await warmup.GetAsync(WarmupPath, warmupCts.Token);
            Assert.Equal(HttpStatusCode.OK, warmupResponse.StatusCode);
        }
        catch
        {
            await host.DisposeAsync(); // never leave a started host behind when the warm-up fails
            throw;
        }

        return host;
    }

    private static async Task<string> ReadUntilAsync(Stream stream, string needle, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (!text.ToString().Contains(needle, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read == 0)
            {
                throw new IOException("SSE stream closed before the expected event arrived");
            }

            text.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        return text.ToString();
    }

    private sealed class SseHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = baseAddress;
        public string Token { get; } = token;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
