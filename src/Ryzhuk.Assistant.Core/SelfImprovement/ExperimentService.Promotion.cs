using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// Outcome of a promotion or rollback request: the experiment now awaiting the owner's approval and the id of that approval, or a
/// fixed error code (and, for a conflict, the relative names of the conflicted files: never their contents).
/// </summary>
public sealed record ExperimentPromotionResult(
    ExperimentRecord? Experiment, string? ApprovalId, string? ErrorCode, IReadOnlyList<string> ConflictPaths)
{
    internal static ExperimentPromotionResult Refused(string code, IReadOnlyList<string>? conflictPaths = null) => new(null, null, code, conflictPaths ?? []);
}

/// <summary>
/// TASK-018 (AS-8): the promotion of a measured experiment and its rollback, both ONLY behind the owner's explicit approval.
/// <para>
/// Promotion is the local merge of the candidate commit (the task branch <c>rz/&lt;task&gt;</c>) into an owner-chosen local branch,
/// with the plumbing of <see cref="CodingTaskBranchMerger"/> (no checkout, no push, the owner's work tree and index are never
/// touched). A request only computes the merge and, when it is clean, creates a SEPARATE approval (<c>experiment.promote</c>) bound
/// to the experiment, the candidate commit, the SHA-256 of the verdict the owner saw, the target branch, the commit it pointed to and
/// the merged tree. The verdict is advisory (its numbers come from the candidate's own code) and security is non-compensable: an
/// experiment whose verdict is not promotion-eligible can never be promoted, and an eligible one still needs the approval.
/// </para>
/// <para>
/// Rollback never rewrites history. It creates ONE new revert commit on top of the CURRENT head of the target branch (the changes
/// of the promoted merge commit are undone with a three-way merge, so later commits are kept) and moves the branch forward to it
/// with a compare-and-swap. No reset, no force, no push; a later change that conflicts with the revert is a refusal
/// (<c>rollback_conflict</c>), not a guess. Approving executes at most once; whatever fails after the claim is recorded as
/// <c>promote_failed</c> / <c>rollback_failed</c> with a fixed code and the experiment keeps its status.
/// </para>
/// </summary>
public sealed partial class ExperimentService
{
    public const string PromoteActionKind = "experiment.promote";
    public const string RollbackActionKind = "experiment.rollback";

    internal const string PromoteResourceType = "experiment_promote";
    internal const string RollbackResourceType = "experiment_rollback";

    private const string ApprovalActor = "experiment";

    private void RegisterPromotionApprovals()
    {
        // Strict (the approval layer ignores the client's echo, claims the approval before the handler runs and refuses a changed or
        // unavailable hash): both resource types are registered strict explicitly, the action kinds are not coding_task ones.
        _approvals.RegisterHashProvider(PromoteResourceType, PromoteHashFor, strict: true);
        _approvals.RegisterIdentifiedHandler(PromoteActionKind, PromoteApprovedAsync);
        _approvals.RegisterDenyHandler(PromoteActionKind, OnApprovalDenied);
        _approvals.RegisterHashProvider(RollbackResourceType, RollbackHashFor, strict: true);
        _approvals.RegisterIdentifiedHandler(RollbackActionKind, RollbackApprovedAsync);
        _approvals.RegisterDenyHandler(RollbackActionKind, OnApprovalDenied);
    }

    // ------------------------------------------------------------------ promotion request

