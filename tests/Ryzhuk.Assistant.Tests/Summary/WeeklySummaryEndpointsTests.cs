using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>
/// WEEKLY1: <c>GET /v1/assistant/summary/week</c> on an in-process Kestrel host (ephemeral port, temp data root, real DI container,
/// shipped defaults) with a fixed clock whose local zone is UTC.
/// </summary>
[Trait("Category", "Slow")]
public sealed class WeeklySummaryEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/summary/week";
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    // STAB9: the fixed clock is well before any real run, but the DI ledger takes the DI TimeProvider (STAB4), so StartAsync gives the AuditLedger the system clock:
    // the host's real-time audit lines (permission_sync) then fall after "until" and never move a count.
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-weekly-api-" + Guid.NewGuid().ToString("n"));

    public WeeklySummaryEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    [Fact]
    public async Task WeeklySummary_Endpoint_CountsAndBudget()
    {
        await using var host = await StartAsync();
        Seed(host, longDescription: null);

        using var response = await host.SendAsync(host.Request());
        var body = await ReadJsonAsync(response);
        var expected = await host.Services.GetRequiredService<MorningSummaryService>().BuildAsync(Now.AddDays(-7), Now, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var done = body.GetProperty("done");
        Assert.Equal(3, done.GetProperty("missions_completed").GetInt32());
        Assert.Equal(expected.Done.MissionsCompleted, done.GetProperty("missions_completed").GetInt32());
        Assert.Equal(expected.Done.MissionsFailed, done.GetProperty("missions_failed").GetInt32());
        Assert.Equal(expected.Done.ChatMessages, done.GetProperty("chat_messages").GetInt32());
        Assert.Equal(expected.Done.ApprovalsDecided, done.GetProperty("approvals_decided").GetInt32());
        Assert.Equal(expected.Done.BudgetMovements, done.GetProperty("budget_movements").GetInt32());
        Assert.Equal(expected.Done.MissionActions, done.GetProperty("mission_actions").GetInt32());
        Assert.Equal(expected.Done.OtherActions, done.GetProperty("other_actions").GetInt32());
        Assert.Equal(expected.Pending.ApprovalCount, body.GetProperty("pending").GetProperty("approvals").GetInt32());
        Assert.Equal(Now.AddDays(-7), DateTimeOffset.Parse(body.GetProperty("since").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(Now, DateTimeOffset.Parse(body.GetProperty("until").GetString()!, CultureInfo.InvariantCulture));

        var budget = body.GetProperty("budget");
        Assert.Equal(2000, budget.GetProperty("spent_7d_cents").GetInt64());
        Assert.Equal(285, budget.GetProperty("avg_per_day_cents").GetInt64());
        Assert.Equal(3500, budget.GetProperty("per_month_cents").GetInt64());
        Assert.Equal(3100, budget.GetProperty("month_spent_cents").GetInt64());
        Assert.Equal("a_rischio", budget.GetProperty("status").GetString());
        Assert.Equal("2026-06-17", budget.GetProperty("cap_reached_on").GetString());
        Assert.Contains("20,00 €", body.GetProperty("text_it").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WeeklySummary_Get_NoAuditWrite()
    {
        await using var host = await StartAsync();
        Seed(host, longDescription: null);
        // The replication send loop writes its first-round record (audit_replication.purge) whenever it gets scheduled (STAB12): baseline after it.
        var baseline = await AuditBaseline.TakeAsync(host.Services);

        using var response = await host.SendAsync(host.Request());
        var added = baseline.DescribeHandler();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(added.Length == 0, "audit records written by the GET: " + string.Join("; ", added));
    }

    [Fact]
    public async Task HostAuditLine_AfterUntil_NotCounted()
    {
        await using var host = await StartAsync();
        Seed(host, longDescription: null);
        using var first = await host.SendAsync(host.Request());
        var otherBefore = (await ReadJsonAsync(first)).GetProperty("done").GetProperty("other_actions").GetInt32();

        // The line the host's background writer (PermissionSyncService) adds between two GETs: stamped by the host's own clock, not by the fixed test clock.
        var written = host.Audit.Write("assistant", "permission_sync", "allow");
        using var second = await host.SendAsync(host.Request());
        var otherAfter = (await ReadJsonAsync(second)).GetProperty("done").GetProperty("other_actions").GetInt32();

        Assert.Equal(otherBefore, otherAfter);
        Assert.True(DateTimeOffset.Parse(written.At, CultureInfo.InvariantCulture) > Now, "host audit line stamped " + written.At + " must fall after until " + Now.ToString("o", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task WeeklySummary_Unauthorized(string? token)
    {
        await using var host = await StartAsync();
        using var request = host.Request(bearer: false);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await host.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WeeklySummary_NonOwnerOrigin_IsRefused()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(origin: "untrusted_content"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WeeklySummary_NoCap_AndNoSpend_IsExplicitNullAndNessunTetto()
    {
        await using var host = await StartAsync();
        host.Services.GetRequiredService<BudgetService>().UpdateSettings(
            new BudgetSettingsUpdate(100m, "within_limit", null, null, null, null, "Mac Studio", 0m), Owner, "c");

        using var response = await host.SendAsync(host.Request());
        var budget = (await ReadJsonAsync(response)).GetProperty("budget");

        Assert.Equal("nessun_tetto", budget.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, budget.GetProperty("per_month_cents").ValueKind);
        Assert.Equal(JsonValueKind.Null, budget.GetProperty("cap_reached_on").ValueKind);
        Assert.Equal(0, budget.GetProperty("spent_7d_cents").GetInt64());
    }

    [Fact]
    public async Task WeeklySummary_Text_SafeAndCultureInvariant()
    {
        await using var host = await StartAsync();
        var longDescription = "Abbonamento /home/secret/projects/private-notes.txt " + new string('x', 80);
        Seed(host, longDescription);

        using var response = await host.SendAsync(host.Request());
        var raw = await response.Content.ReadAsStringAsync();
        var text = JsonDocument.Parse(raw).RootElement.GetProperty("text_it").GetString()!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(longDescription, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("Abbonamento", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/home/", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 20), raw, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Token, raw, StringComparison.Ordinal);

        // The renderer reads no current culture: the same input gives the same bytes under it-IT and the invariant culture.
        var done = new MorningSummaryDone(1234, 3, 0, 1, 0, 0, 0);
        var pending = new MorningSummaryPending(0, 0, 0, []);
        var budget = new WeeklySummaryBudget(123456, 17636, null, 350000, 300000, new DateOnly(2026, 6, 17), SpendForecast.AtRisk);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var invariant = WeeklySummaryRenderer.Render(Now.AddDays(-7), Now, TimeZoneInfo.Utc, done, pending, budget);
            CultureInfo.CurrentCulture = ItalianCulture();
            var italian = WeeklySummaryRenderer.Render(Now.AddDays(-7), Now, TimeZoneInfo.Utc, done, pending, budget);

            Assert.Equal(invariant, italian);
            Assert.Contains("1234,56 €", italian, StringComparison.Ordinal);
            Assert.DoesNotContain("1.234", italian, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>it-IT when the runtime has ICU; in globalization-invariant mode (CI containers) an invariant clone with the Italian separators, which differs from the invariant culture the same way.</summary>
    private static CultureInfo ItalianCulture()
    {
        try
        {
            return new CultureInfo("it-IT");
        }
        catch (CultureNotFoundException)
        {
            var italian = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            italian.NumberFormat.NumberDecimalSeparator = ",";
            italian.NumberFormat.NumberGroupSeparator = ".";
            italian.NumberFormat.CurrencyDecimalSeparator = ",";
            italian.DateTimeFormat.DateSeparator = "-";
            return italian;
        }
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(6, 0)]
    [InlineData(12, 0)]
    [InlineData(23, 59)]
    public async Task WeeklySummary_BudgetWindow_IsSevenCalendarDays(int hour, int minute)
    {
        // Budget entries carry a day, not a time: the window is exactly the 7 local calendar days D-6..D (D = today in the
        // zone), divided by 7, whatever the time of day. UTC+10, D = 2026-06-16.
        var zone = TimeZoneInfo.CreateCustomTimeZone("weekly-test-plus10", TimeSpan.FromHours(10), "plus10", "plus10");
        var today = new DateOnly(2026, 6, 16);
        var now = new DateTimeOffset(today.Year, today.Month, today.Day, hour, minute, 0, TimeSpan.FromHours(10)).ToUniversalTime();
        await using var host = await StartAsync(now, zone);
        var store = host.Services.GetRequiredService<BudgetStore>();
        foreach (var (daysAgo, cents) in new[] { (9, 9000L), (8, 8000L), (7, 5000L), (6, 1000L), (0, 2000L) })
        {
            store.Insert(new BudgetEntry(BudgetStore.NewEntryId(), BudgetEntryKinds.Expense, cents, BudgetRecurrences.None, today.AddDays(-daysAgo), "voce", null, null, now));
        }

        using var response = await host.SendAsync(host.Request());
        var budget = (await ReadJsonAsync(response)).GetProperty("budget");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3000, budget.GetProperty("spent_7d_cents").GetInt64());
        Assert.Equal(428, budget.GetProperty("avg_per_day_cents").GetInt64());
    }

    [Theory]
    [InlineData(0, "Non c'è niente che aspetta te. ")]
    [InlineData(1, "Aspetta te: 1 cosa da decidere. ")]
    [InlineData(2, "Aspettano te: 2 cose da decidere. ")]
    public void WeeklySummaryRenderer_SingularPlural(int waiting, string expected)
    {
        var done = new MorningSummaryDone(0, 0, 0, 0, 0, 0, 0);
        var pending = new MorningSummaryPending(waiting, 0, 0, []);
        var budget = new WeeklySummaryBudget(0, 0, null, null, 0, null, SpendForecast.NoCap);

        var text = WeeklySummaryRenderer.Render(Now.AddDays(-7), Now, TimeZoneInfo.Utc, done, pending, budget);

        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.DoesNotContain("1 cose", text, StringComparison.Ordinal);
    }

    /// <summary>Three missions done inside the window (one more outside it), two 10,00 € expenses in the last 7 days, 1,00 € 8 days ago and one 10,00 € 9 days ago (both outside), a 35,00 € monthly cap.</summary>
    private static void Seed(WeeklyHost host, string? longDescription)
    {
        var missions = host.Services.GetRequiredService<MissionStore>();
        foreach (var (id, at) in new[] { ("msn-w1", Now.AddDays(-1)), ("msn-w2", Now.AddDays(-3)), ("msn-w3", Now.AddHours(-2)), ("msn-old", Now.AddDays(-9)) })
        {
            missions.Save(new MissionRecord
            {
                Id = id,
                Goal = "g",
                WorkingFolder = "wf",
                Branch = "b",
                BudgetCapEur = 1m,
                AcceptanceCriteria = [],
                Status = MissionStatus.Completed,
                TranscriptJson = "[]",
                CreatedAt = at.ToString("O", CultureInfo.InvariantCulture),
                UpdatedAt = at.ToString("O", CultureInfo.InvariantCulture),
            });
        }

        var budget = host.Services.GetRequiredService<BudgetService>();
        budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, null, 35m, null, "Mac Studio", 0m), Owner, "c");
        var store = host.Services.GetRequiredService<BudgetStore>();
        foreach (var (day, cents, description) in new[]
        {
            (new DateOnly(2026, 6, 14), 1000L, longDescription ?? "uno"),
            (new DateOnly(2026, 6, 10), 1000L, longDescription ?? "due"),
            (new DateOnly(2026, 6, 7), 100L, "otto giorni fa"),
            (new DateOnly(2026, 6, 6), 1000L, "vecchia"),
        })
        {
            store.Insert(new BudgetEntry(BudgetStore.NewEntryId(), BudgetEntryKinds.Expense, cents, BudgetRecurrences.None, day, description, null, null, Now));
        }
    }

    [Fact]
    public async Task Routing_Block()
    {
        await using var host = await StartAsync();
        var regret = host.Services.GetRequiredService<RoutingRegretStore>();
        regret.RecordAnswer("conv-aaaaaaaaaaaa", "turn-1", RouteReasons.SimpleQuestion, null);
        regret.ObserveOwnerMessage("conv-aaaaaaaaaaaa", "No, sbagliato");
        regret.RecordAnswer("conv-bbbbbbbbbbbb", "turn-2", RouteReasons.SimpleQuestion, null);
        regret.RecordAnswer("conv-cccccccccccc", "turn-3", RouteReasons.HardKeyword, null);

        using var response = await host.SendAsync(host.Request());
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var routing = body.GetProperty("routing");
        Assert.Equal(3, routing.GetProperty("answers").GetInt32());
        Assert.Equal(1, routing.GetProperty("redone").GetInt32());
        Assert.Equal(0.33, routing.GetProperty("rate").GetDouble());
        var reasons = routing.GetProperty("reasons").EnumerateArray().ToList();
        Assert.Equal(new[] { RouteReasons.HardKeyword, RouteReasons.SimpleQuestion }.Order(StringComparer.Ordinal).ToList(), reasons.Select(r => r.GetProperty("reason").GetString()!).ToList());
        var simple = reasons.Single(r => r.GetProperty("reason").GetString() == RouteReasons.SimpleQuestion);
        Assert.Equal(2, simple.GetProperty("answers").GetInt32());
        Assert.Equal(1, simple.GetProperty("redone").GetInt32());
        Assert.Equal(0.5, simple.GetProperty("rate").GetDouble());
        Assert.EndsWith("Instradamento: su 3 risposte instradate, 1 rifatte o corrette (33%), da leggere come tendenza.", body.GetProperty("text_it").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routing_Block_NoAnswers()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request());
        var body = await ReadJsonAsync(response);

        var routing = body.GetProperty("routing");
        Assert.Equal(0, routing.GetProperty("answers").GetInt32());
        Assert.Equal(0, routing.GetProperty("rate").GetDouble());
        Assert.Empty(routing.GetProperty("reasons").EnumerateArray());
        Assert.EndsWith("Instradamento: nessuna risposta instradata registrata questa settimana (il conteggio richiede la tracciatura attiva).", body.GetProperty("text_it").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Routing_StoreFailure_SummaryStillServed()
    {
        await using var host = await StartAsync();
        Seed(host, longDescription: null);
        _ = host.Services.GetRequiredService<RoutingRegretStore>(); // creates the table before it is dropped
        using (var connection = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = host.Services.GetRequiredService<AssistantDataPaths>().DatabasePath }.ToString()))
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE chat_route_regret";
            drop.ExecuteNonQuery();
        }

        using var response = await host.SendAsync(host.Request());
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, body.GetProperty("done").GetProperty("missions_completed").GetInt32());
        Assert.Equal(2000, body.GetProperty("budget").GetProperty("spent_7d_cents").GetInt64());
        Assert.True(!body.TryGetProperty("routing", out var routing) || routing.ValueKind == JsonValueKind.Null, "routing must be absent or null: " + body);
        Assert.DoesNotContain("Instradamento", body.GetProperty("text_it").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExistingFields_Unchanged()
    {
        await using var host = await StartAsync();
        Seed(host, longDescription: null);
        host.Services.GetRequiredService<RoutingRegretStore>().RecordAnswer("conv-aaaaaaaaaaaa", "turn-1", RouteReasons.SimpleQuestion, null);

        using var response = await host.SendAsync(host.Request());
        var body = await ReadJsonAsync(response);

        Assert.Equal(new[] { "budget", "done", "pending", "routing", "since", "text_it", "until" }.ToList(), body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(Now.AddDays(-7), DateTimeOffset.Parse(body.GetProperty("since").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(Now, DateTimeOffset.Parse(body.GetProperty("until").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(3, body.GetProperty("done").GetProperty("missions_completed").GetInt32());
        Assert.Equal(2000, body.GetProperty("budget").GetProperty("spent_7d_cents").GetInt64());
        Assert.Equal(285, body.GetProperty("budget").GetProperty("avg_per_day_cents").GetInt64());
        Assert.Equal("a_rischio", body.GetProperty("budget").GetProperty("status").GetString());
        var text = body.GetProperty("text_it").GetString()!;
        Assert.StartsWith("Questa è la tua settimana, dal ", text, StringComparison.Ordinal);
        Assert.Contains("Negli ultimi 7 giorni hai speso 20,00 €", text, StringComparison.Ordinal);
        Assert.Contains("Al ritmo di questa settimana il tetto finisce il", text, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private Task<WeeklyHost> StartAsync() => StartAsync(Now, TimeZoneInfo.Utc);

    private async Task<WeeklyHost> StartAsync(DateTimeOffset now, TimeZoneInfo zone)
    {
        var app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0, configureServices: services =>
        {
            services.AddSingleton<TimeProvider>(new FixedClock(now, zone));
            // Same ledger as production (redaction and anchors resolved like the DI default constructor) except the stamp clock.
            services.AddSingleton(sp => new AuditLedger(sp.GetRequiredService<AssistantDataPaths>(), sp.GetService<StoredSecretRedaction>(), sp.GetService<IAuditAnchorStore>(), TimeProvider.System));
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new WeeklyHost(app, new Uri(address), app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
    }

    private sealed class FixedClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private sealed class WeeklyHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public WeeklyHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IServiceProvider Services => _app.Services;

        public AuditLedger Audit => _app.Services.GetRequiredService<AuditLedger>();

        public HttpRequestMessage Request(string? origin = "owner_command", bool bearer = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, Route);
            if (bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            }

            if (origin is not null)
            {
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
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
