using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>MCP1BA: PUT /mcp/servers/{id}/allowlist on a real host (same harness as <see cref="RegistryIntegrationTests"/>).</summary>
[Trait("Category", "Slow")]
public sealed class McpAllowlistEndpointTests : IAsyncLifetime
{
    private const string ServerId = "srv";
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-mcpallow-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };

        var now = DateTimeOffset.UtcNow.ToString("O");
        _app.Services.GetRequiredService<McpServerStore>().Upsert(new McpServerDescriptor
        {
            Id = ServerId,
            Name = "Server",
            Transport = McpTransportKind.Http,
            Url = "http://127.0.0.1:1/mcp",
            ToolAllowlist = ["keep", "drop"],
            CreatedAt = now,
        });
        var tools = _app.Services.GetRequiredService<ToolStore>();
        foreach (var name in new[] { "keep", "drop" })
        {
            tools.Upsert(new ToolDescriptor { Id = $"{ServerId}.{name}", Name = name, Provider = ToolProvider.Mcp, SourceServer = ServerId, State = PermissionToggle.On, CreatedAt = now });
        }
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

    private HttpRequestMessage Put(string id, string json, string origin = "owner_command", string? token = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/v1/assistant/mcp/servers/{id}/allowlist")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Length == 0 ? _token : token);
        }

        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private HttpRequestMessage Owner(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, "/v1/assistant" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private IReadOnlyList<string>? StoredAllowlist() => _app.Services.GetRequiredService<McpServerStore>().Get(ServerId)!.ToolAllowlist;

    private async Task<List<ApprovalItemDto>> PendingFor(string id) =>
        (await (await _client.SendAsync(Owner(HttpMethod.Get, "/approvals"))).Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options))!
            .Where(a => a.ResourceRef == $"mcp:{id}" && a.State == ApprovalState.Pending).ToList();

    [Fact]
    public async Task Owner_put_saves_the_allowlist_and_forces_the_removed_tool_off()
    {
        var response = await _client.SendAsync(Put(ServerId, """{"allowlist":["keep"]}"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["keep"], StoredAllowlist());
        var tools = _app.Services.GetRequiredService<ToolStore>();
        Assert.Equal(PermissionToggle.Off, tools.Get($"{ServerId}.drop")!.State);
        Assert.Equal(PermissionToggle.On, tools.Get($"{ServerId}.keep")!.State);
        var audit = _app.Services.GetRequiredService<AuditLedger>().ReadAll();
        Assert.Contains(audit, r => r.Action == "mcp_tool_not_allowlisted" && r.Detail.Contains($"{ServerId}.drop", StringComparison.Ordinal));
        Assert.DoesNotContain(audit, r => r.Action == "mcp_tool_not_allowlisted" && r.Detail.Contains($"{ServerId}.keep", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unknown_server_is_404_and_creates_no_approval()
    {
        var response = await _client.SendAsync(Put("missing", """{"allowlist":["keep"]}""", origin: "self_initiative"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await PendingFor("missing"));
    }

    public static TheoryData<string> HostileBodies() => new()
    {
        "not json",
        "{}",
        """{"allowlist":null}""",
        """{"allowlist":"keep"}""",
        """{"allowlist":["keep"],"allowlist":["drop"]}""",
        """{"allowlist":[null]}""",
        """{"allowlist":[""]}""",
        """{"allowlist":["a\u0000b"]}""",
        """{"allowlist":["a\nb"]}""",
        """{"allowlist":["a\u007fb"]}""",
        """{"allowlist":["a b"]}""",
        """{"allowlist":["keep​"]}""",
        JsonSerializer.Serialize(new { allowlist = new[] { new string('a', 129) } }),
        JsonSerializer.Serialize(new { allowlist = Enumerable.Range(0, 129).Select(i => $"t{i}").ToArray() }),
    };

    [Theory]
    [MemberData(nameof(HostileBodies))]
    public async Task Hostile_body_is_400_creates_no_approval_and_changes_nothing(string body)
    {
        var response = await _client.SendAsync(Put(ServerId, body, origin: "self_initiative"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("\u0000", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await PendingFor(ServerId));
        Assert.Equal(["keep", "drop"], StoredAllowlist());
    }

    [Theory]
    [InlineData("application/json; charset=utf-7", HttpStatusCode.BadRequest)]
    [InlineData("application/json; charset=bogus", HttpStatusCode.BadRequest)]
    [InlineData("text/plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task Bogus_charset_or_content_type_is_refused_and_changes_nothing(string contentType, HttpStatusCode expected)
    {
        var request = Put(ServerId, """{"allowlist":["keep"]}""");
        request.Content!.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);

        var response = await _client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(["keep", "drop"], StoredAllowlist());
    }

    [Fact]
    public async Task Body_over_the_production_cap_is_413_and_creates_no_approval()
    {
        var names = Enumerable.Range(0, 128).Select(i => i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + new string('a', 120)).ToArray();
        var json = JsonSerializer.Serialize(new { allowlist = names, pad = new string('x', Ryzhuk.Assistant.Api.Endpoints.OwnerRouteKit.MaxBodyBytes) });

        var response = await _client.SendAsync(Put(ServerId, json, origin: "self_initiative"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(await PendingFor(ServerId));
        Assert.Equal(["keep", "drop"], StoredAllowlist());
    }

    [Fact]
    public async Task Limits_are_inclusive_for_the_longest_name_and_the_largest_list()
    {
        var longest = new string('a', 128);
        var largest = Enumerable.Range(0, 127).Select(i => $"t{i}").Append(longest).ToArray();

        var response = await _client.SendAsync(Put(ServerId, JsonSerializer.Serialize(new { allowlist = largest })));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(128, StoredAllowlist()!.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Missing_or_wrong_token_is_401_and_changes_nothing(string? token)
    {
        var response = await _client.SendAsync(Put(ServerId, """{"allowlist":["keep"]}""", token: token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(["keep", "drop"], StoredAllowlist());
    }

    [Fact]
    public async Task Non_owner_origin_only_queues_an_approval_and_changes_nothing()
    {
        var response = await _client.SendAsync(Put(ServerId, """{"allowlist":["keep"]}""", origin: "self_initiative"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(await PendingFor(ServerId));
        Assert.Equal(["keep", "drop"], StoredAllowlist());
        Assert.Equal(PermissionToggle.On, _app.Services.GetRequiredService<ToolStore>().Get($"{ServerId}.drop")!.State);
    }

    [Fact]
    public async Task Approved_request_applies_the_list_and_a_server_changed_meanwhile_is_409()
    {
        var first = await _client.SendAsync(Put(ServerId, """{"allowlist":["keep"]}""", origin: "self_initiative"));
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;
        var approved = await _client.SendAsync(Owner(HttpMethod.Post, $"/approvals/{firstId}/approve"));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(["keep"], StoredAllowlist());

        var second = await _client.SendAsync(Put(ServerId, """{"allowlist":[]}""", origin: "self_initiative"));
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;
        var ownerEdit = await _client.SendAsync(Put(ServerId, """{"allowlist":["keep","other"]}"""));
        Assert.Equal(HttpStatusCode.OK, ownerEdit.StatusCode);

        var stale = await _client.SendAsync(Owner(HttpMethod.Post, $"/approvals/{secondId}/approve"));

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(["keep", "other"], StoredAllowlist());
    }
}
