using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD12B: the owner-only coordinator settings routes (GET/PUT /orchestrator/settings) on a real host (temp data root, nothing paid).</summary>
[Trait("Category", "Slow")]
public sealed class CoordinatorSettingsEndpointTests
{
    private const string Settings = "/v1/assistant/orchestrator/settings";
    private const string UsageRoute = "/v1/assistant/budget/usage";
    private const string AllFive = "{\"coord_run_eur\":5.00,\"coord_node_eur\":1.25,\"coord_day_eur\":20,\"coord_explore_pct\":30,\"coord_merge_requires_owner\":true}";

    public static TheoryData<string, string> Routes() => new()
    {
        { "GET", Settings },
        { "PUT", Settings },
    };

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> JsonOf(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static string Body(string run, string node, string day, string explore = "10", string merge = "false") =>
        $"{{\"coord_run_eur\":{run},\"coord_node_eur\":{node},\"coord_day_eur\":{day},\"coord_explore_pct\":{explore},\"coord_merge_requires_owner\":{merge}}}";

    private static HttpRequestMessage Request(string method, string path) => new(new HttpMethod(method), path) { Content = method == "PUT" ? Json(AllFive) : null };

    private static CoordinatorLimitsRead Stored(CoordinatorHost host) => host.Services.GetRequiredService<UsageGuard>().GetCoordinatorLimits();

    private static bool AnySettingsAudit(CoordinatorHost host) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Any(a => a.Action == "budget.coordinator_limits");

    [Fact]
    public async Task Settings_default_are_null_limits_explore_10_merge_off()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync(Settings);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        var root = json.RootElement;
        Assert.True(root.GetProperty("readable").GetBoolean());
        Assert.All(new[] { "coord_run_eur", "coord_node_eur", "coord_day_eur" }, name => Assert.Equal(JsonValueKind.Null, root.GetProperty(name).ValueKind));
        Assert.Equal((10, false), (root.GetProperty("coord_explore_pct").GetInt32(), root.GetProperty("coord_merge_requires_owner").GetBoolean()));
    }

    [Fact]
    public async Task Put_then_get_returns_the_effective_values_and_null_clears_a_limit()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var put = await client.PutAsync(Settings, Json(AllFive));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        using var putJson = await JsonOf(put);
        Assert.Equal((5.00m, 1.25m, 20m, 30, true), (putJson.RootElement.GetProperty("coord_run_eur").GetDecimal(), putJson.RootElement.GetProperty("coord_node_eur").GetDecimal(), putJson.RootElement.GetProperty("coord_day_eur").GetDecimal(), putJson.RootElement.GetProperty("coord_explore_pct").GetInt32(), putJson.RootElement.GetProperty("coord_merge_requires_owner").GetBoolean()));
        Assert.Equal(new CoordinatorLimits(500, 125, 2000, 30, true), Stored(host).Limits);

        var cleared = await client.PutAsync(Settings, Json(Body("null", "1.25", "20", "30", "true")));
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using var got = await JsonOf(await client.GetAsync(Settings));

