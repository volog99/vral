using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OpportunityExperiments;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>
/// EXEC2 review round: an invalid package or a decision of the owner is a refusal (not an owner request), the experiment runner never leaves an
/// orphan approval, a fail-closed guard on the deferred path, and a hop with an unknown spend still counts against the chain budget.
/// </summary>
public sealed class ExecutorChainReviewFixTests
{
    private static ExecutorRig ReadyRig(bool strongEnabled = true)
    {
        var rig = new ExecutorRig(strongEnabled: strongEnabled);
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        return rig;
    }

    private static Task<ExecutionResult> Best(ExecutorRig rig, TaskPackage package) =>
        rig.Service.RunBestAsync(package, ExecutorRig.Owner, "corr-review", CancellationToken.None);

    // ---- 1: invalid package / decisions of the owner are refusals ----

    [Fact]
    public async Task Empty_goal_is_refused_as_invalid_package_and_asks_the_owner_nothing()
    {
        using var rig = ReadyRig();

        var result = await Best(rig, ExecutorRig.Package(goal: ""));

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("invalid_package", result.ReasonCode);
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Empty(rig.AuditOf("executor.owner_request"));
    }

    [Fact]
    public async Task Over_long_goal_and_memory_are_refused_as_invalid_package()
    {
        using var rig = ReadyRig();

        var longGoal = await Best(rig, ExecutorRig.Package(goal: new string('a', TaskPackageValidator.MaxGoalChars + 1)));
        var longMemory = await Best(rig, ExecutorRig.Package() with { MemoryContext = new string('m', TaskPackageValidator.MaxMemoryChars + 1) });

        Assert.Equal(("invalid_package", ExecutionStatus.Refused), (longGoal.ReasonCode, longGoal.Status));
        Assert.Equal(("invalid_package", ExecutionStatus.Refused), (longMemory.ReasonCode, longMemory.Status));
        Assert.Empty(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Every_executor_excluded_by_the_owner_is_a_refusal_not_an_owner_request()
    {
        using var rig = ReadyRig();
        foreach (var executor in rig.Registry.All)
        {
            rig.Store.SetExcluded(executor.Id, true);
        }

        var result = await Best(rig, ExecutorRig.Package());

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("excluded_by_owner", result.ReasonCode);
        Assert.Empty(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task Every_executor_over_the_package_budget_is_a_refusal_not_an_owner_request()
    {
        using var rig = ReadyRig();

        var result = await Best(rig, ExecutorRig.Package(maxEur: 0.01m));

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        Assert.Equal("over_package_budget", result.ReasonCode);
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Empty(rig.StrongClient.Calls);
    }

    [Fact]
    public async Task Executors_that_are_really_unavailable_still_become_an_owner_request()
    {
        using var rig = ReadyRig(strongEnabled: false);
        rig.Credentials.Remove("anthropic.token");

        var result = await Best(rig, ExecutorRig.Package());

        Assert.Equal("owner_request", result.ReasonCode);
        Assert.Single(rig.Approvals.ListPending());
    }

    // ---- 2: the experiment runner creates no orphan owner request ----

    [Fact]
    public async Task Experiment_step_with_no_executor_available_is_a_refusal_and_leaves_no_pending_approval()
    {
        using var rig = ReadyRig(strongEnabled: false);
        rig.Credentials.Remove("anthropic.token");
        var executor = new ExecutionServiceStepExecutor(rig.Service);
        var experiment = new OpportunityExperiment(
            "exp-000000000001", "gol-000000000001", "opp-000000000001", "Un mini-template si vende", "EUR", 500, 100, DateTimeOffset.UnixEpoch.AddYears(60), [], [],
            ExperimentStatuses.Approved, 0, null, null, null, ExperimentActors.Assistant, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);
        var step = new ExperimentStep(0, "Riassumi le novita", ExperimentExecutorKinds.Gateway, 1, "Un paragrafo", "none");

        var outcome = await executor.ExecuteAsync(experiment, step, CancellationToken.None);

        Assert.Equal(StepOutcomeKind.Refused, outcome.Kind);
        Assert.Null(outcome.ApprovalId);
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Empty(rig.AuditOf("executor.owner_request"));
    }

    [Fact]
    public void An_owner_request_result_never_maps_to_a_step_that_waits_for_an_approval_it_cannot_poll()
    {
        var ownerRequest = new ExecutionResult("run-1", "-", ExecutionStatus.ApprovalRequired, "owner_request", 0m, null, null, "appr-1", ExecutionVerdict.Unverified, DateTimeOffset.UnixEpoch);

        var outcome = ExecutionServiceStepExecutor.Map(ownerRequest);

        Assert.Equal(StepOutcomeKind.Refused, outcome.Kind);
        Assert.Null(outcome.ApprovalId);
    }

    // ---- 4: fail-closed guard on the deferred path ----

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "mission-000000000001")]
    [InlineData(true, "mission-000000000001")]
    public async Task A_deferrable_or_mission_resuming_package_is_refused_through_the_real_run_path(bool deferrable, string? missionId)
    {
        using var rig = ReadyRig();
        var package = ExecutorRig.Package() with { Deferrable = deferrable, ResumeMissionId = missionId };

        var viaBest = await Best(rig, package);
        var viaRun = await rig.RunAsync("anthropic-api", package);

        Assert.All([viaBest, viaRun], r => Assert.Equal((ExecutionStatus.Refused, "deferred_disabled"), (r.Status, r.ReasonCode)));
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.StrongClient.Calls);
        Assert.Empty(rig.Store.PendingDeferred());
        Assert.Empty(rig.Approvals.ListPending());
        Assert.Contains(rig.AuditOf("executor.run"), a => a.Reason == "deferred_disabled");
    }

    // ---- 6: unknown spend counts against the chain ----

    [Fact]
    public async Task A_hop_that_failed_with_unknown_spend_is_charged_its_estimate_so_the_chain_stays_bounded()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Research, ["anthropic-api", "ryzhuk-os"]);
        rig.Http.Responder = _ => throw new HttpRequestException("connection reset");

        // anthropic may have been charged its 0.10 estimate (transport error): 0.12 - 0.10 = 0.02 left, below ryzhuk-os's 0.05.
        var result = await Best(rig, ExecutorRig.Package(maxEur: 0.12m));

        Assert.Equal("owner_request", result.ReasonCode);
        Assert.Empty(rig.StrongClient.Calls);
    }

    [Fact]
    public async Task A_hop_that_failed_with_a_known_zero_cost_does_not_eat_the_chain_budget()
    {
        using var rig = ReadyRig();
        rig.Store.SetPinnedOrder(ExecutorCapabilities.Research, ["anthropic-api", "ryzhuk-os"]);
        rig.Http.Responder = _ => new ExecutorHttpResponse(429, "");

        var result = await Best(rig, ExecutorRig.Package(maxEur: 0.12m));

        Assert.Equal("ryzhuk-os", result.ExecutorId);
        Assert.Equal(ExecutionStatus.Completed, result.Status);
    }
}
