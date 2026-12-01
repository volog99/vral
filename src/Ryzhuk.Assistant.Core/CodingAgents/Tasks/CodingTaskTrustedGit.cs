using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Stable error codes of <see cref="CodingTaskTrustedGit"/>.</summary>
internal static class TrustedGitErrors
{
    /// <summary><c>trusted.git</c> is not byte-for-byte what the assistant wrote (config, forbidden files, link): no git ran on it.</summary>
    public const string Tampered = "trusted_git_tampered";

    /// <summary>Invalid input, an unexpected existing path, or a git command that failed (the cause is never put in the code).</summary>
    public const string Failed = "trusted_git_failed";

    public const string PatchTooLarge = "patch_too_large";

    /// <summary>The staged tree adds, removes or changes a gitlink (mode 160000, a nested repository): no patch is produced.</summary>
    public const string GitlinkChanged = "gitlink_changed";

    /// <summary>The approved base already contains a gitlink (submodule): the coding task is refused before the agent is launched.</summary>
    public const string BaseHasGitlink = "base_has_gitlink";
}

/// <summary>
/// Outcome of <see cref="CodingTaskTrustedGit.BuildPatchAsync"/>. On success <c>ErrorCode</c> is null and, when something
/// changed, <c>PatchPath</c>, <c>WriteTreeId</c> and <c>Files</c> are set; an unchanged tree gives a null <c>PatchPath</c>,
/// no files and zero bytes (the caller decides what "nothing to promote" means). On any error no patch file is left behind.
/// </summary>
internal sealed record PatchResult(
    string? ErrorCode,
    string? PatchPath,
    string? WriteTreeId,
    IReadOnlyList<string> Files,
    long Bytes,
    bool HasBinary,
    IReadOnlyList<string> IgnoredUntracked,
    bool IgnoredTruncated,
    bool IgnoredNotable);

/// <summary>
/// The only git the assistant runs on a coding task's result (TASK-003c spec §3.6 steps 3-5, §4.5, §8 #14/#15): a bare
/// repository <c>trusted.git</c> that the HOST creates before the agent is launched, outside the clone and never written by
/// the child, whose <c>config</c> the host writes itself and re-verifies byte for byte before EVERY git command. The clone's own <c>.git</c> is never read, used or
/// trusted: the clone is only a work tree, so its config, hooks, filters and refs (including anything Claude committed)
/// have no effect. Every command goes through <see cref="GitHardening"/> with an explicit <c>--git-dir</c>.
/// </summary>
/// <remarks>
/// <c>diff</c> always carries <c>--ignore-submodules=all</c> (from <see cref="GitHardening.HardenArgs"/>), so a gitlink is
/// never expanded; a nested repository can only enter the staged tree through a nested <c>.git</c> or <c>.gitmodules</c>,
/// which <see cref="CloneTreeScanner"/> rejects before this class runs.
/// </remarks>
internal sealed partial class CodingTaskTrustedGit
{
    private const string GitDirName = "trusted.git";
    private const string PatchFileName = "result.patch";
    private const string NoHooksDirName = "rz-no-hooks";
    private const long MaxPatchBytesCeiling = 512L * 1024 * 1024;
    private const int MaxIgnoredEntries = 200;
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PatchSizePollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>Files that make git look at another repository or extra attributes/config; none may exist in <c>trusted.git</c>.</summary>
    private static readonly string[] ForbiddenRelativePaths =
    [
        "commondir", "gitdir", "config.worktree", Path.Combine("info", "attributes"),
        Path.Combine("objects", "info", "alternates"), Path.Combine("objects", "info", "http-alternates"),
    ];

    private readonly string _dataRoot;
    private readonly string _taskRoot;
    private readonly string _sourceRepoPath;
    private readonly string _baseSha;
    private readonly byte[]? _expectedConfig;
    private readonly bool _inputsValid;

