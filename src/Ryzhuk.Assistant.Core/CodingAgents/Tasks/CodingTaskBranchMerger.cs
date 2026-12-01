using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Outcome of <see cref="CodingTaskBranchMerger"/>: an error code, or what was computed. <c>TargetSha</c> is the commit the target
/// branch pointed to when it was read, <c>TreeId</c> the tree of the merge of <c>rz/&lt;id&gt;</c> into it, <c>MergeCommitSha</c> the
/// merge commit (only after <see cref="CodingTaskBranchMerger.CompleteAsync"/>). A conflicting merge has the code
/// <c>merge_conflict</c> and the relative names of the conflicted files (never their contents).
/// </summary>
internal sealed record BranchMergeResult(
    string? ErrorCode, string? TargetSha, string? TreeId, string? MergeCommitSha, IReadOnlyList<string> ConflictPaths)
{
    public bool Ok => ErrorCode is null;

    public static BranchMergeResult Fail(string code, string? targetSha = null) => new(code, targetSha, null, null, []);
}

/// <summary>The commit a local branch points to (TASK-018): its parents (in order) and its tree, or an error code.</summary>
internal sealed record BranchRefInspection(string? ErrorCode, string? Sha, IReadOnlyList<string> Parents, string? TreeId)
{
    public bool Ok => ErrorCode is null;

    public static BranchRefInspection Fail(string code) => new(code, null, [], null);
}

/// <summary>
/// TASK-011b: merges the adopted branch <c>rz/&lt;task-id&gt;</c> into an owner-chosen LOCAL branch with plumbing only. It never
/// pushes, fetches or contacts a remote, and it never touches the owner's working tree, index or HEAD: there is no checkout, no
/// <c>git merge</c> and no <c>read-tree -u</c>. The merged tree is computed by <c>merge-tree --write-tree</c> (exit 1 = conflicts,
/// nothing is changed), the merge commit is created by <c>commit-tree</c> (parents: the target, then the task branch) and the
/// target ref moves with <c>update-ref</c> against the old value (compare-and-swap), so a target that moved in between is never
/// overwritten.
/// <para>
/// A branch that is checked out in ANY worktree of the repository (the main one or a linked one, read from
/// <c>git worktree list --porcelain</c>) is refused: moving its ref would leave that working tree and its index out of step with
/// the branch (they would show the merge as a pile of uncommitted reverse changes), and the assistant must never change the
/// owner's working tree. The owner can switch to another branch, or merge by hand.
/// </para>
/// <para>
/// TASK-018 adds the revert of a merge commit this class created (<see cref="PrepareRevertAsync"/> /
/// <see cref="CompleteRevertAsync"/>), with the same plumbing and the same target checks: a three-way merge with the merge commit
/// as base, the current head as "ours" and its first parent as "theirs" gives the tree that undoes it while keeping later
/// commits; one new commit on top of the head, moved to with the same compare-and-swap. History is never rewritten.
/// </para>
/// <para>
/// Nothing in the merged trees or in the owner's repository can make git run a program. The shared <see cref="CodingTaskGit"/>
/// hardening applies (empty hooks directory, no fsmonitor, no external diff, no system or global config, no replace refs, no lazy
/// fetch). The attribute source is the EMPTY tree (<c>GIT_ATTR_SOURCE</c>), so a <c>.gitattributes</c> of the merged trees cannot
/// select a custom merge driver or filter, <c>merge.renormalize</c> is off and <c>merge.default</c> is pinned to <c>text</c>. Those
/// do NOT cover everything: <c>$GIT_DIR/info/attributes</c> is still read and can select a driver for any path. So the real
/// defense is the refusal below: if the repository configuration defines ANY <c>merge.&lt;name&gt;.driver</c>, no merge is
/// computed at all (<c>merge_driver_configured</c>, checked before every <c>merge-tree</c>: at the request and again at the
/// approval), because without a defined driver no attribute can run one. The target must not be a symbolic ref (an alias of a
/// checked-out branch).
/// </para>
/// <para>
/// Accepted race: another process may check the target branch out between the checks here and the <c>update-ref</c>. That is the
/// same millisecond window as <c>git branch -f</c>; the compare-and-swap on the old value still guarantees that no commit is lost
/// and nothing of the owner's content is overwritten.
/// </para>
/// </summary>
internal sealed class CodingTaskBranchMerger
{
    internal const int MaxBranchNameLength = 200;
    internal const int MaxPathChars = 260;
    private const int MaxHeadNameBytes = 1024;

