using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// OBS1 review fix 1 (code MAJOR / sec HIGH): the owner's usage caps must bite on the MISSION's own model turns, driven through the real
/// <see cref="MissionRunner"/> (a scripted chat adapter returning usage), not by calling <see cref="UsageGuard"/> directly.
/// </summary>
public sealed class MissionRunnerUsageCapsTests
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private static RyzhukOsChatResponse Turn(int promptTokens, int completionTokens, decimal? costEur = null) => new()
    {
        Message = RunnerScript.TwoReads().Message,
        Usage = new RyzhukOsChatUsage { PromptTokens = promptTokens, CompletionTokens = completionTokens },
        CostEur = costEur,
    };

    private static void SetCaps(RunnerHost host, long? missionCents, long? missionTokens, long? dayTokens) =>
        host.Service<UsageGuard>().SetCaps(new UsageCaps(missionCents, missionTokens, dayTokens), Owner, "c");

    private static async Task<MissionRecord> RunAsync(RunnerHost host, string id)
    {
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed(id);
        return await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);
    }

    [Fact]
    public async Task A_4000_token_turn_over_a_3000_token_mission_cap_pauses_the_mission_asks_the_owner_and_alerts_once()
    {
        await using var host = RunnerHost.Create(_ => Turn(3900, 100));
        SetCaps(host, null, 3000, null);

        var result = await RunAsync(host, "mission-usage-tokens");

        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.Equal("tetto di utilizzo raggiunto: mission_tokens", result.PauseReason);
        Assert.Contains(host.Service<ApprovalsService>().ListPending(), a => a.ResourceRef == "mission:" + result.Id);
        var alerts = host.Service<UsageGuard>().Alerts(50).Where(a => a.Subject == result.Id && a.Metric == "mission_tokens").ToList();
        Assert.Single(alerts);
        Assert.Equal(4000, alerts[0].Used);
    }

    [Fact]
    public async Task A_turn_costing_more_than_the_mission_eur_cap_pauses_the_mission()
    {
        await using var host = RunnerHost.Create(_ => Turn(10, 10, 0.50m));
        SetCaps(host, 10, null, null); // 10 cents

        var result = await RunAsync(host, "mission-usage-eur");

        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.Equal("tetto di utilizzo raggiunto: mission_eur", result.PauseReason);
    }

    [Fact]
    public async Task A_turn_over_the_day_token_cap_pauses_the_mission()
    {
        await using var host = RunnerHost.Create(_ => Turn(3900, 100));
        SetCaps(host, null, null, 3000);

        var result = await RunAsync(host, "mission-usage-day");

        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.Equal("tetto di utilizzo raggiunto: day_tokens", result.PauseReason);
    }

    [Fact]
    public async Task The_pre_check_pauses_before_the_paid_call_when_the_prompt_estimate_would_pass_the_cap()
    {
        await using var host = RunnerHost.Create(_ => throw new InvalidOperationException("the paid call must not happen"));
        SetCaps(host, null, 100, null);
        host.Service<UsageGuard>().Record("model", 45, 45, 0, DateOnly.FromDateTime(DateTime.Now), "mission-usage-precheck", 0, 0); // 90 of 100 used
        var seeded = host.Seed("mission-usage-precheck");
        host.Service<MissionStore>().Save(seeded with { Goal = new string('g', 2000) }); // ~500 tokens of prompt

        var result = await host.Service<MissionRunner>().RunToCompletionAsync(seeded.Id, CancellationToken.None);

        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.Equal("tetto di utilizzo raggiunto: mission_tokens", result.PauseReason);
        Assert.Equal(["limit_hit"], host.Service<MissionStore>().ListSteps(seeded.Id).Select(x => x.Kind).ToArray()); // no chat_error: the model was never called
    }

    [Fact]
    public async Task Without_any_usage_cap_a_mission_turn_still_runs()
    {
        await using var host = RunnerHost.Create(_ => Turn(900, 100));
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        var mission = host.Seed("mission-usage-none", maxSteps: 1);

        var result = await host.Service<MissionRunner>().RunToCompletionAsync(mission.Id, CancellationToken.None);

        Assert.DoesNotContain("usage_cap", result.PauseReason ?? "", StringComparison.Ordinal);
    }
}
