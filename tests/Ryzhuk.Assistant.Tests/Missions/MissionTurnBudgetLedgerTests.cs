using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>OBS1 follow-up (8): a paid mission turn reaches the owner's budget ledger through the real <see cref="MissionRunner"/>, so the per-day limit and day_eur count it.</summary>
public sealed class MissionTurnBudgetLedgerTests
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private static RyzhukOsChatResponse PaidTurn(decimal costEur, int promptTokens = 300, int completionTokens = 20) => new()
    {
        Message = RunnerScript.TwoReads().Message,
        Usage = new RyzhukOsChatUsage { PromptTokens = promptTokens, CompletionTokens = completionTokens },
        CostEur = costEur,
    };

    private static async Task<MissionRecord> RunAsync(RunnerHost host, string id)
    {
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed(id, maxSteps: 1);
        return await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);
    }

    [Fact]
    public async Task A_paid_turn_is_booked_in_the_owner_ledger_once_with_its_tokens()
    {
        await using var host = RunnerHost.Create(_ => PaidTurn(0.50m));
        host.Service<UsageGuard>().SetCaps(new UsageCaps(null, null, null), Owner, "c");
        host.Service<MissionStore>();

        var result = await RunAsync(host, "mission-ledger-1");

        var entries = host.Service<BudgetService>().GetSummary(Owner, "corr-test").Entries.Where(e => e.Description.Contains("mission_turn", StringComparison.Ordinal)).ToList();
        var entry = Assert.Single(entries);
        Assert.Equal(50, entry.AmountCents);
        Assert.Equal(BudgetEntryKinds.Expense, entry.Kind);
        // The usage is booked by the same call: mission tokens and cost count once, not twice.
        var usage = host.Service<UsageGuard>();
        Assert.Null(usage.OverCap(result.Id));
    }

    [Fact]
    public async Task A_paid_turn_over_the_owners_day_limit_raises_the_day_eur_alert()
    {
        await using var host = RunnerHost.Create(_ => PaidTurn(0.50m));
        host.Service<BudgetService>().UpdateSettings(new BudgetSettingsUpdate(100m, "within_limit", 0.40m, 0.40m, 50m, null, "Mac Studio", 0m), Owner, "corr-setup");

        await RunAsync(host, "mission-ledger-2");

        Assert.Contains(host.Service<UsageGuard>().Alerts(50), a => a.Metric == "day_eur");
    }

    [Fact]
    public async Task A_free_turn_books_tokens_only_and_no_ledger_entry()
    {
        await using var host = RunnerHost.Create(_ => PaidTurn(0m));

        var result = await RunAsync(host, "mission-ledger-3");

        Assert.DoesNotContain(host.Service<BudgetService>().GetSummary(Owner, "corr-test").Entries, e => e.Description.Contains("mission_turn", StringComparison.Ordinal));
        host.Service<UsageGuard>().SetCaps(new UsageCaps(null, 100, null), Owner, "c");
        Assert.Equal("mission_tokens", host.Service<UsageGuard>().OverCap(result.Id));
    }
}
