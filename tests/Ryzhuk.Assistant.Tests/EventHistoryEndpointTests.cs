using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /v1/assistant/events/history on an in-process Kestrel host (ephemeral port, temp data root): owner bearer
/// required, filters, 400 on invalid input, and persistence across a host restart over the same data root.
/// </summary>
[Trait("Category", "Slow")]
public sealed class EventHistoryEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/events/history";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-events-api-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task History_requires_the_owner_bearer(string? token)
    {
        await using var host = await StartAsync();

        var (status, _) = await GetAsync(host, Route, token ?? "", sendBearer: token is not null);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task History_filters_by_type_time_correlation_actor_and_limit()
    {
        await using var host = await StartAsync();
        var bus = host.Bus;
        bus.Publish(Make("a", "rz.assistant.status_changed", "2026-10-14T08:00:00.0000000Z", "c1", "owner"));
        bus.Publish(Make("b", "rz.mission.started", "2026-10-14T09:00:00.0000000Z", "c2", "system"));
        bus.Publish(Make("c", "rz.mission.finished", "2026-10-14T10:00:00.0000000Z", "c2", "system"));

        Assert.Equal(["a", "b", "c"], await IdsAsync(host, Route));
        Assert.Equal(["c"], await IdsAsync(host, Route + "?type=rz.mission.finished"));
        Assert.Equal(["b", "c"], await IdsAsync(host, Route + "?type=rz.mission.*"));
        Assert.Equal(["b", "c"], await IdsAsync(host, Route + "?since=2026-10-14T09:00:00Z"));
        Assert.Equal(["a", "b"], await IdsAsync(host, Route + "?until=2026-10-14T09:00:00Z"));
        Assert.Equal(["b"], await IdsAsync(host, Route + "?since=2026-10-14T08:30:00Z&until=2026-10-14T09:30:00Z"));
        Assert.Equal(["b", "c"], await IdsAsync(host, Route + "?correlation_id=c2"));
        Assert.Equal(["a"], await IdsAsync(host, Route + "?actor_id=owner"));
        Assert.Equal(["c"], await IdsAsync(host, Route + "?limit=1&correlation_id=c2"));
    }

    [Fact]
    public async Task Restricted_events_are_not_returned_by_the_history_endpoint()
    {
        await using var host = await StartAsync();
        host.Bus.Publish(Make("a", "rz.test.one", "2026-10-14T08:00:00.0000000Z", "c1", "owner"));
        host.Bus.Publish(Make("r", "rz.test.one", "2026-10-14T08:30:00.0000000Z", "c-restricted", "owner", EventVisibility.Restricted));

        Assert.Equal(["a"], await IdsAsync(host, Route));
        Assert.Empty(await IdsAsync(host, Route + "?correlation_id=c-restricted"));
        Assert.DoesNotContain("c-restricted", (await GetAsync(host, Route + "?limit=1000", host.Token)).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=1001")]
    [InlineData("limit=abc")]
    [InlineData("type=rz.*.x")]
    [InlineData("since=yesterday")]
    [InlineData("until=2026-99-99")]
    [InlineData("since=2026-10-14T10:00:00Z&until=2026-10-14T09:00:00Z")]
    public async Task Invalid_filters_return_400_with_a_message(string query)
    {
        await using var host = await StartAsync();

        var (status, body) = await GetAsync(host, Route + "?" + query, host.Token);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("validation_error", doc.RootElement.GetProperty("error").GetString());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task History_survives_a_host_restart_over_the_same_data_root()
    {
        await using (var first = await StartAsync())
        {
            first.Bus.Publish(Make("before-restart", "rz.test.one", "2026-10-14T08:00:00.0000000Z", "c1", "owner"));
        }

        await using var second = await StartAsync();

        var ids = await IdsAsync(second, Route + "?type=rz.test.*");
        Assert.Contains("before-restart", ids);
    }

    private static EventEnvelope Make(string id, string type, string time, string corr, string actor, EventVisibility visibility = EventVisibility.Owner) => new()
    {
        Id = id,
        Type = type,
        Time = time,
        Subject = "test",
        DataSchema = "rz.event.test/1.0",
        Data = new { },
        CorrelationId = corr,
        RzActorType = ActorType.System,
        RzActorId = actor,
        RzVisibility = visibility,
        RzRisk = EventRisk.Low,
    };

    private static async Task<string[]> IdsAsync(ApiHost host, string route)
    {
        var (status, body) = await GetAsync(host, route, host.Token);
        Assert.Equal(HttpStatusCode.OK, status);
        using var doc = JsonDocument.Parse(body);
        // Other startup events may be present; keep only the ones this test published.
        return doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()!)
            .Where(id => id.Length == 1 || id == "before-restart").ToArray();
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(ApiHost host, string route, string token, bool sendBearer = true)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        if (sendBearer) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, cts.Token);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
    }

    private async Task<ApiHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token);
    }

    private sealed class ApiHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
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
