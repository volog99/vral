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
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Snapshots;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-013c: the approval_id returned with 202 by POST start/pause/resume/stop is a real, persisted approval; approving
/// it runs exactly that lifecycle action once (execute-on-approve, like config.patch). Real host on a temp data dir and
/// an ephemeral port.
/// </summary>
[Trait("Category", "Slow")]
public sealed class LifecycleApprovalTests : IAsyncLifetime
{
    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-lc-appr-" + Guid.NewGuid().ToString("n"));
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

    private ApprovalsService Approvals => _app.Services.GetRequiredService<ApprovalsService>();

    private HttpRequestMessage Request(HttpMethod method, string path, string originType)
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

    private async Task<AssistantState> StateAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/status");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var status = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<AssistantStatusDto>(RyzhukJson.Options);
        return status!.State;
    }

    private async Task<AutonomyMode> ModeAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/config");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var config = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options);
        return config!.AutonomyMode;
    }

    private async Task<string> RequestPendingAsync(string path, string originType = "self_initiative")
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, path, originType));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("require_approval", body.GetProperty("decision").GetProperty("decision").GetString());
        var id = body.GetProperty("approval_id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(id));
        return id!;
    }

    private async Task<string> RequestPendingConfigPatchAsync(AutonomyMode mode)
    {
        var request = Request(HttpMethod.Patch, "/v1/assistant/config", "self_initiative");
        request.Content = JsonContent.Create(new ConfigPatch { AutonomyMode = mode }, options: RyzhukJson.Options);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;
    }

    private async Task OwnerPatchModeAsync(AutonomyMode mode)
    {
        var request = Request(HttpMethod.Patch, "/v1/assistant/config", "owner_command");
        request.Content = JsonContent.Create(new ConfigPatch { AutonomyMode = mode }, options: RyzhukJson.Options);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(request)).StatusCode);
    }

    /// <summary>The binding hash the service writes for a self_initiative lifecycle approval (action + origin type + state + mode).</summary>
    private static string BindingHash(string action, AssistantState state, AutonomyMode mode) =>
        CanonicalJson.Sha256Hex(new { action, origin = "SelfInitiative", state, mode });

    private int ExecutedCount(string action) =>
        _app.Services.GetRequiredService<AuditLedger>().ReadAll().Count(r => r.Action == action && r.Outcome == "approved_executed");

    private Task<HttpResponseMessage> ApproveAsync(string id, string originType = "owner_command") =>
        _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/approvals/{id}/approve", originType));

    private Task<HttpResponseMessage> DenyAsync(string id) =>
        _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/approvals/{id}/deny", "owner_command"));

    private async Task<string[]> PendingIdsAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/approvals");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var items = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<List<ApprovalItemDto>>(RyzhukJson.Options);
        return items!.Select(i => i.Id).ToArray();
    }

    [Fact]
    public async Task Pending_lifecycle_returns_a_real_persisted_approval_and_changes_nothing()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");

        Assert.StartsWith("appr-", id, StringComparison.Ordinal);
        Assert.Contains(id, await PendingIdsAsync());
        var item = Approvals.Get(id)!;
        Assert.Equal(ApprovalState.Pending, item.State);
        Assert.Equal("assistant.lifecycle", item.ActionKind);
        Assert.Equal("lifecycle:start:SelfInitiative", item.ResourceRef);
        Assert.False(string.IsNullOrEmpty(item.ResourceHash));
        Assert.Equal(AssistantState.Offline, await StateAsync());
    }

    [Fact]
    public async Task Each_request_gets_its_own_approval_id()
    {
        var first = await RequestPendingAsync("/v1/assistant/start");
        var second = await RequestPendingAsync("/v1/assistant/start");

        Assert.NotEqual(first, second);
        Assert.Equal(2, (await PendingIdsAsync()).Count(i => i == first || i == second));
    }

    [Fact]
    public async Task Approving_runs_the_bound_action_exactly_once_and_replay_is_refused()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");

        var approve = await ApproveAsync(id);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var body = await approve.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("result").GetProperty("executed").GetBoolean());
        Assert.Equal(AssistantState.Online, await StateAsync());
        Assert.Equal(ApprovalState.Approved, Approvals.Get(id)!.State);
        Assert.DoesNotContain(id, await PendingIdsAsync());

        // The owner stops the service; replaying the approval must not start it again.
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/stop", "owner_command"))).StatusCode);
        var replay = await ApproveAsync(id);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
    }

    [Fact]
    public async Task Denying_runs_nothing_and_a_later_approve_is_refused()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");

        Assert.Equal(HttpStatusCode.OK, (await DenyAsync(id)).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
        Assert.Equal(ApprovalState.Denied, Approvals.Get(id)!.State);

        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(id)).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
    }

    [Fact]
    public async Task Only_the_owner_can_approve_a_lifecycle_approval()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");

        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(id, "self_initiative")).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
        Assert.Equal(ApprovalState.Pending, Approvals.Get(id)!.State);
    }

    [Fact]
    public async Task Unknown_approval_id_is_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync("appr-does-not-exist")).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
    }

    [Fact]
    public async Task Approving_a_config_patch_never_runs_a_lifecycle_action_and_vice_versa()
    {
        var lifecycleId = await RequestPendingAsync("/v1/assistant/start");
        var configId = await RequestPendingConfigPatchAsync(AutonomyMode.Manual);
        Assert.NotEqual(lifecycleId, configId);

        // Approving the config patch changes the mode but does not start the service.
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(configId)).StatusCode);
        Assert.Equal(AutonomyMode.Manual, await ModeAsync());
        Assert.Equal(AssistantState.Offline, await StateAsync());
        Assert.Equal(ApprovalState.Pending, Approvals.Get(lifecycleId)!.State);

        // The lifecycle entry was bound to the previous runtime (mode changed): it is refused, not executed.
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(lifecycleId)).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());

        // A fresh lifecycle approval starts the service and leaves the mode alone.
        var freshId = await RequestPendingAsync("/v1/assistant/start");
        var otherConfigId = await RequestPendingConfigPatchAsync(AutonomyMode.Locked);
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(freshId)).StatusCode);
        Assert.Equal(AssistantState.Online, await StateAsync());
        Assert.Equal(AutonomyMode.Manual, await ModeAsync());
        Assert.Equal(ApprovalState.Pending, Approvals.Get(otherConfigId)!.State);
    }

    [Fact]
    public async Task Approval_for_one_action_does_not_run_another_action()
    {
        await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"));
        var pauseId = await RequestPendingAsync("/v1/assistant/pause");
        var stopId = await RequestPendingAsync("/v1/assistant/stop");

        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(pauseId)).StatusCode);

        Assert.Equal(AssistantState.Paused, await StateAsync());
        Assert.Equal(ApprovalState.Pending, Approvals.Get(stopId)!.State);
    }

    [Fact]
    public async Task Approval_requested_before_a_state_change_is_refused_when_the_runtime_moved_on()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/pause", "owner_command"))).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(id)).StatusCode);
        Assert.Equal(AssistantState.Paused, await StateAsync());
    }

    [Fact]
    public async Task Emergency_stop_entered_after_the_request_blocks_the_approval()
    {
        var id = await RequestPendingAsync("/v1/assistant/start");
        await OwnerPatchModeAsync(AutonomyMode.EmergencyStop);

        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(id)).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
        Assert.Equal(AutonomyMode.EmergencyStop, await ModeAsync());
    }

    [Fact]
    public async Task Gate_closed_at_execution_time_does_not_execute_and_is_audited()
    {
        // Defence in depth: even with an approval whose binding still matches the runtime (forged here the way the
        // service would have written it), a self_initiative lifecycle action is denied by the policy while
        // emergency_stop is active. The handler must not execute it and must leave an audit trace.
        await OwnerPatchModeAsync(AutonomyMode.EmergencyStop);
        var hash = BindingHash("start", AssistantState.Offline, AutonomyMode.EmergencyStop);
        var payload = JsonSerializer.Serialize(
            new { action = "start", origin = new ActionOrigin { Type = ActionOriginType.SelfInitiative }, correlation_id = "lc-gate-closed" },
            RyzhukJson.Options);
        var entry = Approvals.Enqueue(ApprovalKind.Approval, "lifecycle:start:SelfInitiative", hash, "assistant", "test", "assistant.lifecycle", payload, snapshotRequired: false);

        var approve = await ApproveAsync(entry.Id);

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var body = await approve.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("result").GetProperty("executed").GetBoolean());
        Assert.Equal(AssistantState.Offline, await StateAsync());
        Assert.Contains(
            _app.Services.GetRequiredService<AuditLedger>().ReadAll(),
            r => r.Action == "start" && r.Outcome == "approval_execute_blocked");
    }

    [Fact]
    public async Task Tampered_payload_action_that_disagrees_with_the_approved_binding_is_not_executed()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"))).StatusCode);
        var mode = await ModeAsync();

        // The entry was approved as "pause" (resource_ref + hash) but its payload was edited to say "stop".
        var hash = BindingHash("pause", AssistantState.Online, mode);
        var payload = JsonSerializer.Serialize(
            new { action = "stop", origin = new ActionOrigin { Type = ActionOriginType.SelfInitiative }, correlation_id = "lc-tampered" },
            RyzhukJson.Options);
        var entry = Approvals.Enqueue(ApprovalKind.Approval, "lifecycle:pause:SelfInitiative", hash, "assistant", "test", "assistant.lifecycle", payload, snapshotRequired: false);

        var approve = await ApproveAsync(entry.Id);

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var body = await approve.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("result").GetProperty("executed").GetBoolean());
        Assert.Equal(AssistantState.Online, await StateAsync());
        Assert.Equal(0, ExecutedCount("stop") + ExecutedCount("pause"));
        Assert.Contains(
            _app.Services.GetRequiredService<AuditLedger>().ReadAll(),
            r => r.Action == "approval_execute_blocked" && r.Reason.Contains("binding", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Concurrent_approvals_of_the_same_lifecycle_entry_run_the_action_once()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"))).StatusCode);
        var id = await RequestPendingAsync("/v1/assistant/pause");

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => ApproveAsync(id))));

        Assert.Equal(
            new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray());
        Assert.Equal(AssistantState.Paused, await StateAsync());
        Assert.Equal(1, ExecutedCount("pause"));
    }

    [Fact]
    public async Task Approved_resume_while_paused_executes_exactly_once()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/pause", "owner_command"))).StatusCode);
        var id = await RequestPendingAsync("/v1/assistant/resume");
        Assert.Equal(AssistantState.Paused, await StateAsync());

        var approve = await ApproveAsync(id);

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.True((await approve.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("executed").GetBoolean());
        Assert.Equal(AssistantState.Online, await StateAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(id)).StatusCode);
        Assert.Equal(1, ExecutedCount("resume"));
    }

    [Fact]
    public async Task Expired_lifecycle_approval_is_never_executed()
    {
        var hash = BindingHash("start", AssistantState.Offline, await ModeAsync());
        var payload = JsonSerializer.Serialize(
            new { action = "start", origin = new ActionOrigin { Type = ActionOriginType.SelfInitiative }, correlation_id = "lc-expired" },
            RyzhukJson.Options);
        var entry = Approvals.Enqueue(ApprovalKind.Approval, "lifecycle:start:SelfInitiative", hash, "assistant", "test", "assistant.lifecycle", payload, snapshotRequired: false, ttl: TimeSpan.FromMinutes(-1));

        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(entry.Id)).StatusCode);
        Assert.Equal(AssistantState.Offline, await StateAsync());
    }

    [Fact]
    public async Task Owner_lifecycle_command_is_still_executed_directly()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/start", "owner_command"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AssistantState.Online, await StateAsync());
        Assert.Empty(await PendingIdsAsync());
    }
}