        Assert.Equal(JsonValueKind.Null, got.RootElement.GetProperty("coord_run_eur").ValueKind);
        Assert.Equal(1.25m, got.RootElement.GetProperty("coord_node_eur").GetDecimal());
        Assert.Equal(new CoordinatorLimits(null, 125, 2000, 30, true), Stored(host).Limits);
        Assert.Contains(host.Services.GetRequiredService<AuditLedger>().ReadAll(), a => a.Action == "budget.coordinator_limits" && a.Outcome == "allow");
    }

    [Theory]
    [InlineData("{\"coord_run_eur\":5.00,\"coord_day_eur\":20,\"coord_explore_pct\":30,\"coord_merge_requires_owner\":true}")]
    [InlineData("{\"coord_run_eur\":5.00,\"coord_node_eur\":1.25,\"coord_explore_pct\":30,\"coord_merge_requires_owner\":true}")]
    [InlineData("{\"coord_run_eur\":5.00,\"coord_node_eur\":1.25,\"coord_day_eur\":20,\"coord_merge_requires_owner\":true}")]
    [InlineData("{\"coord_run_eur\":5.00,\"coord_node_eur\":1.25,\"coord_day_eur\":20,\"coord_explore_pct\":30}")]
    [InlineData("{}")]
    public async Task Hostile_put_missing_a_member_is_400_and_changes_nothing(string partial)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync(Settings, Json(Body("5.00", "null", "null")))).StatusCode);

        var response = await client.PutAsync(Settings, Json(partial));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var got = await JsonOf(await client.GetAsync(Settings));
        Assert.Equal(5.00m, got.RootElement.GetProperty("coord_run_eur").GetDecimal());
        Assert.Equal(new CoordinatorLimits(500, null, null, 10, false), Stored(host).Limits);
    }

    [Fact]
    public async Task Hostile_put_null_explore_or_merge_is_400_and_changes_nothing()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var nullExplore = await client.PutAsync(Settings, Json(Body("1", "1", "1", "null", "false")));
        var nullMerge = await client.PutAsync(Settings, Json(Body("1", "1", "1", "10", "null")));

        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest], [nullExplore.StatusCode, nullMerge.StatusCode]);
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    [Fact]
    public async Task Put_does_not_change_budget_usage_caps()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        host.Services.GetRequiredService<UsageGuard>().SetCaps(new UsageCaps(700, 1234, 5678), ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "t-caps");
        var before = await (await client.GetAsync(UsageRoute)).Content.ReadAsStringAsync();
        using var beforeJson = JsonDocument.Parse(before);
        Assert.Equal(1234, beforeJson.RootElement.GetProperty("caps").GetProperty("mission_tokens").GetInt64());

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync(Settings, Json(AllFive))).StatusCode);

        using var after = JsonDocument.Parse(await (await client.GetAsync(UsageRoute)).Content.ReadAsStringAsync());
        Assert.Equal(beforeJson.RootElement.GetProperty("caps").GetRawText(), after.RootElement.GetProperty("caps").GetRawText());
    }

    [Theory]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, 101, 0)")]
    public async Task Corrupt_settings_read_as_readable_false(string corruptRow)
    {
        await using var host = await CoordinatorHost.StartAsync();
        var paths = host.Services.GetRequiredService<AssistantDataPaths>();
        _ = host.Services.GetRequiredService<UsageGuard>();
        Exec(paths, corruptRow);
        using var client = host.Client();

        var response = await client.GetAsync(Settings);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        Assert.False(json.RootElement.GetProperty("readable").GetBoolean());
        Assert.All(new[] { "coord_run_eur", "coord_node_eur", "coord_day_eur", "coord_explore_pct", "coord_merge_requires_owner" }, name => Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty(name).ValueKind));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static void Exec(AssistantDataPaths paths, string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task Routes_are_401_without_or_with_a_wrong_token(string method, string path)
    {
        await using var host = await CoordinatorHost.StartAsync();
        var token = host.OwnerToken;
        foreach (var client in new[] { host.Client(bearer: false), host.Client(token: "wrong-token") })
        {
            using (client)
            {
                var response = await client.SendAsync(Request(method, path));

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }
        }

        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
        Assert.False(AnySettingsAudit(host));
    }

    [Fact]
    public async Task Hostile_non_owner_origin_put_is_403()
    {
        await using var host = await CoordinatorHost.StartAsync();
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var client = host.Client(origin: origin);

            var get = await client.GetAsync(Settings);
            var put = await client.PutAsync(Settings, Json(AllFive));
            // Deny before validate: a hostile origin with an invalid body is 403, never the 400 that would reveal the schema.
            var invalid = await client.PutAsync(Settings, Json("{\"coord_run_eur\":-1,\"x\":1"));
            var oversize = await client.PutAsync(Settings, Json("{\"coord_run_eur\":" + new string('1', 65 * 1024) + "}"));

            Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], [get.StatusCode, put.StatusCode, invalid.StatusCode, oversize.StatusCode]);
            Assert.DoesNotContain(host.OwnerToken, await put.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
        Assert.Contains(host.Services.GetRequiredService<AuditLedger>().ReadAll(), a => a.Action == "coordinator.route_denied" && a.Outcome == "deny");
        Assert.False(AnySettingsAudit(host));
    }

    [Theory, MemberData(nameof(Routes))]
    public async Task A_failing_deny_audit_still_answers_403_and_changes_nothing(string method, string path)
    {
        await using var host = await CoordinatorHost.StartAsync(services =>
            services.AddSingleton<AuditLedger>(sp => new FailingAudit(sp.GetRequiredService<AssistantDataPaths>(), "coordinator.route_denied")));
        using var client = host.Client(origin: "untrusted_content");

        var response = await client.SendAsync(Request(method, path));

        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} with a failing audit -> {(int)response.StatusCode}");
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    [Fact]
    public async Task A_failing_settings_audit_is_a_503_and_never_a_500()
    {
        await using var host = await CoordinatorHost.StartAsync(services =>
            services.AddSingleton<AuditLedger>(sp => new FailingAudit(sp.GetRequiredService<AssistantDataPaths>(), "budget.coordinator_limits")));
        using var client = host.Client();

        var response = await client.PutAsync(Settings, Json(AllFive));

        Assert.True(response.StatusCode == HttpStatusCode.ServiceUnavailable, $"a failing settings audit -> {(int)response.StatusCode}");
        Assert.DoesNotContain(host.OwnerToken, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        // The audit write sits inside the store transaction: nothing was stored when it failed.
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    [Fact]
    public async Task A_torn_last_audit_line_is_a_503_and_never_a_500_and_stores_nothing()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        // A half-written last record, as another writer that died mid-append would leave it (the ledger re-reads the tail when the size changed).
        var auditPath = host.Services.GetRequiredService<AssistantDataPaths>().AuditLogPath;
        using (var stream = new FileStream(auditPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            stream.Write(Encoding.UTF8.GetBytes("{\"seq\":99999,\"at\":\"20"));
        }

        var response = await client.PutAsync(Settings, Json(AllFive));

        Assert.True(response.StatusCode == HttpStatusCode.ServiceUnavailable, $"a torn last audit line -> {(int)response.StatusCode}");
        Assert.DoesNotContain(host.OwnerToken, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    private sealed class FailingAudit(AssistantDataPaths paths, string failingAction) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == failingAction
                ? throw new IOException("audit ledger unavailable (test)")
                : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Theory]
    [InlineData("{\"coord_run_eur\":1,")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("{\"coord_run_eur\":1,\"coord_node_eur\":1,\"coord_day_eur\":1,\"coord_explore_pct\":10,\"coord_merge_requires_owner\":false,\"x\":1}")]
    [InlineData("{\"coord_run_eur\":1,\"coord_run_eur\":2,\"coord_node_eur\":1,\"coord_day_eur\":1,\"coord_explore_pct\":10,\"coord_merge_requires_owner\":false}")]
    [InlineData("{\"coord_run_eur\":1,\"coord_node_eur\":1,\"coord_day_eur\":1,\"coord_explore_pct\":1.5,\"coord_merge_requires_owner\":false}")]
    [InlineData("{\"coord_run_eur\":1,\"coord_node_eur\":1,\"coord_day_eur\":1,\"coord_explore_pct\":10,\"coord_merge_requires_owner\":\"yes\"}")]
    public async Task Hostile_malformed_and_unknown_member_are_400(string body)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.PutAsync(Settings, Json(body));

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{body} -> {(int)response.StatusCode}");
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
        // A bogus body charset is a bad request as well, never a server fault.
        var content = new StringContent(AllFive, Encoding.UTF8);
        content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("application/json; charset=bogus");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(Settings, content)).StatusCode);
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    [Fact]
    public async Task Hostile_oversize_is_413()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var padding = new string('1', 65 * 1024);
        var text = "{\"coord_run_eur\":" + padding + "}";

        var declared = await client.PutAsync(Settings, Json(text));
        var chunked = await client.PutAsync(Settings, new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(text))) { Headers = { { "Content-Type", "application/json" } } });

        Assert.Equal([HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.RequestEntityTooLarge], [declared.StatusCode, chunked.StatusCode]);
        Assert.DoesNotContain(padding, await declared.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }

    [Theory]
    [InlineData("-0.01", "money")]
    [InlineData("5.001", "money")]
    [InlineData("1000000000.01", "money")]
    [InlineData("79228162514264337593543950335", "money")]
    [InlineData("1e400", "money")]
    [InlineData("101", "explore")]
    [InlineData("-1", "explore")]
    public async Task Hostile_negative_three_decimals_and_huge_values_are_400(string value, string kind)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var body = kind == "money" ? Body(value, "1", "1") : Body("1", "1", "1", explore: value);

        var response = await client.PutAsync(Settings, Json(body));

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{value} -> {(int)response.StatusCode}");
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
        Assert.False(AnySettingsAudit(host));
    }

    [Fact]
    public async Task Put_accepts_the_exact_maximum_and_zero_explore()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.PutAsync(Settings, Json(Body("1000000000", "0", "0.01", explore: "0")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new CoordinatorLimits(BudgetMoney.MaxCents, 0, 1, 0, false), Stored(host).Limits);
    }

    [Fact]
    public async Task Hostile_repeated_put_is_idempotent()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var first = await client.PutAsync(Settings, Json(AllFive));
        var second = await client.PutAsync(Settings, Json(AllFive));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], [first.StatusCode, second.StatusCode]);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(new CoordinatorLimits(500, 125, 2000, 30, true), Stored(host).Limits);
    }

    [Fact]
    public async Task Parallel_puts_all_succeed_and_leave_one_of_the_written_values()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var responses = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => client.PutAsync(Settings, Json(Body(i + ".00", "null", "null")))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var run = Stored(host).Limits!.RunCents!.Value;
        Assert.True(run is >= 100 and <= 800 && run % 100 == 0, "stored run cents " + run);
    }

    [Fact]
    public async Task Hostile_control_chars_in_a_string_field_are_400_and_not_echoed()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.PutAsync(Settings, Json("{\"coord_run_eur\":\"1\\u0000\",\"coord_node_eur\":null,\"coord_day_eur\":null,\"coord_explore_pct\":10,\"coord_merge_requires_owner\":false}"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("\\u0000", text, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', text);
        Assert.Equal(CoordinatorLimits.Default, Stored(host).Limits);
    }
}
