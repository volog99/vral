using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>TASK046C3: the read-only day/month spend next to the owner's limits, the same sums the spend evaluator compares.</summary>
public sealed class BudgetSpendAgainstLimitsTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-budget-limits-" + Guid.NewGuid().ToString("n"));
    private readonly AuditLedger _audit;
    private readonly BudgetService _budget;

    public BudgetSpendAgainstLimitsTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(paths);
        _budget = new BudgetService(new BudgetStore(paths), _audit, new FixedTimeProvider(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero)));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Spend_today_and_this_month_is_shown_next_to_the_limits_without_writing_anything()
    {
        _budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, 5m, 40m, null, "Mac Studio", 0m), Owner, "c");
        _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 1.5m, new DateOnly(2026, 10, 15), "oggi", null, null, null), Owner, "c");
        _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 10m, new DateOnly(2026, 10, 2), "inizio mese", null, null, null), Owner, "c");
        _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.Expense, 99m, new DateOnly(2026, 9, 30), "mese scorso", null, null, null), Owner, "c");
        _budget.AddEntry(new NewBudgetEntry(BudgetEntryKinds.RevenueCollected, 7m, new DateOnly(2026, 10, 15), "incasso", null, null, null), Owner, "c");
        var before = _audit.ReadAll().Count(r => r.Action.StartsWith("budget.", StringComparison.Ordinal));

        var spend = _budget.GetSpendAgainstLimits();

        Assert.Equal(new BudgetSpendAgainstLimits(150, 500, 1150, 4000), spend);
        Assert.Equal(before, _audit.ReadAll().Count(r => r.Action.StartsWith("budget.", StringComparison.Ordinal)));
    }

    [Fact]
    public void Null_limits_stay_null()
    {
        _budget.UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", null, null, null, null, "Mac Studio", 0m), Owner, "c");

        var spend = _budget.GetSpendAgainstLimits();

        Assert.Equal(new BudgetSpendAgainstLimits(0, null, 0, null), spend);
    }
}
