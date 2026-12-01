using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>TASK046C3: the orchestrator lines of the morning summary (verified steps, steps waiting for the owner, spend against the limits).</summary>
public sealed class MorningSummaryOrchestratorTests : IDisposable
{
    private const string Planted = "sk-test-SECRET123"; // fake, secret-shaped test value
    private const string Markup = "<b>TITOLO-9f2c</b>";

    private readonly ExecutorRig _rig = new();
    private readonly GoalService _goals;
    private readonly string _brokenRoot = Path.Combine(Path.GetTempPath(), "rz-morning-orch-" + Guid.NewGuid().ToString("n"));

    public MorningSummaryOrchestratorTests()
    {
        _goals = new GoalService(new GoalStore(_rig.Paths), _rig.Audit, _rig.Time);
        Directory.CreateDirectory(_brokenRoot);
    }

    public void Dispose()
    {
        _rig.Dispose();
        TestDirectories.DeleteRecursive(_brokenRoot);
    }

    [Fact]
    public async Task Counts_verified_waiting_and_failed_steps_of_active_goals_only()
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo attivo", 10));
        Step(goal, "run-000000000001", ExecutionStatus.Completed, AgentCertainty.Alta);
        Step(goal, "run-000000000002", ExecutionStatus.Completed, AgentCertainty.Media);
        Step(goal, "run-000000000003", ExecutionStatus.ApprovalRequired, null);
        Step(goal, "run-000000000004", ExecutionStatus.Failed, AgentCertainty.Bassa);
        Step(goal, "run-000000000005", ExecutionStatus.Refused, null);
        _goals.AddActivity(new NewActivity(goal.Id, "Mai delegata"));
        var paused = _goals.CreateGoal(new NewGoal("Obiettivo fermo", 10));
        Step(paused, "run-000000000006", ExecutionStatus.Completed, AgentCertainty.Alta);
        Step(paused, "run-000000000007", ExecutionStatus.ApprovalRequired, null);
        _goals.UpdateGoal(paused.Id, new GoalUpdate(Status: GoalStatuses.Paused));

        var summary = await BuildAsync(Service());

