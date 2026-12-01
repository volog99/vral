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

/// <summary>Approval gate, happy path, promotion and the approved patch commit.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleApprovalTests : CodingTaskLifecycleTestBase
{
    // ---------------------------------------------------------------- approval gate

    [Fact]
    public async Task Deny_TaskDenied_ExecutorNeverCalled_NoCloneDir()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();

        Assert.True(h.Approvals.Deny(approvalId).Outcome == ApprovalActionOutcome.Denied);
        Assert.Equal(CodingTaskStatus.Denied, h.Get(task.Id).Status);

        var late = await h.ApproveAsync(approvalId);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, late.Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        Assert.Equal(CodingTaskStatus.Denied, h.Get(task.Id).Status);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task MainMovedBeforeApprove_409_ExecutorNeverCalled()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();

        h.CommitSource("other.txt", "main moved\n", "main moved after submit");
        var result = await h.ApproveAsync(approvalId);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(CodingTaskStatus.PendingApproval, h.Get(task.Id).Status);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);
        Assert.Empty(h.Executor.Calls);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
    }

    [Fact]
    public async Task DoubleApproveConcurrent_ExecutorCalledOnce()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();

        var outcomes = await Task.WhenAll(
            Task.Run(() => h.ApproveAsync(approvalId)),
            Task.Run(() => h.ApproveAsync(approvalId)));
        Assert.Single(outcomes, o => o.Outcome == ApprovalActionOutcome.Approved);
        Assert.Single(outcomes, o => o.Outcome == ApprovalActionOutcome.AlreadyResolved);

        await Task.WhenAll(
            Task.Run(() => h.Worker.ProcessAsync(task.Id, CancellationToken.None)),
            Task.Run(() => h.Worker.ProcessAsync(task.Id, CancellationToken.None)));

        Assert.Single(h.Executor.Calls);
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);
    }

    [Fact]
    public async Task CancelThenApprove_NeverRuns()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();

        Assert.True(h.Service.Cancel(task.Id));
        Assert.Equal(CodingTaskStatus.Cancelled, h.Get(task.Id).Status);
        Assert.Equal(ApprovalState.Denied, h.ApprovalStore.Get(approvalId)!.State);

        var late = await h.ApproveAsync(approvalId);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, late.Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        Assert.Equal(CodingTaskStatus.Cancelled, h.Get(task.Id).Status);
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task ApproveThenCancelWhileQueued_NeverRuns()
    {
        using var h = new Harness();
        var id = await h.QueueAsync();

        Assert.True(h.Service.Cancel(id));
        await h.Worker.ProcessAsync(id, CancellationToken.None);

        Assert.Equal(CodingTaskStatus.Cancelled, h.Get(id).Status);
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task RunApprovalExpired_TaskExpired()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit();
        h.ExpireApproval(approvalId);

        // Before the sweep the approval refuses on its own...
        var late = await h.ApproveAsync(approvalId);
        Assert.Equal(ApprovalActionOutcome.Expired, late.Outcome);
        Assert.Equal(CodingTaskStatus.PendingApproval, h.Get(task.Id).Status);

        // ...and the sweep settles the task.
        Assert.Equal(1, h.Service.ExpireDue(DateTimeOffset.UtcNow));
        var expired = h.Get(task.Id);
        Assert.Equal(CodingTaskStatus.Expired, expired.Status);
        Assert.Equal("approval_expired", expired.ErrorCode);
        Assert.Equal(ApprovalState.Denied, h.ApprovalStore.Get(approvalId)!.State);
        Assert.Equal(0, h.Service.ExpireDue(DateTimeOffset.UtcNow));
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task PromotionApprovalExpired_TaskBackToQuarantined()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        Assert.Null(promotion.ErrorCode);
        var approvalId = promotion.Task!.PromotionApprovalId!;
        h.ExpireApproval(approvalId);

        Assert.Equal(1, h.Service.ExpireDue(DateTimeOffset.UtcNow));

        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.Equal(ApprovalState.Denied, h.ApprovalStore.Get(approvalId)!.State);
        // The patch is still there and can be put up for promotion again, with a fresh approval.
        var again = h.Service.RequestPromotion(quarantined.Id);
        Assert.Null(again.ErrorCode);
        Assert.NotEqual(approvalId, again.Task!.PromotionApprovalId);
    }

    // ---------------------------------------------------------------- happy path and promotion

    [Fact]
    public async Task HappyPath_QuarantinedWithPatch_ThenPromote_Adopted()
    {
        using var h = new Harness();
        var before = h.SnapshotSource();
        var (submitted, runApprovalId) = h.Submit(DefaultPrompt);
        var runApproval = h.ApprovalStore.Get(runApprovalId)!;
        Assert.Equal("coding_task:" + submitted.Id, runApproval.ResourceRef);
        Assert.Equal(submitted.ResourceHash, runApproval.ResourceHash);
        Assert.Equal("coding_task.run", runApproval.ActionKind);

        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(runApprovalId)).Outcome);
        await h.Worker.ProcessAsync(submitted.Id, CancellationToken.None);

        var quarantined = h.Get(submitted.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, quarantined.Status);
        Assert.Null(quarantined.ErrorCode);
        Assert.False(quarantined.PromotionBlocked);
        Assert.True(quarantined.PatchBytes > 0);
        Assert.Equal(1, quarantined.FilesChanged);
        Assert.NotNull(quarantined.WriteTreeId);
        Assert.NotNull(quarantined.PatchSha256);
        Assert.Equal(0.01m, quarantined.EstimatedCostUsd);
        Assert.Equal(2, quarantined.NumTurns);

        // After the run only the patch is kept: the clone and the trusted git are gone.
        var taskRoot = h.TaskPaths.TaskRoot(submitted.Id);
        Assert.False(Directory.Exists(Path.Combine(taskRoot, "repo")));
        Assert.False(Directory.Exists(Path.Combine(taskRoot, "trusted.git")));
        var patchPath = Path.Combine(taskRoot, "result.patch");
        var hashedBytes = await File.ReadAllBytesAsync(patchPath);
        Assert.Equal(quarantined.PatchSha256, Convert.ToHexStringLower(SHA256.HashData(hashedBytes)));
        Assert.Equal(quarantined.PatchBytes, hashedBytes.Length);

        // TASK-010: the collected file list is stored with the patch and the development result is built from the stored data.
        Assert.Equal(quarantined.FilesChanged, quarantined.PatchFiles!.Count);
        var result = CodingTaskResultBuilder.Build(quarantined)!;
        Assert.Equal(Ryzhuk.Assistant.Contracts.DevelopmentResultStatus.AwaitingApproval, result.Status);
        Assert.Empty(result.Validate());
        Assert.Equal(quarantined.PatchFiles, result.FilesTouched);
        Assert.Equal(quarantined.PatchSha256, Assert.Single(result.Evidence, e => e.Kind == "diff").Sha256);

        var promotion = h.Service.RequestPromotion(submitted.Id);
        Assert.Null(promotion.ErrorCode);
        var pending = promotion.Task!;
        Assert.Equal(CodingTaskStatus.PromotionPending, pending.Status);
        var promotionApproval = h.ApprovalStore.Get(pending.PromotionApprovalId!)!;
        Assert.Equal(ApprovalKind.Promotion, promotionApproval.Kind);
        Assert.Equal("coding_task_patch:" + submitted.Id, promotionApproval.ResourceRef);
        Assert.Equal("coding_task.promote", promotionApproval.ActionKind);
        Assert.Equal(CodingTaskHashing.PromotionHash(hashedBytes, quarantined.WriteTreeId!, quarantined.BaseSha), promotionApproval.ResourceHash);

        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(promotionApproval.Id)).Outcome);

        var adopted = h.Get(submitted.Id);
        Assert.Equal(CodingTaskStatus.Adopted, adopted.Status);
        var quarantineFile = Path.Combine(h.TaskPaths.QuarantineDir(submitted.Id), "result.patch");
        Assert.Equal(hashedBytes, await File.ReadAllBytesAsync(quarantineFile));
        Assert.False(Directory.Exists(taskRoot));

        // TASK-011a: the only change in the source repository is the new branch rz/<id> (one commit on the base); HEAD, index,
        // tree, the other refs, the HEAD reflog and the work tree are as before.
        var after = h.SnapshotSource();
        var branchRef = "refs/heads/rz/" + submitted.Id;
        var refLines = after.Refs.ReplaceLineEndings("|").Split('|', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(refLines, line => line.EndsWith(branchRef, StringComparison.Ordinal));
        Assert.Equal(before.Refs.ReplaceLineEndings("|"), string.Concat(refLines.Where(line => !line.EndsWith(branchRef, StringComparison.Ordinal)).Select(line => line + "|")));
        Assert.Equal(before, after with { Refs = before.Refs });
        Assert.Equal("rz/" + submitted.Id, adopted.CommitBranch);
        Assert.Equal(RunGit(h.SourceRepo, "rev-parse", "refs/heads/rz/" + submitted.Id).Trim(), adopted.CommitSha);
        Assert.Equal(h.BaseSha, RunGit(h.SourceRepo, "rev-parse", "refs/heads/rz/" + submitted.Id + "^").Trim());
        Assert.Equal(quarantined.WriteTreeId, RunGit(h.SourceRepo, "rev-parse", "refs/heads/rz/" + submitted.Id + "^{tree}").Trim());
        // The host only ever launched the pinned CLI; it never ran apply/am/merge/push/commit anywhere.
        Assert.Single(h.Executor.Calls);
        var launch = h.Executor.Calls[0];
        Assert.Equal(h.ClaudePath, launch.Executable);
        string[] forbiddenVerbs = ["apply", "am", "merge", "push", "commit", "cherry-pick", "reset", "checkout"];
        Assert.DoesNotContain(launch.Arguments, a => forbiddenVerbs.Contains(a, StringComparer.OrdinalIgnoreCase));
        // The source repository is exactly at the commit the task was approved against: nothing committed, staged or modified.
        Assert.Equal(h.BaseSha, RunGit(h.SourceRepo, "rev-parse", "HEAD").Trim());
        Assert.Equal("", RunGit(h.SourceRepo, "status", "--porcelain").Trim());
        Assert.Equal("2", RunGit(h.SourceRepo, "rev-list", "--count", "--all").Trim());
        foreach (var record in h.Audit.ReadAll())
        {
            var text = record.Action + " " + record.Detail;
            foreach (var forbidden in new[] { "apply", "merge", "push", "git commit", "git am" })
            {
                Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        // The adopt audit record names the branch and the commit, and carries no absolute path.
        var adopt = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.adopt");
        Assert.Contains(adopted.CommitBranch!, adopt.Detail, StringComparison.Ordinal);
        Assert.Contains(adopted.CommitSha!, adopt.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(h.WorkRoot, adopt.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PatchTamperedAfterPromote_ApproveReturns409()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approvalId = promotion.Task!.PromotionApprovalId!;

        var patchPath = Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch");
        await File.AppendAllTextAsync(patchPath, "+tampered after the owner was asked\n");

        var result = await h.ApproveAsync(approvalId);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.NotEqual(CodingTaskStatus.Adopted, h.Get(quarantined.Id).Status);
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch")));
        // A tampered patch can no longer be put up for promotion either.
        Assert.Equal(ApprovalActionOutcome.Denied, h.Approvals.Deny(approvalId).Outcome);
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.Equal("patch_tampered", h.Service.RequestPromotion(quarantined.Id).ErrorCode);
    }

    [Fact]
    public async Task PromoteHandler_PatchChangedAfterHashCheck_BlocksAndThrows()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        var patchPath = Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch");
        await File.AppendAllTextAsync(patchPath, "+swapped between the hash check and the adoption\n");

        // The approval layer's hash check already passed; the handler must re-hash the bytes it adopts on its own.
        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        var after = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.True(after.PromotionBlocked);
        Assert.Equal("patch_tampered", after.ErrorCode);
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch")));
    }

    // ---- TASK-011a: the approved patch becomes a commit on rz/<id> ------------------------------------------------------

    [Fact]
    public async Task Promotion_BranchAlreadyExists_RevertsToQuarantine_ThenAdoptsOnceTheBranchIsGone()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var branch = "rz/" + quarantined.Id;
        RunGit(h.SourceRepo, "branch", branch, h.BaseSha);
        var before = h.SnapshotSource();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;

        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        var reverted = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, reverted.Status);
        Assert.False(reverted.PromotionBlocked);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.promote" && r.Reason == "branch_exists");
        Assert.Equal(before, h.SnapshotSource());
        Assert.Equal(h.BaseSha, RunGit(h.SourceRepo, "rev-parse", branch).Trim());
        Assert.True(File.Exists(Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch")));

        // Still promotable: once the owner removed the old branch the same patch is adopted.
        RunGit(h.SourceRepo, "branch", "-D", branch);
        var again = h.Service.RequestPromotion(quarantined.Id);
        Assert.Null(again.ErrorCode);
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(again.Task!.PromotionApprovalId!)).Outcome);
        var adopted = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Adopted, adopted.Status);
        Assert.Equal(branch, adopted.CommitBranch);
    }

    [Fact]
    public async Task Promotion_CommitTreeMismatch_BlocksThePromotionForGood_AndLeavesTheSourceUntouched()
    {
        using var h = new Harness(gitRunner: GitRunnerWith(args =>
            args.Contains("write-tree") ? new SafeProcessResult(true, 0, new string('c', 40) + "\n", "", TimeSpan.Zero, null) : null));
        var quarantined = await h.RunToQuarantinedAsync();
        var before = h.SnapshotSource();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;

        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        var blocked = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, blocked.Status);
        Assert.True(blocked.PromotionBlocked);
        Assert.Equal("commit_tree_mismatch", blocked.ErrorCode);
        Assert.Null(blocked.CommitBranch);
        Assert.Equal(before, h.SnapshotSource());
        Assert.Equal("promotion_blocked", h.Service.RequestPromotion(quarantined.Id).ErrorCode);
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch")));
    }

    [Fact]
    public async Task Promotion_TransitionRefusedAfterTheCommit_DeletesTheBranchAgain()
    {
        using var h = new Harness(wrapStore: true);
        var quarantined = await h.RunToQuarantinedAsync();
        var before = h.SnapshotSource();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        h.HookingStore!.RefuseTransitionTo = CodingTaskStatus.Adopted;

        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        Assert.Equal(CodingTaskStatus.PromotionPending, h.Get(quarantined.Id).Status);
        Assert.Equal(before, h.SnapshotSource());
        Assert.DoesNotContain("rz/", RunGit(h.SourceRepo, "branch", "--list"));
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch")));
    }

    [Fact]
    public async Task Promotion_UnexpectedExceptionAfterTheCommit_DeletesTheBranchAgain()
    {
        using var h = new Harness(wrapStore: true);
        var quarantined = await h.RunToQuarantinedAsync();
        var before = h.SnapshotSource();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        h.HookingStore!.ThrowOnTransitionTo = (CodingTaskStatus.Adopted, new InvalidCastException("injected"));

        await Assert.ThrowsAsync<InvalidCastException>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        Assert.Equal(CodingTaskStatus.PromotionPending, h.Get(quarantined.Id).Status);
        Assert.Equal(before, h.SnapshotSource());
        Assert.DoesNotContain("rz/", RunGit(h.SourceRepo, "branch", "--list"));
        Assert.False(File.Exists(Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch")));
    }

    [Fact]
    public async Task Promotion_GateClosesJustBeforeTheCommit_RevertsWithoutTouchingTheRepository()
    {
        var gate = new ClosesOnSecondCheckGate();
        using var h = new Harness(gateOverride: gate);
        var quarantined = await h.RunToQuarantinedAsync();
        var before = h.SnapshotSource();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        gate.Arm();

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        var after = h.Get(quarantined.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, after.Status);
        Assert.False(after.PromotionBlocked);
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.promote" && r.Reason == "emergency_stop");
        Assert.Equal(before, h.SnapshotSource());
        Assert.DoesNotContain("rz/", RunGit(h.SourceRepo, "branch", "--list"));
    }

    [Fact]
    public async Task StaleQuarantineFile_IdenticalToApprovedBytes_PromotionAdoptsAndKeepsIt()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch"));
        var quarantineFile = Path.Combine(h.TaskPaths.QuarantineDir(quarantined.Id), "result.patch");
        Directory.CreateDirectory(h.TaskPaths.QuarantineDir(quarantined.Id));
        await File.WriteAllBytesAsync(quarantineFile, bytes);

        var result = await h.ApproveAsync(promotion.Task!.PromotionApprovalId!);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(CodingTaskStatus.Adopted, h.Get(quarantined.Id).Status);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(quarantineFile));
    }

    [Fact]
    public async Task StaleQuarantineFile_TruncatedLeftover_MovedAside_PromotionAdopts()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(h.TaskPaths.TaskRoot(quarantined.Id), "result.patch"));
        var quarantineDir = h.TaskPaths.QuarantineDir(quarantined.Id);
        var quarantineFile = Path.Combine(quarantineDir, "result.patch");
        Directory.CreateDirectory(quarantineDir);
        var stale = bytes.AsSpan(0, bytes.Length / 2).ToArray();
        await File.WriteAllBytesAsync(quarantineFile, stale);

        var result = await h.ApproveAsync(promotion.Task!.PromotionApprovalId!);

        // No dead end: the leftover is renamed (never overwritten or deleted), the approved bytes are written fresh, and it is audited.
        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(CodingTaskStatus.Adopted, h.Get(quarantined.Id).Status);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(quarantineFile));
        var moved = Assert.Single(Directory.GetFiles(quarantineDir, "result.patch.stale-*"));
        Assert.Equal(stale, await File.ReadAllBytesAsync(moved));
        Assert.Contains(h.Audit.ReadAll(), r => r.Action == "coding_task.promote" && r.Reason == "stale_quarantine_renamed");
    }

    [Fact]
    public async Task StaleQuarantineFile_IsADirectory_PromotionRefused_NothingMoved()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        var quarantineDir = h.TaskPaths.QuarantineDir(quarantined.Id);
        var quarantineFile = Path.Combine(quarantineDir, "result.patch");
        Directory.CreateDirectory(quarantineFile);

        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        // Only a plain file is moved aside: anything else still refuses, back to Quarantined and untouched.
        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.False(h.Get(quarantined.Id).PromotionBlocked);
        Assert.True(Directory.Exists(quarantineFile));
        Assert.Empty(Directory.GetFileSystemEntries(quarantineDir, "result.patch.stale-*"));
    }

    [SkippableFact]
    public async Task StaleQuarantineFile_IsALink_PromotionRefused_LinkNotFollowedOrMoved()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();
        var promotion = h.Service.RequestPromotion(quarantined.Id);
        var approval = h.ApprovalStore.Get(promotion.Task!.PromotionApprovalId!)!;
        var quarantineDir = h.TaskPaths.QuarantineDir(quarantined.Id);
        Directory.CreateDirectory(quarantineDir);
        var quarantineFile = Path.Combine(quarantineDir, "result.patch");
        var outside = Path.Combine(h.WorkRoot, "outside-target.txt");
        await File.WriteAllTextAsync(outside, "must stay as it is\n");
        try
        {
            File.CreateSymbolicLink(quarantineFile, outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "symbolic links are not available to this user");
        }

        await Assert.ThrowsAnyAsync<Exception>(() => h.Service.PromoteApprovedAsync(approval.PayloadJson, CancellationToken.None));

        Assert.Equal(CodingTaskStatus.Quarantined, h.Get(quarantined.Id).Status);
        Assert.NotNull(new FileInfo(quarantineFile).LinkTarget);
        Assert.Equal("must stay as it is\n", await File.ReadAllTextAsync(outside));
        Assert.Empty(Directory.GetFileSystemEntries(quarantineDir, "result.patch.stale-*"));
    }

    [Fact]
    public async Task Discard_QuarantinedTask_DeletesPatch()
    {
        using var h = new Harness();
        var quarantined = await h.RunToQuarantinedAsync();

        Assert.True(h.Service.Discard(quarantined.Id));

        Assert.Equal(CodingTaskStatus.Discarded, h.Get(quarantined.Id).Status);
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(quarantined.Id)));
        Assert.False(h.Service.Discard(quarantined.Id));
        Assert.False(h.Service.Discard("ct-000000000000"));
    }

    [Fact]
    public async Task EmptyDiff_QuarantinedPatchEmpty_PromoteRejected()
    {
        using var h = new Harness();
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success());

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Quarantined, task.Status);
        Assert.Equal("patch_empty", task.ErrorCode);
        Assert.Equal(0, task.PatchBytes);
        Assert.Equal(0, task.FilesChanged);
        Assert.True(task.PromotionBlocked);
        var before = h.ApprovalStore.ListAll().Count();
        var promotion = h.Service.RequestPromotion(task.Id);
        Assert.Equal("patch_empty", promotion.ErrorCode);
        Assert.Equal(before, h.ApprovalStore.ListAll().Count);
    }

    [Fact]
    public async Task RequestPromotion_RejectsUnknownAndNotQuarantined()
    {
        using var h = new Harness();
        var (task, _) = h.Submit();

        Assert.Equal("task_not_found", h.Service.RequestPromotion("ct-000000000000").ErrorCode);
        Assert.Equal("task_not_found", h.Service.RequestPromotion("not-an-id").ErrorCode);
        Assert.Equal("not_quarantined", h.Service.RequestPromotion(task.Id).ErrorCode);
        await Task.CompletedTask;
    }
}
