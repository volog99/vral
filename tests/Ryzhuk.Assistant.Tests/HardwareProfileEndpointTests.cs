using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests;

/// <summary>GET /v1/assistant/hardware-profile on an in-process Kestrel host (ephemeral port, temp data root).</summary>
[Trait("Category", "Slow")]
public sealed class HardwareProfileEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/hardware-profile";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-hwprofile-api-" + Guid.NewGuid().ToString("n"));

    public HardwareProfileEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_a_valid_bearer_the_route_is_401_and_nothing_is_stored(string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, Route);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(_dataRoot, "hardware_profile.json")));
    }

    [Fact]
    public async Task With_the_bearer_it_returns_the_profile_and_the_second_call_is_not_regenerated()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        using var first = await client.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var firstRoot = firstDocument.RootElement;
        Assert.True(firstRoot.GetProperty("regenerated").GetBoolean());
        Assert.Equal("persisted", firstRoot.GetProperty("persistence_status").GetString());
        var profile = firstRoot.GetProperty("profile");
        Assert.Equal("rz.data.hardware_profile", profile.GetProperty("contract").GetString());
        Assert.Equal("1.0", profile.GetProperty("schema_version").GetString());
        Assert.StartsWith("sha256:", profile.GetProperty("fingerprint").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Array, profile.GetProperty("gpus").ValueKind);
        Assert.Equal(JsonValueKind.Object, profile.GetProperty("unknown_reasons").ValueKind);
        Assert.True(File.Exists(Path.Combine(_dataRoot, "hardware_profile.json")));

        using var second = await client.GetAsync(Route);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        var secondRoot = secondDocument.RootElement;
        Assert.False(secondRoot.GetProperty("regenerated").GetBoolean());
        Assert.Equal("unchanged", secondRoot.GetProperty("persistence_status").GetString());
        Assert.Equal(profile.GetProperty("generated_at").GetString(), secondRoot.GetProperty("profile").GetProperty("generated_at").GetString());
        Assert.Equal(profile.GetProperty("fingerprint").GetString(), secondRoot.GetProperty("profile").GetProperty("fingerprint").GetString());
    }

    [Fact]
    public async Task There_is_no_write_verb_on_the_route()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        using var response = await client.PostAsync(Route, new StringContent("{}"));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task The_inventory_and_the_profile_both_use_the_registered_hardware_probe()
    {
        var probe = new FakeProbe();
        await using var host = await StartAsync(services => services.AddSingleton<IHardwareProbe>(probe));
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);

        using var profileResponse = await client.GetAsync(Route);
        using var profileDocument = JsonDocument.Parse(await profileResponse.Content.ReadAsStringAsync());
        var profile = profileDocument.RootElement.GetProperty("profile");
        Assert.Equal("Fake CPU", profile.GetProperty("cpu").GetProperty("model").GetString());
        Assert.Equal("4242424242", profile.GetProperty("ram").GetProperty("physical_bytes").GetString());

        using var inventoryResponse = await client.GetAsync("/v1/assistant/environment-inventory");
        using var inventoryDocument = JsonDocument.Parse(await inventoryResponse.Content.ReadAsStringAsync());
        var memory = inventoryDocument.RootElement.GetProperty("current").GetProperty("values").EnumerateArray()
            .Single(x => x.GetProperty("key").GetString() == "hardware.physical_memory_bytes");
        Assert.Equal("4242424242", memory.GetProperty("value").GetString());
    }

    private async Task<TestHost> StartAsync(Action<IServiceCollection>? configureServices = null)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: configureServices);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new TestHost(app, new Uri(address), token);
    }

    private sealed class FakeProbe : IHardwareProbe
    {
        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => HardwareProbeResult<ulong>.Success(4242424242);

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() =>
            HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success([new DisplayAdapterInfo("Fake GPU", "1.0", 1000)]);

        public HardwareProbeResult<string> GetCpuModel() => HardwareProbeResult<string>.Success("Fake CPU");
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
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