    /// <summary>
    /// Computes the merge of the candidate into <paramref name="targetBranch"/> and, when it is clean, puts it up for the owner's
    /// <c>experiment.promote</c> approval. Refused, in this order, with a fixed code: the gate is closed; <c>experiment_not_found</c>;
    /// <c>experiment_transition_invalid</c> (not <c>Measured</c>); <c>experiment_busy</c> (an approval is pending);
    /// <c>experiment_not_eligible</c> (the verdict does not say so; there is no override); <c>merge_target_invalid</c>;
    /// <c>experiment_not_own_repository</c>; the merge refusals (<c>merge_source_moved</c>, <c>merge_target_checked_out</c>,
    /// <c>merge_driver_configured</c>, <c>merge_conflict</c> with the conflicted paths, <c>merge_failed</c>). No approval exists and no
    /// ref changed after a refusal.
    /// </summary>
    public async Task<ExperimentPromotionResult> RequestPromoteAsync(string? id, string? targetBranch, CancellationToken ct)
    {
        if (_gate.ClosedReason() is { } closed)
        {
            return RefuseRequest("promote_requested", ExperimentErrors.FromGate(closed), null);
        }

        if (!ExperimentIds.IsValid(id) || SettleIfStale(_store.Get(id)) is not { } experiment)
        {
            return RefuseRequest("promote_requested", ExperimentErrors.NotFound, null);
        }

        if (experiment.Status != ExperimentStatus.Measured)
        {
            return RefuseRequest("promote_requested", ExperimentErrors.TransitionInvalid, experiment);
        }

        if (ExperimentPromotionStates.IsPending(experiment.Promotion.State))
        {
            return RefuseRequest("promote_requested", ExperimentErrors.Busy, experiment);
        }

        if (ExperimentPromotionStates.IsUnrecorded(experiment.Promotion.State))
        {
            return RefuseRequest("promote_requested", experiment.Promotion.State, experiment);
        }

        if (experiment.Verdict is not { PromotionEligible: true })
        {
            return RefuseRequest("promote_requested", ExperimentErrors.NotEligible, experiment);
        }

        if (!CodingTaskBranchMerger.IsValidTargetBranch(targetBranch))
        {
            return RefuseRequest("promote_requested", CodingTaskErrors.MergeTargetInvalid, experiment);
        }

        if (!TryResolveOwnRepository(experiment.RepositoryId, out var source))
        {
            return RefuseRequest("promote_requested", ExperimentErrors.NotOwnRepository, experiment);
        }

        var merge = await _merger.PrepareAsync(experiment.CodingTaskId, experiment.CandidateCommit, targetBranch!, source, ct).ConfigureAwait(false);
        if (!merge.Ok)
        {
            var code = MergeRefusalCode(merge.ErrorCode, rollback: false);
            return RefuseRequest("promote_requested", code, experiment, code == CodingTaskErrors.MergeConflict ? merge.ConflictPaths : null);
        }

        var hash = ExperimentHashing.PromoteHash(
            experiment.Id, experiment.CandidateCommit, ExperimentHashing.VerdictSha256(experiment.Verdict), targetBranch!, merge.TargetSha!, merge.TreeId!);
        var reason = $"Promote experiment {experiment.Id} (candidate {experiment.CandidateCommit[..12]}) by merging it into {targetBranch}: merged tree "
            + $"{merge.TreeId![..12]}. The verdict is advisory only (benchmarks_trust {experiment.Verdict.BenchmarksTrust}): its numbers were produced by the "
            + "candidate's own code, so review the change itself.";
        var next = experiment.Promotion with
        {
            State = ExperimentPromotionStates.PendingApproval,
            Target = targetBranch,
            TargetSha = merge.TargetSha,
            TreeId = merge.TreeId,
            ErrorCode = null,
        };
        return Enqueue(experiment, ExperimentStatus.Measured, PromoteResourceType, PromoteActionKind, hash, reason, next, "promote_requested");
    }

    // ------------------------------------------------------------------ rollback request

