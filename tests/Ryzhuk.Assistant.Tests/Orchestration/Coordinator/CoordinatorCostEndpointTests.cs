using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD12A: the owner-only costs route (<c>GET /orchestrator/costs</c>) on a real host with production default options (temp data root, no provider contacted).</summary>
[Trait("Category", "Slow")]
public sealed class CoordinatorCostEndpointTests
{
    private const string Costs = "/v1/assistant/orchestrator/costs";
    private const string RunA = "r-0123456789abcdef";
    private const string RunB = "r-fedcba9876543210";
    private const string NodeA = "n-0123456789abcdef";
    private const string NonDisponibile = "non disponibile";

    private static DateOnly Today(CoordinatorHost host) => DateOnly.FromDateTime(host.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);

    private static async Task<JsonDocument> JsonOf(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static CoordinatorCostRow Row(string run, string executor, long cents, long? estimate, DateOnly day, string node = NodeA, string kind = "research") =>
        new(run, node, executor, "family-x", "model-x", kind, 10, 20, cents, estimate, estimate is null ? CostSources.ProviderReported : CostSources.Estimated, day);

    private static bool AnyCoordinatorDeny(CoordinatorHost host) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Any(a => a.Action == "coordinator.route_denied" && a.Outcome == "deny");

    [Fact]
    public async Task Costs_with_no_data_say_non_disponibile()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync(Costs + "?group=executor&days=30");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        Assert.Equal(NonDisponibile, json.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Costs_by_executor_return_eur_aggregates()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var ledger = host.Services.GetRequiredService<CoordinatorCostLedger>();
        var today = Today(host);
        Assert.True(ledger.Record(Row(RunA, "ex-a", 120, 100, today)));
        Assert.True(ledger.Record(Row(RunA, "ex-a", 80, 50, today)));
        Assert.True(ledger.Record(Row(RunB, "ex-b", 500, null, today)));
        Assert.True(ledger.Record(Row(RunA, "ex-a", 700, null, today.AddDays(-10))));
        using var client = host.Client();

        var response = await client.GetAsync(Costs + "?group=executor&days=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        var rows = json.RootElement.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ex-a", "ex-b"], rows.Select(r => r.GetProperty("key").GetString()));
        var a = rows[0];
        Assert.Equal(
            (2.00m, 2, 0.80m, 1.20m, 0.50m, 0m),
            (a.GetProperty("eur").GetDecimal(), a.GetProperty("steps").GetInt32(), a.GetProperty("p50_eur").GetDecimal(), a.GetProperty("p90_eur").GetDecimal(), a.GetProperty("estimate_error_eur").GetDecimal(), a.GetProperty("waste_eur").GetDecimal()));
        var b = rows[1];
        Assert.Equal((5.00m, 1), (b.GetProperty("eur").GetDecimal(), b.GetProperty("steps").GetInt32()));

        // The 30-day window takes the older row in; run and day filters narrow it.
        using var wide = await JsonOf(await client.GetAsync(Costs + "?group=executor&days=30"));
        var wideA = wide.RootElement.GetProperty("rows").EnumerateArray().First();
        Assert.Equal(("ex-a", 9.00m, 3), (wideA.GetProperty("key").GetString(), wideA.GetProperty("eur").GetDecimal(), wideA.GetProperty("steps").GetInt32()));
        using var byRun = await JsonOf(await client.GetAsync(Costs + "?group=run&days=7&run=" + RunB));
        Assert.Equal([RunB], byRun.RootElement.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("key").GetString()));
        using var byDay = await JsonOf(await client.GetAsync(Costs + "?group=day&days=7&day=" + today.AddDays(-10).ToString("yyyy-MM-dd")));
        Assert.Equal(7.00m, Assert.Single(byDay.RootElement.GetProperty("rows").EnumerateArray()).GetProperty("eur").GetDecimal());
    }

    [Fact]
    public async Task Costs_without_any_parameter_use_the_defaults()
    {
        await using var host = await CoordinatorHost.StartAsync();
        host.Services.GetRequiredService<CoordinatorCostLedger>().Record(Row(RunA, "ex-a", 250, null, Today(host)));
        using var client = host.Client();

        var response = await client.GetAsync(Costs);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonOf(response);
        var row = Assert.Single(json.RootElement.GetProperty("rows").EnumerateArray());
        Assert.Equal((RunA, 2.50m), (row.GetProperty("key").GetString(), row.GetProperty("eur").GetDecimal()));
    }

    [Theory]
    [InlineData("?run=&day=&group=&days=")]
    [InlineData("?group=&days=7")]
    [InlineData("?days=&group=executor")]
    public async Task Costs_empty_optional_fields_take_their_safe_default(string query)
    {
        // The panel template sends every field, empty when unused (plan COORD13): an empty optional field is absent, never a 400.
        await using var host = await CoordinatorHost.StartAsync();
        host.Services.GetRequiredService<CoordinatorCostLedger>().Record(Row(RunA, "ex-a", 250, null, Today(host)));
        host.Services.GetRequiredService<CoordinatorCostLedger>().Record(Row(RunA, "ex-a", 700, null, Today(host).AddDays(-10)));
        using var client = host.Client();

        var response = await client.GetAsync(Costs + query);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{query} -> {(int)response.StatusCode}");
        using var json = await JsonOf(response);
        var row = Assert.Single(json.RootElement.GetProperty("rows").EnumerateArray());
        Assert.Equal(2.50m, row.GetProperty("eur").GetDecimal()); // 7-day window, the 10-day-old row stays out
    }

    [Fact]
    public async Task Costs_unavailable_store_is_503_audited_and_never_500()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var token = host.OwnerToken;
        _ = host.Services.GetRequiredService<CoordinatorCostLedger>(); // creates the table before the test breaks it
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath }.ToString()))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE coord_cost";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        using var client = host.Client();

        var response = await client.GetAsync(Costs + "?group=executor&days=7");
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.ServiceUnavailable, $"broken store -> {(int)response.StatusCode}");
        using var json = JsonDocument.Parse(text);
        Assert.Equal("costs_unavailable", json.RootElement.GetProperty("error").GetString());
        Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        Assert.DoesNotContain("coord_cost", text, StringComparison.Ordinal);
        Assert.DoesNotContain(host.DataRoot, text, StringComparison.Ordinal);
        Assert.Contains(host.Services.GetRequiredService<AuditLedger>().ReadAll(), a => a.Action == "coordinator.costs_unavailable" && a.Outcome == "error");
    }

    [Fact]
    public async Task Costs_route_is_401_without_or_with_a_wrong_token()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var token = host.OwnerToken;
        foreach (var client in new[] { host.Client(bearer: false), host.Client(token: "wrong-token") })
        {
            using (client)
            {
                var response = await client.GetAsync(Costs + "?group=run&days=7");
                var text = await response.Content.ReadAsStringAsync();

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.DoesNotContain(token, text, StringComparison.Ordinal);
            }
        }
    }

    [Theory, InlineData("untrusted_content"), InlineData("self_initiative")]
    public async Task Hostile_costs_non_owner_origin_is_403(string origin)
    {
        await using var host = await CoordinatorHost.StartAsync();
        host.Services.GetRequiredService<CoordinatorCostLedger>().Record(Row(RunA, "ex-a", 250, null, Today(host)));
        using var client = host.Client(origin: origin);

        // Deny before validate: the invalid group must not turn the refusal into a 400.
        foreach (var query in new[] { "?group=executor&days=7", "?group=bogus&days=abc" })
        {
            var response = await client.GetAsync(Costs + query);
            var text = await response.Content.ReadAsStringAsync();

            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"origin {origin} {query} -> {(int)response.StatusCode}");
            Assert.DoesNotContain(host.OwnerToken, text, StringComparison.Ordinal);
            Assert.DoesNotContain("ex-a", text, StringComparison.Ordinal);
        }

        Assert.True(AnyCoordinatorDeny(host), "the route must audit the denial as coordinator.route_denied");
    }

    [Fact]
    public async Task A_failing_deny_audit_still_answers_403()
    {
        await using var host = await CoordinatorHost.StartAsync(services =>
            services.AddSingleton<AuditLedger>(sp => new RouteDeniedFailingAudit(sp.GetRequiredService<AssistantDataPaths>())));
        using var client = host.Client(origin: "untrusted_content");

        var response = await client.GetAsync(Costs + "?group=run&days=7");

        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"failing audit -> {(int)response.StatusCode}");
    }

    private sealed class RouteDeniedFailingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "coordinator.route_denied"
                ? throw new IOException("audit ledger unavailable (test)")
                : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Theory]
    [InlineData("group=bogus&days=7", "bogus")]
    [InlineData("group=run&days=8", "days")]
    [InlineData("group=run&days=abc", "abc")]
    [InlineData("group=run&days=0", "days")]
    [InlineData("group=run&days=-7", "days")]
    [InlineData("group=run&days=007", "days")]
    [InlineData("group=run&days=7&days=30", "days")]
    [InlineData("group=run&group=day&days=7", "group")]
    [InlineData("group=run&days=7&run=&run=", "run")]
    [InlineData("group=run&days=&days=", "days")]
    [InlineData("group=RUN&days=7", "RUN")]
    [InlineData("group=run&days=7&day=2026-13-40", "2026-13-40")]
    [InlineData("group=run&days=7&day=%00", "day")]
    [InlineData("group=run&days=7&run=r-AAAAAAAAAAAAAAAA", "AAAAAAAA")]
    public async Task Hostile_bad_group_and_days_are_400(string query, string notEchoed)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync(Costs + "?" + query);
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{query} -> {(int)response.StatusCode}");
        Assert.DoesNotContain(notEchoed, text, StringComparison.Ordinal);
    }

    [Theory, InlineData("r-%00aaaaaaaaaaaaaa", "aaaaaaaaaaaaaa"), InlineData("r-%0d%0aaaaaaaaaaaaaa", "aaaaaaaaaaaaaa"), InlineData("..%2F..%2Fetc", "etc"), InlineData("r-%EF%BB%BFaaaaaaaaaaaaa", "aaaaaaaaaaaaa")]
    public async Task Hostile_control_chars_in_run_are_400_and_not_echoed(string run, string notEchoed)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.GetAsync(Costs + "?group=run&days=7&run=" + run);
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{run} -> {(int)response.StatusCode}");
        Assert.DoesNotContain(notEchoed, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hostile_very_long_run_is_400_and_not_echoed()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var run = "r-" + new string('a', 5000);

        var response = await client.GetAsync(Costs + "?group=run&days=7&run=" + run);
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"long run -> {(int)response.StatusCode}");
        Assert.DoesNotContain("aaaaaaaa", text, StringComparison.Ordinal);
        Assert.True(text.Length < 500, text.Length.ToString());
    }

    [Fact]
    public async Task Hostile_repeated_get_returns_the_same_rows()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var ledger = host.Services.GetRequiredService<CoordinatorCostLedger>();
        ledger.Record(Row(RunA, "ex-a", 120, 100, Today(host)));
        ledger.Record(Row(RunB, "ex-b", 80, null, Today(host)));
        using var client = host.Client();

        var first = await (await client.GetAsync(Costs + "?group=executor&days=7")).Content.ReadAsStringAsync();
        var second = await (await client.GetAsync(Costs + "?group=executor&days=7")).Content.ReadAsStringAsync();
        var third = await (await client.GetAsync(Costs + "?group=executor&days=7")).Content.ReadAsStringAsync();

        Assert.Contains("ex-a", first, StringComparison.Ordinal);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
        Assert.Equal(2, host.Services.GetRequiredService<CoordinatorCostLedger>().Aggregate(new CostQuery(null, null, CostGroups.Executor, 7)).Count);
    }
}
