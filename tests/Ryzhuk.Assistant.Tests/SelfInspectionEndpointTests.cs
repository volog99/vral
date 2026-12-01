using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// GET /v1/assistant/self-inspection on an in-process Kestrel host (ephemeral port, temp data root):
/// owner bearer required, and a string status in a 200 body for the authenticated owner.
/// </summary>
[Trait("Category", "Slow")]
public sealed class SelfInspectionEndpointTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-selfinspect-api-" + Guid.NewGuid().ToString("n"));

    private readonly string _sourceRoot;

    public SelfInspectionEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _sourceRoot = Path.Combine(_dataRoot, "fixture-repo");
        Directory.CreateDirectory(_sourceRoot);
        File.WriteAllText(Path.Combine(_sourceRoot, "AGENTS.md"), "# Agents\n");
        File.WriteAllText(Path.Combine(_sourceRoot, "Fixture.sln"), "Microsoft Visual Studio Solution File\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Self_inspection_rejects_missing_or_invalid_bearer_with_401(string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/self-inspection");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, cts.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Self_inspection_returns_200_with_a_string_status_and_no_absolute_paths_for_the_owner()
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/self-inspection");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command"); // PERMREAL1C: the permission check needs the request origin
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var response = await client.SendAsync(request, cts.Token);
        var body = await response.Content.ReadAsStringAsync(cts.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        var status = document.RootElement.GetProperty("status");
        Assert.Equal(JsonValueKind.String, status.ValueKind);
        Assert.Equal("ok", status.GetString());
        Assert.Equal("fixture-repo", document.RootElement.GetProperty("root_name").GetString());
        Assert.DoesNotContain(_sourceRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
        Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ApiHost> StartAsync()
    {
        // Hermetic options: a machine-level RYZHUK_ASSISTANT_SOURCE_ROOT must not influence the host under test.
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services => services.AddSingleton(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = _sourceRoot, StartDirectory = _sourceRoot }));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new ApiHost(app, new Uri(address), token);
    }

    private sealed class ApiHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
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
