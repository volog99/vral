using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1A (spec permessi-reali §4.3): a <c>permission:*</c> graph node of a NotYetEnforced name is "blocked" even with state on.</summary>
[Trait("Category", "Slow")]
public sealed class GraphPermissionNodeEnforcementTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-graphperm-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, "/v1/assistant" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        return request;
    }

    private async Task<Dictionary<string, string>> PermissionNodeStatusesAsync()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/graph"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var graph = await response.Content.ReadFromJsonAsync<JsonElement>();
        return graph.GetProperty("nodes").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == "permission")
            .ToDictionary(n => n.GetProperty("id").GetString()!, n => n.GetProperty("status").GetString()!);
    }

    [Fact]
    public async Task Marked_permission_node_is_blocked_even_with_state_on_and_unmarked_follow_the_state()
    {
        var before = await PermissionNodeStatusesAsync();
        Assert.Equal("blocked", before["permission:self_improve_experimental"]);
        Assert.Equal("blocked", before["permission:governor_manage"]);
        Assert.Equal("idle", before["permission:read_files"]);

        var patch = await _client.SendAsync(Request(HttpMethod.Patch, "/permissions", new Dictionary<string, PermissionEntry>
        {
            ["read_files"] = new PermissionEntry { State = PermissionToggle.Off },
        }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var after = await PermissionNodeStatusesAsync();
        Assert.Equal("blocked", after["permission:read_files"]);
        Assert.Equal("blocked", after["permission:self_improve_experimental"]);
    }

    [Fact]
    public async Task Every_marker_name_has_a_blocked_node()
    {
        var statuses = await PermissionNodeStatusesAsync();

        Assert.All(PermissionCatalog.NotYetEnforced, name => Assert.Equal("blocked", statuses["permission:" + name]));
    }
}
