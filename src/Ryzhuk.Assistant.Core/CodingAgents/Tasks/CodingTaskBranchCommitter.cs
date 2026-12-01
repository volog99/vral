using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;
using static Ryzhuk.Assistant.Core.CodingAgents.Tasks.CodingTaskGit;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Outcome of <see cref="CodingTaskBranchCommitter.CommitAsync"/>: an error code, or the branch and commit that now exist.</summary>
internal sealed record BranchCommitResult(string? ErrorCode, string? Branch, string? CommitSha)
{
    public bool Ok => ErrorCode is null;

    public static BranchCommitResult Fail(string code) => new(code, null, null);
}

/// <summary>
/// TASK-011a: after the owner approved a promotion, commits EXACTLY the approved patch bytes on a new branch
/// <c>rz/&lt;task-id&gt;</c> of the source repository. It never merges, never pushes and never touches the owner's checked-out
/// branch, HEAD, index or working tree.
/// <para>
/// Plumbing only, no work tree and no checkout: a private index file (<c>GIT_INDEX_FILE</c>, in a scratch directory below the
/// task root, never inside the owner's repository) is filled with <c>read-tree &lt;BaseSha&gt;</c>, the patch is applied to it
/// with <c>apply --cached</c>, and <c>write-tree</c> must give the tree id the owner approved (<see cref="CodingTaskRecord.WriteTreeId"/>)
/// BEFORE <c>commit-tree</c> creates the one commit (parent = <c>BaseSha</c>). The ref is created with <c>update-ref</c> against the
/// all-zero old value, so it can never replace an existing branch. Without a checkout no smudge/clean filter and no
/// <c>post-checkout</c> hook has anything to run, and no linked-worktree metadata is written into the source repository.
/// </para>
/// <para>
/// Every call goes through the shared <see cref="CodingTaskGit"/> runner (<see cref="GitHardening"/>: hooks path = an empty
/// assistant-owned directory, no fsmonitor, no external diff/ssh, no transport protocol; explicit <c>--git-dir</c>/<c>--work-tree</c>,
/// fixed identity, no system or global config). No network command exists in this class.
/// </para>
/// </summary>
internal sealed class CodingTaskBranchCommitter
{
    internal const string BranchPrefix = "rz/";
    internal const int MaxPromptChars = 72;

    private const string ScratchPrefix = "branch-commit-";
    private const string PatchFileName = "approved.patch";
    private const string IndexFileName = "index";
    private const string FallbackSubject = "coding task";

    private readonly CodingTaskPaths _paths;
    private readonly CodingTaskGit _git;

    public CodingTaskBranchCommitter(CodingTaskPaths paths, GitProcessRunner? runner = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _git = new CodingTaskGit(paths.DataDirectory, runner);
    }

    public static string BranchName(string taskId) => BranchPrefix + taskId;

    /// <summary>
    /// Commits <paramref name="approvedPatch"/> (the bytes the caller already re-hashed against the approval) for
    /// <paramref name="task"/>. On any failure the source repository is left exactly as it was: the scratch directory is removed and a
    /// ref this call created is deleted again. Error codes: <c>repository_unavailable</c>, <c>branch_exists</c> and <c>base_missing</c>
    /// (checked before anything is created), <c>commit_tree_mismatch</c> (the patch does not give the approved tree),
    /// <c>task_root_unsafe</c>, <c>commit_failed</c>.
    /// </summary>
    public async Task<BranchCommitResult> CommitAsync(CodingTaskRecord task, byte[] approvedPatch, SourceRepositoryResolution source, Func<string?> refMoveGate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(approvedPatch);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(refMoveGate);
        ct.ThrowIfCancellationRequested();

        if (!source.Ok || !string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal) || !IsCleanAbsolutePath(source.GitDir))
        {
            return BranchCommitResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (!CodingTaskIds.IsValid(task.Id) || !IsFullHexSha(task.BaseSha) || !IsFullHexSha(task.WriteTreeId) || approvedPatch.Length == 0)
        {
            return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
        }

        var gitDir = Path.GetFullPath(source.GitDir);
        var taskRoot = _paths.TaskRoot(task.Id);
        // The task root itself is checked below, once it exists (an absent path counts as linked for IsReparsePoint).
        if (!_paths.IsRootLinkFree() || LocalPathGuard.HasLinkedAncestor(_paths.WorkDirectory, Path.GetFullPath(taskRoot)))
        {
            return BranchCommitResult.Fail(CodingTaskErrors.TaskRootUnsafe);
        }

        // The task root is normally gone once the patch is quarantined; it is only the assistant-owned place git runs in, so it is
        // recreated for this call and removed again if this call created it.
        var rootExisted = Directory.Exists(taskRoot);
        try
        {
            Directory.CreateDirectory(taskRoot);
            if (LocalPathGuard.IsReparsePoint(taskRoot))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.TaskRootUnsafe);
            }

