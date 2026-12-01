using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests;

/// <summary>GET /v1/assistant/observations on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class ObservationsEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/observations";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-observations-" + Guid.NewGuid().ToString("n"));

    public ObservationsEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_a_valid_bearer_the_route_is_401(string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, Route);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task With_the_bearer_it_returns_the_snake_case_ordered_catalog_with_generated_at()
    {
        await using var host = await StartAsync();
        using var client = Authorized(host);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(DateTimeOffset.TryParse(root.GetProperty("generated_at").GetString(), out _));
        var sources = root.GetProperty("sources").EnumerateArray().ToArray();
        Assert.NotEmpty(sources);

        string[] required =
            ["id", "name_it", "explanation_it", "category", "status", "source", "coverage_it", "authorization", "last_observed_at", "evidence"];
        foreach (var source in sources)
        {
            foreach (var name in required) Assert.True(source.TryGetProperty(name, out _), $"missing {name}");
        }

        string[] categories = ["system", "hardware", "agents", "events", "desktop", "browser", "audio", "video", "screen"];
        var categoryOrder = sources.Select(s => Array.IndexOf(categories, s.GetProperty("category").GetString())).ToArray();
        Assert.DoesNotContain(-1, categoryOrder);
        Assert.Equal(categoryOrder.Order(), categoryOrder);

        string[] statuses = ["active", "partial", "not_connected", "not_active", "degraded", "unknown"];
        Assert.All(sources, s => Assert.Contains(s.GetProperty("status").GetString(), statuses));

        // Nothing has scanned, probed or run yet: no real source may claim to be active or carry a time.
        foreach (var id in new[] { "system.runtime", "hardware.memory", "agents.coding_cli", "agents.activity", "self_assessment.benchmarks" })
        {
            var entry = Find(sources, id);
            Assert.Equal("not_active", entry.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, entry.GetProperty("last_observed_at").ValueKind);
        }

        var desktop = Find(sources, "desktop.windows");
        Assert.Equal("explicit_consent_required", desktop.GetProperty("authorization").GetString());
        Assert.Equal("not_connected", desktop.GetProperty("status").GetString());
    }

    [Fact]
    public async Task After_an_inventory_scan_the_runtime_source_is_active_with_a_real_time()
    {
        await using var host = await StartAsync();
        using var client = Authorized(host);
        using (var scan = await client.GetAsync("/v1/assistant/environment-inventory"))
        {
            Assert.Equal(HttpStatusCode.OK, scan.StatusCode);
        }

        using var response = await client.GetAsync(Route);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var runtime = Find(document.RootElement.GetProperty("sources").EnumerateArray().ToArray(), "system.runtime");
        Assert.Equal("active", runtime.GetProperty("status").GetString());
        Assert.True(DateTimeOffset.TryParse(runtime.GetProperty("last_observed_at").GetString(), out var at));
        Assert.True(at <= DateTimeOffset.UtcNow.AddMinutes(1));
    }

    private static JsonElement Find(JsonElement[] sources, string id) => Assert.Single(sources, s => s.GetProperty("id").GetString() == id);

    private static HttpClient Authorized(ObservationsHost host)
    {
        var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        return client;
    }

    private async Task<ObservationsHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ObservationsHost(app, new Uri(address), token);
    }

    private sealed class ObservationsHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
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
