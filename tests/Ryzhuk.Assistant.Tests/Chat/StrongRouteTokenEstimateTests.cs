using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Tests.Chat;

/// <summary>
/// OBS1 follow-up (9): the token estimate that <c>ChatService.RouteStrongAsync</c> hands to the spend check covers the WHOLE prompt (system, memory, history,
/// question), end to end through the chat: a day token cap stops the paid call before it is made.
/// </summary>
public sealed class StrongRouteTokenEstimateTests
{
    private const string HardPrefix = "Analizza i pro e i contro di questa scelta. ";

    private static ChatRig NewRig() => new(
        settings =>
        {
            settings.Routing.StrongModel = "strong-test-model";
            settings.MaxMessageChars = 60_000;
        },
        withUsage: true);

    private static void Allow(ChatRig rig, long? dayTokens)
    {
        rig.Budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ChatRig.Owner, "corr-setup");
        rig.Usage!.SetCaps(new UsageCaps(null, null, dayTokens), ChatRig.Owner, "corr-caps");
    }

    [Fact]
    public async Task A_short_question_under_the_day_cap_reaches_the_strong_model()
    {
        using var rig = NewRig();
        Allow(rig, dayTokens: 5_000);

        var result = await rig.SendAsync(HardPrefix + "Va bene?");

        Assert.Equal("Risposta del modello forte.", result.Response!.Reply);
        Assert.Single(rig.StrongClient.Calls);
        Assert.Equal("allow", Assert.Single(rig.AuditOf("chat.route")).Outcome);
    }

    [Fact]
    public async Task A_long_question_is_stopped_by_the_day_cap_before_the_paid_call()
    {
        using var rig = NewRig();
        Allow(rig, dayTokens: 5_000);

        // About 10000 tokens by the 4-characters-per-token estimate: over the cap of 5000 on its own.
        var result = await rig.SendAsync(HardPrefix + new string('x', 40_000));

        Assert.Empty(rig.StrongClient.Calls);
        Assert.NotEqual("allow", Assert.Single(rig.AuditOf("chat.route")).Outcome);
        Assert.DoesNotContain("Risposta del modello forte.", result.Response!.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_estimate_counts_the_history_not_only_the_new_question()
    {
        using var rig = NewRig();
        Allow(rig, dayTokens: null);
        var first = await rig.SendAsync(HardPrefix + new string('y', 40_000));
        Assert.Single(rig.StrongClient.Calls);

        // Now the owner caps the day below what the earlier long turn alone weighs, and asks a SHORT hard question in the same conversation.
        rig.Usage!.SetCaps(new UsageCaps(null, null, 5_000), ChatRig.Owner, "corr-caps-2");
        var second = await rig.SendAsync(HardPrefix + "E adesso?", first.Response!.ConversationId);

        Assert.Single(rig.StrongClient.Calls);
        Assert.DoesNotContain("Risposta del modello forte.", second.Response!.Reply, StringComparison.Ordinal);
        Assert.NotEqual("allow", rig.AuditOf("chat.route")[^1].Outcome);
    }
}
