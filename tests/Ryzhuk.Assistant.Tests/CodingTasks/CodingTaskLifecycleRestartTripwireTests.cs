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

/// <summary>Restart and expiry, hostile agent, path scope and the tripwire on the stop paths.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleRestartTripwireTests : CodingTaskLifecycleTestBase
{
    // ---------------------------------------------------------------- restart and expiry

    [Fact]
    public async Task RestartWithQueued_FailedHostRestarted_NeverRuns()
    {
        using var h = new Harness();
        var queued = await h.QueueAsync("queued task");
        var preparing = await h.QueueAsync("preparing task");
        var running = await h.QueueAsync("running task");
        var collecting = await h.QueueAsync("collecting task");
        Assert.True(h.Store.TryTransition(preparing, CodingTaskStatus.Queued, CodingTaskStatus.Preparing));
        Assert.True(h.Store.TryTransition(running, CodingTaskStatus.Queued, CodingTaskStatus.Preparing));
        Assert.True(h.Store.TryTransition(running, CodingTaskStatus.Preparing, CodingTaskStatus.Running));
        Assert.True(h.Store.TryTransition(collecting, CodingTaskStatus.Queued, CodingTaskStatus.Preparing));
        Assert.True(h.Store.TryTransition(collecting, CodingTaskStatus.Preparing, CodingTaskStatus.Running));
        Assert.True(h.Store.TryTransition(collecting, CodingTaskStatus.Running, CodingTaskStatus.Collecting));

        h.Service.ReconcileOnStartup();

        foreach (var id in new[] { queued, preparing, running, collecting })
        {
            var task = h.Get(id);
            Assert.Equal(CodingTaskStatus.Failed, task.Status);
            Assert.Equal("host_restarted", task.ErrorCode);
            await h.Worker.ProcessAsync(id, CancellationToken.None);
            Assert.Equal(CodingTaskStatus.Failed, h.Get(id).Status);
        }

        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task WorkerStart_ReconcilesPreviousRunBeforeStartReturns()
    {
        using var h = new Harness();
        var queued = await h.QueueAsync("queued task");
        var running = await h.QueueAsync("running task");
        Assert.True(h.Store.TryTransition(running, CodingTaskStatus.Queued, CodingTaskStatus.Preparing));
        Assert.True(h.Store.TryTransition(running, CodingTaskStatus.Preparing, CodingTaskStatus.Running));
        var orphan = Path.Combine(h.TaskPaths.Root, "ct-bbbbbbbbbbbb");
        Directory.CreateDirectory(Path.Combine(orphan, "repo"));

        await h.Worker.StartAsync(CancellationToken.None);
        try
        {
            // No waiting: the reconcile is part of StartAsync, not of the background loop that runs after it.
            foreach (var id in new[] { queued, running })
            {
                Assert.Equal(CodingTaskStatus.Failed, h.Get(id).Status);
                Assert.Equal("host_restarted", h.Get(id).ErrorCode);
            }

            Assert.False(Directory.Exists(orphan));
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }

        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task TaskApprovedRightAfterWorkerStart_IsNeverFailedAsHostRestarted()
    {
        using var h = new Harness();
        await h.Worker.StartAsync(CancellationToken.None);
        try
        {
            // The start has returned: a reconcile that still ran after this point would fail the freshly approved task.
            var id = await h.QueueAsync("fresh task", workerStarted: true);
            await h.WaitForStatusAsync((id, CodingTaskStatus.Quarantined));

            Assert.Null(h.Get(id).ErrorCode);
            Assert.Single(h.Executor.Calls);
        }
        finally
        {
            await h.Worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ReconcileOnStartup_DeletesOrphans_KeepsQuarantinedAndPromotionPendingPatches()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync("first task");
        var pending = await h.RunToQuarantinedAsync("second task");
        Assert.Null(h.Service.RequestPromotion(pending.Id).ErrorCode);
        var orphan = Path.Combine(h.TaskPaths.Root, "ct-aaaaaaaaaaaa");
        Directory.CreateDirectory(Path.Combine(orphan, "repo"));
        File.WriteAllText(Path.Combine(orphan, "repo", "left-over.txt"), "x");
        File.WriteAllText(Path.Combine(h.TaskPaths.Root, "stray-file.txt"), "x");
        var failedClone = await h.QueueAsync("failed task");
        Directory.CreateDirectory(Path.Combine(h.TaskPaths.TaskRoot(failedClone), "repo"));
        Assert.True(h.Store.TryTransition(failedClone, CodingTaskStatus.Queued, CodingTaskStatus.Preparing));

        h.Service.ReconcileOnStartup();

        Assert.False(Directory.Exists(orphan));
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.Root, "stray-file.txt")));
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(failedClone)));
        Assert.True(File.Exists(Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch")));
        Assert.True(File.Exists(Path.Combine(h.TaskPaths.TaskRoot(pending.Id), "result.patch")));
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.Equal(CodingTaskStatus.PromotionPending, h.Get(pending.Id).Status);
    }

    // ---------------------------------------------------------------- hostile agent

    [Fact]
    public async Task AgentWritesSourceRepoRef_HostTamperSuspected_PromoteRejected()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            File.WriteAllText(Path.Combine(h.SourceRepo, ".git", "refs", "heads", "agent-evil"), h.BaseSha + "\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("source_repo_changed", task.TripwireFindings, StringComparison.Ordinal);
        var before = h.ApprovalStore.ListAll().Count();
        var promotion = h.Service.RequestPromotion(task.Id);
        Assert.Equal("promotion_blocked", promotion.ErrorCode);
        Assert.Equal(before, h.ApprovalStore.ListAll().Count);
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);
    }

    [Theory]
    [InlineData("settings", "claude_settings_changed")]
    [InlineData("owner_token", "owner_token_changed")]
    [InlineData("startup", "startup_entries_changed")]
    [InlineData("claude_json_security", "claude_json_security_changed")]
    [InlineData("scheduled_tasks", "scheduled_tasks_changed")]
    public async Task HardStopFinding_DiscardsPatch_Failed_HostTamperSuspected(string tamper, string finding)
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            h.Tamper(tamper);
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains(finding, task.TripwireFindings, StringComparison.Ordinal);
        Assert.True(task.PromotionBlocked);
        Assert.Null(task.PatchSha256);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        // One call, asserted as is: a task that failed on a hard-stop finding reports the block, not "not quarantined".
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    // ---------------------------------------------------------------- path scope (TASK-008)

    [Fact]
    public async Task PathScope_AgentEditsOutsideAllowedPaths_QuarantinedButNeverPromotable()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "src", "app.txt"), "outside the scope\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunScopedAsync(["docs/**"], null);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("patch_paths_violation", task.ErrorCode);
        Assert.Equal("path_not_allowed:src/app.txt", task.TripwireFindings);
        Assert.NotNull(task.PatchSha256);
        Assert.True(File.Exists(Path.Combine(h.TaskPaths.TaskRoot(task.Id), "result.patch")));
        var approvalsBefore = h.ApprovalStore.ListAll().Count;
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
        Assert.Equal(approvalsBefore, h.ApprovalStore.ListAll().Count);
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);

        // The finish audit lists the repo-relative path only: no clone, task root or temp path leaks into it.
        var finish = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.finish");
        Assert.Contains("path_not_allowed:src/app.txt", finish.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(h.WorkRoot, finish.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(h.WorkRoot.Replace('\\', '/'), finish.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), finish.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PathScope_AgentEditsInsideAllowedPaths_StaysPromotable()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            Directory.CreateDirectory(Path.Combine(call.WorkingDirectory, "docs"));
            File.WriteAllText(Path.Combine(call.WorkingDirectory, "docs", "a.md"), "# A\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunScopedAsync(["docs/**"], null);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.False(task.PromotionBlocked);
        Assert.Null(task.ErrorCode);
        Assert.Null(task.TripwireFindings);
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task PathScope_ForbiddenWinsOverAllowed_AndDeleteOfAForbiddenFileCounts()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.Delete(Path.Combine(call.WorkingDirectory, "src", "app.txt"));
            File.WriteAllText(Path.Combine(call.WorkingDirectory, "src", "new.txt"), "fine\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunScopedAsync(["src/**"], ["src/app.txt"]);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("path_forbidden:src/app.txt", task.TripwireFindings);
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task PathScope_EmptyAllowedList_NothingMayChange()
    {
        using var h = new Harness();

        var task = await h.RunScopedAsync([], null);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("path_not_allowed:README.md", task.TripwireFindings);
    }

    [Fact]
    public async Task PathScope_SecretShapedFileName_IsRedactedInTheStoredFindingAndTheAudit()
    {
        var secret = "ghp_" + new string('a', 36);
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.WriteAllText(Path.Combine(call.WorkingDirectory, "src", secret + ".txt"), "x\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunScopedAsync(["docs/**"], null);

        Assert.True(task.PromotionBlocked);
        Assert.Contains("path_not_allowed:", task.TripwireFindings, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", task.TripwireFindings, StringComparison.Ordinal);
        var finish = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.finish");
        Assert.Contains("[REDACTED:", finish.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", finish.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PathScope_NotSet_BehavesAsBefore()
    {
        using var h = new Harness();

        var task = await h.RunScopedAsync(null, null);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.False(task.PromotionBlocked);
        Assert.Null(task.TripwireFindings);
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task PathScope_AlongsideATripwireFinding_KeepsBothAndTheTamperCode()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            File.WriteAllText(Path.Combine(h.SourceRepo, ".git", "refs", "heads", "agent-evil"), h.BaseSha + "\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunScopedAsync(["docs/**"], null);

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("source_repo_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Contains("path_not_allowed:README.md", task.TripwireFindings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PathScope_ScopeChangedInTheDatabase_NoLongerMatchesTheApprovedHash_NothingRuns()
    {
        using var h = new Harness();
        var (submitted, approvalId) = h.Submit(allowedPaths: ["docs/**"]);
        h.TamperPathsInDatabase(submitted.Id, "[\"**\"]");

        // The approval was bound to the stored scope: the widened scope no longer matches, so the approval refuses.
        Assert.Equal(ApprovalActionOutcome.HashMismatch, (await h.ApproveAsync(approvalId)).Outcome);

        await h.Worker.ProcessAsync(submitted.Id, CancellationToken.None);

        Assert.NotEqual(CodingTaskStatus.Quarantined, h.Get(submitted.Id).Status);
        Assert.Empty(h.Executor.Calls);
    }

    [Theory]
    [InlineData("C:/x")]
    [InlineData("../x")]
    [InlineData("a//b")]
    [InlineData("/abs")]
    public void PathScope_InvalidListsAtSubmit_AreRejected_NothingCreated(string path)
    {
        using var h = new Harness();

        Assert.Equal("paths_invalid", h.Service.Submit(DefaultPrompt, false, "owner", [path], null).ErrorCode);
        Assert.Equal("paths_invalid", h.Service.Submit(DefaultPrompt, false, "owner", null, [path]).ErrorCode);
        Assert.Empty(h.Store.List(10));
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Fact]
    public void PathScope_ValidListsAtSubmit_AreStoredAndBoundIntoTheApprovedHash()
    {
        using var h = new Harness();

        var (task, approvalId) = h.Submit(allowedPaths: ["docs/**"], forbiddenPaths: ["docs/secret"]);

        Assert.Equal(["docs/**"], h.Get(task.Id).AllowedPaths);
        Assert.Equal(["docs/secret"], h.Get(task.Id).ForbiddenPaths);
        Assert.Equal(task.ResourceHash, h.ApprovalStore.Get(approvalId)!.ResourceHash);
        Assert.NotEqual(h.Submit().Task.ResourceHash, task.ResourceHash);
    }

    [Fact]
    public async Task InformationalFindingOnly_ClaudeJsonChanged_StaysQuarantinedAndPromotable()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            File.WriteAllText(h.ClaudeJson, """{"numStartups":3}""");
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.False(task.PromotionBlocked);
        Assert.Null(task.ErrorCode);
        Assert.Null(task.TripwireFindings);
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("claude_json_changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApprovalsChanged_SecondTaskApprovedByOwnerDuringRun_BlocksPromotion()
    {
        // Ruling (conservative): only this run's own approval rows are exempt. The owner approving ANOTHER coding task while
        // a run is in flight is indistinguishable from an agent forging an approval, so it blocks this patch's promotion
        // (the owner can resubmit). The patch itself is kept for review.
        using var h = new Harness();
        string? otherId = null;
        h.Executor.Behavior = async (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            var other = h.Service.Submit("another task", false, "owner");
            Assert.Null(other.ErrorCode);
            otherId = other.Task!.Id;
            Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(other.Approval!.Id)).Outcome);
            return FakeCodingAgentProcessExecutor.Success();
        };

        var task = await h.RunAsync();

        Assert.NotNull(otherId);
        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("approvals_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task ApprovalsChanged_NewCodingTaskApprovalRowCreatedDuringRun_BlocksPromotion()
    {
        // Even a merely PENDING row of another coding task (a planted or forged request) is a finding.
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            Assert.Null(h.Service.Submit("planted task", false, "agent").ErrorCode);
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.True(task.PromotionBlocked);
        Assert.Contains("approvals_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    [Fact]
    public async Task ApprovalsChanged_UnrelatedPendingRequestDuringRun_StaysUnblocked()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            h.Approvals.Enqueue(ApprovalKind.Approval, "other:thing", "", "tester", "unrelated pending request", "other.kind", "{}", false);
            return Task.FromResult(FakeCodingAgentProcessExecutor.Success());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.False(task.PromotionBlocked);
        Assert.Null(task.ErrorCode);
        Assert.Null(task.TripwireFindings);
        Assert.Null(h.Service.RequestPromotion(task.Id).ErrorCode);
    }

    // ---------------------------------------------------------------- tripwire on the stop paths

    [Fact]
    public async Task OwnerTokenWrittenThenTimeout_Failed_HostTamperSuspected()
    {
        using var h = new Harness();
        h.Executor.Behavior = (call, _) =>
        {
            File.AppendAllText(Path.Combine(call.WorkingDirectory, "README.md"), "changed\n");
            h.Tamper("owner_token");
            return Task.FromResult(FakeCodingAgentProcessExecutor.TimedOut());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("owner_token_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.True(task.PromotionBlocked);
        Assert.Null(task.PatchSha256);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("owner_token_changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnerTokenWrittenThenOwnerCancel_Failed_HostTamperSuspected()
    {
        using var h = new Harness();
        var tampered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Executor.Behavior = (_, ct) =>
        {
            h.Tamper("owner_token");
            tampered.SetResult();
            return FakeCodingAgentProcessExecutor.BlockUntilCancelledAsync(ct);
        };
        var id = await h.QueueAsync();

        var run = h.Worker.ProcessAsync(id, CancellationToken.None);
        await tampered.Task.WaitAsync(FakeCodingAgentProcessExecutor.WaitTimeout);
        Assert.True(h.Service.Cancel(id));
        await run;

        var task = h.Get(id);
        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("owner_token_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.True(task.PromotionBlocked);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(id)));
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("owner_token_changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnerReviewFindingThenTimeout_StaysTimedOut_FindingAudited()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) =>
        {
            File.WriteAllText(Path.Combine(h.SourceRepo, ".git", "refs", "heads", "agent-evil"), h.BaseSha + "\n");
            return Task.FromResult(FakeCodingAgentProcessExecutor.TimedOut());
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.TimedOut, task.Status);
        Assert.Equal("timeout", task.ErrorCode);
        Assert.Contains("source_repo_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("source_repo_changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnrelatedOperationCanceled_Failed_OperationAborted()
    {
        // An OperationCanceledException that is NOT the run's own cancellation must not leave the task Running forever
        // (nor be reported as an owner cancel): it settles as a failure with its own code.
        using var h = new Harness();
        h.Executor.Behavior = async (_, _) =>
        {
            await Task.Yield();
            throw new OperationCanceledException("not ours");
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("operation_aborted", task.ErrorCode);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Null(h.Registry.GetReason(task.Id));
    }

    [Theory]
    [InlineData("runner_failed")]
    [InlineData("operation_aborted")]
    public async Task ExecutorThrowsAfterAgentWroteOwnerToken_Failed_HostTamperSuspected(string how)
    {
        // The executor blows up after the agent was launched and had already touched the host: the generic failure paths
        // must still compare the tripwire before the cleanup erases the evidence.
        using var h = new Harness();
        h.Executor.Behavior = async (_, _) =>
        {
            h.Tamper("owner_token");
            await Task.Yield();
            throw how == "runner_failed" ? new InvalidOperationException("boom") : new OperationCanceledException("not ours");
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("host_tamper_suspected", task.ErrorCode);
        Assert.Contains("owner_token_changed", task.TripwireFindings, StringComparison.Ordinal);
        Assert.True(task.PromotionBlocked);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.finish" && r.Detail.Contains("owner_token_changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecutorThrowsAfterLaunch_NoTamper_KeepsRunnerFailedWithExceptionDetail()
    {
        using var h = new Harness();
        h.Executor.Behavior = async (_, _) =>
        {
            await Task.Yield();
            throw new InvalidOperationException("boom with a secret path C:\\private");
        };

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("runner_failed", task.ErrorCode);
        Assert.False(task.PromotionBlocked);
        var finish = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.finish");
        Assert.Contains("InvalidOperationException", finish.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("secret path", finish.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("capability_stop")]
    [InlineData("autonomy_emergency_stop")]
    [InlineData("paused")]
    [InlineData("safe_mode")]
    [InlineData("locked")]
    [InlineData("offline")]
    [InlineData("error")]
    public async Task RequestPromotion_WhileStopped_CreatesNoApproval_AndReturnsTheStopCode(string scenario)
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var approvalsBefore = h.ApprovalStore.ListAll().Count();
        h.CloseGate(scenario);

        var result = h.Service.RequestPromotion(quarantined.Id);

        Assert.Equal(ExpectedClosedCode(scenario), result.ErrorCode);
        Assert.Equal(approvalsBefore, h.ApprovalStore.ListAll().Count());
        var after = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.Null(after.PromotionApprovalId);
    }
}
