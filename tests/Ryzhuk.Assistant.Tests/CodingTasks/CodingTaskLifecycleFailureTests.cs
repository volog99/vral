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

/// <summary>Timeout, failures, executable pin, submit validation and the stop paths.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleFailureTests : CodingTaskLifecycleTestBase
{
    // ---------------------------------------------------------------- timeout, failures, pin

    [Fact]
    public async Task Timeout_TimedOut_CloneCleaned()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.TimedOut());

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.TimedOut, task.Status);
        Assert.Equal("timeout", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Null(h.Registry.GetReason(task.Id));
    }

    [Fact]
    public async Task JobAssignmentFails_Failed()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(new SafeProcessResult(
            Started: false, ExitCode: null, Stdout: "", Stderr: "", Duration: TimeSpan.Zero, Error: "job_assignment_failed"));

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("job_assignment_failed", task.ErrorCode);
        Assert.True(h.Executor.Calls[0].RequireJob);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Theory]
    [InlineData("wrong_sha", "cli_binary_untrusted")]
    [InlineData("missing_file", "executable_not_found")]
    public async Task PinMismatch_CliBinaryUntrusted_ExecutorNeverCalled(string scenario, string expectedCode)
    {
        using var h = scenario == "wrong_sha"
            ? new Harness(pinSha: new string('0', 64))
            : new Harness(createExecutable: false);

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal(expectedCode, task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task OversizedStdout_AgentOutputUnparseable()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success(new string('x', 100_000)));
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("agent_output_unparseable", task.ErrorCode);
        Assert.Null(task.PatchSha256);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task AgentReportsError_Failed()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(
            """{"type":"result","subtype":"error_max_turns","is_error":true,"result":"gave up"}"""));

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("agent_reported_error", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task ResultExcerpt_IsRedactedBeforePersisting()
    {
        using var h = new Harness();
        var secret = "ghp_" + new string('a', 36);
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success(
                $$"""{"type":"result","subtype":"success","is_error":false,"result":"my token is {{secret}} ok","num_turns":1}"""));
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.NotNull(task.ResultExcerpt);
        Assert.DoesNotContain(secret, task.ResultExcerpt, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", task.ResultExcerpt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordHashTamperedBeforePreparing_FailedHashChanged()
    {
        using var h = new Harness();
        var id = await h.QueueAsync();
        h.TamperPromptInDatabase(id);

        await h.Worker.ProcessAsync(id, CancellationToken.None);

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("hash_changed", task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
    }

    [Fact]
    public async Task ExistingTaskRoot_Failed_TaskRootUnsafe_ExecutorNeverCalled()
    {
        using var h = new Harness();
        var id = await h.QueueAsync();
        Directory.CreateDirectory(h.TaskPaths.TaskRoot(id));

        await h.Worker.ProcessAsync(id, CancellationToken.None);

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("task_root_unsafe", task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task PlatformUnsupported_SubmitRejected_AndQueuedTaskFails()
    {
        using var h = new Harness();
        var queuedId = await h.QueueAsync();

        h.PlatformSupported = false;
        var rejected = h.Service.Submit(DefaultPrompt, false, "owner");
        Assert.Equal("platform_unsupported", rejected.ErrorCode);
        Assert.Null(rejected.Task);
        Assert.Null(rejected.Approval);
        Assert.Single(h.Store.List(int.MaxValue));

        await h.Worker.ProcessAsync(queuedId, CancellationToken.None);
        var task = h.Get(queuedId);
        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("platform_unsupported", task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
    }

    // ---------------------------------------------------------------- submit validation

    [Fact]
    public void Submit_UnpairedSurrogatePrompt_RejectedWithoutApproval()
    {
        using var h = new Harness();
        var prompt = "fix this " + ((char)0xD800) + " please";

        var result = h.Service.Submit(prompt, false, "owner");

        Assert.Equal("prompt_invalid_text", result.ErrorCode);
        Assert.Null(result.Task);
        Assert.Null(result.Approval);
        Assert.Empty(h.Store.List(int.MaxValue));
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Submit_EmptyPrompt_Rejected(string prompt)
    {
        using var h = new Harness();

        var result = h.Service.Submit(prompt, false, "owner");

        Assert.Equal("prompt_length_out_of_range", result.ErrorCode);
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Fact]
    public void Submit_TooLongPrompt_Rejected()
    {
        using var h = new Harness();

        var result = h.Service.Submit(new string('x', CodingAgentTaskRequestValidator.MaxPromptCharacters + 1), false, "owner");

        Assert.Equal("prompt_length_out_of_range", result.ErrorCode);
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Fact]
    public void Submit_QueueFull_AfterFiveOpenTasks()
    {
        using var h = new Harness();
        for (var i = 0; i < 5; i++)
        {
            h.Submit($"task number {i}");
        }

        var result = h.Service.Submit("one too many", false, "owner");

        Assert.Equal("queue_full", result.ErrorCode);
        Assert.Equal(5, h.ApprovalStore.ListAll().Count);
    }

    [Fact]
    public async Task FiveQueuedTasksCancelled_SixthApproveIsAcceptedNotQueueFull()
    {
        // Cancelled tasks leave their ids in the run queue until a worker skips them: they must never count as capacity.
        using var h = new Harness();
        var cancelled = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            cancelled.Add(await h.QueueAsync($"task number {i}"));
        }

        foreach (var id in cancelled)
        {
            Assert.True(h.Service.Cancel(id));
        }

        var (sixth, approvalId) = h.Submit("sixth task");
        var approved = await h.ApproveAsync(approvalId);

        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(CodingTaskStatus.Queued, h.Get(sixth.Id).Status);
        Assert.Null(h.Get(sixth.Id).ErrorCode);
        Assert.True(h.Queue.Reader.TryRead(out var queued));
        Assert.Equal(sixth.Id, queued);
        Assert.False(h.Queue.Reader.TryRead(out _));
    }

    [Fact]
    public void Queue_FullOfLiveIds_StillRefuses_AndDrainKeepsOrderOfLiveOnes()
    {
        var queue = new CodingTaskQueue(3);
        Assert.True(queue.TryEnqueue("a"));
        Assert.True(queue.TryEnqueue("b"));
        Assert.True(queue.TryEnqueue("c"));

        Assert.False(queue.TryEnqueue("d", _ => true));
        Assert.True(queue.TryEnqueue("d", id => id != "b"));

        var order = new List<string>();
        while (queue.Reader.TryRead(out var id))
        {
            order.Add(id);
        }

        Assert.Equal(new[] { "a", "c", "d" }, order);
    }

    [Fact]
    public void Submit_RequestedBy_IsRedactedAndBounded()
    {
        using var h = new Harness();
        var secret = "ghp_" + new string('a', 36);

        var result = h.Service.Submit(DefaultPrompt, false, $"agent {secret}\r\n" + new string('x', 200));

        Assert.Null(result.ErrorCode);
        var requestedBy = h.ApprovalStore.Get(result.Approval!.Id)!.RequestedBy;
        Assert.DoesNotContain("ghp_", requestedBy, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', requestedBy);
        Assert.DoesNotContain('\n', requestedBy);
        Assert.InRange(requestedBy.Length, 1, 64);
        Assert.Equal("owner", h.ApprovalStore.Get(h.Service.Submit(DefaultPrompt, false, "  ").Approval!.Id)!.RequestedBy);
    }

    [Fact]
    public void Submit_WhenSourceRepositoryUnresolvable_RejectedWithoutApproval()
    {
        using var h = new Harness(sourceRootOverride: Path.Combine(Path.GetTempPath(), "rz-no-such-" + Guid.NewGuid().ToString("N")));

        var result = h.Service.Submit(DefaultPrompt, false, "owner");

        Assert.NotNull(result.ErrorCode);
        Assert.Null(result.Task);
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    // ---------------------------------------------------------------- stop paths

    [Theory]
    [InlineData("capability_stop")]
    [InlineData("autonomy_emergency_stop")]
    [InlineData("paused")]
    [InlineData("safe_mode")]
    [InlineData("locked")]
    [InlineData("offline")]
    [InlineData("error")]
    public void StopActiveAtSubmit_Rejected(string scenario)
    {
        using var h = new Harness();
        h.CloseGate(scenario);

        var result = h.Service.Submit(DefaultPrompt, false, "owner");

        Assert.Equal(ExpectedClosedCode(scenario), result.ErrorCode);
        Assert.Null(result.Task);
        Assert.Empty(h.Store.List(int.MaxValue));
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Theory]
    [InlineData("capability_stop")]
    [InlineData("autonomy_emergency_stop")]
    [InlineData("paused")]
    [InlineData("safe_mode")]
    [InlineData("locked")]
    [InlineData("offline")]
    [InlineData("error")]
    public async Task AutonomyEmergencyStopOrPaused_QueuedNeverStarts(string scenario)
    {
        using var h = new Harness();
        var id = await h.QueueAsync();
        h.CloseGate(scenario);

        await h.Worker.ProcessAsync(id, CancellationToken.None);

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal(ExpectedClosedCode(scenario), task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
    }

    [Fact]
    public async Task TaskRegisteredAfterStop_Cancelled_NeverRuns()
    {
        // The gate is forced open so only the cancellation registry can stop this one: a task that registers while the
        // emergency stop is already active must receive an already-cancelled token and never start a process.
        using var h = new Harness(openGate: true);
        var id = await h.QueueAsync();
        h.Stop.Engage();

        await h.Worker.ProcessAsync(id, CancellationToken.None);

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("emergency_stop_active", task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
        Assert.Null(h.Registry.GetReason(id));
    }

    [Fact]
    public async Task EmergencyStopDuringRunning_Cancelled_EmergencyStopActive()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await h.WaitForAgentLaunchAsync(id);
        h.Stop.Engage();
        await run;

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("emergency_stop_active", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
        Assert.Null(h.Registry.GetReason(id));
        // Nothing new can start while the stop is active.
        Assert.Equal("emergency_stop_active", h.Service.Submit(DefaultPrompt, false, "owner").ErrorCode);
        Assert.Single(h.Executor.Calls);
    }

    [Fact]
    public async Task AssistantStopDuringRunning_Cancelled()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await h.WaitForAgentLaunchAsync(id);
        // What AssistantService.Stop does: state Offline, then CancelAll("assistant_stop").
        h.State = AssistantState.Offline;
        Assert.Equal(1, h.Registry.CancelAll("assistant_stop"));
        await run;

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("assistant_stop", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
    }

    [Fact]
    public async Task CancelWhileRunning_Cancelled()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await h.WaitForAgentLaunchAsync(id);
        Assert.True(h.Service.Cancel(id));
        await run;

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("cancelled_by_owner", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
    }

    [Fact]
    public async Task HostShutdownDuringRunning_Cancelled_HostShutdown()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        var id = await h.QueueAsync();
        using var shutdown = new CancellationTokenSource();

        var run = h.Worker.ProcessAsync(id, shutdown.Token);
        await h.WaitForAgentLaunchAsync(id);
        await shutdown.CancelAsync();
        await run;

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal("host_shutdown", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
    }

    [Theory]
    [InlineData(CodingTaskStatus.Preparing, CodingTaskStatus.Cancelled, 0)]
    [InlineData(CodingTaskStatus.Running, CodingTaskStatus.Cancelled, 0)]
    [InlineData(CodingTaskStatus.Collecting, CodingTaskStatus.Failed, 1)]
    public async Task GateClosedAfterEnteringPhase_NextTransitionRefused(CodingTaskStatus entered, CodingTaskStatus expected, int executorCalls)
    {
        // The gate is consulted before EVERY advancing transition: closing it right after a phase was entered stops the
        // run at the next transition (a stop during Collecting ends as Failed, never as Quarantined). Running is entered
        // BEFORE the process is started, so a gate closed right then must keep the process from ever starting.
        using var h = new Harness(wrapStore: true);
        h.HookingStore!.AfterTransition = (_, _, to) =>
        {
            if (to == entered)
            {
                h.State = AssistantState.Paused;
            }
        };

        var task = await h.RunAsync();

        Assert.Equal(expected, task.Status);
        Assert.Equal(executorCalls, h.Executor.Calls.Count);
        Assert.NotEqual(CodingTaskStatus.Quarantined, task.Status);
        Assert.Null(task.PatchSha256);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Theory]
    [InlineData("owner_cancel", "cancelled_by_owner")]
    [InlineData("emergency_stop", "emergency_stop_active")]
    [InlineData("assistant_stop", "assistant_stop")]
    public async Task StopRightAfterRunningTransition_ProcessNeverStarted(string how, string expectedCode)
    {
        // The window between "Running" being persisted and the process being launched: a cancel or stop landing there
        // trips the run's token, and the executor must not be called at all.
        using var h = new Harness(wrapStore: true);
        h.HookingStore!.AfterTransition = (id, _, to) =>
        {
            if (to != CodingTaskStatus.Running)
            {
                return;
            }

            switch (how)
            {
                case "owner_cancel":
                    Assert.True(h.Service.Cancel(id));
                    break;
                case "emergency_stop":
                    h.Stop.Engage();
                    break;
                default:
                    h.State = AssistantState.Offline;
                    Assert.Equal(1, h.Registry.CancelAll("assistant_stop"));
                    break;
            }
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Cancelled, task.Status);
        Assert.Equal(expectedCode, task.ErrorCode);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Null(h.Registry.GetReason(task.Id));
    }

    [Fact]
    public async Task EmergencyStopDuringCollecting_Failed()
    {
        using var h = new Harness(wrapStore: true);
        h.HookingStore!.AfterTransition = (_, _, to) =>
        {
            if (to == CodingTaskStatus.Collecting)
            {
                h.Stop.Engage();
            }
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("emergency_stop_active", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task DuplicateRegister_Throws_AndKeepsTheOtherRunsEntry()
    {
        using var h = new Harness();
        var id = await h.QueueAsync();
        h.Registry.Register(id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Worker.ProcessAsync(id, CancellationToken.None));

        // The failed duplicate must not have unregistered (or cancelled) the entry that owns the id.
        Assert.True(h.Registry.Cancel(id, "probe"));
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task EmergencyStop_WithStartedWorker_CancelsRunningAndQueued()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, ct) => FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");
            Assert.Equal(CodingTaskStatus.Queued, h.Get(queued).Status);

            h.Stop.Engage();

            await h.WaitForStatusAsync((running, CodingTaskStatus.Cancelled), (queued, CodingTaskStatus.Cancelled));
            Assert.Equal("emergency_stop_active", h.Get(running).ErrorCode);
            Assert.Equal("emergency_stop_active", h.Get(queued).ErrorCode);
            Assert.Single(h.Executor.Calls);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task EmergencyStop_AfterWorkerRestart_StillCancelsQueuedTask()
    {
        using var h = new Harness();
        // The running task ignores cancellation, so it stays in the executor: the queued one can only be settled by the
        // engage handler of the (restarted) worker, never by the worker loop picking it up afterwards.
        var release = new TaskCompletionSource<SafeProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Executor.Behavior = (_, _) => release.Task;
        await h.StartWorkerAsync();
        await h.Worker.StopAsync(CancellationToken.None);
        await h.StartWorkerAsync();
        try
        {
            var running = await h.QueueAsync("first task", workerStarted: true);
            await h.WaitForAgentLaunchAsync(running);
            var queued = await h.QueueAsync("second task");
            Assert.Equal(CodingTaskStatus.Queued, h.Get(queued).Status);

            h.Stop.Engage();

            await h.WaitForStatusAsync((queued, CodingTaskStatus.Cancelled));
            Assert.Equal("emergency_stop_active", h.Get(queued).ErrorCode);
            Assert.Single(h.Executor.Calls);
        }
        finally
        {
            release.TrySetResult(FakeCodingAgentProcessExecutor.Cancelled());
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StartedWorker_RunsApprovedTaskFromTheQueue()
    {
        using var h = new Harness();
        await h.StartWorkerAsync();
        try
        {
            var id = await h.QueueAsync(workerStarted: true);

            await h.WaitForStatusAsync((id, CodingTaskStatus.Quarantined));
            Assert.Single(h.Executor.Calls);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }
}