            return await CommitInRootAsync(task, approvedPatch, gitDir, taskRoot, refMoveGate, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
        }
        finally
        {
            if (!rootExisted)
            {
                SafeTreeDeleter.TryDelete(taskRoot);
            }
        }
    }

    private async Task<BranchCommitResult> CommitInRootAsync(CodingTaskRecord task, byte[] approvedPatch, string gitDir, string taskRoot, Func<string?> refMoveGate, CancellationToken ct)
    {
        var branch = BranchName(task.Id);
        var reference = "refs/heads/" + branch;

        // Preconditions, all read-only: nothing is created before they hold.
        var baseCheck = await GitAsync(gitDir, taskRoot, taskRoot, null, ["rev-parse", "--verify", "--quiet", task.BaseSha + "^{commit}"], ct).ConfigureAwait(false);
        if (!Ran(baseCheck) || (baseCheck.ExitCode != 0 && baseCheck.ExitCode != 1))
        {
            return BranchCommitResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (baseCheck.ExitCode != 0 || !string.Equals(baseCheck.Stdout.Trim(), task.BaseSha, StringComparison.Ordinal))
        {
            return BranchCommitResult.Fail(CodingTaskErrors.BaseMissing);
        }

        var existing = await GitAsync(gitDir, taskRoot, taskRoot, null, ["show-ref", "--verify", "--quiet", reference], ct).ConfigureAwait(false);
        if (!Ran(existing) || (existing.ExitCode != 0 && existing.ExitCode != 1))
        {
            return BranchCommitResult.Fail(CodingTaskErrors.RepositoryUnavailable);
        }

        if (existing.ExitCode == 0)
        {
            return BranchCommitResult.Fail(CodingTaskErrors.BranchExists);
        }

        var scratch = Path.Combine(taskRoot, ScratchPrefix + Guid.NewGuid().ToString("N"));
        // 'attempted' is set BEFORE update-ref runs: a timeout, a start error or a cancellation can leave the ref behind although
        // the call reported no success, so every non-success exit past that point removes it (conditionally, see DeleteRefAsync).
        var attempted = false;
        var succeeded = false;
        string? commitSha = null;
        try
        {
            Directory.CreateDirectory(scratch);
            if (LocalPathGuard.IsReparsePoint(scratch))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.TaskRootUnsafe);
            }

            // The very bytes the caller verified, written once to a file only this call knows; the tree id check below proves
            // that what git applies from it is exactly the approved content.
            var patchFile = Path.Combine(scratch, PatchFileName);
            var indexFile = Path.Combine(scratch, IndexFileName);
            await using (var stream = new FileStream(patchFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await stream.WriteAsync(approvedPatch, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            var readTree = await GitAsync(gitDir, scratch, scratch, indexFile, ["read-tree", task.BaseSha], ct).ConfigureAwait(false);
            if (!Succeeded(readTree))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            // A patch that does not apply to the exact base it was built from is not the approved content.
            var apply = await GitAsync(gitDir, scratch, scratch, indexFile, ["apply", "--cached", "--whitespace=nowarn", patchFile], ct).ConfigureAwait(false);
            if (!Ran(apply))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            if (apply.ExitCode != 0)
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitTreeMismatch);
            }

            var writeTree = await GitAsync(gitDir, scratch, scratch, indexFile, ["write-tree"], ct).ConfigureAwait(false);
            if (!Succeeded(writeTree))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            var tree = writeTree.Stdout.Trim();
            if (!IsFullHexSha(tree) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(tree), Encoding.ASCII.GetBytes(task.WriteTreeId!)))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitTreeMismatch);
            }

            var commit = await GitAsync(
                gitDir, scratch, scratch, indexFile,
                [
                    "commit-tree", tree, "-p", task.BaseSha,
                    "-m", Subject(task.Id, task.Prompt),
                    "-m", "Approved-Patch-Sha256: " + (task.PatchSha256 ?? ""),
                ], ct).ConfigureAwait(false);
            commitSha = commit.Stdout.Trim();
            if (!Succeeded(commit) || !IsFullHexSha(commitSha))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            // PERMREAL1F: asked again right before the ref moves (the approval and the work above took time): a denial, or a gate that cannot
            // answer, leaves no ref; the unreferenced commit object is harmless.
            if (ClosedReason(refMoveGate) is { } closed)
            {
                return BranchCommitResult.Fail(closed);
            }

            // Against the all-zero old value: creates the ref only if it still does not exist.
            attempted = true;
            var update = await GitAsync(gitDir, scratch, scratch, null, ["update-ref", reference, commitSha, ZeroSha], ct).ConfigureAwait(false);
            if (!Succeeded(update))
            {
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            var verify = await GitAsync(gitDir, scratch, scratch, null, ["rev-parse", "--verify", "--quiet", reference], ct).ConfigureAwait(false);
            if (!Succeeded(verify) || !string.Equals(verify.Stdout.Trim(), commitSha, StringComparison.Ordinal))
            {
                // Not succeeded: the finally block removes the ref again.
                return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
            }

            succeeded = true;
            return new BranchCommitResult(null, branch, commitSha);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return BranchCommitResult.Fail(CodingTaskErrors.CommitFailed);
        }
        finally
        {
            if (attempted && !succeeded)
            {
                // Failed, timed out or cancelled once the ref may exist: it can only be the one this call tried to create (the
                // delete is conditional on our commit), so it goes away again.
                await DeleteRefAsync(gitDir, scratch, reference, commitSha!).ConfigureAwait(false);
            }

            SafeTreeDeleter.TryDelete(scratch);
        }
    }

    private static string? ClosedReason(Func<string?> gate)
    {
        try
        {
            return gate();
        }
        catch (Exception)
        {
            return CodingTaskErrors.GitCommitDenied; // fail closed
        }
    }

    /// <summary>
    /// Removes <c>rz/&lt;task-id&gt;</c> again, but only while it still points at <paramref name="commitSha"/> (the commit this
    /// promotion created): a branch the owner moved or created is never touched. True when the branch is gone.
    /// </summary>
    public async Task<bool> DeleteBranchAsync(string taskId, string commitSha, SourceRepositoryResolution source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!CodingTaskIds.IsValid(taskId) || !IsFullHexSha(commitSha) || !source.Ok || !IsCleanAbsolutePath(source.GitDir))
        {
            return false;
        }

        var taskRoot = _paths.TaskRoot(taskId);
        if (!_paths.IsRootLinkFree() || LocalPathGuard.HasLinkedAncestor(_paths.WorkDirectory, Path.GetFullPath(taskRoot)))
        {
            return false;
        }

        var rootExisted = Directory.Exists(taskRoot);
        try
        {
            Directory.CreateDirectory(taskRoot);
            if (LocalPathGuard.IsReparsePoint(taskRoot))
            {
                return false;
            }

            return await DeleteRefAsync(Path.GetFullPath(source.GitDir), taskRoot, "refs/heads/" + BranchName(taskId), commitSha).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (!rootExisted)
            {
                SafeTreeDeleter.TryDelete(taskRoot);
            }
        }
    }

    /// <summary>
    /// <c>rz(&lt;id&gt;): &lt;first prompt line&gt;</c>: redacted, control characters turned into spaces, at most
    /// <see cref="MaxPromptChars"/> characters of the prompt line (the owner's prompt is the only free text in the commit).
    /// </summary>
    internal static string Subject(string taskId, string prompt)
    {
        var firstLine = (prompt ?? "").Split('\n', 2)[0];
        var cleaned = string.Concat(firstLine.Select(static c => char.IsControl(c) ? ' ' : c)).Trim();
        // An incomplete redaction (a pattern timed out) means the line cannot be trusted: it is left out entirely.
        var result = cleaned.Length == 0 ? new RedactionResult("", true) : CodingTaskRedactor.Default.RedactChunked(cleaned);
        var redacted = result.Complete ? result.Text.Trim() : "";
        if (redacted.Length > MaxPromptChars)
        {
            var length = char.IsHighSurrogate(redacted[MaxPromptChars - 1]) ? MaxPromptChars - 1 : MaxPromptChars;
            redacted = redacted[..length].TrimEnd();
        }

        return $"rz({taskId}): {(redacted.Length == 0 ? FallbackSubject : redacted)}";
    }

    private async Task<bool> DeleteRefAsync(string gitDir, string workDirectory, string reference, string commitSha)
    {
        try
        {
            var result = await GitAsync(gitDir, workDirectory, workDirectory, null, ["update-ref", "-d", reference, commitSha], CancellationToken.None).ConfigureAwait(false);
            return Succeeded(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private Task<SafeProcessResult> GitAsync(
        string gitDir, string workTree, string workingDirectory, string? indexFile, IReadOnlyList<string> args, CancellationToken ct) =>
        _git.RunAsync(gitDir, workTree, workingDirectory, indexFile, args, ct);
}