    public CodingTaskTrustedGit(string dataRoot, string taskRoot, string sourceRepoPath, string approvedBaseSha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentNullException.ThrowIfNull(taskRoot);
        ArgumentNullException.ThrowIfNull(sourceRepoPath);
        ArgumentNullException.ThrowIfNull(approvedBaseSha);

        _dataRoot = dataRoot;
        _taskRoot = taskRoot;
        _sourceRepoPath = sourceRepoPath;
        _baseSha = approvedBaseSha;
        _inputsValid = IsFullHexSha(approvedBaseSha) && IsAbsoluteCleanPath(taskRoot) && IsAbsoluteCleanPath(sourceRepoPath);
        GitDir = _inputsValid ? Path.Combine(taskRoot, GitDirName) : "";
        PatchPath = _inputsValid ? Path.Combine(taskRoot, PatchFileName) : "";
        _expectedConfig = _inputsValid ? BuildExpectedConfig(GitDir) : null;
    }

    /// <summary><c>&lt;taskRoot&gt;/trusted.git</c> (empty when the constructor inputs were invalid).</summary>
    public string GitDir { get; }

    /// <summary><c>&lt;taskRoot&gt;/result.patch</c> (empty when the constructor inputs were invalid).</summary>
    public string PatchPath { get; }

