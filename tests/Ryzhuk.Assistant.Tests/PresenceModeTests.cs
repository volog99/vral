using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-022a: presence_mode in GET/PATCH /config. Real host on a temp data dir and an ephemeral port (restarted on the
/// same dir to prove persistence). Presence is orthogonal to the autonomy mode and "emergency" is derived, never stored.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PresenceModeTests : IAsyncLifetime
{
    private const string ConfigPath = "/v1/assistant/config";
    private const string PresenceChanged = "rz.assistant.presence_changed";

    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-presence-" + Guid.NewGuid().ToString("n"));
        await StartAppAsync();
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

    private async Task StartAppAsync()
    {
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
    }

    private async Task RestartAppAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        await StartAppAsync();
    }

    private HttpRequestMessage Request(HttpMethod method, string path, string originType = "owner_command")
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, originType);
        if (originType == "owner_command")
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return request;
    }

    private Task<HttpResponseMessage> PatchAsync(string json, string originType = "owner_command")
    {
        var request = Request(HttpMethod.Patch, ConfigPath, originType);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PatchPresenceAsync(string value, string originType = "owner_command") =>
        PatchAsync($$"""{"presence_mode":"{{value}}"}""", originType);

    private async Task<JsonElement> GetConfigAsync() =>
        await (await _client.SendAsync(Request(HttpMethod.Get, ConfigPath))).Content.ReadFromJsonAsync<JsonElement>();

    private async Task<string?> GetPresenceAsync() => (await GetConfigAsync()).GetProperty("presence_mode").GetString();

    private AssistantEventBus Bus => _app.Services.GetRequiredService<AssistantEventBus>();

    private List<JsonElement> PresenceEvents() => Bus.GetRecent()
        .Where(e => e.Type == PresenceChanged)
        .Select(e => JsonSerializer.SerializeToElement(e.Data, RyzhukJson.Options))
        .ToList();

    private static string StoredPresence(string? json) =>
        JsonNode.Parse(json!)!.AsObject()["presence_mode"]!.GetValue<string>();

    private string? StoredConfigJson() => _app.Services.GetRequiredService<SqliteAssistantStore>().LoadConfigJson();

    /// <summary>Rewrites the persisted config with <paramref name="mutate"/> applied, then restarts the host on it.</summary>
    private async Task RestartWithPersistedConfigAsync(Action<JsonObject> mutate)
    {
        var config = JsonNode.Parse(StoredConfigJson()!)!.AsObject();
        mutate(config);
        _app.Services.GetRequiredService<SqliteAssistantStore>().SaveConfigJson(config.ToJsonString());
        await RestartAppAsync();
    }

    private async Task EnsureStoredConfigAsync()
    {
        // A no-op owner patch of presence persists the config file (a fresh data dir has none yet).
        Assert.Equal(HttpStatusCode.OK, (await PatchPresenceAsync("silent")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PatchPresenceAsync("work")).StatusCode);
    }

    [Fact]
    public async Task Fresh_config_defaults_to_work()
    {
        Assert.Equal("work", await GetPresenceAsync());
        Assert.Empty(PresenceEvents());
    }

    [Fact]
    public async Task Persisted_config_without_the_field_loads_as_work()
    {
        await EnsureStoredConfigAsync();

        await RestartWithPersistedConfigAsync(config => Assert.True(config.Remove("presence_mode")));

        Assert.Equal("work", await GetPresenceAsync());
    }

    [Theory]
    [InlineData("\"bogus\"")]
    [InlineData("\"Focus\"")]
    [InlineData("\"emergency\"")]
    [InlineData("\"\"")]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Persisted_invalid_value_fails_closed_to_private(string rawJson)
    {
        await EnsureStoredConfigAsync();

        await RestartWithPersistedConfigAsync(config => config["presence_mode"] = JsonNode.Parse(rawJson));

        Assert.Equal("private", await GetPresenceAsync());
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("silent")]
    [InlineData("private")]
    public async Task Patch_changes_presence_persists_it_and_emits_one_event(string value)
    {
        var response = await PatchPresenceAsync(value);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(value, await GetPresenceAsync());
        Assert.Equal(value, StoredPresence(StoredConfigJson()));

        var evt = Assert.Single(PresenceEvents());
        Assert.Equal("work", evt.GetProperty("previous").GetString());
        Assert.Equal(value, evt.GetProperty("current").GetString());
        Assert.Equal("owner_command", evt.GetProperty("origin").GetString());
        Assert.Equal(3, evt.EnumerateObject().Count());

        await RestartAppAsync();
        Assert.Equal(value, await GetPresenceAsync());
    }

    [Fact]
    public async Task Patch_back_to_work_reports_the_previous_value()
    {
        await PatchPresenceAsync("private");
        await PatchPresenceAsync("work");

        Assert.Equal("work", await GetPresenceAsync());
        var events = PresenceEvents();
        Assert.Equal(2, events.Count);
        Assert.Equal("private", events[1].GetProperty("previous").GetString());
        Assert.Equal("work", events[1].GetProperty("current").GetString());
    }

    [Fact]
    public async Task Patch_with_the_same_value_emits_no_event_but_still_succeeds()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchPresenceAsync("work")).StatusCode);
        Assert.Empty(PresenceEvents());

        await PatchPresenceAsync("focus");
        Assert.Equal(HttpStatusCode.OK, (await PatchPresenceAsync("focus")).StatusCode);
        Assert.Single(PresenceEvents());
    }

    [Fact]
    public async Task Patch_without_presence_leaves_it_alone()
    {
        await PatchPresenceAsync("silent");

        Assert.Equal(HttpStatusCode.OK, (await PatchAsync("""{"autonomy_mode":"manual"}""")).StatusCode);

        Assert.Equal("silent", await GetPresenceAsync());
        Assert.Single(PresenceEvents());
    }

    [Fact]
    public async Task Patch_emergency_is_rejected_with_the_fixed_code_and_changes_nothing()
    {
        await PatchPresenceAsync("focus");

        var response = await PatchPresenceAsync("emergency");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("presence_emergency_via_emergency_stop", body.GetProperty("error").GetString());
        Assert.Equal("focus", await GetPresenceAsync());
        Assert.Single(PresenceEvents());
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("Focus")]
    [InlineData("")]
    [InlineData("EMERGENCY")]
    public async Task Patch_unknown_value_is_a_400_and_changes_nothing(string value)
    {
        var response = await PatchPresenceAsync(value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_presence_mode", body.GetProperty("error").GetString());
        Assert.Equal("work", await GetPresenceAsync());
        Assert.Empty(PresenceEvents());
    }

    [Fact]
    public async Task A_bad_presence_does_not_apply_the_rest_of_the_patch()
    {
        var response = await PatchAsync("""{"autonomy_mode":"manual","presence_mode":"bogus"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEqual("manual", (await GetConfigAsync()).GetProperty("autonomy_mode").GetString());
    }

    [Fact]
    public async Task Emergency_stop_reports_emergency_keeps_the_stored_value_and_resume_restores_it()
    {
        await PatchPresenceAsync("focus");
        var autonomyBefore = (await GetConfigAsync()).GetProperty("autonomy_mode").GetString();

        Assert.Equal(HttpStatusCode.OK, (await PatchAsync("""{"autonomy_mode":"emergency_stop"}""")).StatusCode);

        var config = await GetConfigAsync();
        Assert.Equal("emergency", config.GetProperty("presence_mode").GetString());
        Assert.Equal("focus", StoredPresence(StoredConfigJson()));
        Assert.Single(PresenceEvents());

        // The derived value survives a restart while still in emergency_stop, and so does the stored one.
        await RestartAppAsync();
        Assert.Equal("emergency", await GetPresenceAsync());

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume"))).StatusCode);

        var resumed = await GetConfigAsync();
        Assert.Equal("focus", resumed.GetProperty("presence_mode").GetString());
        Assert.Equal(autonomyBefore, resumed.GetProperty("autonomy_mode").GetString());
    }

    [Fact]
    public async Task Presence_can_be_changed_during_emergency_stop_and_the_event_carries_stored_values()
    {
        await PatchAsync("""{"autonomy_mode":"emergency_stop"}""");

        Assert.Equal(HttpStatusCode.OK, (await PatchPresenceAsync("silent")).StatusCode);

        Assert.Equal("emergency", await GetPresenceAsync());
        var evt = Assert.Single(PresenceEvents());
        Assert.Equal("work", evt.GetProperty("previous").GetString());
        Assert.Equal("silent", evt.GetProperty("current").GetString());

        await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume"));
        Assert.Equal("silent", await GetPresenceAsync());
    }

    [Fact]
    public async Task Self_initiative_presence_change_is_not_applied_silently_and_applies_on_owner_approval()
    {
        var response = await PatchPresenceAsync("private", originType: "self_initiative");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("require_approval", body.GetProperty("decision").GetProperty("decision").GetString());
        var approvalId = body.GetProperty("approval_id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(approvalId));
        Assert.Equal("work", await GetPresenceAsync());
        Assert.Empty(PresenceEvents());

        // The persisted patch replays presence too.
        var approve = await _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        Assert.Equal("private", await GetPresenceAsync());
        var evt = Assert.Single(PresenceEvents());
        Assert.Equal("work", evt.GetProperty("previous").GetString());
        Assert.Equal("private", evt.GetProperty("current").GetString());
    }

    [Fact]
    public async Task Self_initiative_invalid_presence_is_rejected_before_any_approval_is_queued()
    {
        var response = await PatchPresenceAsync("emergency", originType: "self_initiative");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var pending = await (await _client.SendAsync(Request(HttpMethod.Get, "/v1/assistant/approvals"))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, pending.GetArrayLength());
    }

    [Fact]
    public async Task Untrusted_content_never_changes_presence()
    {
        var response = await PatchPresenceAsync("silent", originType: "untrusted_content");

        // A denied decision is reported in the body (the API answers 200 for allow and deny alike).
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("deny", body.GetProperty("decision").GetProperty("decision").GetString());
        Assert.Equal("work", await GetPresenceAsync());
        Assert.Empty(PresenceEvents());
    }

    [Fact]
    public async Task Snapshot_captures_the_stored_presence_not_emergency_and_restore_does_not_lose_it()
    {
        await PatchPresenceAsync("private");
        await PatchAsync("""{"autonomy_mode":"emergency_stop"}""");

        var snapshots = _app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Snapshots.SnapshotService>();
        var snapshot = await snapshots.CreateAsync("config", automatic: true);

        Assert.True(snapshots.Restore(snapshot.Id));

        // Still in emergency_stop (the snapshot's mode), and the stored presence is the real one.
        Assert.Equal("emergency", await GetPresenceAsync());
        Assert.Equal("private", StoredPresence(StoredConfigJson()));
    }

    [Fact]
    public async Task Persisted_case_variant_duplicate_key_cannot_smuggle_an_unvalidated_value()
    {
        await EnsureStoredConfigAsync();

        await RestartWithPersistedConfigAsync(config =>
        {
            config["presence_mode"] = "focus";
            config["PRESENCE_MODE"] = "not-a-presence";
        });

        Assert.Equal("private", await GetPresenceAsync());
    }

    [Fact]
    public async Task Restore_with_invalid_presence_fails_closed_to_private_and_emits_one_event()
    {
        var assistant = _app.Services.GetRequiredService<AssistantService>();

        assistant.RestoreConfig(assistant.GetStoredConfig() with { PresenceMode = "bogus" });

        Assert.Equal("private", await GetPresenceAsync());
        var evt = Assert.Single(PresenceEvents());
        Assert.Equal("work", evt.GetProperty("previous").GetString());
        Assert.Equal("private", evt.GetProperty("current").GetString());
        Assert.Equal("owner_command", evt.GetProperty("origin").GetString());
        Assert.Contains(_app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditLedger>().ReadAll(), r => r.Action == "presence_changed");
    }

    [Fact]
    public async Task Restore_of_an_old_snapshot_without_presence_resets_to_work()
    {
        await PatchPresenceAsync("silent");
        var assistant = _app.Services.GetRequiredService<AssistantService>();
        var stored = JsonNode.Parse(JsonSerializer.Serialize(assistant.GetStoredConfig(), RyzhukJson.Options))!.AsObject();
        Assert.True(stored.Remove("presence_mode"));

        assistant.RestoreConfig(stored.Deserialize<ConfigDto>(RyzhukJson.Options)!);

        Assert.Equal("work", await GetPresenceAsync());
        Assert.Equal(2, PresenceEvents().Count);
    }

    [Fact]
    public async Task Snapshot_restore_that_changes_presence_emits_one_event_and_an_unchanged_one_none()
    {
        await PatchPresenceAsync("focus");
        var snapshots = _app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Snapshots.SnapshotService>();
        var snapshot = await snapshots.CreateAsync("config", automatic: true);
        await PatchPresenceAsync("silent");
        Assert.Equal(2, PresenceEvents().Count);

        Assert.True(snapshots.Restore(snapshot.Id));

        Assert.Equal("focus", await GetPresenceAsync());
        var events = PresenceEvents();
        Assert.Equal(3, events.Count);
        Assert.Equal("silent", events[2].GetProperty("previous").GetString());
        Assert.Equal("focus", events[2].GetProperty("current").GetString());

        Assert.True(snapshots.Restore(snapshot.Id));
        Assert.Equal(3, PresenceEvents().Count);
    }

    [Fact]
    public async Task Pending_config_approval_is_refused_once_the_config_changed()
    {
        var response = await PatchPresenceAsync("private", originType: "self_initiative");
        var approvalId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString();
        await PatchPresenceAsync("focus");

        var approve = await _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));

        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        Assert.Equal("focus", await GetPresenceAsync());
    }
}
