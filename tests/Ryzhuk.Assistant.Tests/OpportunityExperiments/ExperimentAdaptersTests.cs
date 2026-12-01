using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;
using Xunit;
using StepOutcome = Ryzhuk.Assistant.Core.OpportunityExperiments.StepOutcome;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>TASK-047a4: the production adapters between the runner and the existing executor and limits machinery.</summary>
public sealed class ExperimentAdaptersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-exp-adapters-" + Guid.NewGuid().ToString("n"));

    public ExperimentAdaptersTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static ExecutionResult Result(ExecutionStatus status) => new("run-1", "exec", status, "reason_code", 0m, null, null, null, ExecutionVerdict.Unverified, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(ExecutionStatus.Completed, StepOutcomeKind.Succeeded)]
    [InlineData(ExecutionStatus.Submitted, StepOutcomeKind.Succeeded)]
    [InlineData(ExecutionStatus.ApprovalRequired, StepOutcomeKind.WaitingApproval)]
    [InlineData(ExecutionStatus.Refused, StepOutcomeKind.Refused)]
    [InlineData(ExecutionStatus.Failed, StepOutcomeKind.Failed)]
    public void Execution_status_maps_to_a_step_outcome_and_only_a_refusal_means_nothing_ran(ExecutionStatus status, StepOutcomeKind expected)
    {
        var outcome = ExecutionServiceStepExecutor.Map(Result(status));
        Assert.Equal(expected, outcome.Kind);
        Assert.Equal("reason_code", outcome.Code);
    }

    [Fact]
    public void Every_execution_status_is_mapped_explicitly()
    {
        foreach (var status in Enum.GetValues<ExecutionStatus>())
        {
            var kind = ExecutionServiceStepExecutor.Map(Result(status)).Kind;
            Assert.True(status is ExecutionStatus.Completed or ExecutionStatus.Submitted ? kind == StepOutcomeKind.Succeeded : kind != StepOutcomeKind.Succeeded, status.ToString());
        }
    }

    [Theory]
    [InlineData("none")]
    [InlineData("spend")]
    [InlineData("contact")]
    [InlineData("publish")]
    public async Task Every_executor_step_runs_with_untrusted_input_whatever_its_action_label(string actionKind)
    {
        using var rig = new ExecutorRig();
        rig.AllowSpend();
        var executor = new ExecutionServiceStepExecutor(rig.Service);
        var experiment = new OpportunityExperiment(
            "exp-000000000001", "gol-000000000001", "opp-000000000001", "Un mini-template si vende", "EUR", 500, 100, DateTimeOffset.UnixEpoch.AddYears(60), [], [],
            ExperimentStatuses.Approved, 0, null, null, null, ExperimentActors.Assistant, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);
        var step = new ExperimentStep(0, "Riassumi le novita", ExperimentExecutorKinds.Gateway, 1, "Un paragrafo", actionKind);

        await executor.ExecuteAsync(experiment, step, CancellationToken.None);

        Assert.NotEmpty(rig.Policy.Facts);
        Assert.All(rig.Policy.Facts, f => Assert.True(f is not null && f.Taint.HasFlag(Ryzhuk.Assistant.Core.Policy.StepTaint.UntrustedInput)));
    }

    [Fact]
    public void Identical_call_cap_is_the_stricter_of_three_and_the_owner_step_cap_and_never_looser_when_unreadable()
    {
        var store = new MissionLimitsStore(new AssistantDataPaths(_root));
        var caps = new MissionCapsExperimentCaps(store);
        Assert.Equal(3, caps.MaxIdenticalCalls);

        store.Save(new GlobalMissionCaps(50m, 24, 2, 3));
        Assert.Equal(2, caps.MaxIdenticalCalls);

        store.Save(new GlobalMissionCaps(50m, 24, 40, 3));
        Assert.Equal(3, caps.MaxIdenticalCalls);

        File.WriteAllText(new AssistantDataPaths(_root).MissionLimitsPath, "not json");
        Assert.Equal(3, caps.MaxIdenticalCalls);
    }
}
