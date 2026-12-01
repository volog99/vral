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

/// <summary>
/// PERMREAL1A (spec permessi-reali §4.3): GET /permissions keeps today's fields and adds <c>enforced</c> and
/// <c>effective_state</c>; a name in <see cref="PermissionCatalog.NotYetEnforced"/> is never shown as "on". PATCH reports the marked
/// names of the body in <c>not_enforced</c>. Real host with production default options.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PermissionsReadViewTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-permview-" + Guid.NewGuid().ToString("n"));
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

    private async Task<JsonElement> GetPermissionsAsync()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/permissions"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> PatchAsync(Dictionary<string, PermissionEntry> body)
    {
        var response = await _client.SendAsync(Request(HttpMethod.Patch, "/permissions", body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Get_marked_name_is_not_enforced_even_when_state_is_on_and_keeps_todays_fields()
    {
        var permissions = await GetPermissionsAsync();

        var marked = permissions.GetProperty("self_improve_experimental");
        Assert.Equal("on", marked.GetProperty("state").GetString());
        Assert.False(marked.GetProperty("enforced").GetBoolean());
        Assert.Equal("not_enforced", marked.GetProperty("effective_state").GetString());
        Assert.Equal(JsonValueKind.Array, marked.GetProperty("scope").ValueKind);
        Assert.False(marked.GetProperty("owner_command_only").GetBoolean());

        var governor = permissions.GetProperty("governor_manage");
        Assert.True(governor.GetProperty("owner_command_only").GetBoolean());
        Assert.False(governor.GetProperty("enforced").GetBoolean());
        Assert.Equal("not_enforced", governor.GetProperty("effective_state").GetString());
    }

    [Fact]
    public async Task Get_marked_name_stays_not_enforced_when_state_is_off()
    {
        await PatchAsync(new() { ["self_improve_experimental"] = new PermissionEntry { State = PermissionToggle.Off } });

        var marked = (await GetPermissionsAsync()).GetProperty("self_improve_experimental");
        Assert.Equal("off", marked.GetProperty("state").GetString());
        Assert.Equal("not_enforced", marked.GetProperty("effective_state").GetString());
    }

    [Fact]
    public async Task Get_unmarked_name_is_enforced_and_effective_state_follows_the_stored_state()
    {
        var before = (await GetPermissionsAsync()).GetProperty("read_files");
        Assert.True(before.GetProperty("enforced").GetBoolean());
        Assert.Equal(before.GetProperty("state").GetString(), before.GetProperty("effective_state").GetString());

        await PatchAsync(new() { ["read_files"] = new PermissionEntry { State = PermissionToggle.Off } });

        var after = (await GetPermissionsAsync()).GetProperty("read_files");
        Assert.Equal("off", after.GetProperty("state").GetString());
        Assert.True(after.GetProperty("enforced").GetBoolean());
        Assert.Equal("off", after.GetProperty("effective_state").GetString());
    }

    [Fact]
    public async Task Get_flags_exactly_the_marker_names_as_not_enforced()
    {
        var permissions = await GetPermissionsAsync();

        var notEnforced = permissions.EnumerateObject()
            .Where(p => !p.Value.GetProperty("enforced").GetBoolean())
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(PermissionCatalog.NotYetEnforced.Order(StringComparer.Ordinal).ToArray(), notEnforced);
        Assert.All(
            permissions.EnumerateObject().Where(p => p.Value.GetProperty("enforced").GetBoolean()),
            p => Assert.Equal(p.Value.GetProperty("state").GetString(), p.Value.GetProperty("effective_state").GetString()));
    }

    [Fact]
    public async Task Patch_on_a_marked_name_saves_and_reports_it_in_not_enforced()
    {
        var response = await PatchAsync(new() { ["self_improve_experimental"] = new PermissionEntry { State = PermissionToggle.Off } });

        Assert.Equal(["self_improve_experimental"], response.GetProperty("not_enforced").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("off", response.GetProperty("result").GetProperty("self_improve_experimental").GetProperty("state").GetString());
        Assert.Equal("off", (await GetPermissionsAsync()).GetProperty("self_improve_experimental").GetProperty("state").GetString());
    }

    [Fact]
    public async Task Patch_on_an_unmarked_name_has_an_empty_not_enforced()
    {
        var response = await PatchAsync(new() { ["read_files"] = new PermissionEntry { State = PermissionToggle.Off } });

        var notEnforced = response.GetProperty("not_enforced");
        Assert.Equal(JsonValueKind.Array, notEnforced.ValueKind);
        Assert.Equal(0, notEnforced.GetArrayLength());
    }

    [Fact]
    public async Task Patch_mixed_body_lists_only_the_marked_names()
    {
        var response = await PatchAsync(new()
        {
            ["read_files"] = new PermissionEntry { State = PermissionToggle.Off },
            ["self_improve_experimental"] = new PermissionEntry { State = PermissionToggle.Off },
        });

        Assert.Equal(["self_improve_experimental"], response.GetProperty("not_enforced").EnumerateArray().Select(e => e.GetString()!).ToArray());
    }
}
