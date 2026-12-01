using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// QUALFIX1-S3 (R5): GET /v1/assistant/events sends an SSE keepalive comment while idle, caps concurrent streams (503 over
/// the cap, slot freed on disconnect) and never writes Restricted events. In-process Kestrel on an ephemeral port.
/// </summary>
[Trait("Category", "Slow")]
public sealed class EventsSseHygieneTests : IDisposable
{
    private const string Route = "/v1/assistant/events";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-sse-hygiene-" + Guid.NewGuid().ToString("n"));

    public EventsSseHygieneTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Production_defaults_are_15_second_keepalive_and_16_streams()
    {
        var options = new EventStreamOptions();
        Assert.Equal(TimeSpan.FromSeconds(15), options.KeepaliveInterval);
        Assert.Equal(16, options.MaxConcurrentStreams);
    }

    [Fact]
    public async Task Idle_stream_receives_a_keepalive_comment_and_no_event()
    {
        await using var host = await StartAsync(new EventStreamOptions { KeepaliveInterval = TimeSpan.FromMilliseconds(100) });
        using var client = host.NewClient();

        using var response = await OpenAsync(client, host.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync();

        var text = await ReadUntilAsync(stream, ": keepalive\n\n", TimeSpan.FromSeconds(10));

        Assert.StartsWith(": connected\n\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("event:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seventeenth_stream_gets_503_json_and_a_freed_slot_is_reusable()
    {
        // Production default cap (16), not a test-cheap one.
        await using var host = await StartAsync(options: null);
        using var client = host.NewClient();
        var open = new List<HttpResponseMessage>();
        try
        {
            for (var i = 0; i < 16; i++)
            {
                var ok = await OpenAsync(client, host.Token);
                open.Add(ok);
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using (var rejected = await OpenAsync(client, host.Token))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
                Assert.Equal("application/json", rejected.Content.Headers.ContentType?.MediaType);
                var body = await rejected.Content.ReadAsStringAsync();
                Assert.Contains("\"error\"", body, StringComparison.Ordinal);
                Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
            }

            // Client abort frees the slot (decrement in finally).
            open[0].Dispose();
            open.RemoveAt(0);

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            HttpResponseMessage? accepted = null;
            while (DateTime.UtcNow < deadline)
            {
                var attempt = await OpenAsync(client, host.Token);
                if (attempt.StatusCode == HttpStatusCode.OK)
                {
                    accepted = attempt;
                    break;
                }

                attempt.Dispose();
                await Task.Delay(50);
            }

            Assert.NotNull(accepted);
            open.Add(accepted!);
        }
        finally
        {
            foreach (var response in open) response.Dispose();
        }
    }

    [Fact]
    public async Task Over_cap_request_without_bearer_is_still_401_not_503()
    {
        await using var host = await StartAsync(new EventStreamOptions { MaxConcurrentStreams = 1 });
        using var client = host.NewClient();
        using var first = await OpenAsync(client, host.Token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, Route);
        using var unauth = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
    }

    [Fact]
    public async Task Restricted_events_are_never_written_to_the_stream()
    {
        await using var host = await StartAsync(options: null);
        using var client = host.NewClient();
        using var response = await OpenAsync(client, host.Token);
        await using var stream = await response.Content.ReadAsStreamAsync();

        var bus = host.App.Services.GetRequiredService<AssistantEventBus>();
        bus.Publish(bus.BuildEnvelope("rz.test.restricted_only", "t/restricted", new { secret = "RESTRICTED-PAYLOAD-MARKER" },
            ActorType.Owner, "owner", EventVisibility.Restricted, EventRisk.Low, "corr-sse"));
        bus.Publish(bus.BuildEnvelope("rz.test.owner_visible", "t/owner", new { ok = true },
            ActorType.Owner, "owner", EventVisibility.Owner, EventRisk.Low, "corr-sse"));

        var text = await ReadUntilAsync(stream, "event: rz.test.owner_visible", TimeSpan.FromSeconds(10));

        Assert.DoesNotContain("rz.test.restricted_only", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RESTRICTED-PAYLOAD-MARKER", text, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
    }

    private async Task<SseHost> StartAsync(EventStreamOptions? options)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0,
            configureServices: options is null ? null : services => services.AddSingleton(options));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new SseHost(app, new Uri(address), token);
    }

    private static async Task<string> ReadUntilAsync(Stream stream, string needle, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (!text.ToString().Contains(needle, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read == 0) throw new IOException("SSE stream closed before the expected text arrived");
            text.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        return text.ToString();
    }

    private sealed class SseHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public Uri BaseAddress { get; } = baseAddress;
        public string Token { get; } = token;

        public HttpClient NewClient() => new() { BaseAddress = BaseAddress, Timeout = Timeout.InfiniteTimeSpan };

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }
}
