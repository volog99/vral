using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>EXEC2 review round (chat side): the self-check fix round only gets what the first chain left, and a rejected answer does not stay cached.</summary>
public sealed partial class ExecutorRoutingTests
{
    [Fact]
    public async Task The_fix_round_gets_only_the_budget_the_first_chain_left()
    {
        using var rig = new RoutingRig(estimateEur: 0.01m, perUse: true, selfCheck: true);
        rig.Exec.AllowSpend();
        rig.Fake.Output = p => ExecutorOutput.Done(p.SuccessCriteria.Contains("Una verifica", StringComparison.Ordinal) ? FixedAnswer : WrongAnswer, 0.10m);
        rig.Chat.Client.EnqueueSelfCheck(FailAmounts);

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal(FixedAnswer, result.Response!.Reply);
        Assert.Equal(2, rig.Fake.Runs);
        // 0.25 default minus the 0.10 the first answer cost; never a fresh 0.25.
        Assert.Equal(TaskBudget.Default.MaxEur - 0.10m, rig.Fake.LastPackage!.Budget.MaxEur);
    }

    [Fact]
    public async Task No_budget_left_after_the_first_chain_means_no_fix_round_and_the_owner_is_asked()
    {
        using var rig = new RoutingRig(estimateEur: 0.01m, perUse: true, selfCheck: true);
        rig.Exec.AllowSpend();
        rig.Fake.Output = _ => ExecutorOutput.Done(WrongAnswer, TaskBudget.Default.MaxEur);
        rig.Chat.Client.EnqueueSelfCheck(FailAmounts);

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal(1, rig.Fake.Runs);
        Assert.DoesNotContain(WrongAnswer, result.Response!.Reply, StringComparison.Ordinal);
        Assert.Contains("dimmi come vuoi procedere", result.Response.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_rejected_by_the_self_check_is_not_served_from_the_cache_on_the_next_request()
    {
        using var rig = new RoutingRig(cache: NewCache(), selfCheck: true);
        rig.Fake.Output = p => ExecutorOutput.Done(p.SuccessCriteria.Contains("Una verifica", StringComparison.Ordinal) ? FixedAnswer : WrongAnswer, 0m);
        rig.Chat.Client.EnqueueSelfCheck(FailAmounts);

        var first = await rig.Chat.SendAsync(ResearchRequest);
        Assert.Equal(FixedAnswer, first.Response!.Reply);
        Assert.Equal(2, rig.Fake.Runs);

        // The same request again: the rejected first answer must not come back from the cache (a run, not a 0 EUR hit).
        await rig.Chat.SendAsync(ResearchRequest);

        Assert.Equal(3, rig.Fake.Runs);
    }

    [Fact]
    public async Task An_answer_the_self_check_passed_stays_cached()
    {
        using var rig = new RoutingRig(cache: NewCache(), selfCheck: true);
        rig.Fake.Output = _ => ExecutorOutput.Done(FixedAnswer, 0m);

        await rig.Chat.SendAsync(ResearchRequest);
        await rig.Chat.SendAsync(ResearchRequest);

        Assert.Equal(1, rig.Fake.Runs);
    }
}