    /// <summary>
    /// <c>init --bare</c>, host-written config, fetch of the approved base from the source repository. Returns null on success
    /// or an error code; a failure removes the <c>trusted.git</c> this call created (and nothing else).
    /// </summary>
    public async Task<string?> InitAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_inputsValid || !Directory.Exists(_taskRoot) || !Directory.Exists(_sourceRepoPath) || Path.Exists(GitDir) || new DirectoryInfo(GitDir).LinkTarget is not null)
        {
            // Never touch (let alone delete) something this call did not create.
            return TrustedGitErrors.Failed;
        }

        var created = false;
        try
        {
            var init = await RunGitAsync(["init", "--bare", "--template=", "--", GitDir], GitTarget.Init, workTree: null, ct).ConfigureAwait(false);
            created = Directory.Exists(GitDir);
            if (!Succeeded(init))
            {
                return Cleanup(created, TrustedGitErrors.Failed, ct);
            }

            Directory.CreateDirectory(Path.Combine(GitDir, NoHooksDirName));
            await File.WriteAllBytesAsync(Path.Combine(GitDir, "config"), _expectedConfig!, ct).ConfigureAwait(false);

            // Fetch by SHA from the owner's (trusted) repository. 'protocol.file.allow=always' is the same targeted exception to
            // GitHardening's 'protocol.allow=never' as in IsolatedCloneManager: only the local 'file' transport.
            var fetch = await RunGitAsync(
                ["-c", "protocol.file.allow=always", "fetch", "--no-tags", "--no-recurse-submodules", "--", _sourceRepoPath, _baseSha],
                GitTarget.Bare, workTree: null, ct).ConfigureAwait(false);
            if (IsTampered(fetch))
            {
                return Cleanup(created, TrustedGitErrors.Tampered, ct);
            }

            if (!Succeeded(fetch))
            {
                return Cleanup(created, TrustedGitErrors.Failed, ct);
            }

            var verify = await RunGitAsync(["rev-parse", "--verify", "--quiet", _baseSha + "^{commit}"], GitTarget.Bare, workTree: null, ct).ConfigureAwait(false);
            if (IsTampered(verify))
            {
                return Cleanup(created, TrustedGitErrors.Tampered, ct);
            }

            return Succeeded(verify) && string.Equals(verify.Stdout.Trim(), _baseSha, StringComparison.Ordinal)
                ? null
                : Cleanup(created, TrustedGitErrors.Failed, ct);
        }
        catch (OperationCanceledException)
        {
            SafeTreeDeleter.TryDelete(created ? GitDir : null);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Cleanup(created || Directory.Exists(GitDir), TrustedGitErrors.Failed, ct);
        }
    }

    /// <summary>
    /// SECFIX1 F5: makes this host-owned repository the one git directory the Claude Code child reads (through
    /// <c>GIT_DIR</c>/<c>GIT_WORK_TREE</c>, see <see cref="CodingAgentTaskEnvironment"/>), so the clone's own <c>.git</c> (whatever
    /// spelling the agent plants a config in) is never consulted by the child's <c>git status|diff|log</c>. Points <c>HEAD</c> at the
    /// approved base (detached) and fills the index from it, without touching the work tree. Null on success, else an error code;
    /// a failure removes this <c>trusted.git</c>.
    /// </summary>
    public async Task<string?> PrepareAgentViewAsync(string workTree, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(workTree);
        if (!_inputsValid || !IsAbsoluteCleanPath(workTree) || !Directory.Exists(workTree) || IsLink(workTree))
        {
            return TrustedGitErrors.Failed;
        }

        try
        {
            // SECFIX1 (review): 'diff.ignoreSubmodules=all' is only a default; a '.gitmodules' written by the agent can override it
            // per submodule ('ignore=none'), and git then enters the nested repository (its own agent-writable config and
            // attributes) on the next allowed 'git status|diff'. The root cause is the gitlink itself, so a base that contains one
            // is refused before the agent exists (closed-set error); with none in the index no submodule can be named at all.
            var modes = await RunGitAsync(["ls-tree", "-r", "--format=%(objectmode)", _baseSha], GitTarget.Bare, workTree: null, ct).ConfigureAwait(false);
            if (Rejected(modes, ct) is { } modesError)
            {
                return Cleanup(true, modesError, ct);
            }

            // Fail closed when the listing was cut by the output cap: an unseen gitlink is still a gitlink.
            if (modes.Stdout.Length >= SafeProcessRunner.DefaultMaxOutputChars)
            {
                return Cleanup(true, TrustedGitErrors.Failed, ct);
            }

            if (modes.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains("160000", StringComparer.Ordinal))
            {
                return Cleanup(true, TrustedGitErrors.BaseHasGitlink, ct);
            }

            var head = await RunGitAsync(["update-ref", "--no-deref", "HEAD", _baseSha], GitTarget.Bare, workTree: null, ct).ConfigureAwait(false);
            if (Rejected(head, ct) is { } headError)
            {
                return Cleanup(true, headError, ct);
            }

            var index = await RunGitAsync(["read-tree", _baseSha], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(index, ct) is { } indexError)
            {
                return Cleanup(true, indexError, ct);
            }

            // Best effort, host git before the agent exists: stat data for the fresh clone, so the child's first 'git status' does not
            // re-hash the whole tree. Only tampering of the trusted config is fatal; any other outcome just leaves the index unrefreshed.
            var refresh = await RunGitAsync(["update-index", "-q", "--refresh"], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            return IsTampered(refresh) ? Cleanup(true, TrustedGitErrors.Tampered, ct) : null;
        }
        catch (OperationCanceledException)
        {
            SafeTreeDeleter.TryDelete(GitDir);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Cleanup(true, TrustedGitErrors.Failed, ct);
        }
    }

    /// <summary>
    /// Stages the clone's final work tree against the approved base and writes the binary patch to <see cref="PatchPath"/>.
    /// Order: <c>read-tree &lt;base&gt;</c> (so tracked-but-ignored unchanged files stay as in the base and deleted files show as
    /// deletions), <c>add -A</c>, <c>write-tree</c>, the file list, then <c>diff --cached --binary --no-renames</c> straight to
    /// a file. More than <paramref name="maxFiles"/> files or more than <paramref name="maxPatchBytes"/> bytes gives
    /// <c>patch_too_large</c>; the file size is watched while git writes, so a huge diff is stopped, not completed.
    /// <c>PatchResult.Files</c> is listed with <c>--no-renames</c>: a rename or copy appears as a deletion of the old path plus an
    /// addition of the new one, so the path scope of the task (TASK-008) sees BOTH sides.
    /// </summary>
    public async Task<PatchResult> BuildPatchAsync(string workTree, long maxPatchBytes, int maxFiles, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(workTree);
        if (!_inputsValid || !IsAbsoluteCleanPath(workTree) || maxPatchBytes is <= 0 or > MaxPatchBytesCeiling || maxFiles <= 0
            || !Directory.Exists(workTree) || IsLink(workTree) || Path.Exists(PatchPath) || new FileInfo(PatchPath).LinkTarget is not null)
        {
            // Not Fail(): an existing patch path is not ours to delete.
            return new PatchResult(TrustedGitErrors.Failed, null, null, [], 0, false, [], false, false);
        }

        try
        {
            var readTree = await RunGitAsync(["read-tree", _baseSha], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(readTree, ct) is { } readTreeError)
            {
                return Fail(readTreeError);
            }

            var add = await RunGitAsync(["add", "-A", "--"], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(add, ct) is { } addError)
            {
                return Fail(addError);
            }

            var writeTree = await RunGitAsync(["write-tree"], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(writeTree, ct) is { } writeTreeError)
            {
                return Fail(writeTreeError);
            }

            var treeId = writeTree.Stdout.Trim();
            if (!IsFullHexSha(treeId))
            {
                return Fail(TrustedGitErrors.Failed);
            }

            // A gitlink (mode 160000) never ships: the nested-repository scan rejects a nested '.git' first, this is the
            // independent check on what git really staged.
            var tree = await RunGitAsync(["diff-tree", "-r", "--no-renames", _baseSha, treeId], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(tree, ct) is { } treeError)
            {
                return Fail(treeError);
            }

            if (tree.Stdout.Length >= SafeProcessRunner.DefaultMaxOutputChars)
            {
                return Fail(TrustedGitErrors.PatchTooLarge);
            }

            if (ChangesGitlink(tree.Stdout))
            {
                return Fail(TrustedGitErrors.GitlinkChanged);
            }

            // What git left out on purpose (.gitignore rules): never in the patch, always shown to the owner. Not an error.
            var ignored = await RunGitAsync(["ls-files", "--others", "--ignored", "--exclude-standard", "--directory", "-z"], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(ignored, ct) is { } ignoredError)
            {
                return Fail(ignoredError);
            }

            var (ignoredUntracked, ignoredTruncated, ignoredNotable) = ParseIgnored(ignored.Stdout);

            var list = await RunGitAsync(["diff", "--cached", "--name-only", "-z", "--no-renames", _baseSha, "--"], GitTarget.WorkTree, workTree, ct).ConfigureAwait(false);
            if (Rejected(list, ct) is { } listError)
            {
                return Fail(listError);
            }

            // The runner keeps only the TAIL of an over-long output without saying so: a full buffer means "maybe cut", never "complete".
            if (list.Stdout.Length >= SafeProcessRunner.DefaultMaxOutputChars)
            {
                return Fail(TrustedGitErrors.PatchTooLarge);
            }

            var files = list.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (files.Length > maxFiles)
            {
                return Fail(TrustedGitErrors.PatchTooLarge);
            }

            if (files.Length == 0)
            {
                return new PatchResult(null, null, treeId, [], 0, false, ignoredUntracked, ignoredTruncated, ignoredNotable);
            }

            return await WritePatchAsync(workTree, treeId, files, (ignoredUntracked, ignoredTruncated, ignoredNotable), maxPatchBytes, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            DeletePatchFile();
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(TrustedGitErrors.Failed);
        }
    }

    /// <summary>Removes <c>trusted.git</c> (discard path). Links inside are removed, never followed. Returns false if something could not be deleted.</summary>
    public bool Delete() => _inputsValid && SafeTreeDeleter.TryDelete(GitDir);

    /// <summary>True when any raw <c>diff-tree</c> line (<c>:oldmode newmode oldsha newsha status\tpath</c>) has a gitlink on either side.</summary>
    private static bool ChangesGitlink(string rawDiffTree)
    {
        foreach (var line in rawDiffTree.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] != ':')
            {
                continue;
            }

            var parts = line.Split(' ', 3);
            if (parts.Length >= 2 && (parts[0] == ":160000" || parts[1] == "160000"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The first <see cref="MaxIgnoredEntries"/> entries of <c>ls-files -z</c>. The runner keeps only the TAIL of an over-long
    /// output, so a full buffer means "cut": the first (possibly partial) entry is dropped and the list is marked truncated.
    /// <c>Notable</c> is computed over ALL parsed entries before the cap (any entry outside <c>bin</c>/<c>obj</c>) and is also
    /// true whenever the head was lost: what was cut cannot be ruled out, so the result errs toward flagging.
    /// </summary>
    internal static (IReadOnlyList<string> Entries, bool Truncated, bool Notable) ParseIgnored(string output)
    {
        var entries = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var cut = output.Length >= SafeProcessRunner.DefaultMaxOutputChars;
        if (cut && entries.Length > 0)
        {
            entries = entries[1..];
        }

        var truncated = cut || entries.Length > MaxIgnoredEntries;
        var notable = cut || SensitivePathClassifier.HasNotableIgnoredFile(entries);
        return (entries.Take(MaxIgnoredEntries).ToArray(), truncated, notable);
    }

    private async Task<PatchResult> WritePatchAsync(
        string workTree, string treeId, string[] files, (IReadOnlyList<string> Entries, bool Truncated, bool Notable) ignored, long maxPatchBytes, CancellationToken ct)
    {
        var tooLarge = 0;
        using var limitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchdog = Task.Run(async () =>
        {
            try
            {
                while (!limitCts.IsCancellationRequested)
                {
                    await Task.Delay(PatchSizePollInterval, limitCts.Token).ConfigureAwait(false);
                    var info = new FileInfo(PatchPath);
                    if (info.Exists && info.Length > maxPatchBytes)
                    {
                        Interlocked.Exchange(ref tooLarge, 1);
                        await limitCts.CancelAsync().ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The git command ended (or the caller cancelled): nothing left to watch.
            }
        }, CancellationToken.None);

        SafeProcessResult diff;
        try
        {
            diff = await RunGitAsync(
                ["diff", "--cached", "--binary", "--full-index", "--no-renames", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", _baseSha, "--output=" + PatchPath, "--"],
                GitTarget.WorkTree, workTree, limitCts.Token).ConfigureAwait(false);
        }
        finally
        {
            await limitCts.CancelAsync().ConfigureAwait(false);
            await watchdog.ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref tooLarge) == 1)
        {
            return Fail(TrustedGitErrors.PatchTooLarge);
        }

        if (IsTampered(diff))
        {
            return Fail(TrustedGitErrors.Tampered);
        }

        var patch = new FileInfo(PatchPath);
        if (!Succeeded(diff) || !patch.Exists || patch.LinkTarget is not null || patch.Length == 0)
        {
            return Fail(TrustedGitErrors.Failed);
        }

        if (patch.Length > maxPatchBytes)
        {
            return Fail(TrustedGitErrors.PatchTooLarge);
        }

        var hasBinary = ContainsBinaryHunk(await File.ReadAllBytesAsync(PatchPath, ct).ConfigureAwait(false));
        return new PatchResult(null, PatchPath, treeId, files, patch.Length, hasBinary, ignored.Entries, ignored.Truncated, ignored.Notable);
    }

    /// <summary>A line that STARTS with "GIT binary patch" (content lines start with ' ', '+', '-' or '\').</summary>
    private static bool ContainsBinaryHunk(ReadOnlySpan<byte> patch)
    {
        ReadOnlySpan<byte> marker = "GIT binary patch"u8;
        var offset = 0;
        while (offset < patch.Length)
        {
            var found = patch[offset..].IndexOf(marker);
            if (found < 0)
            {
                return false;
            }

            var index = offset + found;
            if (index == 0 || patch[index - 1] == (byte)'\n')
            {
                return true;
            }

            offset = index + 1;
        }

        return false;
    }

    /// <summary>The code for a command that must stop the build (tampered, failed to run, non-zero exit), else null. A cancelled run throws.</summary>
    private static string? Rejected(SafeProcessResult result, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return IsTampered(result) ? TrustedGitErrors.Tampered : Succeeded(result) ? null : TrustedGitErrors.Failed;
    }

    private static bool IsTampered(SafeProcessResult result) => string.Equals(result.Error, TrustedGitErrors.Tampered, StringComparison.Ordinal);

    private static bool Succeeded(SafeProcessResult result) => result.Started && result.ExitCode == 0 && result.Error is null;

    private PatchResult Fail(string code)
    {
        DeletePatchFile();
        return new PatchResult(code, null, null, [], 0, false, [], false, false);
    }

    /// <summary>Deletes the patch file of this task; a link planted there is removed without being followed.</summary>
    private void DeletePatchFile() => SafeTreeDeleter.TryDelete(PatchPath);

    /// <summary>Deletes the <c>trusted.git</c> this call created, then reports <paramref name="code"/> (or cancellation).</summary>
    private string Cleanup(bool created, string code, CancellationToken ct)
    {
        SafeTreeDeleter.TryDelete(created ? GitDir : null);
        ct.ThrowIfCancellationRequested();
        return code;
    }

    private enum GitTarget
    {
        /// <summary><c>git init --bare</c>: the git dir does not exist yet, so there is nothing to pre-check and no <c>--git-dir</c>.</summary>
        Init,

        /// <summary>A command on the bare repository only.</summary>
        Bare,

        /// <summary>A command on the bare repository with the clone as work tree.</summary>
        WorkTree,
    }

    /// <summary>
    /// One hardened git command: <c>--git-dir</c> explicit (plus <c>--work-tree</c> when staging), then the
    /// <see cref="GitHardening.HardenArgs"/> options and subcommand. Before it starts (every command except the very first
    /// <c>init</c>) <c>trusted.git</c> is verified; a mismatch means git is never launched and the result carries
    /// <see cref="TrustedGitErrors.Tampered"/>. The process runs in <c>taskRoot</c>, never in the untrusted work tree.
    /// </summary>
    private async Task<SafeProcessResult> RunGitAsync(IReadOnlyList<string> args, GitTarget target, string? workTree, CancellationToken ct)
    {
        if (target != GitTarget.Init && !IntegrityOk())
        {
            return new SafeProcessResult(false, null, "", "", TimeSpan.Zero, TrustedGitErrors.Tampered);
        }

        var hardened = GitHardening.HardenArgs(_dataRoot, args);
        var full = target switch
        {
            GitTarget.Init => hardened,
            GitTarget.Bare => GitHardening.WithExplicitBareGitDir(GitDir, hardened),
            _ => GitHardening.WithExplicitGitDir(GitDir, workTree ?? throw new ArgumentNullException(nameof(workTree)), hardened),
        };

        var environment = new Dictionary<string, string>(GitHardening.ExtraEnvironment(_dataRoot), StringComparer.Ordinal)
        {
            // A 'refs/replace/*' ref could substitute any object (a different base commit, a different tree).
            ["GIT_NO_REPLACE_OBJECTS"] = "1",
            // The 'fetch' reads the owner's source repository: never let a host git call take optional locks there (index refresh).
            ["GIT_OPTIONAL_LOCKS"] = "0",
        };

        return await SafeProcessRunner.RunAsync("git", full, _taskRoot, GitTimeout, ct, environment).ConfigureAwait(false);
    }

    /// <summary>True when <c>trusted.git</c> is a real directory whose <c>config</c> equals the host-written bytes and which holds none of the redirecting files.</summary>
    internal bool IntegrityOk()
    {
        if (!_inputsValid)
        {
            return false;
        }

        try
        {
            var dir = new DirectoryInfo(GitDir);
            if (!dir.Exists || IsLink(GitDir))
            {
                return false;
            }

            var config = new FileInfo(Path.Combine(GitDir, "config"));
            if (!config.Exists || config.LinkTarget is not null || config.Length != _expectedConfig!.Length
                || !File.ReadAllBytes(config.FullName).AsSpan().SequenceEqual(_expectedConfig))
            {
                return false;
            }

            return !ForbiddenRelativePaths.Any(relative =>
            {
                var path = Path.Combine(GitDir, relative);
                return Path.Exists(path) || new FileInfo(path).LinkTarget is not null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The exact bytes of <c>trusted.git/config</c> (UTF-8, no BOM, LF). No <c>filter.*</c>, no <c>include</c>, no
    /// <c>diff.*</c>/<c>textconv</c> section: a filter that is not defined does not exist, and a config that differs from this
    /// is refused before git reads it.
    /// </summary>
    internal static byte[] BuildExpectedConfig(string gitDir)
    {
        var hooksPath = Path.Combine(gitDir, NoHooksDirName).Replace('\\', '/');
        var text = new StringBuilder()
            .Append("[core]\n")
            .Append("\trepositoryformatversion = 0\n")
            .Append("\tfilemode = ").Append(OperatingSystem.IsWindows() ? "false" : "true").Append('\n')
            .Append("\tbare = true\n")
            .Append("\tlogallrefupdates = false\n")
            .Append("\thooksPath = \"").Append(hooksPath.Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\"\n")
            .Append("\tfsmonitor = false\n")
            .Append("\tattributesFile =\n")
            .Append("\texcludesFile =\n")
            .Append("\tautocrlf = false\n")
            .Append("\tlongpaths = true\n")
            .Append("[gc]\n")
            .Append("\tauto = 0\n")
            .Append("[maintenance]\n")
            .Append("\tauto = false\n")
            .ToString();
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
    }

    private static bool IsLink(string path)
    {
        var info = new DirectoryInfo(path);
        return info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    /// <summary>Fully qualified, no control characters or quotes (the path is embedded in the config file), and not starting with '-'.</summary>
    private static bool IsAbsoluteCleanPath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && !PathScope.IsDangerousRawPath(path)
        && !path.Any(c => char.IsControl(c) || c == '"')
        && path[0] != '-';

    private static bool IsFullHexSha(string? value) => value is not null && FullHexSha().IsMatch(value);

    [GeneratedRegex(@"^[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FullHexSha();
}

/// <summary>Deletes a file or directory tree WITHOUT ever following a link: a reparse point (junction, symlink) is removed itself, its target is untouched.</summary>
internal static class SafeTreeDeleter
{
    /// <summary>Best effort; false if something remained. A null or missing path is already "deleted".</summary>
    public static bool TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return true;
        }

        try
        {
            Delete(path);
            return !Path.Exists(path) && new FileInfo(path).LinkTarget is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Delete(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (!info.Exists && info.LinkTarget is null)
        {
            return;
        }

        if (info is DirectoryInfo directory && info.LinkTarget is null && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var child in directory.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                Delete(child.FullName);
            }

            directory.Delete(recursive: false);
            return;
        }

        // A link (directory or file) or a plain file: remove the entry itself, never its target.
        if (info is DirectoryInfo linkedDirectory)
        {
            linkedDirectory.Delete(recursive: false);
            return;
        }

        if (info.LinkTarget is null)
        {
            // git writes object files read-only on Windows.
            info.Attributes = FileAttributes.Normal;
        }

        info.Delete();
    }
}