    /// <summary>
    /// Computes the revert of the promoted merge commit on top of the CURRENT head of its target branch and, when it is clean, puts it
    /// up for the owner's <c>experiment.rollback</c> approval. Refused, in this order, with a fixed code: the gate is closed;
    /// <c>experiment_not_found</c>; <c>experiment_transition_invalid</c> (not <c>Promoted</c>); <c>experiment_busy</c>;
    /// <c>experiment_not_own_repository</c>; the target refusals of the promotion; <c>rollback_conflict</c> (a later change of the
    /// branch conflicts with the revert; the conflicted paths are returned); <c>rollback_failed</c> (the promoted commit is no longer
    /// part of the branch). No approval exists and no ref changed after a refusal.
    /// </summary>
    public async Task<ExperimentPromotionResult> RequestRollbackAsync(string? id, CancellationToken ct)
    {
        if (_gate.ClosedReason() is { } closed)
        {
            return RefuseRequest("rollback_requested", ExperimentErrors.FromGate(closed), null);
        }

        if (!ExperimentIds.IsValid(id) || SettleIfStale(_store.Get(id)) is not { } experiment)
        {
            return RefuseRequest("rollback_requested", ExperimentErrors.NotFound, null);
        }

        if (experiment.Status != ExperimentStatus.Promoted || experiment.Promotion is not { PromotedCommit: { } promotedCommit, Target: { } target })
        {
            return RefuseRequest("rollback_requested", ExperimentErrors.TransitionInvalid, experiment);
        }

        if (ExperimentPromotionStates.IsPending(experiment.Promotion.State))
        {
            return RefuseRequest("rollback_requested", ExperimentErrors.Busy, experiment);
        }

        if (ExperimentPromotionStates.IsUnrecorded(experiment.Promotion.State))
        {
            return RefuseRequest("rollback_requested", experiment.Promotion.State, experiment);
        }

        if (!TryResolveOwnRepository(experiment.RepositoryId, out var source))
        {
            return RefuseRequest("rollback_requested", ExperimentErrors.NotOwnRepository, experiment);
        }

        var revert = await _merger.PrepareRevertAsync(experiment.CodingTaskId, promotedCommit, target, source, ct).ConfigureAwait(false);
        if (!revert.Ok)
        {
            var code = MergeRefusalCode(revert.ErrorCode, rollback: true);
            return RefuseRequest("rollback_requested", code, experiment, code == ExperimentErrors.RollbackConflict ? revert.ConflictPaths : null);
        }

        var hash = ExperimentHashing.RollbackHash(experiment.Id, promotedCommit, target, revert.TargetSha!, revert.TreeId!);
        var reason = $"Roll back experiment {experiment.Id}: add a NEW commit on {target} that undoes the promoted merge {promotedCommit[..12]} "
            + $"(revert tree {revert.TreeId![..12]}). History is not rewritten and nothing is pushed.";
        var next = experiment.Promotion with
        {
            State = ExperimentPromotionStates.RollbackPendingApproval,
            TargetSha = revert.TargetSha,
            TreeId = revert.TreeId,
            ErrorCode = null,
        };
        return Enqueue(experiment, ExperimentStatus.Promoted, RollbackResourceType, RollbackActionKind, hash, reason, next, "rollback_requested");
    }

    /// <summary>The approval row first, then the compare-and-set that binds it to the experiment (a lost race denies the row again).</summary>
    private ExperimentPromotionResult Enqueue(
        ExperimentRecord experiment, ExperimentStatus status, string resourceType, string actionKind, string hash, string reason,
        ExperimentPromotion next, string auditAction)
    {
        var approval = _approvals.Enqueue(
            ApprovalKind.Approval,
            resourceType + ":" + experiment.Id,
            hash,
            ApprovalActor,
            reason,
            actionKind,
            JsonSerializer.Serialize(new { experimentId = experiment.Id, hash }),
            snapshotRequired: false,
            _approvalTtl);

        var pending = next with { ApprovalId = approval.Id };
        if (!_store.TryUpdatePromotion(experiment.Id, status, experiment.Promotion, pending))
        {
            _approvals.ResolveAsDenied(approval.Id, ApprovalActor, "experiment_not_requestable");
            return RefuseRequest(auditAction, ExperimentErrors.Busy, experiment);
        }

        _notifier.Audit(auditAction, "allow", "pending_approval", experiment.Id, experiment.CodingTaskId, Details(pending, extra: ("resourceHash", hash)));
        var current = _store.Get(experiment.Id) ?? experiment with { Promotion = pending };
        _notifier.Changed(current);
        return new ExperimentPromotionResult(current, approval.Id, null, []);
    }

    // ------------------------------------------------------------------ approval: promote

