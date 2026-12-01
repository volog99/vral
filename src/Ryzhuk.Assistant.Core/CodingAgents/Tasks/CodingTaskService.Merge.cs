using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Outcome of <see cref="CodingTaskService.RequestMergeAsync"/>: the task now awaiting the merge approval, or an error code.</summary>
public sealed record MergeRequestResult(CodingTaskRecord? Task, string? ErrorCode);

/// <summary>
/// TASK-011b: the local merge of an adopted task's branch <c>rz/&lt;id&gt;</c> into an owner-chosen branch. A merge request
/// computes the merge now (nothing is changed); only when it is clean does it create a SEPARATE approval
/// (<c>coding_task.merge</c>) bound to the task id, the merged commit, the target branch name, the commit the target pointed to
/// and the merged tree id. Approving it re-verifies all of that against the repository as it is at that moment and then moves the
/// target ref with a compare-and-swap (<see cref="CodingTaskBranchMerger"/>). No push, fetch or remote, and the owner's work tree,
/// index and HEAD are never touched. The task stays <c>Adopted</c>; its <see cref="CodingTaskRecord.Merge"/> tracks the merge.
/// </summary>
public sealed partial class CodingTaskService
{
    internal const string MergeActionKind = "coding_task.merge";
    internal const string MergeResourceType = "coding_task_merge";

    private void RegisterMergeApproval()
    {
        // Strict by construction (type prefix "coding_task"): no provider or a changed hash refuses the approval.
        _approvals.RegisterHashProvider(MergeResourceType, MergeHashFor, strict: true);
        _approvals.RegisterIdentifiedHandler(MergeActionKind, MergeApprovedAsync);
        _approvals.RegisterDenyHandler(MergeActionKind, OnMergeDenied);
    }

    /// <summary>
    /// Computes the merge of <c>rz/&lt;id&gt;</c> into <paramref name="targetBranch"/> and, when it is clean, puts it up for the
    /// owner's merge approval. Error codes (in this order): <c>task_not_found</c>; <c>not_adopted</c> (not Adopted, or no recorded
    /// commit); <c>merge_not_allowed</c> (a merge approval is pending or the branch is already merged);
    /// <c>merge_target_invalid</c> (bad name, no such branch, a symbolic ref); the gate's stop code (no approval is created while
    /// stopped); a source-repository code; <c>merge_source_moved</c>; <c>merge_target_checked_out</c>; <c>merge_conflict</c> (the
    /// task records the conflicted paths, no approval exists, no ref changed); <c>merge_failed</c>.
    /// </summary>
    public async Task<MergeRequestResult> RequestMergeAsync(string id, string? targetBranch, CancellationToken ct)
    {
        var task = _store.Get(id);
        if (task is null)
        {
            return new MergeRequestResult(null, CodingTaskErrors.TaskNotFound);
        }

        if (task.Status != CodingTaskStatus.Adopted || task.CommitSha is null || task.CommitBranch is null
            || !string.Equals(task.CommitBranch, CodingTaskBranchCommitter.BranchName(task.Id), StringComparison.Ordinal))
        {
            return new MergeRequestResult(task, CodingTaskErrors.NotAdopted);
        }

        var previous = task.Merge?.State ?? CodingTaskMergeStates.None;
        if (previous is CodingTaskMergeStates.PendingApproval or CodingTaskMergeStates.Merged)
        {
            return new MergeRequestResult(task, CodingTaskErrors.MergeNotAllowed);
        }

        if (!CodingTaskBranchMerger.IsValidTargetBranch(targetBranch))
        {
            return new MergeRequestResult(task, CodingTaskErrors.MergeTargetInvalid);
        }

        if (_gate.ClosedReason() is { } closed)
        {
            // Stopped: nothing is computed and no approval row is created.
            return new MergeRequestResult(task, closed);
        }

        var source = _resolver.Resolve();
        if (!source.Ok)
        {
            return new MergeRequestResult(task, source.ErrorCode!);
        }

        if (!string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal))
        {
            return new MergeRequestResult(task, CodingTaskErrors.SourceRepositoryInvalid);
        }

        var merge = await _merger.PrepareAsync(task.Id, task.CommitSha, targetBranch!, source, ct).ConfigureAwait(false);
        if (merge.ErrorCode == CodingTaskErrors.MergeConflict)
        {
            return RecordConflict(task, previous, targetBranch!, merge);
        }

        if (!merge.Ok)
        {
            var code = merge.ErrorCode is CodingTaskErrors.MergeTargetInvalid or CodingTaskErrors.MergeSourceMoved or CodingTaskErrors.MergeTargetCheckedOut
                or CodingTaskErrors.MergeDriverConfigured
                ? merge.ErrorCode
                : CodingTaskErrors.MergeFailed;
            _notifier.Audit("merge_blocked", "error", task.Id, code, new { phase = "requested", branch = targetBranch, commitSha = task.CommitSha, targetSha = merge.TargetSha });
            return new MergeRequestResult(task, code);
        }

