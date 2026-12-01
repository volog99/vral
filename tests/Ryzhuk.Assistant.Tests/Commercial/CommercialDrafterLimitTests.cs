using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Commercial;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Commercial;

/// <summary>TASK-047B2FIX3: the draft cap pre-check (L1, injected cap), a cancelled paid run (L2), the single count of a closed proposal (L3) and the paid refusal (LOW-1).</summary>
public sealed class CommercialDrafterLimitTests : IDisposable
{
    private const string ValidReply = "{\"subject\":\"Proposta per {nome}\",\"body\":\"Buongiorno {nome},\\nvi propongo un foglio per gestire gli ordini.\\nCordiali saluti.\"}";
    private const int Deadline = 30;

    private readonly CommercialFixture _f = new();
    private readonly ExecutorRig _rig = new();

    public CommercialDrafterLimitTests()
    {
        _rig.AllowSpend();
        _rig.StrongClient.Reply = ValidReply;
    }

    public void Dispose()
    {
        _rig.Dispose();
        _f.Dispose();
    }

    private CommercialDrafter DrafterOver(CommercialStore store) => new(_rig.Service, _f.Service, store, _f.Audit, _f.Clock);

    [Fact]
    public async Task L1_a_full_experiment_is_refused_before_the_paid_run()
    {
        var capped = new CommercialStore(_f.Paths, _f.ExperimentStore, maxDraftsPerExperiment: 1);
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);
        _f.NewDraft(experiment.Id, prospect, offer);
        Assert.Equal(1, capped.CountDrafts(experiment.Id));

        var ex = await Assert.ThrowsAsync<CommercialException>(() => DrafterOver(capped).ProposeAsync(experiment.Id, prospect.Id, offer.Id, CommercialActors.Assistant, CancellationToken.None));

        Assert.Equal(CommercialCodes.TooMany, ex.Code);
        Assert.Empty(_rig.StrongClient.Calls);
        Assert.Contains(_f.Audit.ReadAll().Where(r => r.Action.StartsWith("commercial.draft_propos", StringComparison.Ordinal)), r => r.Outcome == "deny");
    }

    [Fact]
    public void L1_the_store_cap_is_bounded()
    {
        Assert.Equal(CommercialStore.MaxDraftsPerExperiment, _f.Store.DraftCap);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommercialStore(_f.Paths, _f.ExperimentStore, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommercialStore(_f.Paths, _f.ExperimentStore, CommercialStore.MaxDraftsPerExperiment + 1));
    }

    [Fact]
    public async Task L2_a_cancelled_provider_call_is_counted_as_a_failed_paid_run()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);
        var drafter = DrafterOver(_f.Store);
        using var cts = new CancellationTokenSource();
        var release = new TaskCompletionSource();
        _rig.StrongClient.Gate = release.Task;

        var pending = drafter.ProposeAsync(experiment.Id, prospect.Id, offer.Id, CommercialActors.Assistant, cts.Token);
        Assert.True(await _rig.StrongClient.Arrived.WaitAsync(TimeSpan.FromSeconds(Deadline)));
        _rig.StrongClient.Fail = new OperationCanceledException(cts.Token);
        await cts.CancelAsync();
        release.SetResult();

        // The gateway turns the provider's cancellation into a failed run (a refusal); an exception that does escape is rethrown only after the count and the audit.
        try
        {
            var refused = await pending;
            Assert.Equal(CommercialDrafter.ExecutorFailed, refused.ReasonCode);
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(1, _f.Store.CountAssistantWork(prospect.Id));
        Assert.Contains(_f.Audit.ReadAll().Where(r => r.Action.StartsWith("commercial.draft_propos", StringComparison.Ordinal)), r => r.Outcome == "deny" && r.Detail.Contains(CommercialDrafter.ExecutorFailed, StringComparison.Ordinal));
        Assert.Empty(_f.Service.Summary(experiment.Id).Drafts);
    }

    [Fact]
    public async Task L3_the_loser_of_a_double_close_does_not_count_the_paid_run_again()
    {
        var experiment = _f.ApprovedExperiment();
        var offer = _f.NewOffer(experiment.Id);
        var prospect = _f.NewProspect(experiment.Id);
        var drafter = DrafterOver(_f.Store);
        _rig.Policy.Outcome = PolicyOutcome.RequireApproval;
        var asked = await drafter.ProposeAsync(experiment.Id, prospect.Id, offer.Id, CommercialActors.Assistant, CancellationToken.None);
        Assert.Equal(CommercialDrafter.ApprovalRequiredOutcome, asked.Outcome);

        // Two collects that both finish a failed run close the same proposal: the first records the paid run, the second finds it closed and records nothing.
        var ids = $"experiment={experiment.Id}";
        drafter.Close(ids, CommercialActors.Owner, asked.ApprovalId!, CommercialDrafter.ExecutorFailed, prospect.Id);
        Assert.Equal(1, _f.Store.CountAssistantWork(prospect.Id));
        var second = drafter.Close(ids, CommercialActors.Owner, asked.ApprovalId!, CommercialDrafter.ExecutorFailed, prospect.Id);

        Assert.Equal(CommercialDrafter.Refused, second.Outcome);
        Assert.Equal(1, _f.Store.CountAssistantWork(prospect.Id));
    }

    [Fact]
    public void MED1_a_parked_proposal_after_a_paid_hop_counts_the_spent_money()
    {
        var parked = new ExecutionResult("run-1", "exec-2", ExecutionStatus.ApprovalRequired, "approval_required", 0m, null, null, "appr-" + new string('a', 32), ExecutionVerdict.Unverified, DateTimeOffset.UnixEpoch);

        Assert.True(CommercialDrafter.SpentBeforeParking(parked with { ChainCostEur = 0.05m }));
        Assert.False(CommercialDrafter.SpentBeforeParking(parked));
    }

    [Theory]
    [InlineData(CommercialDrafter.ExecutorRefused, "0", true)] // a chain that spent money before it was refused
    [InlineData(CommercialDrafter.ExecutorRefused, "0.00", false)] // nothing spent: not a paid run
    [InlineData(CommercialDrafter.ExecutorFailed, "0.00", true)] // a failed run may have been charged
    public void LOW1_a_refused_chain_that_spent_money_is_a_paid_run(string code, string chainCost, bool expected)
    {
        var spent = chainCost == "0" ? 0.05m : decimal.Parse(chainCost, System.Globalization.CultureInfo.InvariantCulture);
        var result = new ExecutionResult("run-1", "exec-1", ExecutionStatus.Refused, "policy_denied", 0m, null, null, null, ExecutionVerdict.Unverified, DateTimeOffset.UnixEpoch) { ChainCostEur = spent };

        Assert.Equal(expected, CommercialDrafter.WasPaid(result, code));
    }
}