    /// <summary>The well-known id of the empty tree, which git resolves without any object in the repository.</summary>
    private const string EmptyTreeSha = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    private static readonly IReadOnlyDictionary<string, string> NoAttributes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GIT_ATTR_SOURCE"] = EmptyTreeSha,
    };

    private readonly CodingTaskPaths _paths;
    private readonly CodingTaskGit _git;

    public CodingTaskBranchMerger(CodingTaskPaths paths, GitProcessRunner? runner = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _git = new CodingTaskGit(paths.DataDirectory, runner);
    }

    /// <summary>
    /// <c>git check-ref-format --branch</c> semantics re-implemented here (so the name never reaches git before it is vetted),
    /// stricter on purpose: ASCII letters, digits and <c>. _ - / + @ # = ,</c> only, 1 to <see cref="MaxBranchNameLength"/>
    /// characters, no leading <c>-</c> or <c>/</c>, no <c>..</c>, <c>//</c>, <c>@{</c>, no component starting with <c>.</c> or ending
    /// with <c>.lock</c>, no trailing <c>.</c> or <c>/</c>, not <c>@</c> or <c>HEAD</c>, not below <c>refs/</c> and never one of the
    /// assistant's own <c>rz/*</c> branches. Whether the branch exists is checked separately.
    /// </summary>
    public static bool IsValidTargetBranch(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxBranchNameLength || name[0] is '-' or '/' or '.' || name[^1] is '/' or '.')
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-' or '/' or '+' or '@' or '#' or '=' or ','))
            {
                return false;
            }
        }

        if (name.Contains("..", StringComparison.Ordinal) || name.Contains("//", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal)
            || name.Equals("@", StringComparison.Ordinal) || name.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("refs/", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(CodingTaskBranchCommitter.BranchPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var component in name.Split('/'))
        {
            if (component.StartsWith('.') || component.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Read-only: checks that the task branch still points at <paramref name="commitSha"/>, that the target exists, is a plain
    /// branch and is checked out nowhere, then computes the merge. Codes: <c>merge_target_invalid</c>, <c>merge_source_moved</c>,
    /// <c>merge_target_checked_out</c>, <c>merge_conflict</c> (with the conflicted paths), <c>merge_failed</c>,
    /// <c>repository_unavailable</c>, <c>task_root_unsafe</c>.
    /// </summary>
    public Task<BranchMergeResult> PrepareAsync(string taskId, string commitSha, string targetBranch, SourceRepositoryResolution source, CancellationToken ct) =>
        InTaskRootAsync(taskId, commitSha, targetBranch, expectedTargetSha: null, expectedTreeId: null, approvalId: null, source, gateClosedReason: null, ct);

    /// <summary>
    /// Merges for real, after the owner's approval: everything <see cref="PrepareAsync"/> checked is checked AGAIN against the
    /// repository as it is now, the target must still be at <paramref name="expectedTargetSha"/> (<c>merge_target_moved</c>), the
    /// merge must give exactly <paramref name="expectedTreeId"/> (<c>merge_tree_changed</c>), then the merge commit is created
    /// and the target ref is moved against <paramref name="expectedTargetSha"/>. <paramref name="gateClosedReason"/> (the emergency
    /// stop / capability gate) is asked again right before the ref moves: a code means no ref is changed.
    /// </summary>
    public Task<BranchMergeResult> CompleteAsync(
        string taskId, string commitSha, string targetBranch, string expectedTargetSha, string expectedTreeId, string approvalId,
        SourceRepositoryResolution source, Func<string?> gateClosedReason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(gateClosedReason);
        return InTaskRootAsync(taskId, commitSha, targetBranch, expectedTargetSha, expectedTreeId, approvalId, source, gateClosedReason, ct);
    }

    private async Task<BranchMergeResult> InTaskRootAsync(
        string taskId, string commitSha, string targetBranch, string? expectedTargetSha, string? expectedTreeId, string? approvalId,
        SourceRepositoryResolution source, Func<string?>? gateClosedReason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();

        var completing = expectedTargetSha is not null;
        if (!IsValidTargetBranch(targetBranch))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeTargetInvalid);
        }

        if (!source.Ok || !CodingTaskGit.IsCleanAbsolutePath(source.GitDir))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (!CodingTaskIds.IsValid(taskId) || !CodingTaskGit.IsFullHexSha(commitSha)
            || (completing && (!CodingTaskGit.IsFullHexSha(expectedTargetSha) || !CodingTaskGit.IsFullHexSha(expectedTreeId) || !IsPlainText(approvalId))))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed);
        }

        return await WithTaskRootAsync(
            taskId, source.GitDir,
            (gitDir, root) => MergeAsync(gitDir, root, taskId, commitSha, targetBranch, expectedTargetSha, expectedTreeId, approvalId, gateClosedReason, ct),
            code => BranchMergeResult.Fail(code)).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs <paramref name="work"/> in the task root: git needs an assistant-owned directory to run in (never the owner's
    /// repository), recreated for this call and removed again if this call created it.
    /// </summary>
    private async Task<T> WithTaskRootAsync<T>(string taskId, string sourceGitDir, Func<string, string, Task<T>> work, Func<string, T> fail)
    {
        var gitDir = Path.GetFullPath(sourceGitDir);
        var taskRoot = _paths.TaskRoot(taskId);
        if (!_paths.IsRootLinkFree() || LocalPathGuard.HasLinkedAncestor(_paths.WorkDirectory, Path.GetFullPath(taskRoot)))
        {
            return fail(CodingTaskErrors.TaskRootUnsafe);
        }

        var rootExisted = Directory.Exists(taskRoot);
        try
        {
            Directory.CreateDirectory(taskRoot);
            if (LocalPathGuard.IsReparsePoint(taskRoot))
            {
                return fail(CodingTaskErrors.TaskRootUnsafe);
            }

            return await work(gitDir, taskRoot).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return fail(CodingTaskErrors.MergeFailed);
        }
        finally
        {
            if (!rootExisted)
            {
                SafeTreeDeleter.TryDelete(taskRoot);
            }
        }
    }

    private async Task<BranchMergeResult> MergeAsync(
        string gitDir, string root, string taskId, string commitSha, string targetBranch, string? expectedTargetSha, string? expectedTreeId,
        string? approvalId, Func<string?>? gateClosedReason, CancellationToken ct)
    {
        var sourceRef = "refs/heads/" + CodingTaskBranchCommitter.BranchName(taskId);
        var targetRef = "refs/heads/" + targetBranch;

        // 1. The task branch is still the commit the owner adopted.
        var sourceNow = await ResolveCommitAsync(gitDir, root, sourceRef, ct).ConfigureAwait(false);
        if (sourceNow.Failed)
        {
            return BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (!string.Equals(sourceNow.Sha, commitSha, StringComparison.Ordinal))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeSourceMoved);
        }

        // 2-4. The target is a plain branch still where it was, checked out nowhere, and no merge driver is defined.
        var (failure, targetSha) = await CheckTargetAsync(gitDir, root, targetRef, expectedTargetSha, ct).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        // 5. The merge itself, in memory: objects are written, no ref, index or working tree is.
        var merge = await _git.RunAsync(
            gitDir, root, root, null, ["merge-tree", "--write-tree", "--no-messages", "--name-only", "-z", targetSha, commitSha], ct, NoAttributes).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(merge) || (merge.ExitCode != 0 && merge.ExitCode != 1))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, targetSha);
        }

        var fields = merge.Stdout.Split('\0');
        var tree = fields[0].Trim();
        if (!CodingTaskGit.IsFullHexSha(tree))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, targetSha);
        }

        if (merge.ExitCode == 1)
        {
            return new BranchMergeResult(CodingTaskErrors.MergeConflict, targetSha, null, null, ConflictPaths(fields));
        }

        if (expectedTargetSha is null)
        {
            return new BranchMergeResult(null, targetSha, tree, null, []);
        }

        if (!string.Equals(tree, expectedTreeId, StringComparison.Ordinal))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeTreeChanged, targetSha);
        }

        return await CommitAsync(
            gitDir, root, targetRef, targetSha, tree,
            ["-p", targetSha, "-p", commitSha, "-m", $"rz({taskId}): merge into {targetBranch}", "-m", "Approved-Merge: " + approvalId],
            "rz merge " + taskId, gateClosedReason, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Steps shared by the merge and the revert: the target is an existing plain branch (a symbolic ref could alias a checked-out
    /// branch) still at <paramref name="expectedTargetSha"/> when one is given, nobody has it checked out (see the class comment)
    /// and no custom merge driver is defined anywhere git reads configuration from. On failure <c>Failure</c> is set; otherwise
    /// <c>TargetSha</c> is the commit the target points to.
    /// </summary>
    private async Task<(BranchMergeResult? Failure, string TargetSha)> CheckTargetAsync(
        string gitDir, string root, string targetRef, string? expectedTargetSha, CancellationToken ct)
    {
        var targetNow = await ResolveCommitAsync(gitDir, root, targetRef, ct).ConfigureAwait(false);
        if (targetNow.Failed)
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable), "");
        }

        if (targetNow.Sha is null)
        {
            return (BranchMergeResult.Fail(expectedTargetSha is null ? CodingTaskErrors.MergeTargetInvalid : CodingTaskErrors.MergeTargetMoved), "");
        }

        var symbolic = await _git.RunAsync(gitDir, root, root, null, ["symbolic-ref", "--quiet", targetRef], ct).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(symbolic) || (symbolic.ExitCode != 0 && symbolic.ExitCode != 1))
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable), "");
        }

        if (symbolic.ExitCode == 0)
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.MergeTargetInvalid), "");
        }

        var targetSha = targetNow.Sha;
        if (expectedTargetSha is not null && !string.Equals(targetSha, expectedTargetSha, StringComparison.Ordinal))
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.MergeTargetMoved, targetSha), "");
        }

        var checkedOut = await IsCheckedOutAsync(gitDir, root, targetRef, ct).ConfigureAwait(false);
        if (checkedOut is null)
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable), "");
        }

        if (checkedOut.Value)
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.MergeTargetCheckedOut, targetSha), "");
        }

        var drivers = await _git.RunAsync(gitDir, root, root, null, ["config", "--name-only", "--get-regexp", @"^merge\..+\.driver$"], ct).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(drivers) || (drivers.ExitCode != 0 && drivers.ExitCode != 1))
        {
            return (BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, targetSha), "");
        }

        if (drivers.ExitCode == 0)
        {
            // Neither the driver name nor its command line is reported anywhere.
            return (BranchMergeResult.Fail(CodingTaskErrors.MergeDriverConfigured, targetSha), "");
        }

        return (null, targetSha);
    }

    /// <summary>
    /// TASK-018: read-only. Computes the tree that undoes the merge commit <paramref name="mergeCommitSha"/> (a two-parent commit
    /// that is an ancestor of the target) on top of the CURRENT head of the target branch: a three-way merge of the head and the
    /// merge commit's first parent with the merge commit as the base, so everything committed after it is kept and only its own
    /// changes are removed. Same refusals as <see cref="PrepareAsync"/> for the target; <c>merge_conflict</c> (with the relative
    /// conflicted paths) when a later change touches the same lines; <c>merge_failed</c> when the commit is not such a merge.
    /// Nothing is written but objects.
    /// </summary>
    public Task<BranchMergeResult> PrepareRevertAsync(string taskId, string mergeCommitSha, string targetBranch, SourceRepositoryResolution source, CancellationToken ct) =>
        InRevertRootAsync(taskId, mergeCommitSha, targetBranch, expectedHeadSha: null, expectedTreeId: null, message: null, source, gateClosedReason: null, ct);

    /// <summary>
    /// TASK-018: reverts for real, after the owner's approval. The target must still be at <paramref name="expectedHeadSha"/>
    /// (<c>merge_target_moved</c>) and the revert must give exactly <paramref name="expectedTreeId"/> (<c>merge_tree_changed</c>);
    /// then ONE new commit with that tree and the head as its only parent is created and the target ref moves forward to it with a
    /// compare-and-swap against the head. History is never rewritten: no reset, no force, the ref only ever advances.
    /// <paramref name="gateClosedReason"/> is asked again right before the ref moves.
    /// </summary>
    public Task<BranchMergeResult> CompleteRevertAsync(
        string taskId, string mergeCommitSha, string targetBranch, string expectedHeadSha, string expectedTreeId, string message,
        SourceRepositoryResolution source, Func<string?> gateClosedReason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(gateClosedReason);
        return InRevertRootAsync(taskId, mergeCommitSha, targetBranch, expectedHeadSha, expectedTreeId, message, source, gateClosedReason, ct);
    }

    private async Task<BranchMergeResult> InRevertRootAsync(
        string taskId, string mergeCommitSha, string targetBranch, string? expectedHeadSha, string? expectedTreeId, string? message,
        SourceRepositoryResolution source, Func<string?>? gateClosedReason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();

        var completing = expectedHeadSha is not null;
        if (!IsValidTargetBranch(targetBranch))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeTargetInvalid);
        }

        if (!source.Ok || !CodingTaskGit.IsCleanAbsolutePath(source.GitDir))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (!CodingTaskIds.IsValid(taskId) || !CodingTaskGit.IsFullHexSha(mergeCommitSha)
            || (completing && (!CodingTaskGit.IsFullHexSha(expectedHeadSha) || !CodingTaskGit.IsFullHexSha(expectedTreeId) || !IsPlainText(message))))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed);
        }

        return await WithTaskRootAsync(
            taskId, source.GitDir,
            (gitDir, root) => RevertAsync(gitDir, root, mergeCommitSha, targetBranch, expectedHeadSha, expectedTreeId, message, gateClosedReason, ct),
            code => BranchMergeResult.Fail(code)).ConfigureAwait(false);
    }

    private async Task<BranchMergeResult> RevertAsync(
        string gitDir, string root, string mergeSha, string targetBranch, string? expectedHeadSha, string? expectedTreeId, string? message,
        Func<string?>? gateClosedReason, CancellationToken ct)
    {
        var targetRef = "refs/heads/" + targetBranch;
        var (failure, headSha) = await CheckTargetAsync(gitDir, root, targetRef, expectedHeadSha, ct).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        // The commit to undo: exactly two parents (a merge made by the promotion), and part of the target's history. A target whose
        // history was rewritten since no longer contains it: nothing is reverted then.
        var parents = await _git.RunAsync(gitDir, root, root, null, ["rev-list", "--parents", "-n", "1", mergeSha + "^{commit}"], ct).ConfigureAwait(false);
        var fields = CodingTaskGit.Succeeded(parents) ? parents.Stdout.Trim().Split(' ') : [];
        if (fields.Length != 3 || !fields.All(CodingTaskGit.IsFullHexSha) || !string.Equals(fields[0], mergeSha, StringComparison.Ordinal))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, headSha);
        }

        var ancestor = await _git.RunAsync(gitDir, root, root, null, ["merge-base", "--is-ancestor", mergeSha, headSha], ct).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(ancestor) || ancestor.ExitCode != 0)
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, headSha);
        }

        // Undo the merge on top of the head: base = the merge commit, one side = the head, the other = the merge's first parent. When
        // the head IS the merge commit this is exactly the first parent's tree.
        var revert = await _git.RunAsync(
            gitDir, root, root, null,
            ["merge-tree", "--write-tree", "--no-messages", "--name-only", "-z", "--merge-base=" + mergeSha, headSha, fields[1]], ct, NoAttributes).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(revert) || (revert.ExitCode != 0 && revert.ExitCode != 1))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, headSha);
        }

        var output = revert.Stdout.Split('\0');
        var tree = output[0].Trim();
        if (!CodingTaskGit.IsFullHexSha(tree))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, headSha);
        }

        if (revert.ExitCode == 1)
        {
            return new BranchMergeResult(CodingTaskErrors.MergeConflict, headSha, null, null, ConflictPaths(output));
        }

        if (expectedHeadSha is null)
        {
            return new BranchMergeResult(null, headSha, tree, null, []);
        }

        if (!string.Equals(tree, expectedTreeId, StringComparison.Ordinal))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeTreeChanged, headSha);
        }

        return await CommitAsync(gitDir, root, targetRef, headSha, tree, ["-p", headSha, "-m", message!], "rz experiment rollback", gateClosedReason, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// TASK-018, read-only: what the local branch <paramref name="targetBranch"/> points to now (the commit, its parents and its tree).
    /// Used to find out, after a restart, whether an approved promotion or rollback moved the ref before the host stopped. Codes:
    /// <c>merge_target_invalid</c> (also a missing branch), <c>repository_unavailable</c>, <c>task_root_unsafe</c>, <c>merge_failed</c>.
    /// </summary>
    public async Task<BranchRefInspection> InspectTargetAsync(string taskId, string targetBranch, SourceRepositoryResolution source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        if (!IsValidTargetBranch(targetBranch))
        {
            return BranchRefInspection.Fail(CodingTaskErrors.MergeTargetInvalid);
        }

        if (!source.Ok || !CodingTaskGit.IsCleanAbsolutePath(source.GitDir))
        {
            return BranchRefInspection.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (!CodingTaskIds.IsValid(taskId))
        {
            return BranchRefInspection.Fail(CodingTaskErrors.MergeFailed);
        }

        return await WithTaskRootAsync(
            taskId, source.GitDir,
            async (gitDir, root) =>
            {
                var targetNow = await ResolveCommitAsync(gitDir, root, "refs/heads/" + targetBranch, ct).ConfigureAwait(false);
                if (targetNow.Failed)
                {
                    return BranchRefInspection.Fail(CodingTaskErrors.RepositoryUnavailable);
                }

                if (targetNow.Sha is not { } sha)
                {
                    return BranchRefInspection.Fail(CodingTaskErrors.MergeTargetInvalid);
                }

                var parents = await _git.RunAsync(gitDir, root, root, null, ["rev-list", "--parents", "-n", "1", sha], ct).ConfigureAwait(false);
                var fields = CodingTaskGit.Succeeded(parents) ? parents.Stdout.Trim().Split(' ') : [];
                var tree = await _git.RunAsync(gitDir, root, root, null, ["rev-parse", "--verify", "--quiet", sha + "^{tree}"], ct).ConfigureAwait(false);
                if (fields.Length < 1 || !fields.All(CodingTaskGit.IsFullHexSha) || !string.Equals(fields[0], sha, StringComparison.Ordinal)
                    || !CodingTaskGit.Succeeded(tree) || !CodingTaskGit.IsFullHexSha(tree.Stdout.Trim()))
                {
                    return BranchRefInspection.Fail(CodingTaskErrors.MergeFailed);
                }

                return new BranchRefInspection(null, sha, fields[1..], tree.Stdout.Trim());
            },
            BranchRefInspection.Fail).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the commit (<paramref name="commitArguments"/>: its parents and messages) and moves the target ref to it against
    /// <paramref name="targetSha"/>. The ref decides what happened, whatever the update reported.
    /// </summary>
    private async Task<BranchMergeResult> CommitAsync(
        string gitDir, string root, string targetRef, string targetSha, string tree, IReadOnlyList<string> commitArguments, string reflogMessage,
        Func<string?>? gateClosedReason, CancellationToken ct)
    {
        // The commit object is harmless on its own (unreferenced); only the update-ref below publishes it.
        var commit = await _git.RunAsync(gitDir, root, root, null, ["commit-tree", tree, .. commitArguments], ct).ConfigureAwait(false);
        var mergeSha = commit.Stdout.Trim();
        if (!CodingTaskGit.Succeeded(commit) || !CodingTaskGit.IsFullHexSha(mergeSha))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeFailed, targetSha);
        }

        // Last gate check, right before the ref moves: an emergency stop raised during the work above still wins.
        if (gateClosedReason?.Invoke() is { } closed)
        {
            return BranchMergeResult.Fail(closed, targetSha);
        }

        // Against the old value: the ref moves only if it still is the commit the merge was computed on. CancellationToken.None
        // from here on: once the ref may have moved, the outcome must be read back, not abandoned.
        var update = await _git.RunAsync(
            gitDir, root, root, null, ["update-ref", "--no-deref", "-m", reflogMessage, targetRef, mergeSha, targetSha], CancellationToken.None).ConfigureAwait(false);

        // Whatever the update reported (it can time out after it took effect), the ref decides what happened.
        var after = await ResolveCommitAsync(gitDir, root, targetRef, CancellationToken.None).ConfigureAwait(false);
        if (!after.Failed && string.Equals(after.Sha, mergeSha, StringComparison.Ordinal))
        {
            return new BranchMergeResult(null, targetSha, tree, mergeSha, []);
        }

        if (!after.Failed && !string.Equals(after.Sha, targetSha, StringComparison.Ordinal))
        {
            return BranchMergeResult.Fail(CodingTaskErrors.MergeTargetMoved, after.Sha);
        }

        return BranchMergeResult.Fail(CodingTaskGit.Succeeded(update) ? CodingTaskErrors.RepositoryUnavailable : CodingTaskErrors.MergeFailed, targetSha);
    }

    /// <summary>The commit a ref points to; <c>Sha == null</c> when the ref does not exist, <c>Failed</c> when git could not tell.</summary>
    private async Task<(bool Failed, string? Sha)> ResolveCommitAsync(string gitDir, string root, string reference, CancellationToken ct)
    {
        var result = await _git.RunAsync(gitDir, root, root, null, ["rev-parse", "--verify", "--quiet", reference + "^{commit}"], ct).ConfigureAwait(false);
        if (!CodingTaskGit.Ran(result) || (result.ExitCode != 0 && result.ExitCode != 1))
        {
            return (true, null);
        }

        var sha = result.Stdout.Trim();
        if (result.ExitCode == 1)
        {
            return (false, null);
        }

        return CodingTaskGit.IsFullHexSha(sha) ? (false, sha) : (true, null);
    }

    /// <summary>
    /// True when <paramref name="reference"/> is the branch of any worktree (main or linked), false when none has it, null when
    /// the list cannot be read (fail closed). A prunable worktree whose directory is gone still counts: only the owner may clean it.
    /// </summary>
    private async Task<bool?> IsCheckedOutAsync(string gitDir, string root, string reference, CancellationToken ct)
    {
        var list = await _git.RunAsync(gitDir, root, root, null, ["worktree", "list", "--porcelain", "-z"], ct).ConfigureAwait(false);
        if (!CodingTaskGit.Succeeded(list))
        {
            return null;
        }

        foreach (var field in list.Stdout.Split('\0'))
        {
            if (field.StartsWith("branch ", StringComparison.Ordinal)
                && string.Equals(field["branch ".Length..].Trim(), reference, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return IsBeingRebased(gitDir, reference);
    }

    /// <summary>
    /// A branch under an ongoing rebase is detached in its worktree, so the worktree list does not show it, but the rebase will move
    /// the branch ref when it finishes. Read straight from the git directory of the main and of every linked worktree
    /// (<c>rebase-merge/head-name</c>, <c>rebase-apply/head-name</c>; small files, bounded read, no git command). Unreadable state is
    /// treated as "being rebased" (fail closed); absent files mean no rebase.
    /// </summary>
    private static bool IsBeingRebased(string gitDir, string reference)
    {
        try
        {
            var dirs = new List<string> { gitDir };
            var linked = Path.Combine(gitDir, "worktrees");
            if (Directory.Exists(linked))
            {
                dirs.AddRange(Directory.EnumerateDirectories(linked));
            }

            foreach (var dir in dirs)
            {
                foreach (var state in new[] { "rebase-merge", "rebase-apply" })
                {
                    var headName = Path.Combine(dir, state, "head-name");
                    if (!File.Exists(headName))
                    {
                        continue;
                    }

                    using var stream = new FileStream(headName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    var buffer = new byte[MaxHeadNameBytes + 1];
                    var read = stream.Read(buffer, 0, buffer.Length);
                    if (read > MaxHeadNameBytes
                        || string.Equals(System.Text.Encoding.UTF8.GetString(buffer, 0, read).Trim(), reference, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Relative file names of a conflicting merge: at most <see cref="CodingTaskMerge.MaxConflictPaths"/>, no repeats, no control characters.</summary>
    private static List<string> ConflictPaths(string[] fields)
    {
        var paths = new List<string>();
        for (var i = 1; i < fields.Length && paths.Count < CodingTaskMerge.MaxConflictPaths; i++)
        {
            var path = fields[i];
            if (path.Length == 0 || path.Any(static c => char.IsControl(c)) || path.StartsWith('/') || path.Contains(':'))
            {
                continue;
            }

            if (path.Length > MaxPathChars)
            {
                path = path[..MaxPathChars];
            }

            if (!paths.Contains(path, StringComparer.Ordinal))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private static bool IsPlainText(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(static c => char.IsControl(c));
}
