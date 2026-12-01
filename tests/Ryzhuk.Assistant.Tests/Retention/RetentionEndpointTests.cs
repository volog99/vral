using System.Globalization;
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
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Retention;

/// <summary>TASK-031: <c>/v1/assistant/retention</c> on an in-process Kestrel host (ephemeral port, temp data and work roots).</summary>
public sealed class RetentionEndpointTests : IDisposable
{
    private const string Root = "/v1/assistant/retention";
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-retention-api-" + Guid.NewGuid().ToString("n"));

    public RetentionEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Theory]
    [InlineData("GET", Root, null)]
    [InlineData("GET", Root, "wrong-token")]
    [InlineData("PUT", Root, null)]
    [InlineData("POST", Root + "/events/purge", null)]
    [InlineData("POST", Root + "/events/purge", "wrong-token")]
    public async Task Without_a_valid_bearer_the_routes_are_401_and_nothing_changes(string method, string route, string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (method != "GET") request.Content = JsonContent.Create(new { events = new { days = 1 }, older_than = "2020-01-01T00:00:00Z", dry_run = false });

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(_dataRoot, "retention.json")));
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
    }

    [Fact]
    public async Task The_production_wiring_purges_research_data_through_the_real_retention_centre()
    {
        await using var host = await StartAsync();
        var research = host.App.Services.GetRequiredService<Ryzhuk.Assistant.Core.Research.ResearchStore>();
        // 60 days old: inside the production default of 90, so the hosted automatic run leaves it for the explicit purge below.
        var stamp = DateTimeOffset.UtcNow.AddDays(-60).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        research.Create(new Ryzhuk.Assistant.Core.Research.ResearchRun
        {
            Id = "res_old",
            Kind = "research",
            Question = "q",
            Status = Ryzhuk.Assistant.Core.Research.ResearchStatus.Completed,
            Phase = Ryzhuk.Assistant.Core.Research.ResearchPhase.Done,
            Provider = "owner_urls",
            CreatedAt = stamp,
            UpdatedAt = stamp,
            CompletedAt = stamp,
        });
        var center = host.App.Services.GetRequiredService<RetentionCenter>();

        Assert.Equal(90, center.Describe().Categories.Single(c => c.Id == "research").Fields.Single().Value);
        var dry = center.Purge(RetentionCategories.Research, DateTimeOffset.UtcNow.AddDays(-30), dryRun: true);
        Assert.Equal(1, dry.MatchedCount);
        var real = center.Purge(RetentionCategories.Research, DateTimeOffset.UtcNow.AddDays(-30), dryRun: false);

        Assert.Equal(1, real.DeletedCount);
        Assert.Null(research.Get("res_old"));
    }

    [Fact]
    public async Task Get_returns_values_defaults_bounds_the_italian_explanation_and_the_unmanaged_list()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.GetAsync(Root);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var categories = root.GetProperty("categories").EnumerateArray().ToList();
        Assert.Equal(["events", "agent_activity", "failure_memory", "coding_tasks", "memory", "agent_messages", "research", "commercial_prospects"], categories.Select(c => c.GetProperty("id").GetString()));
        Assert.All(categories, c => Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("spiegazione").GetString())));
        var days = categories[0].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("id").GetString() == "events.days");
        Assert.Equal(30, days.GetProperty("value").GetInt32());
        Assert.Equal(30, days.GetProperty("default").GetInt32());
        Assert.Equal(1, days.GetProperty("min").GetInt32());
        Assert.Equal(3650, days.GetProperty("max").GetInt32());
        var terminal = categories[3].GetProperty("fields").EnumerateArray().Single();
        Assert.Equal(JsonValueKind.Undefined, terminal.TryGetProperty("value", out var value) ? value.ValueKind : JsonValueKind.Undefined);
        var unmanaged = root.GetProperty("non_gestiti").EnumerateArray().ToList();
        Assert.Equal(["audit", "policy_versions", "approvals", "decisions"], unmanaged.Select(u => u.GetProperty("id").GetString()));
        Assert.All(unmanaged, u => Assert.False(string.IsNullOrWhiteSpace(u.GetProperty("reason").GetString())));
    }

    [Theory]
    [InlineData("""{"events":{"days":0}}""", "events.days")]
    [InlineData("""{"events":{"days":5000}}""", "events.days")]
    [InlineData("""{"failure_memory":{"max_rows":0}}""", "failure_memory.max_rows")]
    [InlineData("""{"events":{"days":"7"}}""", "events.days")]
    [InlineData("""{"events":{"nope":1}}""", "events")]
    [InlineData("""[]""", "body")]
    public async Task Put_with_an_invalid_value_is_400_with_the_field_and_changes_nothing(string body, string field)
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Put(body, "owner_command"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("retention_invalid", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(field, document.RootElement.GetProperty("field").GetString());
        Assert.False(File.Exists(Path.Combine(_dataRoot, "retention.json")));
        Assert.DoesNotContain(host.Audit().ReadAll(), r => r.Action == "retention.changed");
    }

    [Fact]
    public async Task An_owner_put_is_applied_audited_and_read_back_by_the_stores()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Put("""{"events":{"days":90},"coding_tasks":{"terminal_days":365}}""", "owner_command"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var settings = host.App.Services.GetRequiredService<RetentionSettingsStore>().Current;
        Assert.Equal(90, settings.Events.Days);
        Assert.Equal(365, settings.CodingTasks.TerminalDays);
        var entry = Assert.Single(host.Audit().ReadAll(), r => r.Action == "retention.changed");
        using var detail = JsonDocument.Parse(entry.Detail);
        Assert.Equal(["events.days", "coding_tasks.terminal_days"], detail.RootElement.GetProperty("changed_ids").EnumerateArray().Select(e => e.GetString()));

        using var read = await client.GetAsync(Root);
        using var document = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        var days = document.RootElement.GetProperty("categories")[0].GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("id").GetString() == "events.days");
        Assert.Equal(90, days.GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task Relaxing_the_limits_is_not_destructive_and_answers_200_directly()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Put("""{"events":{"days":365},"failure_memory":{"max_rows":50000}}""", "owner_command"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = host.App.Services.GetRequiredService<RetentionSettingsStore>().Current;
        Assert.Equal(365, settings.Events.Days);
        Assert.Equal(50_000, settings.FailureMemory.MaxRows);
    }

    [Theory]
    [InlineData("self_initiative", HttpStatusCode.Accepted)]
    [InlineData("untrusted_content", HttpStatusCode.Forbidden)]
    public async Task A_change_that_did_not_come_from_the_owner_changes_nothing_until_it_is_approved(string origin, HttpStatusCode expected)
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        var settings = host.App.Services.GetRequiredService<RetentionSettingsStore>();

        using var response = await client.SendAsync(host.Put("""{"events":{"days":3}}""", origin));

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(30, settings.Current.Events.Days);
        Assert.False(File.Exists(Path.Combine(_dataRoot, "retention.json")));
        if (expected != HttpStatusCode.Accepted)
        {
            Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
            return;
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;
        var approvals = host.App.Services.GetRequiredService<ApprovalsService>();
        Assert.Equal(ApprovalState.Pending, approvals.Get(approvalId)!.State);
        Assert.Equal(30, settings.Current.Events.Days);

        var result = await approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(3, settings.Current.Events.Days);
    }

    [Fact]
    public async Task An_update_approval_goes_stale_when_the_configuration_changed_after_it_was_requested()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        var settings = host.App.Services.GetRequiredService<RetentionSettingsStore>();
        using var pending = await client.SendAsync(host.Put("""{"events":{"days":3}}""", "self_initiative"));
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        using var document = JsonDocument.Parse(await pending.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;
        using var other = await client.SendAsync(host.Put("""{"events":{"max_total_mb":500}}""", "owner_command"));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        var approvals = host.App.Services.GetRequiredService<ApprovalsService>();
        var result = await approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(ApprovalState.Pending, approvals.Get(approvalId)!.State);
        Assert.Equal(30, settings.Current.Events.Days);
        Assert.Equal(500, settings.Current.Events.MaxTotalMb);
    }

    [Fact]
    public async Task An_approval_echoing_a_hash_cannot_revive_a_stale_update()
    {
        await using var host = await StartAsync();
        using var client = host.Client();
        using var pending = await client.SendAsync(host.Put("""{"events":{"days":3}}""", "self_initiative"));
        using var document = JsonDocument.Parse(await pending.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;
        var approvals = host.App.Services.GetRequiredService<ApprovalsService>();
        var storedHash = approvals.Get(approvalId)!.ResourceHash;
        using var other = await client.SendAsync(host.Put("""{"events":{"max_total_mb":500}}""", "owner_command"));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        var result = await approvals.ApproveAsync(approvalId, storedHash, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(30, host.App.Services.GetRequiredService<RetentionSettingsStore>().Current.Events.Days);
    }

    [Fact]
    public async Task A_self_initiated_real_purge_waits_for_an_approval_and_then_deletes_only_old_terminal_tasks()
    {
        await using var host = await StartAsync();
        var (_, tasks, taskPaths) = host.Stores();
        var old = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        var running = Seed(tasks, taskPaths, CodingTaskStatus.Running, DateTimeOffset.UtcNow.AddDays(-40));
        var recent = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-2));
        var mergePending = Seed(tasks, taskPaths, CodingTaskStatus.Adopted, DateTimeOffset.UtcNow.AddDays(-40), "pending_approval");
        using var client = host.Client();

        using var response = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}","dry_run":false}""", "self_initiative"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(tasks.Get(old));
        Assert.True(Directory.Exists(taskPaths.QuarantineDir(old)));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;

        var result = await host.App.Services.GetRequiredService<ApprovalsService>().ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Null(tasks.Get(old));
        Assert.False(Directory.Exists(taskPaths.QuarantineDir(old)));
        foreach (var kept in new[] { running, recent, mergePending })
        {
            Assert.NotNull(tasks.Get(kept));
            Assert.True(Directory.Exists(taskPaths.QuarantineDir(kept)));
        }
    }

    [Fact]
    public async Task Approving_a_purge_while_the_emergency_stop_is_engaged_deletes_nothing_and_reports_the_failure()
    {
        await using var host = await StartAsync();
        var (_, tasks, taskPaths) = host.Stores();
        var old = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        using var client = host.Client();
        using var response = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}","dry_run":false}""", "self_initiative"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;
        host.App.Services.GetRequiredService<CapabilityEmergencyStop>().Engage();
        var approvals = host.App.Services.GetRequiredService<ApprovalsService>();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => approvals.ApproveAsync(approvalId, null, null, CancellationToken.None));

        Assert.Equal("retention_emergency", failure.Message);
        Assert.Equal(ApprovalState.Pending, approvals.Get(approvalId)!.State);
        Assert.NotNull(tasks.Get(old));
        Assert.True(Directory.Exists(taskPaths.QuarantineDir(old)));
        Assert.DoesNotContain(host.Audit().ReadAll(), r => r.Action == "retention.purged");
        Assert.Contains(host.Audit().ReadAll(), r => r.Action == "retention.refused" && r.Reason == "retention_emergency");
    }
    [Fact]
    public async Task Purge_defaults_to_a_dry_run_that_counts_and_deletes_nothing()
    {
        await using var host = await StartAsync();
        var (center, tasks, taskPaths) = host.Stores();
        var id = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        using var client = host.Client();

        using var response = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}"}""", "owner_command"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(root.GetProperty("dry_run").GetBoolean());
        Assert.Equal(1, root.GetProperty("matched_count").GetInt32());
        Assert.Equal(0, root.GetProperty("deleted_count").GetInt32());
        Assert.NotNull(tasks.Get(id));
        Assert.True(Directory.Exists(taskPaths.QuarantineDir(id)));
        Assert.NotNull(center);
        Assert.DoesNotContain(host.Audit().ReadAll(), r => r.Action == "retention.purged");
    }

    [Fact]
    public async Task A_real_purge_deletes_only_old_terminal_tasks_and_audits_the_counts()
    {
        await using var host = await StartAsync();
        var (_, tasks, taskPaths) = host.Stores();
        var old = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        var running = Seed(tasks, taskPaths, CodingTaskStatus.Running, DateTimeOffset.UtcNow.AddDays(-40));
        var recent = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-2));
        using var client = host.Client();

        using var response = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}","dry_run":false}""", "owner_command"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Null(tasks.Get(old));
        Assert.False(Directory.Exists(taskPaths.QuarantineDir(old)));
        Assert.NotNull(tasks.Get(running));
        Assert.NotNull(tasks.Get(recent));
        var entry = Assert.Single(host.Audit().ReadAll(), r => r.Action == "retention.purged");
        using var detail = JsonDocument.Parse(entry.Detail);
        Assert.Equal(1, detail.RootElement.GetProperty("deleted_count").GetInt32());
    }

    [Fact]
    public async Task A_real_purge_requested_by_a_non_owner_deletes_nothing()
    {
        await using var host = await StartAsync();
        var (_, tasks, taskPaths) = host.Stores();
        var old = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        using var client = host.Client();

        using var response = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}","dry_run":false}""", "untrusted_content"));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(tasks.Get(old));
        Assert.True(Directory.Exists(taskPaths.QuarantineDir(old)));
    }

    [Fact]
    public async Task Unknown_category_is_404_protected_is_403_and_neither_echoes_the_category()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var unknown = await client.SendAsync(host.Purge("secret-name-xyz", $$"""{"older_than":"{{Cutoff(-1)}}"}""", "owner_command"));
        using var audit = await client.SendAsync(host.Purge("audit", $$"""{"older_than":"{{Cutoff(-1)}}","dry_run":false}""", "owner_command"));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var unknownText = await unknown.Content.ReadAsStringAsync();
        Assert.Contains("retention_category_unknown", unknownText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name-xyz", unknownText, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, audit.StatusCode);
        Assert.Contains("retention_category_protected", await audit.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"older_than":"yesterday"}""")]
    [InlineData("""{"older_than":"2999-01-01T00:00:00Z"}""")]
    public async Task Purge_needs_a_valid_past_cutoff(string body)
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Purge("events", body, "owner_command"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("retention_invalid", document.RootElement.GetProperty("error").GetString());
        Assert.Equal("older_than", document.RootElement.GetProperty("field").GetString());
    }

    [Fact]
    public async Task During_the_emergency_stop_a_real_purge_and_a_tighter_limit_are_409_but_a_dry_run_is_answered()
    {
        await using var host = await StartAsync();
        var (_, tasks, taskPaths) = host.Stores();
        var old = Seed(tasks, taskPaths, CodingTaskStatus.Failed, DateTimeOffset.UtcNow.AddDays(-40));
        host.App.Services.GetRequiredService<CapabilityEmergencyStop>().Engage();
        using var client = host.Client();

        using var purge = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}","dry_run":false}""", "owner_command"));
        using var tighten = await client.SendAsync(host.Put("""{"events":{"days":3}}""", "owner_command"));
        using var dry = await client.SendAsync(host.Purge("coding_tasks", $$"""{"older_than":"{{Cutoff(-30)}}"}""", "owner_command"));

        Assert.Equal(HttpStatusCode.Conflict, purge.StatusCode);
        Assert.Contains("retention_emergency", await purge.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, tighten.StatusCode);
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        Assert.NotNull(tasks.Get(old));
        Assert.Equal(30, host.App.Services.GetRequiredService<RetentionSettingsStore>().Current.Events.Days);
    }

    // ------------------------------------------------------------------ helpers

    private static string Cutoff(int days) => DateTimeOffset.UtcNow.AddDays(days).ToString("O", CultureInfo.InvariantCulture);

    // Only the quarantine folder is created: the coding-task worker of the running host reconciles (deletes) work folders at its own pace.
    private string Seed(SqliteCodingTaskStore tasks, CodingTaskPaths taskPaths, CodingTaskStatus status, DateTimeOffset updatedAt, string? mergeState = null)
    {
        var id = CodingTaskIds.New();
        tasks.Insert(CodingTaskRecord.CreatePending(id, "Fix the bug", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", updatedAt));
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_dataRoot).DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coding_tasks SET status=$status, updated_at=$updated, merge_state=$merge WHERE id=$id;";
        command.Parameters.AddWithValue("$status", status.ToString());
        command.Parameters.AddWithValue("$updated", updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$merge", (object?)mergeState ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
        Directory.CreateDirectory(Path.Combine(taskPaths.QuarantineDir(id), "sub"));
        File.WriteAllText(Path.Combine(taskPaths.QuarantineDir(id), "sub", "file.txt"), "content");
        return id;
    }

    private async Task<TestHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new TestHost(app, new Uri(address), token);
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;

        public Uri BaseAddress { get; } = baseAddress;

        public HttpClient Client()
        {
            var client = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        public AuditLedger Audit() => App.Services.GetRequiredService<AuditLedger>();

        public (RetentionCenter Center, SqliteCodingTaskStore Tasks, CodingTaskPaths Paths) Stores() => (
            App.Services.GetRequiredService<RetentionCenter>(),
            App.Services.GetRequiredService<SqliteCodingTaskStore>(),
            App.Services.GetRequiredService<CodingTaskPaths>());

        public HttpRequestMessage Put(string body, string origin) => Request(HttpMethod.Put, Root, body, origin);

        public HttpRequestMessage Purge(string category, string body, string origin) => Request(HttpMethod.Post, $"{Root}/{category}/purge", body, origin);

        private static HttpRequestMessage Request(HttpMethod method, string route, string body, string origin)
        {
            var request = new HttpRequestMessage(method, route) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            return request;
        }

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }
}
