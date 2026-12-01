using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>TASK-042a: balance arithmetic, the savings target and the spend evaluator, on a real SQLite file with a fixed clock.</summary>
public sealed class BudgetServiceTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly ActionOrigin Assistant = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-budget-" + Guid.NewGuid().ToString("n"));
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly BudgetService _budget;

    public BudgetServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _budget = new BudgetService(new BudgetStore(_paths), _audit, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void FreshStore_SeedsCapital100()
    {
        var summary = _budget.GetSummary(Owner, "c");

        Assert.Equal(10_000, summary.CapitalCents);
        Assert.Equal(10_000, summary.BalanceCents);
        Assert.Equal(10_000, summary.AvailableCents);
        Assert.Equal("Mac Studio", summary.Target.Name);
        Assert.False(summary.Target.IsSet);
        Assert.Equal(SpendMode.WithinLimit, summary.Settings.Mode);
        Assert.Equal(0, summary.Settings.Limits.PerOperationCents);
        Assert.Empty(summary.Entries);
    }

    [Fact]
    public void Invoiced_NotInBalance_UntilCollected()
    {
        Add(BudgetEntryKinds.RevenueInvoiced, 500m);
        Assert.Equal(10_000, _budget.GetSummary(Owner, "c").BalanceCents);

        Add(BudgetEntryKinds.RevenueCollected, 200m);

        var summary = _budget.GetSummary(Owner, "c");
        Assert.Equal(30_000, summary.BalanceCents);
        Assert.Equal(20_000, summary.CollectedCents);
        Assert.Equal(50_000, summary.InvoicedOpenCents);
    }

    [Fact]
    public void RecurringExpense_CountsOccurrencesToDate()
    {
        Add(BudgetEntryKinds.Expense, 10m, date: new DateOnly(2026, 7, 15), recurrence: BudgetRecurrences.Monthly);
        Add(BudgetEntryKinds.Expense, 5m);

        var summary = _budget.GetSummary(Owner, "c");

        Assert.Equal(4_000, summary.ExpensesRecurringToDateCents); // Jul, Aug, Sep, Oct (the start month counts)
        Assert.Equal(500, summary.ExpensesOneOffCents);
        Assert.Equal(10_000 - 4_000 - 500, summary.BalanceCents);
        Assert.Equal(1_000, summary.RecurringMonthlyCents);
    }

    [Fact]
    public void RecurringExpense_DueDayNotYetReached_IsNotCountedAndTheEndOfMonthDoesNotDrift()
    {
        Add(BudgetEntryKinds.Expense, 10m, date: new DateOnly(2026, 7, 16), recurrence: BudgetRecurrences.Monthly); // 16 Oct is tomorrow
        Add(BudgetEntryKinds.Expense, 1m, date: new DateOnly(2026, 1, 31), recurrence: BudgetRecurrences.Monthly);
        Add(BudgetEntryKinds.Expense, 100m, date: new DateOnly(2025, 10, 15), recurrence: BudgetRecurrences.Yearly);
        Add(BudgetEntryKinds.Expense, 7m, date: new DateOnly(2026, 11, 1)); // future one-off: not spent yet

        var summary = _budget.GetSummary(Owner, "c");

        // 10 EUR x 3 (Jul, Aug, Sep) + 1 EUR x 9 (Jan..Sep: 31 Jan, 28 Feb, 31 Mar, ...; 31 Oct is not due yet) + 100 EUR x 2 (2025 and 2026)
        Assert.Equal((3 * 1_000) + (9 * 100) + (2 * 10_000), summary.ExpensesRecurringToDateCents);
        Assert.Equal(0, summary.ExpensesOneOffCents);
        Assert.Equal(1_000 + 100 + 833, summary.RecurringMonthlyCents); // 100 EUR / 12 = 8.33
    }

    [Fact]
    public void Target_DistanceAndProgress()
    {
        Add(BudgetEntryKinds.Reserve, 30m);
        SetSettings(targetName: "Mac Studio", targetEur: 1_000m);

        var summary = _budget.GetSummary(Owner, "c");

        Assert.Equal(7_000, summary.AvailableCents); // 100 - 30
        Assert.Equal(10_000, summary.BalanceCents);
        Assert.Equal(3_000, summary.ReservedCents);
        Assert.True(summary.Target.IsSet);
        Assert.Equal(93_000, summary.Target.DistanceCents);
        Assert.Equal(7.0, summary.Target.ProgressPercent);

        Add(BudgetEntryKinds.RevenueCollected, 2_000m);
        var past = _budget.GetSummary(Owner, "c");
        Assert.Equal(0, past.Target.DistanceCents);
        Assert.Equal(100.0, past.Target.ProgressPercent);
    }

    [Fact]
    public void Target_ProgressIsNeverNegative()
    {
        Add(BudgetEntryKinds.Expense, 500m);
        SetSettings(targetEur: 1_000m);

        var summary = _budget.GetSummary(Owner, "c");

        Assert.Equal(-40_000, summary.AvailableCents);
        Assert.Equal(0.0, summary.Target.ProgressPercent);
        Assert.Equal(140_000, summary.Target.DistanceCents);
    }

    [Fact]
    public void DeletingAReserve_ReleasesTheMoney()
    {
        var reserve = Add(BudgetEntryKinds.Reserve, 30m);

        Assert.True(_budget.DeleteEntry(reserve.Id, Owner, "c"));
        Assert.False(_budget.DeleteEntry(reserve.Id, Owner, "c"));

        Assert.Equal(10_000, _budget.GetSummary(Owner, "c").AvailableCents);
    }

    [Fact]
    public void DefaultLimits_AskApproval()
    {
        var evaluation = _budget.EvaluateSpend(1m, null);

        Assert.Equal(SpendDecision.RequiresApproval, evaluation.Decision);
        Assert.Equal("per_operation", evaluation.Limit);
    }

    [Fact]
    public void WithinLimit_EachLimitEnforced()
    {
        SetSettings(mode: "within_limit", perOperation: 50m, perDay: 60m, perMonth: 100m, projects: new Dictionary<string, decimal> { ["p"] = 20m });

        var allowed = _budget.EvaluateSpend(40m, null);
        Assert.Equal(SpendDecision.Allowed, allowed.Decision);

        var perOperation = _budget.EvaluateSpend(51m, null);
        Assert.Equal(SpendDecision.RequiresApproval, perOperation.Decision);
        Assert.Equal("per_operation", perOperation.Limit);
        Assert.Contains("limite per operazione", perOperation.Reason, StringComparison.Ordinal);
        Assert.Contains("50,00 €", perOperation.Reason, StringComparison.Ordinal);

        Add(BudgetEntryKinds.Expense, 30m); // today
        var perDay = _budget.EvaluateSpend(40m, null);
        Assert.Equal(SpendDecision.RequiresApproval, perDay.Decision);
        Assert.Equal("per_day", perDay.Limit);
        Assert.Contains("limite giornaliero", perDay.Reason, StringComparison.Ordinal);

        var project = _budget.EvaluateSpend(25m, "P"); // the project name is case-insensitive
        Assert.Equal(SpendDecision.RequiresApproval, project.Decision);
        Assert.Equal("per_project", project.Limit);
        Assert.Contains("progetto P", project.Reason, StringComparison.Ordinal);

        Add(BudgetEntryKinds.Expense, 45m, date: new DateOnly(2026, 10, 2)); // earlier this month, not today
        var perMonth = _budget.EvaluateSpend(30m, null); // day 30 + 30 = 60 fits, month 75 + 30 = 105 does not
        Assert.Equal(SpendDecision.RequiresApproval, perMonth.Decision);
        Assert.Equal("per_month", perMonth.Limit);
        Assert.Contains("limite mensile", perMonth.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void WithinLimit_TheBoundaryIsInclusive()
    {
        SetSettings(perOperation: 50m, perDay: 60m, perMonth: 100m);
        Add(BudgetEntryKinds.Expense, 10m);

        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(50m, null).Decision); // = per-operation, day 10 + 50 = 60
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(50.01m, null).Decision);

        SetSettings(perOperation: null, perDay: 60m, perMonth: null);
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(50m, null).Decision); // day: 10 already spent + 50 = 60, not above the limit
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(50.01m, null).Decision);
    }

    [Fact]
    public void WithinLimit_ProjectLimitCountsOnlyThatProjectsMonth()
    {
        SetSettings(perOperation: null, perDay: null, perMonth: null, projects: new Dictionary<string, decimal> { ["sito"] = 20m });
        Add(BudgetEntryKinds.Expense, 15m, project: "sito");
        Add(BudgetEntryKinds.Expense, 500m, project: "altro");
        Add(BudgetEntryKinds.Expense, 500m, project: "sito", date: new DateOnly(2026, 9, 30)); // last month

        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(5m, "sito").Decision);
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(5.01m, "sito").Decision);
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(900m, "altro").Decision); // no limit for this project
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(900m, null).Decision);
    }

    [Fact]
    public void RecurringOccurrences_CountAsSpentInTheirWindow()
    {
        SetSettings(perOperation: null, perDay: null, perMonth: 100m);
        Add(BudgetEntryKinds.Expense, 60m, date: new DateOnly(2026, 8, 15), recurrence: BudgetRecurrences.Monthly); // one occurrence this month

        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(40m, null).Decision);
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(40.01m, null).Decision);
    }

    [Fact]
    public void TheDayAndMonthWindows_AreLocalTime()
    {
        // 23:30 UTC on 14 Oct is already 15 Oct 01:30 in Rome (UTC+2): the expense dated 15 Oct is "today".
        var rome = TimeZoneInfo.CreateCustomTimeZone("test-rome", TimeSpan.FromHours(2), "Rome", "Rome");
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 14, 23, 30, 0, TimeSpan.Zero), rome);
        var budget = new BudgetService(new BudgetStore(_paths), _audit, clock);
        budget.UpdateSettings(Update(perOperation: null, perDay: 50m, perMonth: null), Owner, "c");
        budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 30m, new DateOnly(2026, 10, 15), "oggi a Roma", null, null, null), Owner, "c");

        Assert.Equal(SpendDecision.RequiresApproval, budget.EvaluateSpend(30m, null).Decision);
        Assert.Equal(SpendDecision.Allowed, budget.EvaluateSpend(20m, null).Decision);
        // An explicit moment is converted to local time too: noon UTC on the 16th is the 16th in Rome, a day with no spending.
        Assert.Equal(SpendDecision.Allowed, budget.EvaluateSpend(30m, null, new DateTimeOffset(2026, 10, 16, 12, 0, 0, TimeSpan.Zero)).Decision);
    }

    [Fact]
    public void Modes()
    {
        SetSettings(mode: "forbidden", perOperation: null);
        Assert.Equal(SpendDecision.Denied, _budget.EvaluateSpend(1m, null).Decision);

        SetSettings(mode: "ask_always", perOperation: null);
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(1m, null).Decision);

        SetSettings(mode: "no_confirm", perOperation: 0m, perDay: 0m, perMonth: 0m);
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(900m, null).Decision);

        SetSettings(mode: "within_limit", perOperation: null, perDay: null, perMonth: null);
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(900_000m, null).Decision); // null limits = unlimited
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(0.001)]
    public void InvalidAmounts_AreRejected_AndNothingIsStored(double amount)
    {
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, (decimal)amount));
        Assert.Throws<BudgetValidationException>(() => _budget.EvaluateSpend((decimal)amount, null));

        Assert.Empty(_budget.GetSummary(Owner, "c").Entries);
    }

    [Fact]
    public void TheLimitOfOneBillion_IsInclusive()
    {
        Add(BudgetEntryKinds.RevenueCollected, 1_000_000_000m);

        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.RevenueCollected, 1_000_000_000.01m));
        Assert.Equal(100_000_010_000, _budget.GetSummary(Owner, "c").BalanceCents);
    }

    [Fact]
    public void UnknownKindRecurrenceAndMisplacedRecurrence_AreRejected()
    {
        Assert.Throws<BudgetValidationException>(() => Add("donazione", 1m));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, 1m, recurrence: "weekly"));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Reserve, 1m, recurrence: BudgetRecurrences.Monthly));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, 1m, description: "  "));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, 1m, date: new DateOnly(1999, 1, 1)));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, 1m, description: "a\nb"));
        Assert.Throws<BudgetValidationException>(() => Add(BudgetEntryKinds.Expense, 1m, description: new string('x', 201)));

        Assert.Empty(_budget.GetSummary(Owner, "c").Entries);
    }

    [Fact]
    public void InvalidSettings_AreRejected_AndTheOldOnesStay()
    {
        SetSettings(perOperation: 5m);

        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(mode: "yolo"), Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(perOperation: -1m), Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(capital: -1m), Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(targetEur: 2_000_000_000m), Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(projects: new Dictionary<string, decimal> { ["x"] = -1m }), Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _budget.UpdateSettings(Update(targetName: " "), Owner, "c"));

        Assert.Equal(500, _budget.GetSummary(Owner, "c").Settings.Limits.PerOperationCents);
    }

    [Fact]
    public void ABelowConfidenceVoiceOwnerCommand_IsNotTheOwner_AndIsAudited()
    {
        var misheard = new ActionOrigin { Type = ActionOriginType.OwnerCommand, BelowConfidenceThreshold = true };

        Assert.Throws<BudgetForbiddenException>(() => _budget.UpdateSettings(Update(mode: "no_confirm", perOperation: null), misheard, "corr-1"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 1m, null, "x", null, null, null), misheard, "corr-2"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.DeleteEntry("bud-000000000000", misheard, "corr-3"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.GetSummary(misheard, "corr-4"));

        var summary = _budget.GetSummary(Owner, "c");
        Assert.Equal(SpendMode.WithinLimit, summary.Settings.Mode);
        Assert.Empty(summary.Entries);
        Assert.Equal(4, _audit.ReadAll().Count(r => r.Action.StartsWith("budget.", StringComparison.Ordinal) && r.Outcome == "deny"));
    }

    [Fact]
    public void ANonOwnerOrigin_CannotReadOrChangeAnything_AndIsAudited()
    {
        Assert.Throws<BudgetForbiddenException>(() => _budget.UpdateSettings(Update(mode: "no_confirm", perOperation: null), Assistant, "corr-1"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 1m, null, "x", null, null, null), Assistant, "corr-2"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.DeleteEntry("bud-000000000000", Assistant, "corr-3"));
        Assert.Throws<BudgetForbiddenException>(() => _budget.GetSummary(Assistant, "corr-4"));

        var summary = _budget.GetSummary(Owner, "c");
        Assert.Equal(SpendMode.WithinLimit, summary.Settings.Mode);
        Assert.Equal(0, summary.Settings.Limits.PerOperationCents);
        Assert.Empty(summary.Entries);
        Assert.Equal(4, _audit.ReadAll().Count(r => r.Action.StartsWith("budget.", StringComparison.Ordinal) && r.Outcome == "deny"));
    }

    [Fact]
    public void SettingsChange_IsAuditedWithOldAndNewValues_AndNoDescriptionLeaks()
    {
        SetSettings(mode: "no_confirm", capital: 250m, perOperation: 40m, perDay: null, projects: new Dictionary<string, decimal> { ["sito"] = 20m }, targetEur: 1_500m);
        Add(BudgetEntryKinds.Expense, 12.5m, description: "SEGRETO-DA-NON-LOGGARE", project: "sito");
        _budget.EvaluateSpend(10m, "sito", origin: Owner, correlationId: "corr-x");

        var rows = _audit.ReadAll().Where(r => r.Action.StartsWith("budget.", StringComparison.Ordinal)).ToList();
        var settings = Assert.Single(rows, r => r.Action == "budget.settings.update");
        Assert.Contains("capital=100.00->250.00", settings.Detail, StringComparison.Ordinal);
        Assert.Contains("mode=within_limit->no_confirm", settings.Detail, StringComparison.Ordinal);
        Assert.Contains("per_operation=0.00->40.00", settings.Detail, StringComparison.Ordinal);
        Assert.Contains("per_day=0.00->unlimited", settings.Detail, StringComparison.Ordinal);
        Assert.Contains("project[sito]=none->20.00", settings.Detail, StringComparison.Ordinal);
        Assert.Contains("target=0.00->1500.00", settings.Detail, StringComparison.Ordinal);
        Assert.Single(rows, r => r.Action == "budget.entry.add" && r.Detail.Contains("amount=12.50", StringComparison.Ordinal));
        var check = Assert.Single(rows, r => r.Action == "budget.spend_check");
        Assert.Equal("allow", check.Outcome);
        Assert.Contains("correlation=corr-x", check.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(rows, r => r.Detail.Contains("SEGRETO", StringComparison.Ordinal) || r.Reason.Contains("SEGRETO", StringComparison.Ordinal));
    }

    [Fact]
    public void Persists_AcrossInstances()
    {
        SetSettings(mode: "ask_always", capital: 321.5m, perOperation: 12.34m, perDay: null, projects: new Dictionary<string, decimal> { ["sito"] = 9m }, targetName: "Portatile", targetEur: 777m);
        Add(BudgetEntryKinds.Expense, 20m, description: "affitto", recurrence: BudgetRecurrences.Monthly, project: "sito", category: "casa");

        var reopened = new BudgetService(new BudgetStore(new AssistantDataPaths(_root)), _audit, _clock).GetSummary(Owner, "c");

        Assert.Equal(32_150, reopened.CapitalCents);
        Assert.Equal(SpendMode.AskAlways, reopened.Settings.Mode);
        Assert.Equal(1_234, reopened.Settings.Limits.PerOperationCents);
        Assert.Null(reopened.Settings.Limits.PerDayCents);
        Assert.Equal(900, reopened.Settings.Limits.PerProjectMonthCents["sito"]);
        Assert.Equal("Portatile", reopened.Target.Name);
        Assert.Equal(77_700, reopened.Target.AmountCents);
        var entry = Assert.Single(reopened.Entries);
        Assert.Equal(("affitto", "sito", "casa", BudgetRecurrences.Monthly, 2_000L), (entry.Description, entry.Project, entry.Category, entry.Recurrence, entry.AmountCents));
        Assert.Equal(new DateOnly(2026, 10, 15), entry.Date);
    }

    [Fact]
    public void TheSummary_ListsOnlyTheLast50Entries_ButSumsAllOfThem()
    {
        for (var i = 0; i < 55; i++)
        {
            Add(BudgetEntryKinds.RevenueCollected, 1m, date: new DateOnly(2026, 1, 1).AddDays(i));
        }

        var summary = _budget.GetSummary(Owner, "c");

        Assert.Equal(50, summary.Entries.Count);
        Assert.Equal(5_500, summary.CollectedCents);
        Assert.Equal(new DateOnly(2026, 2, 24), summary.Entries[0].Date); // newest first
    }

    private BudgetEntry Add(string kind, decimal amount, DateOnly? date = null, string recurrence = "none", string description = "voce di prova", string? project = null, string? category = null) =>
        _budget.AddEntry(new NewBudgetEntry(kind, amount, date, description, project, category, recurrence), Owner, "c");

    private void SetSettings(
        string mode = "within_limit",
        decimal capital = 100m,
        decimal? perOperation = 0m,
        decimal? perDay = 0m,
        decimal? perMonth = 0m,
        Dictionary<string, decimal>? projects = null,
        string targetName = "Mac Studio",
        decimal targetEur = 0m) =>
        _budget.UpdateSettings(Update(mode, capital, perOperation, perDay, perMonth, projects, targetName, targetEur), Owner, "c");

    private static BudgetSettingsUpdate Update(
        string mode = "within_limit",
        decimal capital = 100m,
        decimal? perOperation = 0m,
        decimal? perDay = 0m,
        decimal? perMonth = 0m,
        Dictionary<string, decimal>? projects = null,
        string targetName = "Mac Studio",
        decimal targetEur = 0m) =>
        new(capital, mode, perOperation, perDay, perMonth, projects, targetName, targetEur);

    private sealed class FixedClock(DateTimeOffset now, TimeZoneInfo? zone = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone { get; } = zone ?? TimeZoneInfo.Utc;
    }
}
