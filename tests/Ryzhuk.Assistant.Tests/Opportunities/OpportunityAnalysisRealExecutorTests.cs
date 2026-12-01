using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>OPPLLM1FIX1: the analysis model adapter on the REAL <see cref="ExecutionService"/> and the REAL <see cref="PolicyEngine"/> (no FakeModel).</summary>
public sealed class OpportunityAnalysisRealExecutorTests
{
    private const string Title = "Bot Telegram per negozi";

    private static Opportunity Row() => new(
        "opp-0123456789ab", "service", Title, ["https://a.example/x"], 50, 900, 0.5, 20, 30, 0.1, 0.8,
        "new", 0, new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero), null);

    private static (ExecutorRig Rig, ExecutionServiceAnalysisModel Model) Build(AutonomyMode mode)
    {
        var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        var service = new ExecutionService(rig.Registry, rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, new EngineGate(mode), rig.Credentials, rig.OwnerToken);
        return (rig, new ExecutionServiceAnalysisModel(service));
    }

    [Fact]
    public async Task Supervised_mode_parks_the_run_behind_an_approval_that_shows_the_title_then_settles()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;

        var parked = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);

        Assert.Null(parked.Text);
        Assert.Equal("approval_required", parked.ReasonCode);
        Assert.False(string.IsNullOrEmpty(parked.ApprovalId));
        Assert.Empty(rig.Http.Requests);
        Assert.Equal(AnalysisPollState.Pending, model.Poll(parked.ApprovalId!).State);
        var pending = Assert.Single(rig.Approvals.ListPending());
        Assert.Contains(Title, pending.Reason, StringComparison.Ordinal);

        await rig.Approvals.ApproveAsync(parked.ApprovalId!, null, null, CancellationToken.None);

        var poll = model.Poll(parked.ApprovalId!);
        Assert.Equal(AnalysisPollState.Settled, poll.State);
        Assert.Equal("Risposta del modello forte.", poll.Result!.Text);
    }

    [Fact]
    public async Task Denying_the_parked_approval_means_the_paid_call_never_happens()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var parked = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);

        model.Deny(parked.ApprovalId!);

        Assert.Equal(AnalysisPollState.NotGranted, model.Poll(parked.ApprovalId!).State);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Orphan_sweep_finds_the_approval_parked_by_the_real_package_and_leaves_unrelated_ones()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var parked = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);
        var unrelatedPackage = OpportunityAnalysisService.BuildPackage(Row()) with { Goal = "Titolo: Altro. Riassumi un testo qualsiasi." };
        var unrelated = await model.RunAsync(unrelatedPackage, "other:t", CancellationToken.None);
        Assert.NotEqual(parked.ApprovalId, unrelated.ApprovalId);
        Assert.Equal(2, rig.Approvals.ListPending().Count);

        var denied = model.DenyOrphans([]);

        Assert.Equal([parked.ApprovalId!], denied);
        Assert.Equal(ApprovalState.Denied, rig.Approvals.Get(parked.ApprovalId!)!.State);
        Assert.Equal(ApprovalState.Pending, rig.Approvals.Get(unrelated.ApprovalId!)!.State);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Orphan_sweep_does_not_deny_a_foreign_approval_that_merely_quotes_the_marker()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var own = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);
        var baseline = OpportunityAnalysisService.BuildPackage(Row());
        var inGoal = await model.RunAsync(baseline with { Goal = "Titolo: X. " + OpportunityAnalysisService.GoalMarker + " Poi fai altro." }, "other:goal", CancellationToken.None);
        var inMemory = await model.RunAsync(baseline with { Goal = "Titolo: Y. Altro lavoro", MemoryContext = OpportunityAnalysisService.GoalMarker }, "other:memory", CancellationToken.None);
        var inCriteria = await model.RunAsync(baseline with { Goal = "Titolo: Z. Altro", SuccessCriteria = OpportunityAnalysisService.GoalMarker }, "other:criteria", CancellationToken.None);
        Assert.Equal(4, rig.Approvals.ListPending().Count);

        var denied = model.DenyOrphans([]);

        Assert.Equal([own.ApprovalId!], denied);
        foreach (var foreign in new[] { inGoal, inMemory, inCriteria })
        {
            Assert.Equal(ApprovalState.Pending, rig.Approvals.Get(foreign.ApprovalId!)!.State);
        }
    }

    [Fact]
    public async Task Orphan_sweep_still_denies_its_own_approval_parked_with_a_reduced_fallback_budget()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var package = OpportunityAnalysisService.BuildPackage(Row());
        var reduced = package with { Budget = package.Budget with { MaxEur = 0.10m } };
        var parked = await model.RunAsync(reduced, "opp-analysis:t", CancellationToken.None);

        var denied = model.DenyOrphans([]);

        Assert.Equal([parked.ApprovalId!], denied);
    }

    [Fact]
    public async Task Orphan_sweep_skips_malformed_and_foreign_shaped_payloads_without_throwing_and_still_denies_its_own()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var own = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);
        var marker = OpportunityAnalysisService.GoalMarker;
        var payloads = new[] { "{not json " + marker, "[]", "null", "{\"Package\":\"" + marker + "\"}", "{\"Package\":{\"Goal\":\"" + marker + "\"}}", "{\"package\":{\"capability\":8}}", "{\"package\":{\"capability\":8,\"goal\":\"Titolo: a" + marker + "\"}}" };
        var ids = payloads.Select((p, i) => rig.Approvals.Enqueue(ApprovalKind.Cost, "executor:raw-" + i, "hash" + i, "test", "raw", ExecutionService.ApprovalActionKind, p, snapshotRequired: false).Id).ToArray();

        var denied = model.DenyOrphans([]);

        Assert.Equal([own.ApprovalId!], denied);
        foreach (var id in ids)
        {
            Assert.Equal(ApprovalState.Pending, rig.Approvals.Get(id)!.State);
        }
    }

    [Fact]
    public async Task Emergency_stop_denies_the_parked_approval_so_approving_it_after_the_resume_runs_nothing()
    {
        var (rig, model) = Build(AutonomyMode.Supervised);
        using var _ = rig;
        var stop = new CapabilityEmergencyStop();
        var store = new OpportunityStore(rig.Paths);
        var capabilities = new FileCapabilityApprovalStore(rig.Paths);
        var analysis = new OpportunityAnalysisService(store, model, capabilities, stop, rig.Audit, rig.Time);
        new OpportunityAnalysisSwitch(capabilities, stop, rig.Audit, analysis).Set(true);
        var row = new OpportunityService(store, rig.Audit, rig.Time, [new OpportunityLegalityFloor()])
            .Create(new OpportunityInput("service", Title, ["https://a.example/x", "https://b.example/y"], 50, 900, 0.5, 20, 30, 0.1, 0.8));
        var parked = await Assert.ThrowsAsync<OpportunityAnalysisPendingException>(() => analysis.AnalyzeAsync(row.Id, CancellationToken.None));
        var unrelated = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()) with { Goal = "Titolo: Altro. Riassumi un testo." }, "other:t", CancellationToken.None);
        var sweep = new OpportunityAnalysisStopSweep(analysis, stop, rig.Audit);
        await sweep.StartAsync(CancellationToken.None);

        stop.Engage();
        // StopAsync drains the signalled sweep before it returns: the deny happened on the stop, not on a collect.
        await sweep.StopAsync(CancellationToken.None);
        stop.Reset();

        Assert.Equal(ApprovalState.Denied, rig.Approvals.Get(parked.ApprovalId)!.State);
        Assert.Equal(ApprovalState.Pending, rig.Approvals.Get(unrelated.ApprovalId!)!.State);
        var approve = await rig.Approvals.ApproveAsync(parked.ApprovalId, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, approve.Outcome);
        Assert.Equal(AnalysisPollState.NotGranted, model.Poll(parked.ApprovalId).State);
        Assert.Empty(rig.Http.Requests);
        var collect = await Assert.ThrowsAsync<OpportunityValidationException>(() => analysis.CollectAsync(row.Id, parked.ApprovalId));
        Assert.Equal(OpportunityCodes.NotFound, collect.Code);
        Assert.Empty(analysis.List(row.Id));
    }

    [Theory]
    [InlineData(AutonomyMode.Sandbox)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public async Task Sandbox_and_emergency_stop_refuse_with_policy_denied_and_no_approval(AutonomyMode mode)
    {
        var (rig, model) = Build(mode);
        using var _ = rig;

        var refused = await model.RunAsync(OpportunityAnalysisService.BuildPackage(Row()), "opp-analysis:t", CancellationToken.None);

        Assert.Null(refused.Text);
        Assert.Null(refused.ApprovalId);
        Assert.Equal("policy_denied", refused.ReasonCode);
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Empty(rig.Http.Requests);
    }

    /// <summary>The production decision function behind the executor gate seam, in a fixed mode.</summary>
    private sealed class EngineGate(AutonomyMode mode) : IExecutorPolicyGate
    {
        public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null) => PolicyEngine.Decide(new PolicyEvaluationRequest
        {
            Origin = origin,
            Mode = mode,
            RiskClass = executor.Risk,
            Permission = PermissionState.On(),
            Capability = executor.PolicyCapability,
            Taint = facts?.Taint ?? StepTaint.None,
            Arguments = facts?.Arguments ?? [],
        });
    }
}