        var hash = CodingTaskHashing.MergeHash(task.Id, task.CommitSha, targetBranch!, merge.TargetSha!, merge.TreeId!);
        var reason = $"Merge branch {task.CommitBranch} of coding task {task.Id} into {targetBranch}: merged tree {merge.TreeId![..12]}";
        var approval = _approvals.Enqueue(
            ApprovalKind.Approval,
            MergeResourceType + ":" + task.Id,
            hash,
            Actor,
            reason,
            MergeActionKind,
            JsonSerializer.Serialize(new { taskId = task.Id, hash }),
            snapshotRequired: false,
            _options.ApprovalTtl);

        var pendingState = new CodingTaskMerge(
            CodingTaskMergeStates.PendingApproval, targetBranch, merge.TargetSha, merge.TreeId, approval.Id);
        if (!_store.TryUpdateMerge(task.Id, previous, pendingState))
        {
            _approvals.ResolveAsDenied(approval.Id, Actor, "task_not_mergeable");
            return new MergeRequestResult(_store.Get(id), CodingTaskErrors.MergeNotAllowed);
        }

        _notifier.Audit("merge_requested", "allow", task.Id, "merge_requested", new
        {
            approvalId = approval.Id,
            branch = targetBranch,
            commitSha = task.CommitSha,
            targetSha = merge.TargetSha,
            treeId = merge.TreeId,
            resourceHash = hash,
        });
        var pending = _store.Get(id) ?? task;
        _notifier.Changed(pending);
        return new MergeRequestResult(pending, null);
    }

    private MergeRequestResult RecordConflict(CodingTaskRecord task, string previous, string targetBranch, BranchMergeResult merge)
    {
        var conflict = new CodingTaskMerge(
            CodingTaskMergeStates.MergeConflict, targetBranch, merge.TargetSha, ConflictPaths: merge.ConflictPaths, Error: CodingTaskErrors.MergeConflict);
        if (_store.TryUpdateMerge(task.Id, previous, conflict))
        {
            _notifier.Audit("merge_conflict", "denied", task.Id, CodingTaskErrors.MergeConflict, new
            {
                branch = targetBranch,
                commitSha = task.CommitSha,
                targetSha = merge.TargetSha,
                conflictedFiles = merge.ConflictPaths.Count,
            });
            if (_store.Get(task.Id) is { } updated)
            {
                _notifier.Changed(updated);
            }
        }

        return new MergeRequestResult(_store.Get(task.Id) ?? task, CodingTaskErrors.MergeConflict);
    }

    private string? MergeHashFor(string taskId)
    {
        try
        {
            var task = _store.Get(taskId);
            if (task is not { Status: CodingTaskStatus.Adopted, CommitSha: { } commitSha }
                || task.Merge is not { State: CodingTaskMergeStates.PendingApproval, Target: { } target, TargetSha: { } targetSha, TreeId: { } treeId })
            {
                return null;
            }

            return CodingTaskHashing.MergeHash(task.Id, commitSha, target, targetSha, treeId);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or SqliteException)
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>coding_task.merge</c> handler. The approval layer verified the hash and claimed the approval (at most once); here
    /// everything is verified AGAIN against the repository as it is now, then the target ref moves. A refused or stale merge
    /// (gate closed, task branch or target moved, target checked out, a different merged tree) is NOT an exception: it is
    /// recorded on the task (<c>failed</c> + the code) and audited, and the approval reports <c>merged = false</c>. The
    /// audit record of the decision is written BEFORE the ref moves; without it nothing moves.
    /// </summary>
    private async Task<object?> MergeApprovedAsync(string approvalId, string payloadJson, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out var payloadHash))
        {
            throw new InvalidOperationException("The coding_task.merge payload is invalid.");
        }

        var task = _store.Get(taskId);
        if (task is not { Status: CodingTaskStatus.Adopted, CommitSha: { } commitSha }
            || task.Merge is not { State: CodingTaskMergeStates.PendingApproval, Target: { } target, TargetSha: { } targetSha, TreeId: { } treeId } merge
            || !string.Equals(merge.ApprovalId, approvalId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The coding task is not awaiting this merge approval.");
        }

        var rehashed = CodingTaskHashing.MergeHash(task.Id, commitSha, target, targetSha, treeId);
        if (!ConstantTimeEquals(rehashed, payloadHash))
        {
            return FailMerge(task, merge, CodingTaskErrors.HashChanged);
        }

        if (_gate.ClosedReason() is { } closed)
        {
            return FailMerge(task, merge, closed);
        }

        var source = _resolver.Resolve();
        if (!source.Ok || !string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal))
        {
            return FailMerge(task, merge, CodingTaskErrors.MergeFailed);
        }

        // The gate is checked once more right before the ref moves: the approval may have waited a while.
        if (_gate.ClosedReason() is { } closedNow)
        {
            return FailMerge(task, merge, closedNow);
        }

        // The decision is on record before anything changes; without an audit trail nothing moves (fail closed).
        if (!_notifier.Audit("merge_approved", "approved", task.Id, "merge_approved", new
        {
            approvalId,
            branch = target,
            commitSha,
            targetSha,
            treeId,
            resourceHash = rehashed,
        }))
        {
            return FailMerge(task, merge, CodingTaskErrors.AuditUnavailable);
        }

        var result = await _merger.CompleteAsync(task.Id, commitSha, target, targetSha, treeId, approvalId, source, MergeClosedReason(task.Id), cancellationToken).ConfigureAwait(false);
        if (!result.Ok)
        {
            return FailMerge(task, merge, result.ErrorCode!);
        }

        var merged = new CodingTaskMerge(CodingTaskMergeStates.Merged, target, targetSha, treeId, approvalId, result.MergeCommitSha);
        if (!_store.TryUpdateMerge(task.Id, CodingTaskMergeStates.PendingApproval, merged, approvalId))
        {
            // The ref moved but the task could not record it: the merge commit is in the audit record below.
            _notifier.Audit("merge_blocked", "error", task.Id, "merge_state_not_recorded", new { approvalId, branch = target, mergeCommitSha = result.MergeCommitSha });
            throw new InvalidOperationException("The coding task changed during the merge.");
        }

        _notifier.Audit("merged", "approved", task.Id, "merged", new
        {
            approvalId,
            branch = target,
            commitSha,
            targetSha,
            treeId,
            mergeCommitSha = result.MergeCommitSha,
        });
        if (_store.Get(task.Id) is { } updated)
        {
            _notifier.Changed(updated);
        }

        return new { taskId = task.Id, merged = true, target, mergeCommitSha = result.MergeCommitSha };
    }

    /// <summary>
    /// PERMREAL1F: the closed-reason function the merger asks again right before the target ref moves: the shared gate (emergency stop, pause) first, then
    /// <c>git_commit</c>. Composed here, not inside the shared gate, so the approved rollback (D5) stays out of it.
    /// </summary>
    private Func<string?> MergeClosedReason(string taskId) =>
        () => _gate.ClosedReason() ?? GitCommitGate.DeniedCodeOrNull(_permissionCheck, "git_commit.merge", taskId);

    /// <summary>The approved merge was not executed: the task records <c>failed</c> + the code, the decision is audited.</summary>
    private object FailMerge(CodingTaskRecord task, CodingTaskMerge merge, string code)
    {
        var approvalId = merge.ApprovalId;
        var failed = merge with { State = CodingTaskMergeStates.Failed, Error = code };
        if (_store.TryUpdateMerge(task.Id, CodingTaskMergeStates.PendingApproval, failed, approvalId))
        {
            _notifier.Audit("merge_blocked", "error", task.Id, code, new
            {
                approvalId,
                branch = merge.Target,
                commitSha = task.CommitSha,
                targetSha = merge.TargetSha,
                treeId = merge.TreeId,
            });
            if (_store.Get(task.Id) is { } updated)
            {
                _notifier.Changed(updated);
            }
        }

        return new { taskId = task.Id, merged = false, code };
    }

    private void OnMergeDenied(string approvalId, string payloadJson)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out _))
        {
            return;
        }

        var task = _store.Get(taskId);
        if (task is { Status: CodingTaskStatus.Adopted, Merge: { State: CodingTaskMergeStates.PendingApproval } merge }
            && string.Equals(merge.ApprovalId, approvalId, StringComparison.Ordinal))
        {
            SettleMergeFailed(task, merge, CodingTaskErrors.MergeDenied);
        }
    }

    private bool ExpireMergeApproval(CodingTaskRecord task, DateTimeOffset now)
    {
        var merge = task.Merge!;
        var approval = merge.ApprovalId is { } id ? _approvalStore.Get(id) : null;

        // A CLAIMED (Approved) approval belongs to the handler that is executing, or has executed, the merge: the sweep never
        // settles it (no 'failed' while a merge runs, no second merge). Only a Pending approval that ran out, or one that was
        // denied or expired, is settled here.
        if (approval is { State: ApprovalState.Approved } || (approval is { State: ApprovalState.Pending } && !IsExpired(approval, now)))
        {
            return false;
        }

        var resolved = approval is { State: ApprovalState.Pending } && _approvals.ResolveAsDenied(approval.Id, Actor, "expired");
        var reverted = SettleMergeFailed(
            task, merge, approval is { State: ApprovalState.Denied } ? CodingTaskErrors.MergeDenied : CodingTaskErrors.ApprovalExpired);
        return resolved || reverted;
    }

    /// <summary>A merge approval that can no longer be answered (denied, expired): the task can be offered a new merge request.</summary>
    private bool SettleMergeFailed(CodingTaskRecord task, CodingTaskMerge merge, string code)
    {
        if (!_store.TryUpdateMerge(task.Id, CodingTaskMergeStates.PendingApproval, merge with { State = CodingTaskMergeStates.Failed, Error = code }, merge.ApprovalId))
        {
            return false;
        }

        _notifier.Audit("merge_blocked", "denied", task.Id, code, new
        {
            approvalId = merge.ApprovalId,
            branch = merge.Target,
            commitSha = task.CommitSha,
            targetSha = merge.TargetSha,
        });
        if (_store.Get(task.Id) is { } updated)
        {
            _notifier.Changed(updated);
        }

        return true;
    }
}