    private string? PromoteHashFor(string experimentId)
    {
        try
        {
            if (!ExperimentIds.IsValid(experimentId)
                || _store.Get(experimentId) is not { Status: ExperimentStatus.Measured, Verdict: { } verdict } experiment
                || experiment.Promotion is not { State: ExperimentPromotionStates.PendingApproval, Target: { } target, TargetSha: { } targetSha, TreeId: { } treeId })
            {
                return null;
            }

            return ExperimentHashing.PromoteHash(experiment.Id, experiment.CandidateCommit, ExperimentHashing.VerdictSha256(verdict), target, targetSha, treeId);
        }
        catch (Exception ex) when (IsRecoverableHashFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>experiment.promote</c> handler. The approval layer verified the hash and claimed the approval (at most once); here the
    /// experiment, its verdict, the candidate and the target are verified AGAIN as they are now, then the target ref moves. A refused
    /// or stale promotion (and any exception after the claim) is NOT thrown: it is recorded as <c>promote_failed</c> + a fixed code,
    /// audited, and the approval reports <c>promoted = false</c>. The audit record of the decision is written BEFORE the ref moves.
    /// </summary>
    private async Task<object?> PromoteApprovedAsync(string approvalId, string payloadJson, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payloadJson, out var experimentId, out var payloadHash))
        {
            throw new InvalidOperationException("The experiment.promote payload is invalid.");
        }

        if (_store.Get(experimentId) is not { Status: ExperimentStatus.Measured } experiment
            || experiment.Promotion is not { State: ExperimentPromotionStates.PendingApproval, Target: { } target, TargetSha: { } targetSha, TreeId: { } treeId } promotion
            || !string.Equals(promotion.ApprovalId, approvalId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The experiment is not awaiting this promotion approval.");
        }

        var refMoved = false;
        try
        {
            if (experiment.Verdict is not { } verdict)
            {
                return Failed(experiment, ExperimentErrors.StateChanged);
            }

            var rehashed = ExperimentHashing.PromoteHash(
                experiment.Id, experiment.CandidateCommit, ExperimentHashing.VerdictSha256(verdict), target, targetSha, treeId);
            if (!ConstantTimeEquals(rehashed, payloadHash))
            {
                return Failed(experiment, CodingTaskErrors.HashChanged);
            }

            // Security is non-compensable and the check is repeated: an approval never promotes what the verdict does not allow.
            if (!verdict.PromotionEligible)
            {
                return Failed(experiment, ExperimentErrors.NotEligible);
            }

            if (_gate.ClosedReason() is { } closed)
            {
                return Failed(experiment, ExperimentErrors.FromGate(closed));
            }

            if (!TryResolveOwnRepository(experiment.RepositoryId, out var source))
            {
                return Failed(experiment, ExperimentErrors.NotOwnRepository);
            }

            // The decision is on record before anything changes; without an audit trail nothing moves (fail closed).
            if (!_notifier.Audit("promote_approved", "approved", "promote_approved", experiment.Id, experiment.CodingTaskId, Details(promotion, extra: ("resourceHash", rehashed))))
            {
                return Failed(experiment, CodingTaskErrors.AuditUnavailable);
            }

            var result = await _merger.CompleteAsync(
                experiment.CodingTaskId, experiment.CandidateCommit, target, targetSha, treeId, approvalId, source,
                () => GateReason() ?? GitCommitGate.DeniedCodeOrNull(_permissionCheck, "git_commit.promote", experiment.Id), cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                return Failed(experiment, result.ErrorCode!);
            }

            // From here the target ref HAS moved: nothing below may report a failure or throw, only record (or give up recording).
            refMoved = true;
            return RecordPromoted(experiment, promotion, result.MergeCommitSha!);
        }
        catch (Exception) when (!refMoved)
        {
            // The claim is final (no second attempt): settle the experiment instead of leaving it pending. Only a fixed code is kept.
            return Failed(experiment, ExperimentErrors.PromoteFailed);
        }
    }

    /// <summary>
    /// The target ref moved to <paramref name="mergeCommit"/>: record <c>Measured -&gt; Promoted</c>. Never throws and never reports a
    /// failure: a store that cannot record it (after one retry) leaves <c>promote_unrecorded</c> with the commit, which blocks any
    /// further request, instead of an experiment that claims nothing happened.
    /// </summary>
    private object RecordPromoted(ExperimentRecord experiment, ExperimentPromotion promotion, string mergeCommit)
    {
        var done = promotion with { State = ExperimentPromotionStates.None, PromotedCommit = mergeCommit, ErrorCode = null };
        if (TryRecordTransition(experiment.Id, ExperimentStatus.Measured, ExperimentStatus.Promoted, done))
        {
            _notifier.Audit("promoted", "approved", "promoted", experiment.Id, experiment.CodingTaskId, Details(done));
            NotifyCurrent(experiment.Id);
            return new { experimentId = experiment.Id, promoted = true, target = promotion.Target, promotedCommit = mergeCommit };
        }

        return Unrecorded(experiment, promotion, mergeCommit, rollback: false);
    }

    /// <summary>One compare-and-set of the status move; a store exception is retried once (a refusal of the compare-and-set is final).</summary>
    private bool TryRecordTransition(string id, ExperimentStatus from, ExperimentStatus to, ExperimentPromotion done)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return _store.TryTransition(id, from, to, promotion: done);
            }
            catch (Exception)
            {
                // Retry once, then give up: the caller settles the unrecorded state.
            }
        }

        return false;
    }

    /// <summary>
    /// The ref moved (or may have) and the experiment could not record it: the state becomes <c>*_unrecorded</c> with the new commit
    /// when it is known, the experiment keeps its status and refuses further requests. Always audited with the commit.
    /// </summary>
    private object Unrecorded(ExperimentRecord experiment, ExperimentPromotion pending, string? commit, bool rollback)
    {
        var code = rollback ? ExperimentErrors.RollbackUnrecorded : ExperimentErrors.PromoteUnrecorded;
        var next = pending with
        {
            State = code,
            ErrorCode = code,
            PromotedCommit = rollback ? pending.PromotedCommit : commit ?? pending.PromotedCommit,
            RollbackCommit = rollback ? commit ?? pending.RollbackCommit : pending.RollbackCommit,
        };

        var settled = false;
        try
        {
            settled = _store.TryUpdatePromotion(experiment.Id, experiment.Status, pending, next);
        }
        catch (Exception)
        {
            // The store is unavailable: the audit record below is then the only trace of the commit.
        }

        _notifier.Audit(code, "error", code, experiment.Id, experiment.CodingTaskId, Details(next, extra: ("stateRecorded", settled ? "true" : "false")));
        if (settled)
        {
            NotifyCurrent(experiment.Id);
        }

        return rollback
            ? new { experimentId = experiment.Id, rolledBack = true, recorded = false, code, rollbackCommit = commit }
            : new { experimentId = experiment.Id, promoted = true, recorded = false, code, promotedCommit = commit };
    }

    // ------------------------------------------------------------------ approval: rollback

    private string? RollbackHashFor(string experimentId)
    {
        try
        {
            if (!ExperimentIds.IsValid(experimentId)
                || _store.Get(experimentId) is not { Status: ExperimentStatus.Promoted } experiment
                || experiment.Promotion is not { State: ExperimentPromotionStates.RollbackPendingApproval, PromotedCommit: { } promoted, Target: { } target, TargetSha: { } head, TreeId: { } treeId })
            {
                return null;
            }

            return ExperimentHashing.RollbackHash(experiment.Id, promoted, target, head, treeId);
        }
        catch (Exception ex) when (IsRecoverableHashFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>experiment.rollback</c> handler: like <see cref="PromoteApprovedAsync"/>, for the revert commit. The head must still be
    /// the one the owner approved the revert on (otherwise <c>rollback_failed</c> + <c>merge_target_moved</c>: nothing moves).
    /// </summary>
    private async Task<object?> RollbackApprovedAsync(string approvalId, string payloadJson, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payloadJson, out var experimentId, out var payloadHash))
        {
            throw new InvalidOperationException("The experiment.rollback payload is invalid.");
        }

        if (_store.Get(experimentId) is not { Status: ExperimentStatus.Promoted } experiment
            || experiment.Promotion is not { State: ExperimentPromotionStates.RollbackPendingApproval, PromotedCommit: { } promotedCommit, Target: { } target, TargetSha: { } head, TreeId: { } treeId } promotion
            || !string.Equals(promotion.ApprovalId, approvalId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The experiment is not awaiting this rollback approval.");
        }

        var refMoved = false;
        try
        {
            var rehashed = ExperimentHashing.RollbackHash(experiment.Id, promotedCommit, target, head, treeId);
            if (!ConstantTimeEquals(rehashed, payloadHash))
            {
                return Failed(experiment, CodingTaskErrors.HashChanged);
            }

            if (_gate.ClosedReason() is { } closed)
            {
                return Failed(experiment, ExperimentErrors.FromGate(closed));
            }

            if (!TryResolveOwnRepository(experiment.RepositoryId, out var source))
            {
                return Failed(experiment, ExperimentErrors.NotOwnRepository);
            }

            // D5: an approved undo is never blocked by git_commit (the emergency stop above and GateReason below still stop it); the record says so.
            var rollbackDetails = Details(promotion, extra: ("resourceHash", rehashed));
            rollbackDetails["permission"] = "git_commit_not_required_d5";
            if (!_notifier.Audit("rollback_approved", "approved", "rollback_approved", experiment.Id, experiment.CodingTaskId, rollbackDetails))
            {
                return Failed(experiment, CodingTaskErrors.AuditUnavailable);
            }

            var message = $"Revert experiment {experiment.Id} (promoted {promotedCommit[..12]})";
            var result = await _merger.CompleteRevertAsync(
                experiment.CodingTaskId, promotedCommit, target, head, treeId, message, source, GateReason, cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                return Failed(experiment, result.ErrorCode == CodingTaskErrors.MergeConflict ? ExperimentErrors.RollbackConflict : result.ErrorCode!);
            }

            // From here the target ref HAS moved: nothing below may report a failure or throw, only record (or give up recording).
            refMoved = true;
            return RecordRolledBack(experiment, promotion, result.MergeCommitSha!);
        }
        catch (Exception) when (!refMoved)
        {
            return Failed(experiment, ExperimentErrors.RollbackFailed);
        }
    }

    /// <summary>Like <see cref="RecordPromoted"/>, for <c>Promoted -&gt; RolledBack</c> and the revert commit.</summary>
    private object RecordRolledBack(ExperimentRecord experiment, ExperimentPromotion promotion, string revertCommit)
    {
        var done = promotion with { State = ExperimentPromotionStates.None, RollbackCommit = revertCommit, ErrorCode = null };
        if (TryRecordTransition(experiment.Id, ExperimentStatus.Promoted, ExperimentStatus.RolledBack, done))
        {
            _notifier.Audit("rolled_back", "approved", "rolled_back", experiment.Id, experiment.CodingTaskId, Details(done));
            NotifyCurrent(experiment.Id);
            return new { experimentId = experiment.Id, rolledBack = true, target = promotion.Target, rollbackCommit = revertCommit };
        }

        return Unrecorded(experiment, promotion, revertCommit, rollback: true);
    }

    // ------------------------------------------------------------------ settling

    /// <summary>The approved action was not executed: <c>*_failed</c> + the code, the experiment keeps its status, the decision is audited.</summary>
    private object Failed(ExperimentRecord experiment, string code)
    {
        var rollback = experiment.Promotion.State == ExperimentPromotionStates.RollbackPendingApproval;
        SettlePending(experiment, rollback ? ExperimentPromotionStates.RollbackFailed : ExperimentPromotionStates.PromoteFailed, code, "error");
        return rollback
            ? new { experimentId = experiment.Id, rolledBack = false, code }
            : new { experimentId = experiment.Id, promoted = false, code };
    }

    /// <summary>The owner denied the approval (or it was denied by the system): the experiment can be offered a new request.</summary>
    private void OnApprovalDenied(string approvalId, string payloadJson)
    {
        if (!TryParsePayload(payloadJson, out var experimentId, out _) || _store.Get(experimentId) is not { } experiment
            || !ExperimentPromotionStates.IsPending(experiment.Promotion.State)
            || !string.Equals(experiment.Promotion.ApprovalId, approvalId, StringComparison.Ordinal))
        {
            return;
        }

        var rollback = experiment.Promotion.State == ExperimentPromotionStates.RollbackPendingApproval;
        SettlePending(experiment, ExperimentPromotionStates.None, rollback ? ExperimentErrors.RollbackDenied : ExperimentErrors.PromoteDenied, "denied");
    }

    /// <summary>
    /// Settles an experiment whose approval was answered or ran out without the experiment hearing of it (read paths and
    /// requests call this): a denied or expired approval clears the pending state with <c>*_denied</c> / <c>*_expired</c>. A CLAIMED
    /// (approved) approval belongs to the handler that is executing, or has executed, the action: it is never settled here, so there
    /// is no <c>failed</c> while an action runs and no second execution.
    /// </summary>
    private ExperimentRecord? SettleIfStale(ExperimentRecord? experiment)
    {
        if (experiment is null || !ExperimentPromotionStates.IsPending(experiment.Promotion.State))
        {
            return experiment;
        }

        var approval = experiment.Promotion.ApprovalId is { } approvalId ? _approvalStore.Get(approvalId) : null;
        if (approval is { State: ApprovalState.Approved } || (approval is { State: ApprovalState.Pending } && !IsExpired(approval)))
        {
            return experiment;
        }

        var rollback = experiment.Promotion.State == ExperimentPromotionStates.RollbackPendingApproval;
        var denied = approval is { State: ApprovalState.Denied };
        var code = rollback
            ? (denied ? ExperimentErrors.RollbackDenied : ExperimentErrors.RollbackExpired)
            : (denied ? ExperimentErrors.PromoteDenied : ExperimentErrors.PromoteExpired);
        SettlePending(experiment, ExperimentPromotionStates.None, code, "denied");
        if (approval is { State: ApprovalState.Pending })
        {
            // Settle first, then close the row: the deny hook then finds nothing pending.
            _approvals.ResolveAsDenied(approval.Id, ApprovalActor, "expired");
        }

        return _store.Get(experiment.Id) ?? experiment;
    }

    /// <summary>
    /// Startup: an approval that was CLAIMED before the host stopped has no handler running any more (the process died with it), so
    /// the target ref is read to see what happened (<see cref="ReconcileClaimedAsync"/>). Every other pending approval is settled like
    /// <see cref="SettleIfStale"/> does.
    /// </summary>
    private async Task SettlePromotionsOnStartupAsync(CancellationToken ct)
    {
        foreach (var experiment in _store.ListPendingPromotions())
        {
            ct.ThrowIfCancellationRequested();
            var approval = experiment.Promotion.ApprovalId is { } approvalId ? _approvalStore.Get(approvalId) : null;
            if (approval is { State: ApprovalState.Approved })
            {
                await ReconcileClaimedAsync(experiment).ConfigureAwait(false);
            }
            else
            {
                SettleIfStale(experiment);
            }
        }
    }

    /// <summary>
    /// Decides a claimed approval from the target ref: the commit the action would have created (promotion: parents are the
    /// pre-image and the candidate; rollback: the only parent is the head the revert was computed on; the tree is the approved one)
    /// is recorded as <c>Promoted</c> / <c>RolledBack</c>; the pre-image still there means nothing moved
    /// (<c>*_failed</c> + <c>experiment_interrupted</c>); anything else, or a ref that cannot be read, is <c>*_unrecorded</c>.
    /// </summary>
    private async Task ReconcileClaimedAsync(ExperimentRecord experiment)
    {
        var rollback = experiment.Promotion.State == ExperimentPromotionStates.RollbackPendingApproval;
        var pending = experiment.Promotion;
        BranchRefInspection? now = null;
        if (pending.Target is { } target && TryResolveOwnRepository(experiment.RepositoryId, out var source))
        {
            try
            {
                now = await _merger.InspectTargetAsync(experiment.CodingTaskId, target, source, _shutdown.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                now = null;
            }
        }

        if (now is { Ok: true, Sha: { } sha } && pending.TargetSha is { } preImage && pending.TreeId is { } tree)
        {
            if (string.Equals(sha, preImage, StringComparison.Ordinal))
            {
                SettlePending(experiment, rollback ? ExperimentPromotionStates.RollbackFailed : ExperimentPromotionStates.PromoteFailed, ExperimentErrors.Interrupted, "error");
                return;
            }

            string[] expectedParents = rollback ? [preImage] : [preImage, experiment.CandidateCommit];
            if (string.Equals(now.TreeId, tree, StringComparison.Ordinal) && now.Parents.SequenceEqual(expectedParents, StringComparer.Ordinal))
            {
                _ = rollback ? RecordRolledBack(experiment, pending, sha) : RecordPromoted(experiment, pending, sha);
                return;
            }
        }

        Unrecorded(experiment, pending, null, rollback);
    }

    /// <summary>One compare-and-set of the pending approval to <paramref name="state"/> + <paramref name="code"/>, audited and published.</summary>
    private bool SettlePending(ExperimentRecord experiment, string state, string code, string outcome)
    {
        var settled = experiment.Promotion with { State = state, ErrorCode = code };
        if (!_store.TryUpdatePromotion(experiment.Id, experiment.Status, experiment.Promotion, settled))
        {
            return false;
        }

        var rollback = experiment.Promotion.State == ExperimentPromotionStates.RollbackPendingApproval;
        var action = state is ExperimentPromotionStates.PromoteFailed or ExperimentPromotionStates.RollbackFailed
            ? (rollback ? "rollback_failed" : "promote_failed")
            : code;
        _notifier.Audit(action, outcome, code, experiment.Id, experiment.CodingTaskId, Details(experiment.Promotion));
        NotifyCurrent(experiment.Id);
        return true;
    }

    // ------------------------------------------------------------------ helpers

    private ExperimentPromotionResult RefuseRequest(string action, string code, ExperimentRecord? experiment, IReadOnlyList<string>? conflictPaths = null)
    {
        _notifier.Audit(action, "denied", code, experiment?.Id, experiment?.CodingTaskId, conflictPaths is { Count: > 0 } ? Count(conflictPaths) : null);
        return ExperimentPromotionResult.Refused(code, conflictPaths);

        static Dictionary<string, string?> Count(IReadOnlyList<string> paths) =>
            new() { ["conflictedFiles"] = paths.Count.ToString(CultureInfo.InvariantCulture) };
    }

    /// <summary>
    /// The merger's refusals the owner can act on keep their code; a revert conflict is <c>rollback_conflict</c>, anything else is
    /// <c>merge_failed</c> (promotion) / <c>rollback_failed</c> (rollback).
    /// </summary>
    private static string MergeRefusalCode(string? code, bool rollback) => code switch
    {
        CodingTaskErrors.MergeConflict => rollback ? ExperimentErrors.RollbackConflict : CodingTaskErrors.MergeConflict,
        CodingTaskErrors.MergeTargetInvalid or CodingTaskErrors.MergeSourceMoved or CodingTaskErrors.MergeTargetCheckedOut or CodingTaskErrors.MergeDriverConfigured => code,
        _ => rollback ? ExperimentErrors.RollbackFailed : CodingTaskErrors.MergeFailed,
    };

    private bool TryResolveOwnRepository(string repositoryId, out SourceRepositoryResolution source)
    {
        try
        {
            source = _resolver.Resolve();
            return source.Ok && string.Equals(source.RepositoryId, repositoryId, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            source = null!;
            return false;
        }
    }

    /// <summary>The gate as a fixed code for the merger's last check right before the ref moves.</summary>
    private string? GateReason() => _gate.ClosedReason() is { } closed ? ExperimentErrors.FromGate(closed) : null;

    private bool IsExpired(ApprovalRecord approval) =>
        !DateTimeOffset.TryParse(approval.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt)
        || expiresAt <= _time.GetUtcNow();

    private void NotifyCurrent(string experimentId)
    {
        try
        {
            if (_store.Get(experimentId) is { } current)
            {
                _notifier.Changed(current);
            }
        }
        catch (Exception)
        {
            // Publishing is best effort: the state is already stored, and a failed read here must not change the outcome.
        }
    }

    /// <summary>Ids and names only: the approval, the target branch, the commits and the tree. Never a message or a path.</summary>
    private static Dictionary<string, string?> Details(ExperimentPromotion promotion, (string Key, string Value)? extra = null)
    {
        var details = new Dictionary<string, string?>
        {
            ["approvalId"] = promotion.ApprovalId,
            ["branch"] = promotion.Target,
            ["targetSha"] = promotion.TargetSha,
            ["treeId"] = promotion.TreeId,
            ["promotedCommit"] = promotion.PromotedCommit,
            ["rollbackCommit"] = promotion.RollbackCommit,
        };
        if (extra is { } pair)
        {
            details[pair.Key] = pair.Value;
        }

        return details;
    }

    private static bool IsRecoverableHashFailure(Exception ex) =>
        ex is ArgumentException or InvalidOperationException or SqliteException or InvalidDataException or JsonException;

    private static bool TryParsePayload(string json, out string experimentId, out string hash)
    {
        experimentId = "";
        hash = "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            experimentId = document.RootElement.GetProperty("experimentId").GetString() ?? "";
            hash = document.RootElement.GetProperty("hash").GetString() ?? "";
            return ExperimentIds.IsValid(experimentId) && hash.Length > 0;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool ConstantTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
