using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>
/// TASK-042a: the <c>/v1/assistant/budget*</c> routes on an in-process Kestrel host (ephemeral port, temp data root) built exactly
/// like production (real DI container, shipped defaults, real audit ledger).
/// </summary>
[Trait("Category", "Slow")]
public sealed class BudgetEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/budget";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-budget-api-" + Guid.NewGuid().ToString("n"));

    public BudgetEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    [Fact]
    public async Task FreshHost_WithProductionDefaults_ShowsCapital100_AndAsksApprovalForEverySpend()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(100m, body.GetProperty("capital").GetDecimal());
        Assert.Equal(100m, body.GetProperty("balance").GetDecimal());
        Assert.Equal(100m, body.GetProperty("available").GetDecimal());
        Assert.Equal(0m, body.GetProperty("invoiced_open").GetDecimal());
        var target = body.GetProperty("target");
        Assert.Equal("Mac Studio", target.GetProperty("name").GetString());
        Assert.False(target.GetProperty("is_set").GetBoolean());
        Assert.Equal("within_limit", body.GetProperty("settings").GetProperty("mode").GetString());
        Assert.Equal(0m, body.GetProperty("settings").GetProperty("limits").GetProperty("per_operation").GetDecimal());

        using var check = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = 1 }));
        var decision = await ReadJsonAsync(check);
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        Assert.Equal("requires_approval", decision.GetProperty("decision").GetString());
        Assert.Equal("per_operation", decision.GetProperty("limit").GetString());
        Assert.Contains("limite per operazione", decision.GetProperty("reason").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task RequiresOwnerAuth(string? token)
    {
        await using var host = await StartAsync();
        var requests = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, Route, null),
            (HttpMethod.Post, Route + "/entries", new { kind = "expense", amount_eur = 1, description = "x" }),
            (HttpMethod.Delete, Route + "/entries/bud-0123456789ab", null),
            (HttpMethod.Put, Route + "/settings", new { capital = 1, mode = "no_confirm", limits = new { }, target = new { name = "x", amount_eur = 0 } }),
            (HttpMethod.Post, Route + "/spend-check", new { amount_eur = 1 }),
        };

        foreach (var (method, path, body) in requests)
        {
            using var request = host.Request(method, path, body, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(host.BudgetAudit);
        Assert.Equal(100m, await CapitalAsync(host));
    }

    [Fact]
    public async Task ANonOwnerOrigin_IsRefused_AndNothingChanges()
    {
        await using var host = await StartAsync();

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var settings = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(mode: "no_confirm", capital: 5), origin: origin));
            using var entry = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/entries", new { kind = "expense", amount_eur = 1, description = "x" }, origin: origin));
            using var read = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: origin));
            using var check = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = 1 }, origin: origin));

            Assert.Equal(HttpStatusCode.Forbidden, settings.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, entry.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, check.StatusCode);
        }

        using var missingOrigin = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));
        Assert.Equal(HttpStatusCode.BadRequest, missingOrigin.StatusCode);

        var summary = await GetSummaryAsync(host);
        Assert.Equal(100m, summary.GetProperty("capital").GetDecimal());
        Assert.Equal("within_limit", summary.GetProperty("settings").GetProperty("mode").GetString());
        Assert.Equal(0, summary.GetProperty("entries").GetArrayLength());
        Assert.Equal(8, host.BudgetAudit.Count);
        Assert.All(host.BudgetAudit, r => Assert.Equal("deny", r.Outcome));
    }

    [Theory]
    [InlineData("""{"kind":"expense","amount_eur":-5,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":0,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":1000000000.01,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":1e400,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":1.234,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":"12","description":"x"}""")]
    [InlineData("""{"kind":"expense","description":"x"}""")]
    [InlineData("""{"kind":"donazione","amount_eur":5,"description":"x"}""")]
    [InlineData("""{"kind":"expense","amount_eur":5,"description":"x","recurrence":"weekly"}""")]
    [InlineData("""{"kind":"reserve","amount_eur":5,"description":"x","recurrence":"monthly"}""")]
    [InlineData("""{"kind":"expense","amount_eur":5,"description":"  "}""")]
    [InlineData("""{"kind":"expense","amount_eur":5,"description":"x","date":"31/12/2026"}""")]
    [InlineData("""{"amount_eur":5,"description":"x"}""")]
    [InlineData("""not json""")]
    public async Task InvalidEntry_Rejected(string json)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Post, Route + "/entries", json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var summary = await GetSummaryAsync(host);
        Assert.Equal(0, summary.GetProperty("entries").GetArrayLength());
        Assert.Equal(100m, summary.GetProperty("balance").GetDecimal());
        Assert.DoesNotContain(host.BudgetAudit, r => r.Action == "budget.entry.add");
    }

    [Theory]
    [InlineData("""{"mode":"no_confirm","limits":{},"target":{"name":"x","amount_eur":0}}""")] // capital missing
    [InlineData("""{"capital":1,"mode":"no_confirm","target":{"name":"x","amount_eur":0}}""")] // limits missing: never silently unlimited
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{},"target":{"name":"x","amount_eur":0}}""")] // empty limits: never silently unlimited
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{"per_operation":50},"target":{"name":"x","amount_eur":0}}""")] // partial limits
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{"per_operation":50,"per_day":10,"per_month":100},"target":{"name":"x","amount_eur":0}}""")] // per_project missing
    [InlineData("""{"capital":1,"mode":"yolo","limits":{},"target":{"name":"x","amount_eur":0}}""")]
    [InlineData("""{"capital":-1,"mode":"no_confirm","limits":{},"target":{"name":"x","amount_eur":0}}""")]
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{"per_day":-1},"target":{"name":"x","amount_eur":0}}""")]
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{"per_project":{"p":-1}},"target":{"name":"x","amount_eur":0}}""")]
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{},"target":{"name":"x","amount_eur":2000000000}}""")]
    [InlineData("""{"capital":1,"mode":"no_confirm","limits":{},"target":{"name":"","amount_eur":0}}""")]
    public async Task InvalidSettings_Rejected_AndTheStoredOnesStay(string json)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(host, HttpMethod.Put, Route + "/settings", json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var summary = await GetSummaryAsync(host);
        Assert.Equal("within_limit", summary.GetProperty("settings").GetProperty("mode").GetString());
        Assert.Equal(100m, summary.GetProperty("capital").GetDecimal());
        Assert.DoesNotContain(host.BudgetAudit, r => r.Action == "budget.settings.update");
    }

    [Fact]
    public async Task ExplicitNullLimits_AreStoredAsUnlimited()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(Raw(
            host,
            HttpMethod.Put,
            Route + "/settings",
            """{"capital":1,"mode":"within_limit","limits":{"per_operation":null,"per_day":null,"per_month":null,"per_project":null},"target":{"name":"x","amount_eur":0}}"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var limits = (await GetSummaryAsync(host)).GetProperty("settings").GetProperty("limits");
        Assert.False(limits.TryGetProperty("per_operation", out var perOperation) && perOperation.ValueKind != JsonValueKind.Null);
        Assert.False(limits.TryGetProperty("per_day", out var perDay) && perDay.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task OwnerRecordsEntries_AndTheSummaryAddsThemUp()
    {
        await using var host = await StartAsync();
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");

        await PostEntryAsync(host, new { kind = "revenue_invoiced", amount_eur = 500, description = "fattura A" });
        await PostEntryAsync(host, new { kind = "revenue_collected", amount_eur = 200.5, description = "incasso", date = today, project = "sito" });
        await PostEntryAsync(host, new { kind = "expense", amount_eur = 5, description = "dominio" });
        var reserve = await PostEntryAsync(host, new { kind = "reserve", amount_eur = 30, description = "accantonamento" });
        using var settings = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(capital: 100, targetEur: 1000)));
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);

        var summary = await GetSummaryAsync(host);
        Assert.Equal(295.5m, summary.GetProperty("balance").GetDecimal());
        Assert.Equal(500m, summary.GetProperty("invoiced_open").GetDecimal());
        Assert.Equal(30m, summary.GetProperty("reserved").GetDecimal());
        Assert.Equal(265.5m, summary.GetProperty("available").GetDecimal());
        var target = summary.GetProperty("target");
        Assert.True(target.GetProperty("is_set").GetBoolean());
        Assert.Equal(734.5m, target.GetProperty("distance_eur").GetDecimal());
        Assert.Equal(26.6, target.GetProperty("progress_pct").GetDouble(), 1);
        Assert.Equal(4, summary.GetProperty("entries").GetArrayLength());

        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/entries/" + reserve));
        using var deletedAgain = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/entries/" + reserve));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
        Assert.Equal(295.5m, (await GetSummaryAsync(host)).GetProperty("available").GetDecimal());
    }

    [Fact]
    public async Task Changes_AreAudited()
    {
        await using var host = await StartAsync();

        using var settings = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(capital: 250, mode: "within_limit", perOperation: 40, perDay: null, perMonth: null, projects: new Dictionary<string, decimal> { ["sito"] = 20 })));
        var id = await PostEntryAsync(host, new { kind = "expense", amount_eur = 12.5, description = "SEGRETO-NEL-TESTO", project = "sito" });
        using var check = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = 5, project = "sito" }));
        using var deleted = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/entries/" + id));

        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var rows = host.BudgetAudit;
        var update = Assert.Single(rows, r => r.Action == "budget.settings.update");
        Assert.Equal("ok", update.Outcome);
        Assert.Contains("capital=100.00->250.00", update.Detail, StringComparison.Ordinal);
        Assert.Contains("per_operation=0.00->40.00", update.Detail, StringComparison.Ordinal);
        Assert.Contains("project[sito]=none->20.00", update.Detail, StringComparison.Ordinal);
        var add = Assert.Single(rows, r => r.Action == "budget.entry.add");
        Assert.Contains($"id={id}", add.Detail, StringComparison.Ordinal);
        Assert.Contains("amount=12.50", add.Detail, StringComparison.Ordinal);
        var spend = Assert.Single(rows, r => r.Action == "budget.spend_check");
        Assert.Equal("allow", spend.Outcome); // 5 <= 40 per operation, and the sito month: 12.50 + 5 <= 20
        Assert.Contains($"id={id}", Assert.Single(rows, r => r.Action == "budget.entry.delete").Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(rows, r => r.Detail.Contains("SEGRETO", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Detail.Contains(host.Token, StringComparison.Ordinal) || r.Reason.Contains(host.Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SpendCheck_ReportsEachDecision_AndRejectsABadAmount()
    {
        await using var host = await StartAsync();
        using var set = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(mode: "forbidden")));
        using var forbidden = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = 1 }));
        using var noConfirm = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(mode: "no_confirm")));
        using var allowed = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = 900 }));
        using var negative = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { amount_eur = -1 }));
        using var missing = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/spend-check", new { project = "x" }));

        Assert.Equal("denied", (await ReadJsonAsync(forbidden)).GetProperty("decision").GetString());
        Assert.Equal("allowed", (await ReadJsonAsync(allowed)).GetProperty("decision").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(2, host.BudgetAudit.Count(r => r.Action == "budget.spend_check"));
    }

    [Fact]
    public async Task A_failing_audit_on_POST_entries_answers_503_and_stores_no_entry()
    {
        await using var host = await StartAsync();
        TestDirectories.ReplaceFileWithDirectory(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_dataRoot).AuditLogPath);

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/entries", new { kind = "expense", amount_eur = 1, description = "x" }));

        await AssertUnavailableAsync(response);
        Assert.Equal(0, (await GetSummaryAsync(host)).GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public async Task A_failing_audit_on_DELETE_entry_answers_503_and_keeps_the_entry()
    {
        await using var host = await StartAsync();
        var id = await PostEntryAsync(host, new { kind = "expense", amount_eur = 3, description = "x" });
        TestDirectories.ReplaceFileWithDirectory(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_dataRoot).AuditLogPath);

        using var response = await host.SendAsync(host.Request(HttpMethod.Delete, Route + "/entries/" + id));

        await AssertUnavailableAsync(response);
        var summary = await GetSummaryAsync(host);
        Assert.Equal(1, summary.GetProperty("entries").GetArrayLength());
        Assert.Equal(id, summary.GetProperty("entries")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task A_failing_audit_on_PUT_settings_answers_503_and_keeps_the_stored_settings()
    {
        await using var host = await StartAsync();
        using var first = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(mode: "no_confirm", capital: 7)));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        TestDirectories.ReplaceFileWithDirectory(new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(_dataRoot).AuditLogPath);

        using var response = await host.SendAsync(host.Request(HttpMethod.Put, Route + "/settings", Settings(mode: "forbidden", capital: 55)));

        await AssertUnavailableAsync(response);
        var summary = await GetSummaryAsync(host);
        Assert.Equal(7m, summary.GetProperty("capital").GetDecimal());
        Assert.Equal("no_confirm", summary.GetProperty("settings").GetProperty("mode").GetString());
    }

    private async Task AssertUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(_dataRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("audit.jsonl", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
    }

    private static object Settings(
        string mode = "within_limit",
        decimal capital = 100,
        decimal? perOperation = 0,
        decimal? perDay = 0,
        decimal? perMonth = 0,
        Dictionary<string, decimal>? projects = null,
        decimal targetEur = 0) =>
        new
        {
            capital,
            mode,
            limits = new { per_operation = perOperation, per_day = perDay, per_month = perMonth, per_project = projects ?? [] },
            target = new { name = "Mac Studio", amount_eur = targetEur },
        };

    private static async Task<string> PostEntryAsync(BudgetHost host, object body)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route + "/entries", body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> GetSummaryAsync(BudgetHost host)
    {
        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<decimal> CapitalAsync(BudgetHost host) => (await GetSummaryAsync(host)).GetProperty("capital").GetDecimal();

    private static HttpRequestMessage Raw(BudgetHost host, HttpMethod method, string path, string json)
    {
        var request = host.Request(method, path);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<BudgetHost> StartAsync()
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new BudgetHost(app, new Uri(address), token);
    }

    private sealed class BudgetHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public BudgetHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IReadOnlyList<AuditRecord> BudgetAudit =>
            _app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("budget.", StringComparison.Ordinal)).ToList();

        public HttpRequestMessage Request(HttpMethod method, string path, object? json = null, string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(method, path);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            }

            if (json is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json");
            }

            return request;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using (request)
            {
                return await _client.SendAsync(request, cts.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
