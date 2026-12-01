using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>OBS1b: owner-set token/EUR caps per mission and per day, the pre-check with an estimate, the post-record, one 80% alert per mission/day and the pause when a cap is exceeded mid-step.</summary>
public sealed class UsageGuardTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly ActionOrigin Assistant = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-usage-" + Guid.NewGuid().ToString("n"));
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _bus = new();
    private readonly BudgetService _budget;
    private readonly UsageGuard _usage;

    public UsageGuardTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _usage = new UsageGuard(_paths, _audit, _clock, _bus);
        _budget = new BudgetService(new BudgetStore(_paths), _audit, _clock, _usage);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    private void SetMode(string mode, decimal? perDay = null) =>
        _budget.UpdateSettings(new BudgetSettingsUpdate(100m, mode, 50m, perDay, null, null, "Mac Studio", 0m), Owner, "c");

    private void SetCaps(long? missionCents, long? missionTokens, long? dayTokens) =>
        _usage.SetCaps(new UsageCaps(missionCents, missionTokens, dayTokens), Owner, "c");

    private int Alerts(string metric) => _usage.Alerts(50).Count(a => a.Metric == metric);

    [Fact]
    public void ByModel_returns_one_row_per_model_ordered_by_cents_then_source_over_an_inclusive_range()
    {
        _usage.Record("model-a", 100, 50, 30, new DateOnly(2026, 10, 1), null, 0, 0);
        _usage.Record("model-a", 10, 5, 20, new DateOnly(2026, 10, 2), "mis-1", 0, 0);
        _usage.Record("model-b", 7, 3, 90, new DateOnly(2026, 10, 2), null, 0, 0);
        _usage.Record("model-a", 1, 1, 500, new DateOnly(2026, 10, 3), null, 0, 0); // outside the range

        var rows = _usage.ByModel(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2));

        Assert.Equal(
            [new ModelUsage("model-b", 1, 7, 3, 90), new ModelUsage("model-a", 2, 110, 55, 50)],
            rows);
    }

    [Fact]
    public void ByModel_breaks_a_cents_tie_by_source_and_is_empty_when_nothing_is_booked()
    {
        Assert.Empty(_usage.ByModel(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));

        _usage.Record("zeta", 1, 1, 10, new DateOnly(2026, 10, 5), null, 0, 0);
        _usage.Record("alpha", 1, 1, 10, new DateOnly(2026, 10, 5), null, 0, 0);

        Assert.Equal(["alpha", "zeta"], _usage.ByModel(new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 5)).Select(r => r.Source));
    }

    [Fact]
    public void ByModel_lists_zero_cent_local_and_subscription_calls_with_their_tokens()
    {
        _usage.RecordTokens("local-llm", 120, 30);
        _usage.RecordTokens("local-llm", 80, 20);

        var row = Assert.Single(_usage.ByModel(new DateOnly(2026, 10, 19), new DateOnly(2026, 10, 19)));

        Assert.Equal(new ModelUsage("local-llm", 2, 200, 50, 0), row);
    }

    [Fact]
    public void Crossing_80_percent_raises_exactly_one_alert_in_the_audit_and_on_the_bus()
    {
        SetMode("no_confirm");
        SetCaps(null, 1000, null);

        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-1", inputTokens: 500, outputTokens: 200);
        Assert.Equal(0, Alerts("mission_tokens"));

        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-1", inputTokens: 100, outputTokens: 50); // 850 = 85%
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-1", inputTokens: 40, outputTokens: 0); // 890, still one alert

        var alert = Assert.Single(_usage.Alerts(50), a => a.Metric == "mission_tokens");
        Assert.Equal("mis-1", alert.Subject);
        Assert.Equal(1000, alert.Cap);
        Assert.True(alert.Used >= 800);
        Assert.Single(_audit.ReadAll(), r => r.Action == "budget.usage_alert");
        Assert.Single(_bus.GetRecent(), e => e.Type == "rz.assistant.budget_usage_alert");
    }

    [Fact]
    public void The_alert_is_deduplicated_per_mission_and_per_day_not_globally()
    {
        SetMode("no_confirm");
        SetCaps(null, 100, 1000);

        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-a", inputTokens: 90, outputTokens: 0);
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-b", inputTokens: 90, outputTokens: 0);
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-a", inputTokens: 5, outputTokens: 0);

        Assert.Equal(2, Alerts("mission_tokens"));
        Assert.Equal(0, Alerts("day_tokens")); // 185 of 1000

        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", inputTokens: 700, outputTokens: 0); // 885 of 1000 today
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", inputTokens: 10, outputTokens: 0);
        Assert.Equal(1, Alerts("day_tokens"));

        _clock.Advance(TimeSpan.FromDays(1));
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", inputTokens: 900, outputTokens: 0);
        Assert.Equal(2, Alerts("day_tokens")); // a new day, a new alert
    }

    [Fact]
    public void A_cap_exceeded_mid_step_is_reported_after_the_actual_cost_is_recorded()
    {
        SetMode("no_confirm");
        SetCaps(null, 1000, null);
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-1", inputTokens: 700, outputTokens: 0);
        Assert.Null(_usage.OverCap("mis-1"));

        // The estimate said it would fit; the actual answer was bigger.
        _budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: "mis-1", inputTokens: 500, outputTokens: 0);

        Assert.Equal("mission_tokens", _usage.OverCap("mis-1"));
        Assert.Null(_usage.OverCap("mis-2"));
    }

    [Fact]
    public void A_cap_of_zero_means_not_set_in_the_pre_check_exactly_as_in_OverCap_and_the_alert()
    {
        SetCaps(null, 0, 0);
        var day = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

        Assert.Null(_usage.Check(1, 50, day, "mis-z", askWhenUnset: false));
        Assert.Equal("usage_unset", _usage.Check(1, 50, day, "mis-z", askWhenUnset: true)!.Limit);
        _usage.Record("model", 500, 500, 1, day, "mis-z", 0, 0);
        Assert.Null(_usage.OverCap("mis-z"));
        Assert.Empty(_usage.Alerts(10));
    }

    [Theory]
    [InlineData(1_000_000_000_001L)]
    [InlineData(long.MaxValue)]
    public void A_token_cap_above_the_bound_is_rejected_and_nothing_is_stored(long tokens)
    {
        Assert.Throws<BudgetValidationException>(() => SetCaps(null, tokens, null));
        Assert.Throws<BudgetValidationException>(() => SetCaps(null, null, tokens));
        Assert.Equal(new UsageCaps(null, null, null), _usage.GetCaps());
        SetCaps(null, 1_000_000_000_000L, null); // the bound itself is allowed and cannot overflow the 80% threshold
        _usage.Record("model", 10, 0, 0, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime), "mis-b", 0, 0);
        Assert.Empty(_usage.Alerts(10));
    }

    [Fact]
    public void The_pre_check_asks_when_the_estimate_would_pass_a_cap_and_otherwise_allows()
    {
        SetMode("no_confirm");
        SetCaps(100, null, null); // 1.00 EUR per mission
        using var scope = UsageScope.Enter("mis-1");
        _budget.RecordModelSpend("m", 0.90m, "p", "c", "corr");

        var fits = _budget.EvaluateSpend(0.05m, "p");
        var over = _budget.EvaluateSpend(0.20m, "p");

        Assert.Equal(SpendDecision.Allowed, fits.Decision);
        Assert.Equal(SpendDecision.RequiresApproval, over.Decision);
        Assert.Equal("usage_mission_eur", over.Limit);
    }

    [Fact]
    public void Without_any_owner_cap_a_mission_spend_asks_in_within_limit_mode_but_not_in_no_confirm_mode()
    {
        SetMode("within_limit", perDay: 50m);
        using var scope = UsageScope.Enter("mis-1");

        var asks = _budget.EvaluateSpend(0.05m, "p");

        Assert.Equal(SpendDecision.RequiresApproval, asks.Decision);
        Assert.Equal("usage_unset", asks.Limit);

        SetMode("no_confirm");
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(0.05m, "p").Decision);
    }

    [Fact]
    public void Outside_a_mission_and_with_no_caps_the_existing_behaviour_is_unchanged()
    {
        SetMode("within_limit", perDay: 50m);

        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(0.05m, "p").Decision);
    }

    [Fact]
    public void Only_the_owner_sets_the_caps_and_a_negative_cap_is_rejected()
    {
        Assert.Throws<BudgetForbiddenException>(() => _usage.SetCaps(new UsageCaps(100, 100, 100), Assistant, "c"));
        Assert.Throws<BudgetValidationException>(() => _usage.SetCaps(new UsageCaps(-1, null, null), Owner, "c"));

        _usage.SetCaps(new UsageCaps(100, null, 5000), Owner, "c");

        Assert.Equal(new UsageCaps(100, null, 5000), _usage.GetCaps());
        Assert.Contains(_audit.ReadAll(), r => r.Action == "budget.usage_caps" && r.Outcome == "deny");
    }

    [Fact]
    public void A_mission_over_its_cap_is_paused_with_exactly_one_owner_approval()
    {
        MissionLimitsTestSupport.SeedGenerousCaps(_root);
        using var host = MissionLimitsTestSupport.BuildHost(_root, _clock);
        var guard = host.Services.GetRequiredService<UsageGuard>();
        var budget = host.Services.GetRequiredService<BudgetService>();
        var enforcer = host.Services.GetRequiredService<MissionLimitEnforcer>();
        var approvals = host.Services.GetRequiredService<ApprovalsService>();
        var store = host.Services.GetRequiredService<MissionStore>();
        var mission = MissionLimitsTestSupport.NewRecord(MissionLimitsTestSupport.Iso(_clock.GetUtcNow()), "mis-over");
        store.Save(mission);
        guard.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");
        Assert.Null(enforcer.Enforce(mission));

        budget.RecordModelSpend("m", 0.01m, "p", "c", "corr", missionId: mission.Id, inputTokens: 1500, outputTokens: 0);
        var paused = enforcer.Enforce(mission);
        var again = enforcer.Enforce(mission);

        Assert.NotNull(paused);
        Assert.Equal(MissionStatus.Paused, paused.Status);
        Assert.Contains("mission_tokens", paused.PauseReason, StringComparison.Ordinal);
        Assert.NotNull(again);
        Assert.Single(approvals.ListPending(), a => a.ResourceRef == "mission:mis-over");
    }
}
