using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>Owner-review findings that survive every ending, and the pause behaviour of the started worker.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecyclePauseTests : CodingTaskLifecycleTestBase
{
    // ---------------------------------------------------------------- owner-review findings survive every ending

    [Theory]
    [InlineData("nonzero_exit", CodingTaskStatus.Failed, "agent_reported_error")]
    [InlineData("unparseable_output", CodingTaskStatus.Failed, "agent_output_unparseable")]
    [InlineData("scan_rejection", CodingTaskStatus.Failed, "nested_repository")]
    [InlineData("cancel_during_collecting", CodingTaskStatus.Failed, "cancelled_by_owner")]
    public async Task OwnerReviewFinding_IsPersistedAndAudited_WhateverEndsTheRunAfterTheCompare(
        string scenario, CodingTaskStatus expectedStatus, string expectedCode)
    {
        // The agent leaves an owner-review trace (a new branch in the source repository) and then fails on purpose: the
        // finding must not vanish with the failure, or a hostile agent could hide it by erroring out.
        using var h = new Harness(wrapStore: scenario == "cancel_during_collecting");
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            File.WriteAllText(Path.Combine(h.SourceRepo, ".git", "refs", "heads", "agent-evil"), h.BaseSha + "\n");
            switch (scenario)
            {
                case "nonzero_exit":
                    return Task.FromResult(new SafeProcessResult(
                        Started: true, ExitCode: 1, Stdout: FakeCodingAgentProcessExecutor.SuccessStdout, Stderr: "", Duration: TimeSpan.FromSeconds(1), Error: null));
                case "unparseable_output":
                    return Task.FromResult(FakeCodingAgentProcessExecutor.Success("this is not json"));
                case "scan_rejection":
                    Directory.CreateDirectory(Path.Combine(call.WorkingDirectory, "nested", ".git"));
                    return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
                default:
                    return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
            }
        };
        if (scenario == "cancel_during_collecting")
        {
            h.HookingStore!.AfterTransition = (id, _, to) =>
            {
                if (to == CodingTaskStatus.Collecting)
                {
                    Assert.True(h.Service.Cancel(id));
                }
            };
        }

        var task = await h.RunAsync();

        Assert.Equal(expectedStatus, task.Status);
        Assert.Equal(expectedCode, task.ErrorCode);
        Assert.Contains("source_repo_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("source_repo_changed", StringComparison.Ordinal));
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Theory]
    [InlineData("job_assignment_failed", "job_assignment_failed")]
    [InlineData("could not start", "process_start_failed")]
    public async Task ProcessNotStartedAfterLaunchAttempt_StillComparesTheTripwire(string error, string codeWithoutTamperCheck)
    {
        // The launch is reported as failed, but the agent may have run before the failure was detected: the tripwire still decides.
        using var h = new Harness();
        h.Executor.Behavior = (_, _) =>
        {
            h.Tamper("owner_token");
            return Task.FromResult(new SafeProcessResult(Started: false, ExitCode: null, Stdout: "", Stderr: "", Duration: TimeSpan.Zero, Error: error));
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.NotEqual(codeWithoutTamperCheck, task.ErrorCode);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("owner_token_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.True(task.PromotionBlocked);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("owner_token_changed", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- pause

    [Fact]
    public async Task PauseDuringRunning_Cancelled_AssistantPaused_TripwireCompared()
    {
        using var h = new Harness();
        CancellationToken launched = default;
        h.Executor.Behavior = (_, ct) =>
        {
            launched = ct;
            File.WriteAllText(Path.Combine(h.SourceRepo, ".git", "refs", "heads", "agent-evil"), h.BaseSha + "\n");
            return FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        };
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await h.WaitForAgentLaunchAsync(id);
        // What AssistantService.Pause does: state Paused, then CancelAll("assistant_paused").
        h.State = AssistantState.Paused;
        Assert.Equal(1, h.Registry.CancelAll("assistant_paused"));
        await run;

        var task = h.Get(id);
        Assert.True(launched.IsCancellationRequested);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("assistant_paused", task.ErrorCode);
        Assert.Contains("source_repo_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
        Assert.Null(h.Registry.GetReason(id));
    }

    [Fact]
    public async Task PauseWithStartedWorker_QueuedTaskWaits_AndRunsAfterResume()
    {
        // Pause is reversible: the running task is cancelled, but a task that is merely queued must neither fail nor be
        // cancelled. It waits while the assistant is paused and runs once it is resumed.
        using var h = new Harness();
        h.Executor.Behavior = BlockFirstLaunchThenSucceed();
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");

            h.State = AssistantState.Paused;
            Assert.Equal(1, h.Registry.CancelAll("assistant_paused"));
            await h.WaitForStatusAsync((running, CodingTaskStatus.Cancelled));

            // The worker re-read the pause gate after the pause: the second task is still waiting, untouched.
            await h.WaitForGateReevaluationsAsync(queued, rounds: 4);
            Assert.Equal(CodingTaskStatus.Queued, h.Get(queued).Status);
            Assert.Null(h.Get(queued).ErrorCode);
            Assert.Single(h.Executor.Calls);

            h.State = AssistantState.Online;
            await h.WaitForStatusAsync((queued, CodingTaskStatus.Quarantined));
            Assert.Equal(2, h.Executor.Calls.Count);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task PauseWithStartedWorker_QueuedTaskCancelledByOwnerWhileWaiting_IsNeverStarted()
    {
        using var h = new Harness();
        h.Executor.Behavior = BlockFirstLaunchThenSucceed();
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");
            h.State = AssistantState.Paused;
            Assert.Equal(1, h.Registry.CancelAll("assistant_paused"));
            await h.WaitForStatusAsync((running, CodingTaskStatus.Cancelled));
            await h.WaitForGateReevaluationsAsync(queued);
            Assert.Equal(CodingTaskStatus.Queued, h.Get(queued).Status);

            Assert.True(h.Service.Cancel(queued));
            h.State = AssistantState.Online;
            await h.RunProbeAsync();

            Assert.Equal(CodingTaskStatus.Cancelled, h.Get(queued).Status);
            Assert.Equal("cancelled_by_owner", h.Get(queued).ErrorCode);
            Assert.Equal(2, h.Executor.Calls.Count);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("error")]
    public async Task StopWithStartedWorker_QueuedTaskIsCancelled_AndNeverRunsAfterStart(string scenario)
    {
        // Only a pause holds a queued task back. Stop (offline) and error disarm it: after the next /start nothing may launch
        // without fresh owner intent.
        using var h = new Harness();
        h.Executor.Behavior = BlockFirstLaunchThenSucceed();
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");

            // What AssistantService.Stop does: state Offline, then CancelAll("assistant_stop").
            h.CloseGate(scenario);
            Assert.Equal(1, h.Registry.CancelAll("assistant_stop"));
            await h.WaitForStatusAsync((running, CodingTaskStatus.Cancelled));
            await h.WaitForStatusAsync((queued, CodingTaskStatus.Cancelled));
            Assert.Contains(h.Get(queued).ErrorCode, new[] { "assistant_not_running", "assistant_stop" });

            h.State = AssistantState.Online;
            await h.RunProbeAsync();

            Assert.Equal(CodingTaskStatus.Cancelled, h.Get(queued).Status);
            Assert.Equal(2, h.Executor.Calls.Count);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("capability_stop")]
    [InlineData("autonomy_emergency_stop")]
    public async Task PauseThenEmergencyStop_HeldQueuedTaskIsCancelled_AndNothingRunsAfterResume(string scenario)
    {
        using var h = new Harness();
        h.Executor.Behavior = BlockFirstLaunchThenSucceed();
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");
            h.State = AssistantState.Paused;
            Assert.Equal(1, h.Registry.CancelAll("assistant_paused"));
            await h.WaitForStatusAsync((running, CodingTaskStatus.Cancelled));
            await h.WaitForGateReevaluationsAsync(queued);
            Assert.Equal(CodingTaskStatus.Queued, h.Get(queued).Status);

            h.CloseGate(scenario);
            await h.WaitForStatusAsync((queued, CodingTaskStatus.Cancelled));
            Assert.Equal("emergency_stop_active", h.Get(queued).ErrorCode);

            // Resume: the emergency stop is lifted and the assistant is online again.
            h.Stop.Reset();
            h.Mode = AutonomyMode.Supervised;
            h.State = AssistantState.Online;
            await h.RunProbeAsync();

            Assert.Equal(CodingTaskStatus.Cancelled, h.Get(queued).Status);
            Assert.Equal(2, h.Executor.Calls.Count);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>The first launch blocks until cancelled (the running task); every later one changes the clone and succeeds (a task that was held back, or the probe).</summary>
    private static Func<FakeExecutorCall, CancellationToken, Task<SafeProcessResult>> BlockFirstLaunchThenSucceed()
    {
        var launches = 0;
        return (call, ct) =>
        {
            if (Interlocked.Increment(ref launches) == 1)
            {
                return FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
            }

            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "agent change\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9)]
    public void WorkerConstruction_GateWaitIntervalBelowTheFloor_Throws(int milliseconds)
    {
        using var h = new Harness();
        var options = new CodingTaskRuntimeOptions { GateWaitInterval = TimeSpan.FromMilliseconds(milliseconds) };
        var notifier = new CodingTaskNotifier(h.Audit, h.Events);

        Assert.Throws<ArgumentOutOfRangeException>(() => new CodingTaskWorker(h.Runner, h.Service, h.Queue, h.Stop, h.Gate, notifier, options));
    }
}
