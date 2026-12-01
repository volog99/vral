using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-013b: nosniff + no-store on every response (success, 401, 404, 409, 500, the dashboard), and the event-log
/// health counters exposed by GET /status. Real host on a temp data root and an ephemeral port.
/// </summary>
[Trait("Category", "Slow")]
public sealed class ResponseHeadersAndEventLogStatusTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-headers-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static TheoryData<string, string, bool, HttpStatusCode> Responses => new()
    {
        { "GET", "/v1/assistant/status", true, HttpStatusCode.OK },
        { "GET", "/v1/assistant/config", true, HttpStatusCode.OK },
        { "GET", "/v1/assistant/events/history", true, HttpStatusCode.OK },
        { "GET", "/v1/assistant/events/history?limit=0", true, HttpStatusCode.BadRequest },
        { "GET", "/v1/assistant/status", false, HttpStatusCode.Unauthorized },
        { "GET", "/v1/assistant/does-not-exist", true, HttpStatusCode.NotFound },
        { "GET", "/assistant", false, HttpStatusCode.OK },
    };

    [Theory]
    [MemberData(nameof(Responses))]
    public async Task Every_response_carries_nosniff_and_no_store(string method, string path, bool authenticated, HttpStatusCode expected)
    {
        await using var host = await StartHostAsync();

        using var response = await SendAsync(host, new HttpMethod(method), path, authenticated);

        Assert.Equal(expected, response.StatusCode);
        AssertHardened(response);
    }

    [Fact]
    public async Task A_conflict_response_carries_nosniff_and_no_store()
    {
        await using var host = await StartHostAsync();
        using var first = await SendAsync(host, HttpMethod.Post, "/v1/assistant/start", authenticated: true, ownerCommand: true);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await SendAsync(host, HttpMethod.Post, "/v1/assistant/start", authenticated: true, ownerCommand: true);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        AssertHardened(second);
    }

    [Fact]
    public async Task An_internal_error_response_carries_nosniff_and_no_store()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.UseMiddleware<ResponseHardeningMiddleware>();
        app.MapGet("/boom", () => Results.Json(new { error = "internal_error" }, statusCode: StatusCodes.Status500InternalServerError));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        using var response = await client.GetAsync("/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertHardened(response);
        await app.StopAsync();
    }

    [Fact]
    public async Task A_cache_policy_set_by_an_endpoint_is_overwritten_with_no_store()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.UseMiddleware<ResponseHardeningMiddleware>();
        app.MapGet("/cached", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "public, max-age=60";
            return Results.Json(new { ok = true });
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        using var response = await client.GetAsync("/cached");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertHardened(response);
        await app.StopAsync();
    }

    [Fact]
    public async Task An_unhandled_exception_in_the_real_pipeline_is_a_generic_500_with_the_headers()
    {
        // Mapped on the built host before it starts, so the route runs through the real middleware pipeline.
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        app.MapGet("/v1/assistant/test-boom", (HttpContext context) =>
        {
            context.Response.Headers["X-Leftover"] = "must-not-survive";
            throw new InvalidOperationException("secret-detail-private-path");
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        await using var host = new TestHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());

        using var response = await SendAsync(host, HttpMethod.Get, "/v1/assistant/test-boom", authenticated: true);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertHardened(response);
        Assert.False(response.Headers.Contains("X-Leftover"));
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret-detail", body, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("internal_error", doc.RootElement.GetProperty("error").GetString());
        Assert.Single(doc.RootElement.EnumerateObject());
    }

    [Fact]
    public async Task Restricted_events_are_not_streamed_over_sse_but_the_next_event_is()
    {
        await using var host = await StartHostAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The subscription exists before the headers are sent, so both events below reach the stream loop.
        var restricted = host.Bus.BuildEnvelope("rz.test.restricted", "test", new { }, ActorType.System, "test", EventVisibility.Restricted, EventRisk.Low, "c-restricted");
        var visible = host.Bus.BuildEnvelope("rz.test.visible", "test", new { }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c-visible");
        host.Bus.Publish(restricted);
        host.Bus.Publish(visible);

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));
        string? dataLine = null;
        while (dataLine is null)
        {
            var line = await reader.ReadLineAsync(cts.Token) ?? throw new InvalidOperationException("The stream ended before any event.");
            if (line.StartsWith("data:", StringComparison.Ordinal)) dataLine = line;
        }

        Assert.Contains(visible.Id, dataLine, StringComparison.Ordinal);
        Assert.DoesNotContain(restricted.Id, dataLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_event_stream_keeps_its_own_cache_policy_and_still_gets_nosniff()
    {
        await using var host = await StartHostAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/events");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-cache", Assert.Single(response.Headers.GetValues("Cache-Control")));
    }

    [Fact]
    public async Task Status_reports_a_healthy_event_log_with_zero_counters()
    {
        await using var host = await StartHostAsync();

        var eventLog = await ReadEventLogAsync(host);

        Assert.False(eventLog.GetProperty("degraded").GetBoolean());
        Assert.Equal(0, eventLog.GetProperty("dropped_events").GetInt64());
    }

    [Fact]
    public async Task Status_reports_a_degraded_event_log_and_the_dropped_count()
    {
        // The events "directory" is a regular file: every write fails with an IOException (see EventLogStoreTests).
        var blocker = Path.Combine(_dataRoot, "events-blocker");
        Directory.CreateDirectory(_dataRoot);
        File.WriteAllText(blocker, "not a directory");
        await using var host = await StartHostAsync(services => services.AddSingleton(
            _ => new EventLogStore(blocker, SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")))));
        host.Bus.Publish(host.Bus.BuildEnvelope("rz.test.one", "test", new { }, ActorType.System, "test", EventVisibility.Owner, EventRisk.Low, "c1"));

        var eventLog = await ReadEventLogAsync(host);

        Assert.True(eventLog.GetProperty("degraded").GetBoolean());
        Assert.True(eventLog.GetProperty("dropped_events").GetInt64() >= 1);
    }

    private static void AssertHardened(HttpResponseMessage response)
    {
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
    }

    private static async Task<JsonElement> ReadEventLogAsync(TestHost host)
    {
        using var response = await SendAsync(host, HttpMethod.Get, "/v1/assistant/status", authenticated: true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("event_log").Clone();
    }

    private static async Task<HttpResponseMessage> SendAsync(TestHost host, HttpMethod method, string path, bool authenticated, bool ownerCommand = false)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(method, path);
        if (authenticated) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        if (ownerCommand)
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        // Buffered read: the returned message stays usable after the client is disposed.
        return await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token);
    }

    private async Task<TestHost> StartHostAsync(Action<IServiceCollection>? configureServices = null)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: configureServices);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new TestHost(app, new Uri(address), token);
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public Uri BaseAddress { get; } = baseAddress;
        public string Token { get; } = token;
        public AssistantEventBus Bus => app.Services.GetRequiredService<AssistantEventBus>();

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
