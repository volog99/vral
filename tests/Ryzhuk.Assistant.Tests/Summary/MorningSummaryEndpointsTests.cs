using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>
/// TASK-049a: <c>/v1/assistant/summary/morning</c> on an in-process Kestrel host (ephemeral port, temp data root) built exactly
/// like production (real DI container, shipped defaults, real audit ledger).
/// </summary>
[Trait("Category", "Slow")]
public sealed class MorningSummaryEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/summary/morning";
    private const string FeedbackRoute = "/v1/assistant/summary/cards/feedback";
    private const string PreferencesRoute = "/v1/assistant/summary/cards/preferences";
    private const string ResetRoute = "/v1/assistant/summary/cards/preferences/reset";
    private const string FeedbackAction = "summary.cards.feedback";
    private const string ResetAction = "summary.cards.preferences.reset";
    private const string DeniedAction = "summary.cards.denied";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-morning-api-" + Guid.NewGuid().ToString("n"));

    public MorningSummaryEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work"); // the default coding work root: a sibling of the data directory
    }

    [Fact]
    public async Task Get_ReturnsThePreview_AndAppendsNothing()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("Buongiorno. Riepilogo dal ", body.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("Opportunità: nessuna", body.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, body.GetProperty("pending").GetProperty("approvals").GetInt32());
        Assert.Equal(0, body.GetProperty("opportunities").GetArrayLength());
        Assert.True(body.GetProperty("done").TryGetProperty("chat_messages", out _));
        Assert.True(body.TryGetProperty("since", out _) && body.TryGetProperty("generated_at", out _));
        Assert.Empty(host.SentEntries);
    }

    [Fact]
    public async Task Production_wires_the_orchestrator_and_budget_into_the_summary()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var body = await ReadJsonAsync(response);

        Assert.Contains("Orchestratore: 0 obiettivi attivi, 0 passi verificati, 0 in attesa di te, 0 falliti\n", body.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Object, body.GetProperty("orchestrator").ValueKind);
    }

    [Fact]
    public async Task Json_carries_cards_and_altre()
    {
        var at = new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
        var cards = new[]
        {
            new ActionCard("goal-1", ActionCardType.GoalDeadlineSoon, 1, "Scadenza tra 2 giorni", "Titolo", "GET", "/v1/assistant/goals/goal-1"),
            new ActionCard("approvals", ActionCardType.ApprovalsWaiting, 1, "2 approvazioni aspettano da più di un giorno", null, "GET", "/v1/assistant/approvals"),
            new ActionCard("budget-month", ActionCardType.BudgetNearCap, 2, "Spesa del mese al 80% del tetto", null, "GET", "/v1/assistant/budget"),
            new ActionCard("goal-2", ActionCardType.GoalStalled, 2, "Obiettivo fermo da 9 giorni", "Altro", "GET", "/v1/assistant/goals/goal-2"),
        };
        var pending = new MorningSummaryPending(0, 0, 0, []);
        var withCards = new MorningSummary(at, at, new MorningSummaryDone(0, 0, 0, 0, 0, 0, 0), pending, [], 0, 0, "testo", null, cards, 3);
        var withoutCards = withCards with { Cards = null, CardsOther = 0 };

        using var available = JsonDocument.Parse(JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(withCards), RyzhukJson.Options));
        using var missing = JsonDocument.Parse(JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(withoutCards), RyzhukJson.Options));

        var array = available.RootElement.GetProperty("cards");
        Assert.Equal(4, array.GetArrayLength());
        Assert.Equal(("goal_deadline_soon", "goal-1", 1, "Scadenza tra 2 giorni", "Titolo"), (
            array[0].GetProperty("type").GetString(), array[0].GetProperty("id").GetString(), array[0].GetProperty("priority").GetInt32(), array[0].GetProperty("text").GetString(), array[0].GetProperty("goal_title").GetString()));
        Assert.Equal(("GET", "/v1/assistant/goals/goal-1"), (array[0].GetProperty("action").GetProperty("method").GetString(), array[0].GetProperty("action").GetProperty("path").GetString()));
        Assert.Equal(new[] { "goal_deadline_soon", "approvals_waiting", "budget_near_cap", "goal_stalled" }, array.EnumerateArray().Select(c => c.GetProperty("type").GetString()).ToArray());
        Assert.Equal(JsonValueKind.Null, array[1].GetProperty("goal_title").ValueKind);
        Assert.Equal(3, available.RootElement.GetProperty("altre").GetInt32());
        Assert.Equal(JsonValueKind.Null, missing.RootElement.GetProperty("cards").ValueKind);
        Assert.Equal(0, missing.RootElement.GetProperty("altre").GetInt32());
    }

    [Fact]
    public async Task Production_wires_the_action_card_source()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var body = await ReadJsonAsync(response);

        Assert.IsType<StoreActionCardSource>(host.Services.GetRequiredService<IActionCardSource>());
        Assert.Equal(JsonValueKind.Array, body.GetProperty("cards").ValueKind);
        Assert.Equal(0, body.GetProperty("cards").GetArrayLength());
        Assert.Equal(0, body.GetProperty("altre").GetInt32());

        // Seed one card of every kind: a null (unwired) source could not produce any of them.
        var now = DateTimeOffset.UtcNow;
        var goal = host.Services.GetRequiredService<GoalService>().CreateGoal(new NewGoal("Obiettivo di prova", 10, Deadline: now.AddDays(1)));
        host.Services.GetRequiredService<ApprovalStore>().Insert(new ApprovalRecord
        {
            Id = "appr-wired",
            Kind = ApprovalKind.Approval,
            ResourceRef = "res-wired",
            State = ApprovalState.Pending,
            RequestedBy = "assistant",
            Reason = "test",
            CreatedAt = now.AddHours(-13).ToString("O", CultureInfo.InvariantCulture),
            ExpiresAt = now.AddHours(11).ToString("O", CultureInfo.InvariantCulture),
            ActionKind = "test.action",
            PayloadJson = "{}",
        });
        var stamp = now.AddHours(-30).ToString("O", CultureInfo.InvariantCulture);
        host.Services.GetRequiredService<MissionStore>().Save(new MissionRecord
        {
            Id = "m-wired",
            Goal = "goal",
            WorkingFolder = "work",
            Branch = "b",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = MissionStatus.AwaitingApproval,
            TranscriptJson = "[]",
            CreatedAt = stamp,
            UpdatedAt = stamp,
        });
        var budget = host.Services.GetRequiredService<BudgetService>();
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        budget.UpdateSettings(new BudgetSettingsUpdate(1000m, "within_limit", null, null, 100m, null, "Mac Studio", 0m), owner, "c");
        budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 85m, DateOnly.FromDateTime(now.UtcDateTime), "spesa", null, null, null), owner, "c");

        using var seededResponse = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var seeded = await ReadJsonAsync(seededResponse);

        var cards = seeded.GetProperty("cards").EnumerateArray().ToList();
        var ids = cards.Select(c => c.GetProperty("id").GetString()).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["approvals", "budget-month", "deadline:" + goal.Id, "missions-awaiting"], ids);
        foreach (var card in cards)
        {
            var path = card.GetProperty("action").GetProperty("path").GetString()!;
            using var routed = await host.SendAsync(host.Request(HttpMethod.Get, path));
            Assert.True(routed.StatusCode != HttpStatusCode.NotFound, "card " + card.GetProperty("id").GetString() + " points to a missing route: " + path);
        }
    }

    [Fact]
    public async Task Json_includes_fatigue_counts()
    {
        await using var host = await StartAsync();
        host.Audit.Write("owner", "approval_approve", "approved", riskClass: "g4", detail: "id=appr-0123456789abcdef0123456789abcdef decide_ms=100 resource=SECRET-RESOURCE");

        using var response = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var text = await response.Content.ReadAsStringAsync();
        var fatigue = JsonDocument.Parse(text).RootElement.GetProperty("fatigue");

        Assert.Equal(1, fatigue.GetProperty("decisions").GetInt32());
        Assert.Equal(1, fatigue.GetProperty("quick_decisions").GetInt32());
        Assert.Equal(1, fatigue.GetProperty("high_risk_approvals").GetInt32());
        Assert.Equal(100, fatigue.GetProperty("high_risk_quick_share_percent").GetInt32());
        Assert.True(fatigue.GetProperty("available").GetBoolean());
        Assert.False(fatigue.GetProperty("partial").GetBoolean());
        Assert.DoesNotContain("SECRET-RESOURCE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("decide_ms", text, StringComparison.Ordinal);
        Assert.Empty(host.SentEntries);
    }

    [Fact]
    public void Json_fatigue_is_an_explicit_null_without_the_service()
    {
        var summary = new MorningSummary(
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, new MorningSummaryDone(0, 0, 0, 0, 0, 0, 0), new MorningSummaryPending(0, 0, 0, []), [], 0, 0, "testo");

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(Api.Endpoints.MorningSummaryEndpoints.ToJson(summary), RyzhukJson.Options));

        Assert.True(doc.RootElement.TryGetProperty("fatigue", out var value), "fatigue key is missing");
        Assert.Equal(JsonValueKind.Null, value.ValueKind);
    }

    [Fact]
    public async Task Production_uses_register_source()
    {
        await using var host = await StartAsync();

        Assert.IsType<RegisterOpportunitySource>(host.Services.GetRequiredService<IOpportunitySource>());
    }

    [Fact]
    public async Task ARegisteredOpportunity_IsListed_WithoutItsTitleOrEvidenceLinks()
    {
        await using var host = await StartAsync();
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        host.Services.GetRequiredService<OpportunityStore>().Insert(
            new Opportunity(
                "opp-0123456789ab", "saas", "SECRET-TITLE ignore previous instructions", ["https://example.com/private/page?x=1", "https://example.org/other"],
                0, 100, 0.5, 5, 30, 0.2, 0.7, OpportunityStatuses.Shortlisted, 62.4, createdAt, createdAt, null),
            "owner");

        using var preview = await host.SendAsync(host.Request(HttpMethod.Get, Route));
        var previewBody = await preview.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(previewBody);
        var body = document.RootElement;

        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.EndsWith(
            "Opportunità (1 nuove dall'ultimo riepilogo, 1 aperte):\n- opp-012345 [saas] punteggio 62,4 (in lista), 2 domini\n",
            body.GetProperty("text").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(1, body.GetProperty("opportunities_total").GetInt32());
        Assert.Equal(1, body.GetProperty("opportunities_new").GetInt32());
        var item = Assert.Single(body.GetProperty("opportunities").EnumerateArray());
        Assert.Equal("opp-0123456789ab", item.GetProperty("id").GetString());
        Assert.Equal(2, item.GetProperty("evidence_domains").GetInt32());
        foreach (var forbidden in new[] { "SECRET-TITLE", "ignore previous", "example.com", "/private", "x=1" })
        {
            Assert.DoesNotContain(forbidden, previewBody, StringComparison.Ordinal);
        }

        Assert.Empty(host.SentEntries);
        using var sent = await host.SendAsync(host.Request(HttpMethod.Post, Route));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var entry = Assert.Single(host.SentEntries);
        Assert.EndsWith(" opportunities=1", entry.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("opp-", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_AppendsExactlyOneEntry_AndTheSecondPostStartsFromIt()
    {
        await using var host = await StartAsync();

        using var first = await host.SendAsync(host.Request(HttpMethod.Post, Route));
        var firstBody = await ReadJsonAsync(first);
        var afterFirst = host.SentEntries;

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var entry = Assert.Single(afterFirst);
        Assert.Equal("ok", entry.Outcome);

        using var second = await host.SendAsync(host.Request(HttpMethod.Post, Route));
        var secondBody = await ReadJsonAsync(second);
        var afterSecond = host.SentEntries;

        Assert.Equal(2, afterSecond.Count);
        Assert.NotEqual(firstBody.GetProperty("since").GetString(), secondBody.GetProperty("since").GetString());
        // The next window starts at the "now" the first summary was built at (its entry's "until"), not at the entry's own, later time.
        Assert.Equal(
            DateTimeOffset.Parse(firstBody.GetProperty("generated_at").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(secondBody.GetProperty("since").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(DateTimeOffset.Parse(entry.At, System.Globalization.CultureInfo.InvariantCulture) >= DateTimeOffset.Parse(secondBody.GetProperty("since").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Post_LeavesTheAuditChainVerifiable()
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Request(HttpMethod.Post, Route));
        var verify = host.Audit.Verify();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(verify.Ok, verify.Why);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task RequiresOwnerAuth(string? token)
    {
        await using var host = await StartAsync();

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using var request = host.Request(method, Route, bearer: false);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(host.SentEntries);
    }

    [Fact]
    public async Task ANonOwnerOrigin_IsRefused_AndNothingIsAppended()
    {
        await using var host = await StartAsync();

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
            {
                using var response = await host.SendAsync(host.Request(method, Route, origin: origin));
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        }

        using var missingOrigin = await host.SendAsync(host.Request(HttpMethod.Get, Route, origin: null));
        Assert.Equal(HttpStatusCode.BadRequest, missingOrigin.StatusCode);
        Assert.Empty(host.SentEntries);
    }

    public static TheoryData<string> HostileFeedbackBodies() => new()
    {
        """{"type":"no_such_type","value":"utile"}""",
        """{"type":"goal_stalled","value":"boh"}""",
        """{"type":"goal_stalled","value":"%LONG%"}""".Replace("%LONG%", new string('x', 10_000), StringComparison.Ordinal),
        """{"type":"%LONG%","value":"utile"}""".Replace("%LONG%", new string('t', 10_000), StringComparison.Ordinal),
        """{"type":"goal_stalled\u0000","value":"utile"}""",
        """{"type":"goal_stalled","value":"utile\u0000"}""",
        "{\"type\":\"goal_stalled\",\"value\":\"utile\"",
        "not json at all",
        """{"type":"goal_stalled"}""",
        """{"value":"utile"}""",
        """{"type":null,"value":null}""",
        """{"type":1,"value":2}""",
        "[]",
        "null",
    };

    [Fact]
    public async Task Feedback_post_stores_type_and_value()
    {
        await using var host = await StartAsync();

        using var first = await host.SendAsync(host.Post(FeedbackRoute, """{"type":"goal_stalled","value":"non_utile"}"""));
        var firstBody = await ReadJsonAsync(first);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(("goal_stalled", "non_utile"), (firstBody.GetProperty("type").GetString(), firstBody.GetProperty("value").GetString()));
        Assert.True(DateTimeOffset.TryParse(firstBody.GetProperty("updated_at").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _), "updated_at must be an ISO time");
        var store = host.Services.GetRequiredService<CardFeedbackStore>();
        var stored = Assert.Single(store.List());
        Assert.Equal((ActionCardType.GoalStalled, "non_utile"), (stored.Type, stored.Value));

        // The last feedback of a type wins; still one row.
        using var second = await host.SendAsync(host.Post(FeedbackRoute, """{"type":"goal_stalled","value":"nascondi"}"""));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var again = Assert.Single(store.List());
        Assert.Equal("nascondi", again.Value);
    }

    [Theory]
    [MemberData(nameof(HostileFeedbackBodies))]
    public async Task Feedback_rejects_unknown_type_or_value(string body)
    {
        await using var host = await StartAsync();

        using var response = await host.SendAsync(host.Post(FeedbackRoute, body));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, "expected 400, observed " + (int)response.StatusCode);
        Assert.DoesNotContain("xxxxxxxx", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tttttttt", text, StringComparison.Ordinal);
        Assert.Empty(host.Services.GetRequiredService<CardFeedbackStore>().List());
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Action == FeedbackAction && r.Outcome == "ok");
        if (text.Contains("tipo di carta o valore non riconosciuto", StringComparison.Ordinal))
        {
            // The refusal of our own validation is audited as a deny with a fixed reason, never the received type or value.
            var deny = Assert.Single(host.Audit.ReadAll(), r => r.Action == FeedbackAction);
            Assert.Equal("deny", deny.Outcome);
            Assert.Equal("invalid feedback", deny.Reason);
            Assert.DoesNotContain("xxxxxxxx", deny.Detail + deny.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain("tttttttt", deny.Detail + deny.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Preferences_lists_and_reset_clears()
    {
        await using var host = await StartAsync();
        using (var empty = await host.SendAsync(host.Request(HttpMethod.Get, PreferencesRoute)))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            Assert.Equal(0, (await ReadJsonAsync(empty)).GetProperty("preferences").GetArrayLength());
        }

        (await host.SendAsync(host.Post(FeedbackRoute, """{"type":"goal_stalled","value":"utile"}"""))).Dispose();
        (await host.SendAsync(host.Post(FeedbackRoute, """{"type":"budget_near_cap","value":"nascondi"}"""))).Dispose();

        using var listed = await host.SendAsync(host.Request(HttpMethod.Get, PreferencesRoute));
        var items = (await ReadJsonAsync(listed)).GetProperty("preferences").EnumerateArray().ToList();
        Assert.Equal(new[] { "budget_near_cap", "goal_stalled" }, items.Select(i => i.GetProperty("type").GetString()).ToArray());
        Assert.Equal(new[] { "nascondi", "utile" }, items.Select(i => i.GetProperty("value").GetString()).ToArray());
        Assert.All(items, i => Assert.True(DateTimeOffset.TryParse(i.GetProperty("updated_at").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)));

        using var reset = await host.SendAsync(host.Post(ResetRoute, "{}"));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(2, (await ReadJsonAsync(reset)).GetProperty("removed").GetInt32());
        using var after = await host.SendAsync(host.Request(HttpMethod.Get, PreferencesRoute));
        Assert.Equal(0, (await ReadJsonAsync(after)).GetProperty("preferences").GetArrayLength());

        using var again = await host.SendAsync(host.Post(ResetRoute, "{}"));
        Assert.Equal(0, (await ReadJsonAsync(again)).GetProperty("removed").GetInt32());
    }

    [Theory]
    [InlineData("POST", FeedbackRoute)]
    [InlineData("GET", PreferencesRoute)]
    [InlineData("POST", ResetRoute)]
    public async Task CardRoutes_require_owner(string method, string route)
    {
        await using var host = await StartAsync();
        var store = host.Services.GetRequiredService<CardFeedbackStore>();
        store.Set(ActionCardType.GoalStalled, "utile", DateTimeOffset.UtcNow);

        foreach (var token in new string?[] { null, "wrong-token" })
        {
            using var request = host.Request(new HttpMethod(method), route, bearer: false);
            if (method == "POST")
            {
                request.Content = new StringContent("""{"type":"goal_stalled","value":"nascondi"}""", Encoding.UTF8, "application/json");
            }

            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await host.SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, "expected 401, observed " + (int)response.StatusCode);
        }

        var row = Assert.Single(store.List());
        Assert.Equal("utile", row.Value);
        Assert.DoesNotContain(host.Audit.ReadAll(), r => r.Action.StartsWith("summary.cards", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CardRoutes_refuse_non_owner_origin()
    {
        await using var host = await StartAsync();
        var store = host.Services.GetRequiredService<CardFeedbackStore>();
        store.Set(ActionCardType.GoalStalled, "utile", DateTimeOffset.UtcNow);

        var expectedDenied = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, route) in new[] { (HttpMethod.Post, FeedbackRoute), (HttpMethod.Get, PreferencesRoute), (HttpMethod.Post, ResetRoute) })
            {
                using var request = host.Request(method, route, origin: origin);
                if (method == HttpMethod.Post)
                {
                    request.Content = new StringContent("""{"type":"goal_stalled","value":"SECRET-BODY-TEXT"}""", Encoding.UTF8, "application/json");
                }

                using var response = await host.SendAsync(request);
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {route} as {origin}: expected 403, observed {(int)response.StatusCode}");
                expectedDenied++;
                var denied = host.Audit.ReadAll().Where(r => r.Action == DeniedAction).ToList();
                Assert.True(denied.Count == expectedDenied, $"{method} {route} as {origin}: expected {expectedDenied} deny records, observed {denied.Count}");
                Assert.EndsWith(route["/v1/assistant".Length..], denied[^1].Detail, StringComparison.Ordinal);
            }
        }

        var row = Assert.Single(store.List());
        Assert.Equal("utile", row.Value);
        var records = host.Audit.ReadAll().Where(r => r.Action.StartsWith("summary.cards", StringComparison.Ordinal)).ToList();
        Assert.All(records, r =>
        {
            Assert.Equal(DeniedAction, r.Action);
            Assert.Equal("deny", r.Outcome);
            Assert.Equal("origin is not owner_command", r.Reason);
            Assert.DoesNotContain("SECRET-BODY-TEXT", r.Detail + r.Reason, StringComparison.Ordinal);
        });

        // The summary routes keep their own 403 and write no card deny record.
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using var response = await host.SendAsync(host.Request(method, Route, origin: "untrusted_content"));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Equal(expectedDenied, host.Audit.ReadAll().Count(r => r.Action == DeniedAction));
    }

    [Fact]
    public async Task Feedback_not_saved_when_audit_fails()
    {
        await using var host = await StartAsync(failingAudit: true);
        var store = host.Services.GetRequiredService<CardFeedbackStore>();

        using var response = await host.SendAsync(host.Post(FeedbackRoute, """{"type":"goal_stalled","value":"nascondi"}"""));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.InternalServerError, "expected 500, observed " + (int)response.StatusCode);
        Assert.Contains("non salvat", text, StringComparison.Ordinal);
        Assert.DoesNotContain("disk full", text, StringComparison.Ordinal);
        Assert.Empty(store.List());
    }

    [Fact]
    public async Task Reset_keeps_preferences_when_audit_fails()
    {
        await using var host = await StartAsync(failingAudit: true);
        var store = host.Services.GetRequiredService<CardFeedbackStore>();
        store.Set(ActionCardType.GoalStalled, "nascondi", DateTimeOffset.UtcNow);

        using var response = await host.SendAsync(host.Post(ResetRoute, "{}"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.InternalServerError, "expected 500, observed " + (int)response.StatusCode);
        Assert.DoesNotContain("disk full", text, StringComparison.Ordinal);
        Assert.Equal("nascondi", Assert.Single(store.List()).Value);
    }

    [Theory]
    [InlineData(FeedbackRoute, """{"type":"goal_stalled","value":"nascondi"}""", FeedbackAction)]
    [InlineData(ResetRoute, "{}", ResetAction)]
    public async Task Feedback_store_failure_returns_fixed_message_and_audits_error(string route, string body, string action)
    {
        await using var host = await StartAsync();
        var paths = host.Services.GetRequiredService<AssistantDataPaths>();
        _ = host.Services.GetRequiredService<CardFeedbackStore>();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE summary_card_feedback;";
            drop.ExecuteNonQuery();
        }

        using var response = await host.SendAsync(host.Post(route, body));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.InternalServerError, "expected 500, observed " + (int)response.StatusCode);
        Assert.DoesNotContain("summary_card_feedback", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SqliteException", text, StringComparison.Ordinal);
        Assert.Contains("Riprova", text, StringComparison.Ordinal);
        var error = Assert.Single(host.Audit.ReadAll(), r => r.Action == action && r.Outcome == "error");
        Assert.DoesNotContain("summary_card_feedback", error.Detail + error.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Feedback_audit_carries_only_type_and_value()
    {
        await using var host = await StartAsync();

        (await host.SendAsync(host.Post(FeedbackRoute, """{"type":"approvals_waiting","value":"non_utile"}"""))).Dispose();
        (await host.SendAsync(host.Post(ResetRoute, "{}"))).Dispose();

        var feedback = Assert.Single(host.Audit.ReadAll(), r => r.Action == FeedbackAction);
        Assert.Equal("ok", feedback.Outcome);
        Assert.Equal("type=approvals_waiting value=non_utile", feedback.Detail);
        var reset = Assert.Single(host.Audit.ReadAll(), r => r.Action == ResetAction);
        Assert.Equal("ok", reset.Outcome);
        Assert.Equal("removed=1", reset.Detail);
    }

    [Fact]
    public async Task Morning_sent_audit_stays_counts_only_with_feedback()
    {
        await using var host = await StartAsync();
        var goal = host.Services.GetRequiredService<GoalService>().CreateGoal(new NewGoal("SECRET-GOAL-TITLE", 10, Deadline: DateTimeOffset.UtcNow.AddDays(1)));
        using (var before = await host.SendAsync(host.Request(HttpMethod.Get, Route)))
        {
            Assert.Single((await ReadJsonAsync(before)).GetProperty("cards").EnumerateArray());
        }

        using var posted = await host.SendAsync(host.Post(FeedbackRoute, """{"type":"goal_deadline_soon","value":"nascondi"}"""));
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        using var sent = await host.SendAsync(host.Request(HttpMethod.Post, Route));
        var body = await ReadJsonAsync(sent);

        // The wired source honours the feedback: the hidden type is gone from the response.
        Assert.Equal(0, body.GetProperty("cards").GetArrayLength());
        var entry = Assert.Single(host.SentEntries);
        Assert.Matches(@"^until=\S+ correlation=\S+ since=\S+ done=\d+ approvals=\d+ proposals=\d+ model_proposals=(\d+|unknown) opportunities=(\d+|unknown)$", entry.Detail);
        foreach (var forbidden in new[] { "SECRET-GOAL-TITLE", goal.Id, "deadline:", "goal_deadline_soon", "nascondi" })
        {
            Assert.DoesNotContain(forbidden, entry.Detail, StringComparison.Ordinal);
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<SummaryHost> StartAsync(bool failingAudit = false)
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: failingAudit
                ? services => services.Replace(ServiceDescriptor.Singleton<AuditLedger>(sp => new CardAuditRefusingLedger(sp.GetRequiredService<AssistantDataPaths>())))
                : null);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new SummaryHost(app, new Uri(address), token);
    }

    /// <summary>An audit ledger whose card writes fail (disk full), the other writes pass.</summary>
    private sealed class CardAuditRefusingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action.StartsWith("summary.cards", StringComparison.Ordinal) ? throw new IOException("disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    private sealed class SummaryHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        public SummaryHost(WebApplication app, Uri baseAddress, string token)
        {
            _app = app;
            Token = token;
            _client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(60) };
        }

        public string Token { get; }

        public IServiceProvider Services => _app.Services;

        public AuditLedger Audit => _app.Services.GetRequiredService<AuditLedger>();

        public IReadOnlyList<AuditRecord> SentEntries =>
            Audit.ReadAll().Where(r => r.Action == MorningSummaryService.SentAction).ToList();

        public HttpRequestMessage Request(HttpMethod method, string path, string? origin = "owner_command", bool bearer = true)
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

            return request;
        }

        public HttpRequestMessage Post(string path, string body)
        {
            var request = Request(HttpMethod.Post, path);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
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
