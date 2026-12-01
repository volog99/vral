using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-028: policy versions with diff and rollback, on a real host (temp data dir, ephemeral port).</summary>
[Trait("Category", "Slow")]
public sealed class PolicyVersionTests : IAsyncLifetime
{
    private const string Policies = "/v1/assistant/policies";

    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-polver-" + Guid.NewGuid().ToString("n"));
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

    private HttpRequestMessage Request(HttpMethod method, string path, string originType = "owner_command", object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, originType);
        if (originType == "owner_command")
        {
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        return request;
    }

    private Task<HttpResponseMessage> PatchPolicyAsync(string id, object value, string originType = "owner_command") =>
        _client.SendAsync(Request(HttpMethod.Patch, $"{Policies}/{id}", originType, new { value }));

    private Task<HttpResponseMessage> PatchConfigAsync(object body, string originType = "owner_command") =>
        _client.SendAsync(Request(HttpMethod.Patch, "/v1/assistant/config", originType, body));

    private Task<HttpResponseMessage> RollbackAsync(int version, string originType = "owner_command") =>
        _client.SendAsync(Request(HttpMethod.Post, $"{Policies}/versions/{version}/rollback", originType));

    private async Task<List<PolicyVersionDto>> VersionsAsync(string query = "")
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, $"{Policies}/versions{query}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<PolicyVersionDto>>(RyzhukJson.Options))!;
    }

    private async Task<ConfigDto> ConfigAsync() =>
        (await (await _client.SendAsync(Request(HttpMethod.Get, "/v1/assistant/config"))).Content.ReadFromJsonAsync<ConfigDto>(RyzhukJson.Options))!;

    private SqliteAssistantStore Store => _app.Services.GetRequiredService<SqliteAssistantStore>();

    private static PolicyVersionWrite Draft(int n) => new(
        PolicyVersionSources.ConfigPatch, "owner_command", "c" + n, null, null, ValuesJson, ValuesJson, "[]", new string('0', 64), ["asr_min_confidence"]);

    private const string ValuesJson = """{"asr_min_confidence":0.85,"autonomy_mode":"supervised","confirm_irreversible_external":true}""";

    // ----------------------------------------------------------------- capture

    [Fact]
    public async Task Patch_policies_applied_immediately_creates_a_version_with_diff_and_sha()
    {
        var response = await PatchPolicyAsync("asr_min_confidence", 0.9);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var version = Assert.Single(await VersionsAsync());
        Assert.Equal(1, version.Version);
        Assert.Equal("policy_patch", version.Source);
        Assert.Equal("owner_command", version.Origin);
        Assert.False(string.IsNullOrWhiteSpace(version.CorrelationId));
        Assert.Null(version.ApprovalId);
        Assert.Null(version.RolledBackFrom);
        Assert.Equal(0.85, version.Previous.AsrMinConfidence);
        Assert.Equal(0.9, version.Current.AsrMinConfidence);
        Assert.Equal("supervised", version.Current.AutonomyMode);
        Assert.True(version.Current.ConfirmIrreversibleExternal);

        var diff = Assert.Single(version.Diff);
        Assert.Equal("asr_min_confidence", diff.Id);
        Assert.Equal(0.85, diff.From.GetDouble());
        Assert.Equal(0.9, diff.To.GetDouble());

        // sha256 is the hash of the canonical current_json.
        Assert.Equal(CanonicalJson.Sha256Hex(version.Current), version.Sha256);
    }

    [Fact]
    public async Task Diff_lists_every_changed_policy_with_from_and_to()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { confirm_irreversible_external = false, autonomy_mode = "mission" })).StatusCode);

        var version = Assert.Single(await VersionsAsync());
        Assert.Equal("config_patch", version.Source);
        Assert.Equal(["confirm_irreversible_external", "autonomy_mode"], version.Diff.Select(d => d.Id));
        Assert.False(version.Diff[0].To.GetBoolean());
        Assert.Equal("supervised", version.Diff[1].From.GetString());
        Assert.Equal("mission", version.Diff[1].To.GetString());
    }

    [Fact]
    public async Task Queued_patch_creates_no_version_until_approved_then_source_is_approval()
    {
        var response = await PatchPolicyAsync("asr_min_confidence", 0.7, "self_initiative");
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var approvalId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()!;

        Assert.Empty(await VersionsAsync());
        Assert.Equal(0.85, (await ConfigAsync()).Authority.AsrMinConfidence);

        var approve = await _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/approvals/{approvalId}/approve"));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var version = Assert.Single(await VersionsAsync());
        Assert.Equal("approval", version.Source);
        Assert.Equal(approvalId, version.ApprovalId);
        Assert.Equal(0.7, version.Current.AsrMinConfidence);
    }

    [Fact]
    public async Task Patch_config_of_a_policy_field_creates_a_version()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { asr_min_confidence = 0.6 })).StatusCode);

        var version = Assert.Single(await VersionsAsync());
        Assert.Equal("config_patch", version.Source);
        Assert.Equal(0.6, version.Current.AsrMinConfidence);
    }

    [Fact]
    public async Task Non_policy_config_changes_create_no_version()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { presence_mode = "focus" })).StatusCode);
        var permissions = new Dictionary<string, PermissionEntry> { ["network_access"] = new() { State = PermissionToggle.Off } };
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { permissions })).StatusCode);

        Assert.Empty(await VersionsAsync());
    }

    [Fact]
    public async Task Unchanged_policy_value_creates_no_version()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchPolicyAsync("asr_min_confidence", 0.85)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { autonomy_mode = "supervised", confirm_irreversible_external = true })).StatusCode);

        Assert.Empty(await VersionsAsync());
    }

    [Fact]
    public async Task Snapshot_restore_that_changes_policy_creates_a_snapshot_restore_version()
    {
        var snapshot = await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/snapshots", body: new SnapshotCreateRequest { Scope = "full" }));
        var snapshotId = (await snapshot.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await PatchPolicyAsync("asr_min_confidence", 0.5)).StatusCode);

        var restore = await _client.SendAsync(Request(HttpMethod.Post, $"/v1/assistant/rollback/{snapshotId}"));
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);

        var versions = await VersionsAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal("snapshot_restore", versions[0].Source);
        Assert.Equal(0.5, versions[0].Previous.AsrMinConfidence);
        Assert.Equal(0.85, versions[0].Current.AsrMinConfidence);
        Assert.Equal(0.85, (await ConfigAsync()).Authority.AsrMinConfidence);
    }

    [Fact]
    public async Task Entering_emergency_stop_and_resume_create_versions_with_their_source()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { autonomy_mode = "emergency_stop" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume"))).StatusCode);

        var versions = await VersionsAsync();
        Assert.Equal(["resume", "emergency_stop"], versions.Select(v => v.Source));
        Assert.Equal("emergency_stop", versions[1].Current.AutonomyMode);
        Assert.Equal("supervised", versions[0].Current.AutonomyMode);
    }

    // ----------------------------------------------------------------- read API

    [Fact]
    public async Task List_is_newest_first_with_limit_and_before_paging()
    {
        foreach (var value in new[] { 0.1, 0.2, 0.3, 0.4, 0.5 })
        {
            Assert.Equal(HttpStatusCode.OK, (await PatchPolicyAsync("asr_min_confidence", value)).StatusCode);
        }

        Assert.Equal([5, 4, 3, 2, 1], (await VersionsAsync()).Select(v => v.Version));
        Assert.Equal([5, 4], (await VersionsAsync("?limit=2")).Select(v => v.Version));
        Assert.Equal([3, 2], (await VersionsAsync("?limit=2&before=4")).Select(v => v.Version));
        Assert.Equal([1], (await VersionsAsync("?limit=2&before=2")).Select(v => v.Version));
        Assert.Empty(await VersionsAsync("?before=1"));
    }

    [Fact]
    public async Task List_limit_is_capped_at_200_and_invalid_values_are_rejected()
    {
        for (var i = 1; i <= 205; i++)
        {
            Store.SaveConfigWithPolicyVersion("{}", Draft(i));
        }

        Assert.Equal(50, (await VersionsAsync()).Count);
        Assert.Equal(200, (await VersionsAsync("?limit=1000")).Count);
        foreach (var bad in new[] { "?limit=0", "?limit=abc", "?limit=-1", "?before=x" })
        {
            var response = await _client.SendAsync(Request(HttpMethod.Get, $"{Policies}/versions{bad}"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Get_returns_one_version_and_404_for_an_unknown_one()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9);

        var found = await _client.SendAsync(Request(HttpMethod.Get, $"{Policies}/versions/1"));
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(1, (await found.Content.ReadFromJsonAsync<PolicyVersionDto>(RyzhukJson.Options))!.Version);

        var missing = await _client.SendAsync(Request(HttpMethod.Get, $"{Policies}/versions/99"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("policy_version_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Versions_endpoints_require_the_owner_token()
    {
        var anonymous = await _client.GetAsync($"{Policies}/versions");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var post = await _client.PostAsync($"{Policies}/versions/1/rollback", null);
        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
    }

    // ----------------------------------------------------------------- rollback

    [Fact]
    public async Task Rollback_restores_the_recorded_values_and_creates_a_rollback_version()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9);   // v1: 0.85 -> 0.9
        await PatchPolicyAsync("asr_min_confidence", 0.6);   // v2: 0.9 -> 0.6
        await PatchPolicyAsync("confirm_irreversible_external", false); // v3

        var response = await RollbackAsync(1);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Version 1 recorded asr=0.9, confirm=true: both fields differ now and are restored.
        var config = await ConfigAsync();
        Assert.Equal(0.9, config.Authority.AsrMinConfidence);
        Assert.True(config.Authority.ConfirmIrreversibleExternal);

        var latest = (await VersionsAsync("?limit=1")).Single();
        Assert.Equal(4, latest.Version);
        Assert.Equal("rollback", latest.Source);
        Assert.Equal(1, latest.RolledBackFrom);
        Assert.Equal(["confirm_irreversible_external", "asr_min_confidence"], latest.Diff.Select(d => d.Id));
    }

    [Fact]
    public async Task Rollback_with_identical_values_reports_no_change_and_creates_nothing()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9);

        var response = await RollbackAsync(1);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("no_change").GetBoolean());
        Assert.Single(await VersionsAsync());
    }

    [Fact]
    public async Task Rollback_of_an_unknown_version_is_404()
    {
        var response = await RollbackAsync(42);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("policy_version_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Rollback_is_refused_while_in_emergency_stop()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9);   // v1
        await PatchConfigAsync(new { autonomy_mode = "emergency_stop" }); // v2

        var response = await RollbackAsync(1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("policy_rollback_emergency", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(AutonomyMode.EmergencyStop, (await ConfigAsync()).AutonomyMode);
        Assert.Equal(2, (await VersionsAsync()).Count);
    }

    [Fact]
    public async Task Rollback_to_a_version_recording_emergency_stop_is_refused()
    {
        await PatchConfigAsync(new { autonomy_mode = "emergency_stop" }); // v1 records emergency_stop
        await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume")); // v2 back to supervised

        var response = await RollbackAsync(1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("policy_rollback_emergency", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(AutonomyMode.Supervised, (await ConfigAsync()).AutonomyMode);
    }

    [Fact]
    public async Task Rollback_by_a_non_owner_origin_gets_the_same_decision_as_an_equivalent_patch()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9);   // v1
        await PatchPolicyAsync("asr_min_confidence", 0.6);   // v2

        foreach (var (origin, expected) in new[] { ("self_initiative", HttpStatusCode.Accepted), ("untrusted_content", HttpStatusCode.Forbidden) })
        {
            var equivalent = await PatchPolicyAsync("asr_min_confidence", 0.9, origin);
            var rollback = await RollbackAsync(1, origin);

            Assert.Equal(expected, equivalent.StatusCode);
            Assert.Equal(expected, rollback.StatusCode);
            if (expected == HttpStatusCode.Accepted)
            {
                Assert.False(string.IsNullOrEmpty((await rollback.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approval_id").GetString()));
            }
        }

        // Nothing was applied by the queued requests.
        Assert.Equal(0.6, (await ConfigAsync()).Authority.AsrMinConfidence);
        Assert.Equal(2, (await VersionsAsync()).Count);
    }

    // ----------------------------------------------------------------- storage

    [Fact]
    public void Versions_are_pruned_to_the_newest_1000()
    {
        var store = Store;
        for (var i = 1; i <= SqliteAssistantStore.MaxPolicyVersions + 5; i++)
        {
            Assert.Equal(i, store.SaveConfigWithPolicyVersion("{}", Draft(i)));
        }

        var all = store.ListPolicyVersions(SqliteAssistantStore.MaxPolicyVersions + 100, before: null);
        Assert.Equal(SqliteAssistantStore.MaxPolicyVersions, all.Count);
        Assert.Equal(SqliteAssistantStore.MaxPolicyVersions + 5, all[0].Version);
        Assert.Equal(6, all[^1].Version);
        Assert.Null(store.GetPolicyVersion(5));
    }

    [Fact]
    public void An_existing_database_without_the_table_is_migrated_additively()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-assistant-polver-mig-" + Guid.NewGuid().ToString("n"));
        try
        {
            var paths = new AssistantDataPaths(root);
            var connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString();
            using (var legacy = SqliteConnectionFactory.Open(connectionString))
            {
                using var create = legacy.CreateCommand();
                create.CommandText = """
                    CREATE TABLE config (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL, updated_at TEXT NOT NULL);
                    INSERT INTO config (id, json, updated_at) VALUES (1, '{"marker":true}', '2026-01-01T00:00:00Z');
                    """;
                create.ExecuteNonQuery();
            }

            var store = new SqliteAssistantStore(paths);

            Assert.Contains("marker", store.LoadConfigJson(), StringComparison.Ordinal);
            Assert.Empty(store.ListPolicyVersions(10, before: null));
            Assert.Equal(1, store.SaveConfigWithPolicyVersion("{}", Draft(1)));
            Assert.Equal("{}", store.LoadConfigJson());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                TestDirectories.DeleteRecursive(root);
            }
        }
    }

    [Fact]
    public async Task A_failed_version_write_rejects_the_change_and_leaves_the_config_untouched()
    {
        var paths = _app.Services.GetRequiredService<AssistantDataPaths>();
        var connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString();
        using (var connection = SqliteConnectionFactory.Open(connectionString))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE policy_versions;";
            drop.ExecuteNonQuery();
        }

        var response = await PatchPolicyAsync("asr_min_confidence", 0.9);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("policy_version_write_failed", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(0.85, (await ConfigAsync()).Authority.AsrMinConfidence);
        Assert.Null(Store.LoadConfigJson()); // the config row was never written
        Assert.DoesNotContain(_app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "policy.version_created");
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    private void ExecuteOnDatabase(string sql)
    {
        var paths = _app.Services.GetRequiredService<AssistantDataPaths>();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task Entering_emergency_stop_still_takes_effect_and_kills_when_the_version_write_fails()
    {
        var cancelled = new ManualResetEventSlim();
        _app.Services.GetRequiredService<Ryzhuk.Assistant.Core.CodingAgents.Tasks.CodingTaskCancellationRegistry>().Register("task-1").Register(() => cancelled.Set());
        ExecuteOnDatabase("DROP TABLE policy_versions;");

        var response = await PatchConfigAsync(new { autonomy_mode = "emergency_stop" });

        // Documented exception to fail-closed: the stop is applied and reported as applied.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AutonomyMode.EmergencyStop, (await ConfigAsync()).AutonomyMode);
        Assert.True(cancelled.IsSet, "the kill path did not run");
        var records = _app.Services.GetRequiredService<AuditLedger>().ReadAll();
        Assert.Contains(records, r => r.Action == "processes_killed");
        var failure = Assert.Single(records, r => r.Action == "policy.version_write_failed" && r.Outcome == "stop_applied_unversioned");
        Assert.Contains("source=emergency_stop", failure.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(records, r => r.Action == "policy.version_created");
    }

    [Fact]
    public async Task Resume_under_a_version_write_failure_stays_in_emergency_stop_and_keeps_the_previous_mode()
    {
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { autonomy_mode = "mission" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PatchConfigAsync(new { autonomy_mode = "emergency_stop" })).StatusCode);
        ExecuteOnDatabase("DROP TABLE policy_versions;");

        var failed = await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume"));

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal("policy_version_write_failed", (await failed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(AutonomyMode.EmergencyStop, (await ConfigAsync()).AutonomyMode);

        // The pre-emergency mode survived the failure: once versions can be written again, resume restores it.
        ExecuteOnDatabase("""
            CREATE TABLE policy_versions (
                version INTEGER PRIMARY KEY AUTOINCREMENT, created_at TEXT NOT NULL, source TEXT NOT NULL, origin TEXT NOT NULL,
                correlation_id TEXT NOT NULL, approval_id TEXT, rolled_back_from INTEGER, previous_json TEXT NOT NULL,
                current_json TEXT NOT NULL, diff_json TEXT NOT NULL, sha256 TEXT NOT NULL);
            """);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Request(HttpMethod.Post, "/v1/assistant/resume"))).StatusCode);
        Assert.Equal(AutonomyMode.Mission, (await ConfigAsync()).AutonomyMode);
    }

    // ----------------------------------------------------------------- audit / event

    [Fact]
    public async Task Audit_and_event_carry_ids_only_never_policy_values()
    {
        await PatchPolicyAsync("asr_min_confidence", 0.9137);
        await RollbackAsync(1); // no_change, audited as policy.rollback_requested
        await PatchPolicyAsync("asr_min_confidence", 0.4242);
        await RollbackAsync(1);

        var records = _app.Services.GetRequiredService<AuditLedger>().ReadAll();
        var created = records.Where(r => r.Action == "policy.version_created").ToList();
        Assert.Equal(3, created.Count);
        Assert.Contains("version=1 source=policy_patch changed_ids=asr_min_confidence", created[0].Detail, StringComparison.Ordinal);
        Assert.Contains("source=rollback", created[2].Detail, StringComparison.Ordinal);

        var requested = records.Where(r => r.Action == "policy.rollback_requested").ToList();
        Assert.Equal(["no_change", "allow"], requested.Select(r => r.Outcome));
        Assert.Contains("target_version=1", requested[1].Detail, StringComparison.Ordinal);

        var eventsResponse = await _client.SendAsync(Request(HttpMethod.Get, "/v1/assistant/events/history?type=rz.assistant.policy_version_created"));
        var eventsText = await eventsResponse.Content.ReadAsStringAsync();
        Assert.Contains("rz.assistant.policy_version_created", eventsText, StringComparison.Ordinal);
        Assert.Contains("changed_ids", eventsText, StringComparison.Ordinal);

        var auditText = string.Join('\n', records.Where(r => r.Action.StartsWith("policy.", StringComparison.Ordinal)).Select(r => $"{r.Reason} {r.Detail}"));
        foreach (var value in new[] { "0.9137", "0.4242" })
        {
            Assert.DoesNotContain(value, auditText, StringComparison.Ordinal);
            Assert.DoesNotContain(value, eventsText, StringComparison.Ordinal);
        }
    }
}
