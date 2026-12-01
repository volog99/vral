using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD7A: the owner-only create, list and get routes of the coordinator on a real host (temp data root, no provider contacted).</summary>
[Trait("Category", "Slow")]
public sealed class CoordinatorRunEndpointTests
{
    private const string Runs = CoordinatorHost.RoutePrefix;
    private const string SomeGoal = "gol-0123456789ab";
    private const string SomeRun = "r-0123456789abcdef";
    private const string Secretish = "pagante-segreto";

    public static TheoryData<string, string> AllRoutes() => new()
    {
        { "POST", Runs },
        { "GET", Runs },
        { "GET", Runs + "/" + SomeRun },
    };

    private static HttpRequestMessage Request(string method, string path) => new(new HttpMethod(method), path)
    {
        Content = method == "POST" ? Json($"{{\"goal_id\":\"{SomeGoal}\"}}") : null,
    };

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> JsonOf(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static int RunCount(CoordinatorHost host) => host.Services.GetRequiredService<CoordinatorRunService>().List(200).Count;

    private static bool AnyCoordinatorDeny(CoordinatorHost host) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Any(a => a.Action == "coordinator.route_denied" && a.Outcome == "deny");

    [Theory, MemberData(nameof(AllRoutes))]
    public async Task Every_route_is_401_without_a_token_and_with_a_wrong_one(string method, string path)
    {
        await using var host = await CoordinatorHost.StartAsync();
        var token = host.OwnerToken;
        foreach (var client in new[] { host.Client(bearer: false), host.Client(token: "wrong-token") })
        {
            using (client)
            {
                var response = await client.SendAsync(Request(method, path));
                var text = await response.Content.ReadAsStringAsync();

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.DoesNotContain(token, text, StringComparison.Ordinal);
            }
        }

        Assert.Equal(0, RunCount(host));
    }

    [Theory, MemberData(nameof(AllRoutes))]
    public async Task Every_route_is_403_for_a_non_owner_origin(string method, string path)
    {
        await using var host = await CoordinatorHost.StartAsync();
        host.NewGoal(1);
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var client = host.Client(origin: origin);
            var response = await client.SendAsync(Request(method, path));
            var text = await response.Content.ReadAsStringAsync();

            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} origin {origin} -> {(int)response.StatusCode}");
            Assert.DoesNotContain(host.OwnerToken, text, StringComparison.Ordinal);
        }

