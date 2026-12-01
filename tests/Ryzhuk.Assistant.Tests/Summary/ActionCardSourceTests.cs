using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>FEATP1A: the action cards of the morning summary. Real stores in a temp directory, a controllable clock, no network.</summary>
public sealed class ActionCardSourceTests : IDisposable
{
    private const string GoalsPrefix = "/v1/assistant/goals/";
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-cards-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Now);
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly GoalService _goals;
    private readonly ApprovalStore _approvalStore;
    private readonly ApprovalsService _approvals;
    private readonly MissionStore _missions;
    private readonly BudgetService _budget;

    public ActionCardSourceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _goals = new GoalService(new GoalStore(_paths), _audit, _clock);
        _approvalStore = new ApprovalStore(_paths);
        _approvals = new ApprovalsService(_approvalStore, _audit, new AssistantEventBus());
        _missions = new MissionStore(_paths);
        _budget = new BudgetService(new BudgetStore(_paths), _audit, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public async Task Deadline_within_three_days_makes_a_card_for_active_goals_only()
    {
        var in2d1h = MakeGoal("Due tra due giorni", Now.AddDays(2).AddHours(1));
        var in3d = MakeGoal("Due tra tre giorni", Now.AddDays(3));
        var in3dPlus = MakeGoal("Due oltre i tre giorni", Now.AddDays(3).AddSeconds(1));
        var dueNow = MakeGoal("Scade adesso", Now);
        var in1h = MakeGoal("Scade tra un'ora", Now.AddHours(1));
        var overdue = MakeGoal("Gia scaduto", Now.AddDays(-1));
        MakeGoal("Senza scadenza", null);
        MakeGoal("In pausa", Now.AddDays(1), GoalStatuses.Paused);
        MakeGoal("Finito", Now.AddDays(1), GoalStatuses.Done);
        MakeGoal("Annullato", Now.AddDays(1), GoalStatuses.Cancelled);

        var window = await ListAsync();

        var cards = window.Items.Where(c => c.Type == ActionCardType.GoalDeadlineSoon).ToDictionary(c => c.Id, StringComparer.Ordinal);
        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Type}:{c.Text}"));
        Assert.True(cards.Count == 5, "expected 5 deadline cards, observed: " + observed);
        Assert.Equal("Scadenza tra 3 giorni", cards[DeadlineId(in2d1h)].Text);
        Assert.Equal("Scadenza tra 3 giorni", cards[DeadlineId(in3d)].Text);
        Assert.Equal("Scadenza entro 24 ore", cards[DeadlineId(dueNow)].Text);
        Assert.Equal("Scadenza entro 24 ore", cards[DeadlineId(in1h)].Text);
        Assert.Equal("Scadenza superata", cards[DeadlineId(overdue)].Text);
        Assert.False(cards.ContainsKey(DeadlineId(in3dPlus)), "a deadline beyond three days must not make a card");
        Assert.All(cards.Values, c =>
        {
            Assert.Equal(1, c.Priority);
            Assert.Equal("GET", c.ActionMethod);
            Assert.Equal(GoalsPrefix + c.Id["deadline:".Length..], c.ActionPath);
        });
        Assert.Equal(0, window.Others);
    }

    [Fact]
    public async Task Stalled_goal_uses_latest_goal_or_activity_update()
    {
        var stalled7 = MakeGoal("Fermo da sette giorni", null, at: Now.AddDays(-7));
        var stalled8 = MakeGoal("Fermo da otto giorni", null, at: Now.AddDays(-8).AddHours(-12));
        var almost = MakeGoal("Quasi fermo", null, at: Now.AddDays(-7).AddSeconds(1));
        var withActivity = MakeGoal("Con attivita recente", null, at: Now.AddDays(-10));
        _clock.Set(Now.AddDays(-1));
        _goals.AddActivity(new NewActivity(withActivity.Id, "Passo recente"));
        var withActivityUpdate = MakeGoal("Con attivita aggiornata", null, at: Now.AddDays(-10));
        _clock.Set(Now.AddDays(-10));
        var activity = _goals.AddActivity(new NewActivity(withActivityUpdate.Id, "Passo da aggiornare"));
        _clock.Set(Now.AddDays(-3));
        _goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));
        var updatedGoal = MakeGoal("Aggiornato di recente", null, at: Now.AddDays(-10));
        _clock.Set(Now.AddDays(-2));
        _goals.UpdateGoal(updatedGoal.Id, new GoalUpdate(Current: 1));
        MakeGoal("Fermo ma in pausa", null, GoalStatuses.Paused, at: Now.AddDays(-20));
        _clock.Set(Now);

        var window = await ListAsync();

        var cards = window.Items.Where(c => c.Type == ActionCardType.GoalStalled).ToDictionary(c => c.Id, StringComparer.Ordinal);
        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Type}:{c.Text}"));
        Assert.True(cards.Count == 2, "expected 2 stalled cards, observed: " + observed);
        Assert.Equal("Obiettivo fermo da 7 giorni", cards[StalledId(stalled7)].Text);
        Assert.Equal("Obiettivo fermo da 8 giorni", cards[StalledId(stalled8)].Text);
        Assert.False(cards.ContainsKey(StalledId(almost)));
        Assert.All(cards.Values, c =>
        {
            Assert.Equal(2, c.Priority);
            Assert.Equal("GET", c.ActionMethod);
            Assert.Equal(GoalsPrefix + c.Id["stalled:".Length..], c.ActionPath);
        });
    }

    [Fact]
    public async Task Approvals_waiting_counts_old_pending_and_awaiting_missions_excluding_expired()
    {
        // Real Enqueue (default 24h TTL): it stamps the real clock, so the moments under test are passed to the source as "now".
        Enqueue();
        Enqueue();
        var shortLived = Enqueue(TimeSpan.FromHours(1));
        var enqueued = DateTimeOffset.UtcNow;
        var at13h = enqueued.AddHours(13);

        Assert.DoesNotContain((await ListAsync(enqueued.AddHours(11))).Items, c => c.Type == ActionCardType.ApprovalsWaiting);

        Approval("appr-unreadable", at13h.AddHours(-48), at13h.AddHours(1), createdOverride: "not-a-date");
        Approval("appr-unreadable-expiry", at13h.AddHours(-48), at13h.AddHours(1), expiresOverride: "");
        Approval("appr-approved", at13h.AddHours(-48), at13h.AddHours(1), ApprovalState.Approved);
        _missions.Save(Mission("m-waiting", MissionStatus.AwaitingApproval, at13h.AddHours(-25)));
        _missions.Save(Mission("m-waiting-exactly-a-day", MissionStatus.AwaitingApproval, at13h.AddHours(-24)));
        _missions.Save(Mission("m-waiting-recent", MissionStatus.AwaitingApproval, at13h.AddHours(-23)));
        _missions.Save(Mission("m-running", MissionStatus.Running, at13h.AddHours(-48)));

        var window = await ListAsync(at13h);

        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Type}:{c.Text}"));
        var approvalsCard = Assert.Single(window.Items, c => c.Id == "approvals");
        Assert.True(approvalsCard.Text == "2 approvazioni aspettano da almeno 12 ore", "shortLived=" + shortLived.Id + ", observed: " + observed);
        Assert.Equal(ActionCardType.ApprovalsWaiting, approvalsCard.Type);
        Assert.Equal(1, approvalsCard.Priority);
        Assert.Null(approvalsCard.GoalTitle);
        Assert.Equal(("GET", "/v1/assistant/approvals"), (approvalsCard.ActionMethod, approvalsCard.ActionPath));
        var missionsCard = Assert.Single(window.Items, c => c.Id == "missions-awaiting");
        Assert.Equal("2 missioni aspettano la tua approvazione da più di un giorno", missionsCard.Text);

        // Every stored approval is past its 24h TTL: none counts, the missions still do.
        var later = await ListAsync(enqueued.AddHours(25));
        Assert.DoesNotContain(later.Items, c => c.Id == "approvals");
        Assert.Contains(later.Items, c => c.Id == "missions-awaiting");
    }

    [Fact]
    public async Task Approvals_and_missions_get_separate_cards_and_routes()
    {
        _missions.Save(Mission("m-one", MissionStatus.AwaitingApproval, Now.AddHours(-30)));

        var missionsOnly = await ListAsync();

        Assert.DoesNotContain(missionsOnly.Items, c => c.Id == "approvals");
        var missionCard = Assert.Single(missionsOnly.Items, c => c.Type == ActionCardType.ApprovalsWaiting);
        Assert.Equal(("missions-awaiting", "1 missione aspetta la tua approvazione da più di un giorno"), (missionCard.Id, missionCard.Text));
        Assert.Equal(("GET", "/v1/assistant/missions"), (missionCard.ActionMethod, missionCard.ActionPath));

        Enqueue();
        _missions.Save(Mission("m-two", MissionStatus.AwaitingApproval, Now.AddHours(-30)));
        var enqueued = DateTimeOffset.UtcNow;

        var both = await ListAsync(enqueued.AddHours(13));

        var waiting = both.Items.Where(c => c.Type == ActionCardType.ApprovalsWaiting).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(["approvals", "missions-awaiting"], waiting.Select(c => c.Id).ToList());
        Assert.Equal("1 approvazione aspetta da almeno 12 ore", waiting[0].Text);
        Assert.Equal(("GET", "/v1/assistant/approvals"), (waiting[0].ActionMethod, waiting[0].ActionPath));
        Assert.Equal("2 missioni aspettano la tua approvazione da più di un giorno", waiting[1].Text);
        Assert.Equal(("GET", "/v1/assistant/missions"), (waiting[1].ActionMethod, waiting[1].ActionPath));
    }

    [Fact]
    public async Task Goal_due_and_stalled_yields_two_cards_with_distinct_ids()
    {
        var goal = MakeGoal("Scade e fermo", Now.AddDays(1), at: Now.AddDays(-9));

        var window = await ListAsync();

        var cards = window.Items.Where(c => c.Type is ActionCardType.GoalDeadlineSoon or ActionCardType.GoalStalled).ToList();
        Assert.Equal(2, cards.Count);
        Assert.Equal(["deadline:" + goal.Id, "stalled:" + goal.Id], cards.OrderBy(c => c.Type).Select(c => c.Id).ToList());
        Assert.Equal(2, cards.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(cards, c => Assert.Equal(GoalsPrefix + goal.Id, c.ActionPath));
    }

    [Fact]
    public async Task Italian_texts_use_correct_forms()
    {
        var overdue = MakeGoal("Scaduto", Now.AddSeconds(-1));
        var in30m = MakeGoal("Tra mezz'ora", Now.AddMinutes(30));
        var in23h = MakeGoal("Tra 23 ore", Now.AddHours(23).AddMinutes(59));
        var in24h = MakeGoal("Tra 24 ore", Now.AddHours(24));
        var in24hPlus = MakeGoal("Poco oltre 24 ore", Now.AddHours(24).AddSeconds(1));
        var stalled = MakeGoal("Fermo", null, at: Now.AddDays(-7));
        SetBudget(perMonthEur: 100m);
        Spend(85m);

        var window = await ListAsync();

        Assert.Equal(0, window.Others); // the cap of seven must not hide a card under test
        var texts = window.Items.ToDictionary(c => c.Id, c => c.Text, StringComparer.Ordinal);
        Assert.Equal("Scadenza superata", texts[DeadlineId(overdue)]);
        Assert.Equal("Scadenza entro 24 ore", texts[DeadlineId(in30m)]);
        Assert.Equal("Scadenza entro 24 ore", texts[DeadlineId(in23h)]);
        Assert.Equal("Scadenza tra 1 giorno", texts[DeadlineId(in24h)]);
        Assert.Equal("Scadenza tra 2 giorni", texts[DeadlineId(in24hPlus)]);
        Assert.Equal("Obiettivo fermo da 7 giorni", texts[StalledId(stalled)]);
        Assert.Equal("Spesa del mese: 85% del tetto", texts["budget-month"]);
    }

    [Fact]
    public async Task Budget_card_at_eighty_percent_of_monthly_cap()
    {
        SetBudget(perMonthEur: 100m);
        Spend(79.99m);
        Assert.DoesNotContain((await ListAsync()).Items, c => c.Type == ActionCardType.BudgetNearCap);

        Spend(0.01m);
        var card = Assert.Single((await ListAsync()).Items, c => c.Type == ActionCardType.BudgetNearCap);
        Assert.Equal("Spesa del mese: 80% del tetto", card.Text);
        Assert.Equal(("budget-month", 2, "GET", "/v1/assistant/budget"), (card.Id, card.Priority, card.ActionMethod, card.ActionPath));
        Assert.Null(card.GoalTitle);

        Spend(9.99m);
        Assert.Equal("Spesa del mese: 89% del tetto", Assert.Single((await ListAsync()).Items, c => c.Type == ActionCardType.BudgetNearCap).Text);

        SetBudget(perMonthEur: null);
        Assert.DoesNotContain((await ListAsync()).Items, c => c.Type == ActionCardType.BudgetNearCap);

        var noBudget = new StoreActionCardSource(_goals, _approvals, _missions, null);
        Assert.DoesNotContain((await noBudget.ListAsync(Now, CancellationToken.None))!.Items, c => c.Type == ActionCardType.BudgetNearCap);
    }

    [Fact]
    public async Task Caps_at_seven_in_deterministic_order()
    {
        var deadlineIds = Enumerable.Range(0, 5).Select(i => MakeGoal("Scade " + i.ToString(CultureInfo.InvariantCulture), Now.AddDays(1)).Id).ToList();
        for (var i = 0; i < 3; i++)
        {
            MakeGoal("Fermo " + i.ToString(CultureInfo.InvariantCulture), null, at: Now.AddDays(-9));
        }

        Approval("appr-cap", Now.AddHours(-30), Now.AddHours(1));
        SetBudget(perMonthEur: 100m);
        Spend(85m);

        var first = await ListAsync();
        var second = await ListAsync();

        var expectedHead = deadlineIds.Order(StringComparer.Ordinal).ToList();
        var observed = string.Join(" | ", first.Items.Select(c => $"{c.Priority}:{c.Type}:{c.Id}"));
        Assert.True(first.Items.Count == 7, "expected 7 cards, observed: " + observed);
        Assert.Equal(3, first.Others);
        Assert.Equal(expectedHead.Select(id => "deadline:" + id).ToList(), first.Items.Take(5).Select(c => c.Id).ToList());
        Assert.All(first.Items.Take(5), c => Assert.Equal((ActionCardType.GoalDeadlineSoon, 1), (c.Type, c.Priority)));
        Assert.Equal((ActionCardType.ApprovalsWaiting, "approvals"), (first.Items[5].Type, first.Items[5].Id));
        Assert.Equal((ActionCardType.BudgetNearCap, "budget-month"), (first.Items[6].Type, first.Items[6].Id));
        Assert.Equal(first.Items.Select(c => c.Id), second.Items.Select(c => c.Id));
        Assert.Equal(first.Others, second.Others);
    }

    [Fact]
    public async Task Goal_title_is_cut_and_never_in_card_text()
    {
        var title = "Titolo-sk-test-SECRET123-" + new string('x', 140);
        var goal = MakeGoal(title, Now.AddDays(1));
        MakeGoal(title + "-fermo", null, at: Now.AddDays(-9));
        Approval("appr-title", Now.AddHours(-30), Now.AddHours(1));

        var window = await ListAsync();

        var goalCards = window.Items.Where(c => c.Type is ActionCardType.GoalDeadlineSoon or ActionCardType.GoalStalled).ToList();
        Assert.Equal(2, goalCards.Count);
        Assert.All(goalCards, c => Assert.True(c.GoalTitle is { Length: 80 } t && title.StartsWith(t, StringComparison.Ordinal), "goal_title observed: " + c.GoalTitle));
        Assert.Equal(title[..80], window.Items.Single(c => c.Id == DeadlineId(goal)).GoalTitle);
        Assert.All(window.Items, c =>
        {
            Assert.DoesNotContain("Titolo", c.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET", c.Text, StringComparison.Ordinal);
        });
        Assert.Null(window.Items.Single(c => c.Type == ActionCardType.ApprovalsWaiting).GoalTitle);
    }

    [Fact]
    public async Task Empty_world_yields_an_empty_window_and_not_null()
    {
        var window = await ListAsync();

        Assert.Empty(window.Items);
        Assert.Equal(0, window.Others);
    }

    [Fact]
    public async Task Failing_source_yields_null_cards()
    {
        var stub = new FakeCards(Task.FromResult<ActionCardWindow?>(new ActionCardWindow([new ActionCard("approvals", ActionCardType.ApprovalsWaiting, 1, "2 approvazioni aspettano da almeno 12 ore", null, "GET", "/v1/assistant/approvals")], 4)));

        var working = await Service(stub).BuildAsync(Now.AddHours(-1), Now, CancellationToken.None);
        Assert.Equal(("approvals", 4), (Assert.Single(working.Cards!).Id, working.CardsOther));
        Assert.Equal(Now, stub.LastNow);

        var none = await Service(null).BuildAsync(Now.AddHours(-1), Now, CancellationToken.None);
        Assert.Empty(none.Cards!);
        Assert.Equal(0, none.CardsOther);

        var throwing = await Service(new FakeCards(Task.FromException<ActionCardWindow?>(new InvalidOperationException("C:\\secret\\path boom")))).BuildAsync(Now.AddHours(-1), Now, CancellationToken.None);
        Assert.Null(throwing.Cards);
        Assert.Equal(0, throwing.CardsOther);
        Assert.StartsWith("Buongiorno.", throwing.Text, StringComparison.Ordinal);

        var answeringNull = await Service(new FakeCards(Task.FromResult<ActionCardWindow?>(null))).BuildAsync(Now.AddHours(-1), Now, CancellationToken.None);
        Assert.Null(answeringNull.Cards);

        var brokenPaths = new AssistantDataPaths(Path.Combine(_root, "broken"));
        var brokenGoals = new GoalService(new GoalStore(brokenPaths), _audit, _clock);
        TestDirectories.ReplaceFileWithDirectory(brokenPaths.DatabasePath);
        var broken = new StoreActionCardSource(brokenGoals, _approvals, _missions, null);
        Assert.Null(await broken.ListAsync(Now, CancellationToken.None));
    }

    [Fact]
    public async Task Failing_source_logs_only_the_exception_type()
    {
        var brokenPaths = new AssistantDataPaths(Path.Combine(_root, "broken-log"));
        var brokenGoals = new GoalService(new GoalStore(brokenPaths), _audit, _clock);
        TestDirectories.ReplaceFileWithDirectory(brokenPaths.DatabasePath);
        var thrown = Record.Exception(() => brokenGoals.ListGoals(status: GoalStatuses.Active));
        Assert.NotNull(thrown);
        Assert.False(string.IsNullOrEmpty(thrown.Message));
        var logger = new CapturingLogger<StoreActionCardSource>();

        var window = await new StoreActionCardSource(brokenGoals, _approvals, _missions, null, logger).ListAsync(Now, CancellationToken.None);

        Assert.Null(window);
        var entry = Assert.Single(logger.Entries);
        Assert.Contains(thrown.GetType().Name, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(thrown.Message, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(brokenPaths.DatabasePath, entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Cancellation_propagates_from_the_card_source()
    {
        var cancelling = new FakeCards(Task.FromCanceled<ActionCardWindow?>(new CancellationToken(canceled: true)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(cancelling).BuildAsync(Now.AddHours(-1), Now, CancellationToken.None));
    }

    [Fact]
    public async Task Hidden_type_is_never_shown_nor_counted()
    {
        // Eight deadline cards (one more than fit) and one budget card.
        for (var i = 0; i < 8; i++)
        {
            MakeGoal("Scade presto " + i.ToString(CultureInfo.InvariantCulture), Now.AddDays(1));
        }

        SetBudget(perMonthEur: 100m);
        Spend(85m);
        var before = await ListAsync(feedback: NewFeedback());
        Assert.True(before.Items.Count == 7 && before.Others == 2, "baseline expected 7 shown and 2 others, observed " + before.Items.Count + "/" + before.Others);

        var feedback = NewFeedback();
        feedback.Set(ActionCardType.GoalDeadlineSoon, CardFeedbackValues.Hide, Now);
        var window = await ListAsync(feedback: feedback);

        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Type}"));
        Assert.True(window.Items.Count == 1 && window.Items[0].Type == ActionCardType.BudgetNearCap, "expected only the budget card, observed: " + observed);
        Assert.Equal(0, window.Others);
    }

    [Fact]
    public async Task NonUtile_lowers_priority_one_step_bounded()
    {
        var goal = MakeGoal("Fermo e in scadenza", Now.AddDays(1), at: Now.AddDays(-8));
        SetBudget(perMonthEur: 100m);
        Spend(85m);
        var feedback = NewFeedback();
        feedback.Set(ActionCardType.BudgetNearCap, CardFeedbackValues.NotUseful, Now);
        feedback.Set(ActionCardType.GoalDeadlineSoon, CardFeedbackValues.NotUseful, Now);

        var window = await ListAsync(feedback: feedback);

        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Priority}"));
        Assert.True(
            window.Items.Select(c => (c.Id, c.Priority)).SequenceEqual([(DeadlineId(goal), 2), (StalledId(goal), 2), ("budget-month", 3)]),
            "observed: " + observed);
    }

    [Fact]
    public async Task Utile_raises_priority_one_step_bounded()
    {
        var goal = MakeGoal("Fermo e in scadenza", Now.AddDays(1), at: Now.AddDays(-8));
        SetBudget(perMonthEur: 100m);
        Spend(85m);
        var feedback = NewFeedback();
        feedback.Set(ActionCardType.GoalStalled, CardFeedbackValues.Useful, Now);
        feedback.Set(ActionCardType.GoalDeadlineSoon, CardFeedbackValues.Useful, Now);

        var window = await ListAsync(feedback: feedback);

        var observed = string.Join(" | ", window.Items.Select(c => $"{c.Id}:{c.Priority}"));
        Assert.True(
            window.Items.Select(c => (c.Id, c.Priority)).SequenceEqual([(DeadlineId(goal), 1), (StalledId(goal), 1), ("budget-month", 2)]),
            "observed: " + observed);
    }

    [Fact]
    public async Task No_feedback_keeps_FEATP1A_order()
    {
        var goal = MakeGoal("Fermo e in scadenza", Now.AddDays(1), at: Now.AddDays(-8));
        SetBudget(perMonthEur: 100m);
        Spend(85m);

        var without = await ListAsync();
        var emptyStore = await ListAsync(feedback: NewFeedback());

        var expected = new[] { (DeadlineId(goal), 1), ("budget-month", 2), (StalledId(goal), 2) };
        Assert.True(without.Items.Select(c => (c.Id, c.Priority)).SequenceEqual(expected), "without store: " + string.Join(" | ", without.Items.Select(c => $"{c.Id}:{c.Priority}")));
        Assert.True(emptyStore.Items.Select(c => (c.Id, c.Priority)).SequenceEqual(expected), "empty store: " + string.Join(" | ", emptyStore.Items.Select(c => $"{c.Id}:{c.Priority}")));
        Assert.Equal(0, emptyStore.Others);
    }

    [Fact]
    public async Task Drift_card_appears_and_can_be_hidden()
    {
        var spans = new SpanStore(_paths);
        for (var day = 0; day <= 14; day++)
        {
            for (var i = 0; i < 100; i++)
            {
                var errors = day == 0 ? 9 : 2;
                var id = day.ToString("x2", CultureInfo.InvariantCulture) + i.ToString("x4", CultureInfo.InvariantCulture);
                var attrs = new Dictionary<string, string> { [SpanAttributes.Outcome] = i < errors ? "failed" : "completed" };
                spans.Insert(new SpanRecord("t" + id, "s" + id, null, SpanKinds.ExecutorCall, Now.AddDays(-day).AddHours(-12).AddSeconds(i), 10, attrs));
            }
        }

        var sentinel = new DriftSentinel(spans, _clock);
        var withoutSentinel = await ListAsync();
        Assert.DoesNotContain(withoutSentinel.Items, c => c.Type == ActionCardType.Drift);

        var window = await ListAsync(drift: sentinel);
        var card = Assert.Single(window.Items, c => c.Type == ActionCardType.Drift);
        Assert.Equal("drift:errors", card.Id);
        Assert.Equal(2, card.Priority);
        Assert.Equal("Da ieri gli errori di esecutori e modelli sono passati dal 2% al 9%", card.Text);
        Assert.Null(card.GoalTitle);
        Assert.Equal("GET", card.ActionMethod);
        Assert.Equal("/v1/assistant/traces", card.ActionPath);

        var feedback = NewFeedback();
        feedback.Set(ActionCardType.Drift, CardFeedbackValues.Hide, Now);
        var hidden = await ListAsync(feedback: feedback, drift: sentinel);
        Assert.DoesNotContain(hidden.Items, c => c.Type == ActionCardType.Drift);
        Assert.Equal(0, hidden.Others);
    }

    [Fact]
    public async Task Failing_span_store_drops_only_the_drift_cards()
    {
        var goal = MakeGoal("Scade presto", Now.AddDays(1));
        var spans = new SpanStore(_paths);
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString()))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE trace_spans";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var logger = new CapturingLogger<StoreActionCardSource>();
        var source = new StoreActionCardSource(_goals, _approvals, _missions, _budget, logger, drift: new DriftSentinel(spans, _clock));
        var window = await source.ListAsync(Now, CancellationToken.None);

        Assert.NotNull(window);
        Assert.Contains(window.Items, c => c.Id == DeadlineId(goal));
        Assert.DoesNotContain(window.Items, c => c.Type == ActionCardType.Drift);
        var entry = Assert.Single(logger.Entries);
        Assert.Contains(nameof(SqliteException), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("trace_spans", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);

        // A hidden type skips the scan altogether: the broken store is never read, so nothing is logged.
        var feedback = NewFeedback();
        feedback.Set(ActionCardType.Drift, CardFeedbackValues.Hide, Now);
        var hiddenLogger = new CapturingLogger<StoreActionCardSource>();
        var hidden = await new StoreActionCardSource(_goals, _approvals, _missions, _budget, hiddenLogger, feedback, new DriftSentinel(spans, _clock)).ListAsync(Now, CancellationToken.None);
        Assert.NotNull(hidden);
        Assert.Empty(hiddenLogger.Entries);
    }

    private CardFeedbackStore NewFeedback() => new(_paths);

    private static string DeadlineId(Goal goal) => "deadline:" + goal.Id;

    private static string StalledId(Goal goal) => "stalled:" + goal.Id;

    private ApprovalItemDto Enqueue(TimeSpan? ttl = null) =>
        _approvals.Enqueue(ApprovalKind.Approval, "res-" + Guid.NewGuid().ToString("n"), "hash", "assistant", "test", "test.action", "{}", false, ttl);

    private Goal MakeGoal(string title, DateTimeOffset? deadline, string status = GoalStatuses.Active, DateTimeOffset? at = null)
    {
        _clock.Set(at ?? Now);
        try
        {
            return _goals.CreateGoal(new NewGoal(title, 10, Deadline: deadline, Status: status));
        }
        finally
        {
            _clock.Set(Now);
        }
    }

    private void Approval(string id, DateTimeOffset created, DateTimeOffset expires, ApprovalState state = ApprovalState.Pending, string? createdOverride = null, string? expiresOverride = null) =>
        _approvalStore.Insert(new ApprovalRecord
        {
            Id = id,
            Kind = ApprovalKind.Approval,
            ResourceRef = "res-" + id,
            State = state,
            RequestedBy = "assistant",
            Reason = "test",
            CreatedAt = createdOverride ?? created.ToString("O", CultureInfo.InvariantCulture),
            ExpiresAt = expiresOverride ?? expires.ToString("O", CultureInfo.InvariantCulture),
            ActionKind = "test.action",
            PayloadJson = "{}",
        });

    private void SetBudget(decimal? perMonthEur) =>
        _budget.UpdateSettings(new BudgetSettingsUpdate(1000m, "within_limit", null, null, perMonthEur, null, "Mac Studio", 0m), Owner, "c");

    private void Spend(decimal eur) =>
        _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, eur, DateOnly.FromDateTime(Now.UtcDateTime), "spesa", null, null, null), Owner, "c");

    private async Task<ActionCardWindow> ListAsync(DateTimeOffset? now = null, CardFeedbackStore? feedback = null, DriftSentinel? drift = null) =>
        (await new StoreActionCardSource(_goals, _approvals, _missions, _budget, feedback: feedback, drift: drift).ListAsync(now ?? Now, CancellationToken.None))!;

    private MorningSummaryService Service(IActionCardSource? cards) =>
        new(_audit, _approvals, new ConversationStore(_paths), _missions, new NoModelProposals(), _clock, cards: cards);

    private static MissionRecord Mission(string id, MissionStatus status, DateTimeOffset updatedAt) => new()
    {
        Id = id,
        Goal = "goal",
        WorkingFolder = "work",
        Branch = "b",
        BudgetCapEur = 1m,
        AcceptanceCriteria = [],
        Status = status,
        TranscriptJson = "[]",
        CreatedAt = updatedAt.ToString("O", CultureInfo.InvariantCulture),
        UpdatedAt = updatedAt.ToString("O", CultureInfo.InvariantCulture),
    };

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Set(DateTimeOffset value) => _now = value;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private sealed class FakeCards(Task<ActionCardWindow?> answer) : IActionCardSource
    {
        public DateTimeOffset? LastNow { get; private set; }

        public Task<ActionCardWindow?> ListAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            LastNow = now;
            return answer;
        }
    }

    private sealed class NoModelProposals : IPendingModelProposalSource
    {
        public Task<int?> CountApplicableAsync(CancellationToken cancellationToken) => Task.FromResult<int?>(0);
    }
}
