using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>OBS1 follow-up (7): the tokens of calls that cost nothing per use (the local model, a subscription executor) reach the owner's token caps, through the real chat path.</summary>
public sealed partial class ExecutorRoutingTests
{
    [Fact]
    public async Task Local_model_tokens_count_against_the_day_token_cap()
    {
        using var rig = new ChatRig(withUsage: true);
        rig.Client.Usage = new UsageDetails { InputTokenCount = 700, OutputTokenCount = 200 };
        rig.Usage!.SetCaps(new UsageCaps(null, null, 1_000), ChatRig.Owner, "corr-caps");
        Assert.Null(rig.Usage.OverCap("mission-none"));

        await rig.SendAsync("che ore sono");

        // The classifier call and the answer call each reported 900 tokens: the day is over its cap of 1000.
        Assert.Equal("day_tokens", rig.Usage.OverCap("mission-none"));
        Assert.Contains(rig.Usage.Alerts(10), a => a.Metric == "day_tokens");
    }

    [Fact]
    public async Task A_local_model_that_reports_no_usage_books_nothing_and_still_answers()
    {
        using var rig = new ChatRig(withUsage: true);
        rig.Usage!.SetCaps(new UsageCaps(null, null, 1), ChatRig.Owner, "corr-caps");

        var result = await rig.SendAsync("che ore sono");

        Assert.Equal(rig.Client.Answer, result.Response!.Reply);
        Assert.Null(rig.Usage.OverCap("mission-none"));
    }

    [Fact]
    public async Task Subscription_executor_tokens_count_against_the_day_token_cap_without_any_euro_booked()
    {
        using var rig = new RoutingRig(withUsage: true);
        rig.Exec.Usage!.SetCaps(new UsageCaps(null, null, 1_000), RoutingRig.Owner, "corr-caps");
        rig.Fake.Output = _ => ExecutorOutput.Done("Ecco la funzione.", 0m, inputTokens: 800, outputTokens: 400);

        var result = await rig.Chat.SendAsync(CodeRequest);

        Assert.Equal("Ecco la funzione.", result.Response!.Reply);
        Assert.Equal("day_tokens", rig.Exec.Usage.OverCap("mission-none"));
        Assert.DoesNotContain(rig.Exec.Budget.GetSummary(RoutingRig.Owner, "corr-test").Entries, e => e.Description.Contains("fake-exec", StringComparison.Ordinal));
    }
}