        Assert.Equal(0, RunCount(host));
        Assert.True(AnyCoordinatorDeny(host), "the route must audit the denial as coordinator.route_denied");
        // The route-level check answers before the body is read or the service runs: no create row, not even a denied one.
        Assert.DoesNotContain(host.Services.GetRequiredService<AuditLedger>().ReadAll(), a => a.Action == "coordinator.create");
    }

    [Theory, MemberData(nameof(AllRoutes))]
    public async Task A_failing_deny_audit_still_answers_403_and_creates_no_run(string method, string path)
    {
        await using var host = await CoordinatorHost.StartAsync(services =>
            services.AddSingleton<AuditLedger>(sp => new RouteDeniedFailingAudit(sp.GetRequiredService<AssistantDataPaths>())));
        host.NewGoal(1);
        using var client = host.Client(origin: "untrusted_content");

        var response = await client.SendAsync(Request(method, path));

        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} with a failing audit -> {(int)response.StatusCode}");
        Assert.Equal(0, RunCount(host));
    }

    private sealed class RouteDeniedFailingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "coordinator.route_denied"
                ? throw new IOException("audit ledger unavailable (test)")
                : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public async Task Create_then_get_returns_the_run_and_its_nodes()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, activities) = host.NewGoal(2);
        using var client = host.Client();

        var created = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\"}}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = await JsonOf(created);
        var run = createdJson.RootElement.GetProperty("run");
        var runId = run.GetProperty("id").GetString()!;
        Assert.True(CoordinatorIds.IsRunId(runId), runId);
        Assert.Equal((goalId, RunStates.AwaitingPlan), (run.GetProperty("goal_id").GetString(), run.GetProperty("state").GetString()));

        var got = await client.GetAsync(Runs + "/" + runId);

        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        using var gotJson = await JsonOf(got);
        Assert.Equal(runId, gotJson.RootElement.GetProperty("run").GetProperty("id").GetString());
        Assert.Equal(0m, gotJson.RootElement.GetProperty("run").GetProperty("spent_eur").GetDecimal());
        var nodes = gotJson.RootElement.GetProperty("nodes").EnumerateArray().ToList();
        Assert.Equal(activities.OrderBy(a => a, StringComparer.Ordinal), nodes.Select(n => n.GetProperty("activity_id").GetString()!).OrderBy(a => a, StringComparer.Ordinal));
        Assert.All(nodes, n => Assert.Equal((NodeKinds.Research, NodeStates.Proposed, 0, 0), (n.GetProperty("kind").GetString(), n.GetProperty("state").GetString(), n.GetProperty("attempt").GetInt32(), n.GetProperty("fix_round").GetInt32())));
        Assert.All(nodes, n => Assert.True(CoordinatorIds.IsNodeId(n.GetProperty("id").GetString()), "node id"));

        var list = await client.GetAsync(Runs + "?limit=5");
        using var listJson = await JsonOf(list);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(runId, Assert.Single(listJson.RootElement.GetProperty("runs").EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public async Task Spent_eur_is_spent_cents_divided_by_one_hundred()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, _) = host.NewGoal(1);
        using var client = host.Client();
        using var created = await JsonOf(await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\"}}")));
        var runId = created.RootElement.GetProperty("run").GetProperty("id").GetString()!;
        Exec(host, "UPDATE coord_run SET spent_cents = 1234 WHERE id = $id", ("$id", runId));

        using var got = await JsonOf(await client.GetAsync(Runs + "/" + runId));

        Assert.Equal(12.34m, got.RootElement.GetProperty("run").GetProperty("spent_eur").GetDecimal());
    }

    [Theory, InlineData("{not json"), InlineData(""), InlineData("[]"), InlineData("{\"goal_id\":5}"), InlineData("null")]
    public async Task Hostile_malformed_json_is_400(string body)
    {
        await using var host = await CoordinatorHost.StartAsync();
        host.NewGoal(1);
        using var client = host.Client();

        var response = await client.PostAsync(Runs, Json(body));

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"body '{body}' -> {(int)response.StatusCode}");
        Assert.Equal(0, RunCount(host));
    }

    [Fact]
    public async Task A_non_json_media_type_is_415_and_a_missing_goal_id_is_400()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var plain = await client.PostAsync(Runs, new StringContent($"{{\"goal_id\":\"{SomeGoal}\"}}", Encoding.UTF8, "text/plain"));
        var missing = await client.PostAsync(Runs, Json("{}"));
        var nulled = await client.PostAsync(Runs, Json("{\"goal_id\":null}"));

        // The host-wide gate (AssistantApiHost) refuses a non-JSON media type up front with 415; the request still reaches the app.
        Assert.Equal([HttpStatusCode.UnsupportedMediaType, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest], [plain.StatusCode, missing.StatusCode, nulled.StatusCode]);
    }

    [Fact]
    public async Task Hostile_oversize_body_is_413()
    {
        await using var host = await CoordinatorHost.StartAsync();
        host.NewGoal(1);
        using var client = host.Client();
        var padding = new string('a', 65 * 1024);

        var declared = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{padding}\"}}"));
        // No Content-Length: the stream is capped by the server, not only by the declared size.
        var chunked = await client.PostAsync(Runs, new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes($"{{\"goal_id\":\"{padding}\"}}"))) { Headers = { { "Content-Type", "application/json" } } });

        Assert.Equal([HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.RequestEntityTooLarge], [declared.StatusCode, chunked.StatusCode]);
        Assert.DoesNotContain(padding, await declared.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, RunCount(host));
    }

    [Fact]
    public async Task Hostile_duplicate_goal_id_key_is_400_and_creates_no_run()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, _) = host.NewGoal(1);
        using var client = host.Client();

        var response = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{SomeGoal}\",\"goal_id\":\"{goalId}\"}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, RunCount(host));
    }

    [Fact]
    public async Task Hostile_unknown_member_is_400()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, _) = host.NewGoal(1);
        using var client = host.Client();

        var response = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\",\"x\":1}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, RunCount(host));
    }

    [Fact]
    public async Task Hostile_bogus_charset_is_400_not_500()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var content = new StringContent($"{{\"goal_id\":\"{SomeGoal}\"}}", Encoding.UTF8);
        content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("application/json; charset=bogus");

        var response = await client.PostAsync(Runs, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Hostile_duplicate_create_is_409()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, _) = host.NewGoal(1);
        using var client = host.Client();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\"}}"))).StatusCode);

        var second = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\"}}"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        using var json = await JsonOf(second);
        Assert.Equal("conflict", json.RootElement.GetProperty("error").GetString());
        Assert.Equal(1, RunCount(host));
    }

    [Fact]
    public async Task Create_for_an_unknown_goal_is_404_and_for_a_malformed_goal_id_is_400_without_echo()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var unknown = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{SomeGoal}\"}}"));
        var bad = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"GOL-{Secretish}\"}}"));

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.BadRequest], [unknown.StatusCode, bad.StatusCode]);
        Assert.DoesNotContain(Secretish, await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory, InlineData("r-%00aaaaaaaaaaaaaa"), InlineData("r-AAAAAAAAAAAAAAAA"), InlineData("..%2F..%2Fetc")]
    public async Task Hostile_malformed_ids_are_400_and_not_echoed(string id)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync(Runs + "/" + id);
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{id} -> {(int)response.StatusCode}");
        Assert.DoesNotContain(id, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Uri.UnescapeDataString(id), text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hostile_very_long_id_is_400_and_not_echoed()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var id = new string('a', 5000);

        var response = await client.GetAsync(Runs + "/" + id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(id, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_of_an_unknown_run_is_404_and_a_bad_limit_is_400()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var unknown = await client.GetAsync(Runs + "/" + SomeRun);
        var badLimit = await client.GetAsync(Runs + "?limit=" + Secretish);
        var noLimit = await client.GetAsync(Runs + "?limit=");

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.OK], [unknown.StatusCode, badLimit.StatusCode, noLimit.StatusCode]);
        Assert.DoesNotContain(Secretish, await badLimit.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cycle_is_409_plan_invalid_cycle()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (goalId, acts) = host.NewGoal(2);
        Exec(host, "UPDATE goal_activities SET depends_on_json = $d WHERE id = $a", ("$d", $"[\"{acts[1]}\"]"), ("$a", acts[0]));
        Exec(host, "UPDATE goal_activities SET depends_on_json = $d WHERE id = $a", ("$d", $"[\"{acts[0]}\"]"), ("$a", acts[1]));
        using var client = host.Client();

        var response = await client.PostAsync(Runs, Json($"{{\"goal_id\":\"{goalId}\"}}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = await JsonOf(response);
        Assert.Equal(("plan_invalid", "cycle"), (json.RootElement.GetProperty("error").GetString(), json.RootElement.GetProperty("code").GetString()));
        Assert.Equal(0, RunCount(host));
    }

    [Fact]
    public async Task Overview_route_still_answers()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync("/v1/assistant/orchestrator/overview");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        Assert.True(json.RootElement.TryGetProperty("goals", out _));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; values are parameters.")]
    private static void Exec(CoordinatorHost host, string sql, params (string Name, string Value)[] parameters)
    {
        var path = new AssistantDataPaths(host.DataRoot).DatabasePath;
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }
}