        Assert.NotNull(summary.Orchestrator);
        Assert.Equal((1, 1, 1, 2), (summary.Orchestrator.ActiveGoals, summary.Orchestrator.Verified, summary.Orchestrator.Waiting, summary.Orchestrator.Failed));
        Assert.Contains("Orchestratore: 1 obiettivi attivi, 1 passi verificati, 1 in attesa di te, 2 falliti\n", summary.Text, StringComparison.Ordinal);
        Assert.False(summary.Orchestrator.Partial);
    }

    [Fact]
    public async Task A_capped_overview_marks_the_counts_as_partial_never_exact()
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo lungo", 10));
        for (var i = 0; i <= OrchestratorOverview.MaxStepsPerGoal; i++)
        {
            _goals.AddActivity(new NewActivity(goal.Id, "Passo " + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var summary = await BuildAsync(Service());

        Assert.True(summary.Orchestrator!.Partial);
        Assert.Contains("Orchestratore: 1 obiettivi attivi, 0 passi verificati, 0 in attesa di te, 0 falliti (parziale: almeno)\n", summary.Text, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(summary), RyzhukJson.Options));
        Assert.True(json.RootElement.GetProperty("orchestrator").GetProperty("partial").GetBoolean());
    }

    [Fact]
    public async Task Spend_today_and_this_month_is_shown_against_each_limit()
    {
        _rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, 5m, 40m, null, "Mac Studio", 0m), ExecutorRig.Owner, "c");
        var today = DateOnly.FromDateTime(_rig.Time.GetUtcNow().UtcDateTime);
        _rig.Budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 1.5m, today, "oggi", null, null, null), ExecutorRig.Owner, "c");
        _rig.Budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 10m, new DateOnly(today.Year, today.Month, 1), "inizio mese", null, null, null), ExecutorRig.Owner, "c");

        var summary = await BuildAsync(Service());

        Assert.Equal((150L, (long?)500, 1150L, (long?)4000), (summary.Orchestrator!.DaySpentCents, summary.Orchestrator.DayLimitCents, summary.Orchestrator.MonthSpentCents, summary.Orchestrator.MonthLimitCents));
        Assert.Contains("- spesa di oggi: 1,50 € su un tetto di 5,00 €\n", summary.Text, StringComparison.Ordinal);
        Assert.Contains("- spesa del mese: 11,50 € su un tetto di 40,00 €\n", summary.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Null_limits_say_nessun_tetto()
    {
        _rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, null, null, null, "Mac Studio", 0m), ExecutorRig.Owner, "c");

        var summary = await BuildAsync(Service());

        Assert.Equal(((long?)null, (long?)null), (summary.Orchestrator!.DayLimitCents, summary.Orchestrator.MonthLimitCents));
        Assert.Contains("- spesa di oggi: 0,00 € (nessun tetto)\n", summary.Text, StringComparison.Ordinal);
        Assert.Contains("- spesa del mese: 0,00 € (nessun tetto)\n", summary.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_throwing_overview_makes_the_line_unavailable_and_leaves_the_rest_unchanged()
    {
        var brokenPaths = new AssistantDataPaths(_brokenRoot);
        var brokenGoals = new GoalService(new GoalStore(brokenPaths), _rig.Audit, _rig.Time);
        TestDirectories.ReplaceFileWithDirectory(brokenPaths.DatabasePath);
        var broken = new OrchestratorOverview(brokenGoals, _rig.AgentMessages, _rig.Store);
        Assert.ThrowsAny<Exception>(() => broken.Build());

        var baseline = await BuildAsync(Service(overview: null, budget: null));
        var summary = await BuildAsync(Service(overview: broken));

        AssertUnavailable(summary, baseline);
    }

    [Fact]
    public async Task A_throwing_budget_read_makes_the_line_unavailable_and_leaves_the_rest_unchanged()
    {
        var brokenPaths = new AssistantDataPaths(_brokenRoot);
        var brokenBudget = new BudgetService(new BudgetStore(brokenPaths), _rig.Audit, _rig.Time);
        TestDirectories.ReplaceFileWithDirectory(brokenPaths.DatabasePath);
        Assert.ThrowsAny<Exception>(() => brokenBudget.GetSpendAgainstLimits());

        var baseline = await BuildAsync(Service(overview: null, budget: null));
        var summary = await BuildAsync(Service(budget: brokenBudget));

        AssertUnavailable(summary, baseline);
    }

    [Fact]
    public async Task Goal_and_activity_titles_never_reach_the_summary_text()
    {
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo " + Planted + " " + Markup, 10));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Passo " + Planted + " " + Markup));
        Delegate(goal, activity, "run-000000000008", ExecutionStatus.ApprovalRequired, null);

        var summary = await BuildAsync(Service());

        Assert.Equal(1, summary.Orchestrator!.Waiting);
        Assert.DoesNotContain(Planted, summary.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("TITOLO-9f2c", summary.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", summary.Text, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(summary), RyzhukJson.Options);
        Assert.DoesNotContain(Planted, json, StringComparison.Ordinal);
        Assert.DoesNotContain("TITOLO-9f2c", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_carries_counts_and_amounts_or_an_explicit_null()
    {
        _rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, 5m, null, null, "Mac Studio", 0m), ExecutorRig.Owner, "c");
        var goal = _goals.CreateGoal(new NewGoal("Obiettivo", 10));
        Step(goal, "run-000000000009", ExecutionStatus.Completed, AgentCertainty.Alta);

        using var available = JsonDocument.Parse(JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(await BuildAsync(Service())), RyzhukJson.Options));
        using var missing = JsonDocument.Parse(JsonSerializer.Serialize(MorningSummaryEndpoints.ToJson(await BuildAsync(Service(overview: null, budget: null))), RyzhukJson.Options));

        var orchestrator = available.RootElement.GetProperty("orchestrator");
        Assert.Equal((1, 1, 0, 0, 500L, JsonValueKind.Null), (
            orchestrator.GetProperty("active_goals").GetInt32(),
            orchestrator.GetProperty("verified").GetInt32(),
            orchestrator.GetProperty("waiting").GetInt32(),
            orchestrator.GetProperty("failed").GetInt32(),
            orchestrator.GetProperty("day_limit_cents").GetInt64(),
            orchestrator.GetProperty("month_limit_cents").ValueKind));
        Assert.Equal(0L, orchestrator.GetProperty("day_spent_cents").GetInt64());
        Assert.Equal(JsonValueKind.Null, missing.RootElement.GetProperty("orchestrator").ValueKind);
    }

    [Fact]
    public async Task Goal_titles_never_reach_tray_text_or_audit()
    {
        var title = "Obiettivo " + Planted + " " + Markup;
        var goal = _goals.CreateGoal(new NewGoal(title, 10, Deadline: _rig.Time.GetUtcNow().AddDays(1)));
        var source = new StoreActionCardSource(_goals, _rig.Approvals, new MissionStore(_rig.Paths), _rig.Budget);
        var service = new MorningSummaryService(_rig.Audit, _rig.Approvals, new ConversationStore(_rig.Paths), new MissionStore(_rig.Paths), new NoModelProposals(), _rig.Time, null, null, null, source);

        var summary = await service.SendAsync("owner", "corr-cards", CancellationToken.None);

        var card = Assert.Single(summary.Cards!);
        Assert.Equal(("deadline:" + goal.Id, ActionCardType.GoalDeadlineSoon), (card.Id, card.Type));
        Assert.Contains("SECRET123", card.GoalTitle, StringComparison.Ordinal);
        var sent = _rig.Audit.ReadAll().Where(r => r.Action == MorningSummaryService.SentAction).ToList();
        Assert.Single(sent);
        foreach (var leaked in new[] { Planted, "TITOLO-9f2c", "<b>", "Obiettivo " })
        {
            Assert.DoesNotContain(leaked, summary.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(leaked, card.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(leaked, sent[0].Detail, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Default_wiring_without_overview_or_budget_still_builds_the_summary()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_rig.Audit);
        services.AddSingleton(_rig.Approvals);
        services.AddSingleton(new ConversationStore(_rig.Paths));
        services.AddSingleton(new MissionStore(_rig.Paths));
        services.AddSingleton<IPendingModelProposalSource>(new NoModelProposals());
        services.AddSingleton<MorningSummaryService>();
        using var provider = services.BuildServiceProvider();

        var summary = await provider.GetRequiredService<MorningSummaryService>().PreviewAsync(CancellationToken.None);

        Assert.Null(summary.Orchestrator);
        Assert.Contains("Orchestratore: non disponibile\n", summary.Text, StringComparison.Ordinal);
    }

    private static void AssertUnavailable(MorningSummary summary, MorningSummary baseline)
    {
        Assert.Null(summary.Orchestrator);
        Assert.Contains("Orchestratore: non disponibile\n", summary.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("obiettivi attivi", summary.Text, StringComparison.Ordinal);
        Assert.Equal(baseline.Text, summary.Text);
        Assert.Equal(baseline.Done, summary.Done);
        Assert.Equal((baseline.Pending.ApprovalCount, baseline.Pending.Proposals), (summary.Pending.ApprovalCount, summary.Pending.Proposals));
    }

    private void Step(Goal goal, string runId, ExecutionStatus status, string? certainty) =>
        Delegate(goal, _goals.AddActivity(new NewActivity(goal.Id, "Passo " + runId)), runId, status, certainty);

    private void Delegate(Goal goal, Activity activity, string runId, ExecutionStatus status, string? certainty)
    {
        var at = _rig.Time.GetUtcNow();
        _rig.AgentMessages.Append(new AgentMessage(AgentMessageStore.NewId(), at, AgentIds.Assistant, "anthropic-api", AgentMessageKinds.Request, goal.Id, activity.Id, "act:x", runId, null, "richiesta", "obiettivo 3 car."));
        _rig.AgentMessages.Append(new AgentMessage(AgentMessageStore.NewId(), at.AddSeconds(1), "anthropic-api", AgentIds.Assistant, AgentMessageKinds.Result, goal.Id, activity.Id, "act:x", runId, certainty, "risultato", "risposta 9 car."));
        _rig.Store.Insert(new ExecutionResult(runId, "anthropic-api", status, "ok", 0.01m, null, null, null, ExecutionVerdict.Unverified, at));
    }

    private MorningSummaryService Service() => Service(new OrchestratorOverview(_goals, _rig.AgentMessages, _rig.Store), _rig.Budget);

    private MorningSummaryService Service(OrchestratorOverview? overview) => Service(overview, _rig.Budget);

    private MorningSummaryService Service(BudgetService? budget) => Service(new OrchestratorOverview(_goals, _rig.AgentMessages, _rig.Store), budget);

    private MorningSummaryService Service(OrchestratorOverview? overview, BudgetService? budget) =>
        new(_rig.Audit, _rig.Approvals, new ConversationStore(_rig.Paths), new MissionStore(_rig.Paths), new NoModelProposals(), _rig.Time, null, overview, budget);

    private Task<MorningSummary> BuildAsync(MorningSummaryService service)
    {
        var now = _rig.Time.GetUtcNow();
        return service.BuildAsync(now.AddHours(-1), now, CancellationToken.None);
    }

    private sealed class NoModelProposals : IPendingModelProposalSource
    {
        public Task<int?> CountApplicableAsync(CancellationToken cancellationToken) => Task.FromResult<int?>(0);
    }
}
