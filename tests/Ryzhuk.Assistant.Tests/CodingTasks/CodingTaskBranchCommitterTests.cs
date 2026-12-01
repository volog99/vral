using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-011a (AS-9c): the approved patch is committed on a new branch <c>rz/&lt;id&gt;</c> of the source repository by plumbing
/// commands only. REAL temporary git repositories (raw git below is test scaffolding, never the code under test); no network,
/// no host run. The owner's repository must be byte for byte as before, except for the one new branch on success.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskBranchCommitterTests : IDisposable
{
    private const string RepoId = "self";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rzt-bc-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;
    private readonly string _helper;
    private readonly string _marker;
    private readonly AssistantDataPaths _data;
    private readonly CodingTaskPaths _paths;
    private readonly string _baseSha;
    private readonly string _treeId;
    private readonly byte[] _patch;
    private readonly string _taskId = CodingTaskIds.New();

    public CodingTaskBranchCommitterTests()
    {
        _source = Path.Combine(_root, "src");
        _helper = Path.Combine(_root, "helper");
        _marker = Path.Combine(_root, "marker.txt");
        Directory.CreateDirectory(_source);
        Directory.CreateDirectory(_helper);

        var dataRoot = Path.Combine(_root, "data");
        _data = new AssistantDataPaths(dataRoot, Path.Combine(dataRoot, "missions"), Path.Combine(_root, "work"));
        _paths = new CodingTaskPaths(_data);
        Directory.CreateDirectory(_paths.Root);

        // The source repository (the owner's): one base commit, plus a dirty work tree and a staged file the commit must not touch.
        InitRepo(_source);
        WriteBaseFiles(_source);
        RunGit(_source, "add", "-A");
        RunGit(_source, "commit", "-m", "base");
        _baseSha = RunGit(_source, "rev-parse", "HEAD").Trim();

        // The approved patch and its tree id are produced in a separate repository holding the same base content.
        InitRepo(_helper);
        WriteBaseFiles(_helper);
        RunGit(_helper, "add", "-A");
        RunGit(_helper, "commit", "-m", "base");
        File.WriteAllText(Path.Combine(_helper, "edit.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(_helper, "new.txt"), "brand new\n");
        File.Delete(Path.Combine(_helper, "gone.txt"));
        RunGit(_helper, "add", "-A");
        _treeId = RunGit(_helper, "write-tree").Trim();
        _patch = Encoding.UTF8.GetBytes(RunGit(_helper, "diff", "--cached", "--binary"));

        // Owner's local state that must survive untouched: an unstaged edit, a staged new file, an untracked file.
        File.WriteAllText(Path.Combine(_source, "keep.txt"), "keep, edited by the owner\n");
        File.WriteAllText(Path.Combine(_source, "staged.txt"), "staged\n");
        RunGit(_source, "add", "staged.txt");
        File.WriteAllText(Path.Combine(_source, "untracked.txt"), "untracked\n");
    }

    public void Dispose()
    {
        SafeTreeDeleter.TryDelete(_root);
        TestDirectories.DeleteRecursive(_root);
    }

    // ---- 1. happy path -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Commit_HappyPath_CreatesOneCommitOnTheBase_AndLeavesTheOwnerRepositoryUntouched()
    {
        var before = Snapshot();

        var result = await Committer().CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        var branch = "rz/" + _taskId;
        Assert.Equal(branch, result.Branch);
        Assert.Equal(RunGit(_source, "rev-parse", "refs/heads/" + branch).Trim(), result.CommitSha);

        // One commit whose parent is the base and whose tree is exactly the approved tree.
        Assert.Equal(_baseSha, RunGit(_source, "rev-parse", branch + "^").Trim());
        Assert.Equal(_treeId, RunGit(_source, "rev-parse", branch + "^{tree}").Trim());
        Assert.Equal("2", RunGit(_source, "rev-list", "--count", branch).Trim());
        Assert.Equal("one\ntwo\n", RunGit(_source, "show", branch + ":edit.txt"));
        Assert.Equal("brand new\n", RunGit(_source, "show", branch + ":new.txt"));
        Assert.DoesNotContain("gone.txt", RunGit(_source, "ls-tree", "-r", "--name-only", branch));
        Assert.DoesNotContain("staged.txt", RunGit(_source, "ls-tree", "-r", "--name-only", branch));

        // Identity and message.
        Assert.Equal("Ryzhuk Assistant <assistant@ryzhuk.local>", RunGit(_source, "log", "-1", "--format=%an <%ae>", branch).Trim());
        Assert.Equal("Ryzhuk Assistant <assistant@ryzhuk.local>", RunGit(_source, "log", "-1", "--format=%cn <%ce>", branch).Trim());
        var message = RunGit(_source, "log", "-1", "--format=%B", branch).Trim().ReplaceLineEndings("\n");
        Assert.Equal($"rz({_taskId}): add the feature\n\nApproved-Patch-Sha256: {PatchSha()}", message);

        // The owner's repository: HEAD, index, work tree, status and every other ref as before; only the new branch is added.
        var after = Snapshot();
        Assert.Equal(before with { Refs = before.Refs + "refs/heads/" + branch + "\n" }, after);
        Assert.Equal("main", RunGit(_source, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.Single(RunGit(_source, "worktree", "list").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_BaseMovedOnTheOwnersBranch_StillStartsFromTheBase()
    {
        File.WriteAllText(Path.Combine(_source, "later.txt"), "later\n");
        RunGit(_source, "add", "later.txt");
        RunGit(_source, "commit", "-m", "later");

        var result = await Committer().CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(_baseSha, RunGit(_source, "rev-parse", "rz/" + _taskId + "^").Trim());
        Assert.Equal(_treeId, RunGit(_source, "rev-parse", "rz/" + _taskId + "^{tree}").Trim());
    }

    [Fact]
    public async Task Commit_TaskRootAbsent_IsRecreatedAndRemovedAgain()
    {
        Assert.False(Directory.Exists(_paths.TaskRoot(_taskId)));

        var result = await Committer().CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(Directory.Exists(_paths.TaskRoot(_taskId)));
    }

    // ---- 2./3. preconditions: nothing is created -----------------------------------------------------------------------

    [Fact]
    public async Task Commit_BranchAlreadyExists_IsRefused_AndTheExistingBranchIsKept()
    {
        RunGit(_source, "branch", "rz/" + _taskId, _baseSha);
        var before = Snapshot();

        var result = await Committer().CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.BranchExists, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        Assert.Equal(_baseSha, RunGit(_source, "rev-parse", "rz/" + _taskId).Trim());
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_BaseShaNotInTheRepository_IsBlocked_AndTheRepositoryIsUnchanged()
    {
        var before = Snapshot();

        var result = await Committer().CommitAsync(Task() with { BaseSha = new string('a', 40) }, _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.BaseMissing, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_BaseShaIsATree_NotACommit_IsBlocked()
    {
        var result = await Committer().CommitAsync(Task() with { BaseSha = _treeId }, _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.BaseMissing, result.ErrorCode);
    }

    [Fact]
    public async Task Commit_RepositoryNotResolved_OrNotGit_IsUnavailable()
    {
        var notGit = Path.Combine(_root, "plain");
        Directory.CreateDirectory(notGit);
        var runner = new RecordingRunner();

        Assert.Equal(
            CodingTaskErrors.RepositoryUnavailable,
            (await Committer(runner.Run).CommitAsync(Task(), _patch, SourceRepositoryResolution.Fail("repository_not_self"), static () => null, CancellationToken.None)).ErrorCode);
        Assert.Equal(
            CodingTaskErrors.RepositoryUnavailable,
            (await Committer().CommitAsync(Task(), _patch, Source() with { RepositoryId = "other" }, static () => null, CancellationToken.None)).ErrorCode);
        Assert.Equal(
            CodingTaskErrors.RepositoryUnavailable,
            (await Committer().CommitAsync(Task(), _patch, Source() with { GitDir = notGit }, static () => null, CancellationToken.None)).ErrorCode);
        Assert.Equal(
            CodingTaskErrors.RepositoryUnavailable,
            (await Committer().CommitAsync(Task(), _patch, Source() with { GitDir = "relative/.git" }, static () => null, CancellationToken.None)).ErrorCode);
        Assert.Empty(runner.Calls);
        AssertNoScratchLeft();
    }

    // ---- 4. tree mismatch ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Commit_WriteTreeIdTampered_IsBlocked_NoBranch_NoScratch()
    {
        var before = Snapshot();

        var result = await Committer().CommitAsync(Task() with { WriteTreeId = new string('b', 40) }, _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.CommitTreeMismatch, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        Assert.DoesNotContain("rz/", RunGit(_source, "branch", "--list"));
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_PatchThatDoesNotApplyToTheBase_IsBlocked()
    {
        var before = Snapshot();
        var other = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(_patch).Replace("one", "uno", StringComparison.Ordinal));

        var result = await Committer().CommitAsync(Task(), other, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.CommitTreeMismatch, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_PatchThatAppliesButGivesAnotherTree_IsBlocked()
    {
        var before = Snapshot();
        var other = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(_patch).Replace("brand new", "brand NEW", StringComparison.Ordinal));

        var result = await Committer().CommitAsync(Task(), other, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.CommitTreeMismatch, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        AssertNoScratchLeft();
    }

    // ---- 5. nothing configured in the owner's repository runs ----------------------------------------------------------

    [Fact]
    public async Task Commit_HooksAndConfiguredCommandsInTheSourceRepository_NeverRun()
    {
        // Real hooks (would write the marker) in .git/hooks and in a configured core.hooksPath, an fsmonitor command, a gpg
        // program, a credential helper, an ssh command and a custom editor: none may run.
        var script = "#!/bin/sh\necho ran >> \"" + _marker.Replace('\\', '/') + "\"\nexit 0\n";
        var hooksPath = Path.Combine(_root, "evil-hooks");
        Directory.CreateDirectory(hooksPath);
        foreach (var dir in new[] { Path.Combine(_source, ".git", "hooks"), hooksPath })
        {
            Directory.CreateDirectory(dir);
            foreach (var hook in new[] { "pre-commit", "commit-msg", "post-commit", "reference-transaction", "post-checkout", "pre-push", "update", "prepare-commit-msg" })
            {
                var file = Path.Combine(dir, hook);
                File.WriteAllText(file, script.ReplaceLineEndings("\n"));
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }

        var tool = Path.Combine(_root, "tool.sh");
        File.WriteAllText(tool, script.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var toolPath = tool.Replace('\\', '/');
        RunGit(_source, "config", "core.hooksPath", hooksPath);
        RunGit(_source, "config", "core.fsmonitor", toolPath);
        RunGit(_source, "config", "gpg.program", toolPath);
        RunGit(_source, "config", "commit.gpgsign", "true");
        RunGit(_source, "config", "credential.helper", toolPath);
        RunGit(_source, "config", "core.sshCommand", toolPath);
        RunGit(_source, "config", "core.editor", toolPath);
        RunGit(_source, "config", "core.pager", toolPath);

        var result = await Committer().CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(File.Exists(_marker), "Something configured in the source repository was executed.");
        Assert.Equal(_treeId, RunGit(_source, "rev-parse", "rz/" + _taskId + "^{tree}").Trim());
        // The commit is not signed although the repository asks for it.
        Assert.DoesNotContain("gpgsig", RunGit(_source, "cat-file", "-p", "rz/" + _taskId));
    }

    [Fact]
    public async Task Commit_RepoLocalFilterDriversAndAttributes_NeverRun()
    {
        // .gitattributes in the base and in the patch route every .txt file through a configured filter driver
        // (clean, smudge and long-running process). Applying the patch to the private index must run none of them.
        var src = Path.Combine(_root, "src-filter");
        var helper = Path.Combine(_root, "helper-filter");
        foreach (var dir in new[] { src, helper })
        {
            Directory.CreateDirectory(dir);
            InitRepo(dir);
            File.WriteAllText(Path.Combine(dir, ".gitattributes"), "*.txt filter=evil\n");
            File.WriteAllText(Path.Combine(dir, "edit.txt"), "one\n");
            RunGit(dir, "add", "-A");
            RunGit(dir, "commit", "-m", "base");
        }

        var baseSha = RunGit(src, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(helper, ".gitattributes"), "*.txt filter=evil2\n* filter=evil\n");
        File.WriteAllText(Path.Combine(helper, "edit.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(helper, "new.txt"), "brand new\n");
        RunGit(helper, "add", "-A");
        var treeId = RunGit(helper, "write-tree").Trim();
        var patch = Encoding.UTF8.GetBytes(RunGit(helper, "diff", "--cached", "--binary"));

        var tool = Path.Combine(_root, "filter.sh");
        var script = "#!/bin/sh\necho ran >> \"" + _marker.Replace('\\', '/') + "\"\ncat\n";
        File.WriteAllText(tool, script.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var toolPath = tool.Replace('\\', '/');
        foreach (var driver in new[] { "evil", "evil2" })
        {
            RunGit(src, "config", "filter." + driver + ".clean", toolPath);
            RunGit(src, "config", "filter." + driver + ".smudge", toolPath);
        }

        // Control: the configuration is effective, git does run the driver when asked to hash a work-tree file.
        File.WriteAllText(Path.Combine(src, "probe.txt"), "probe\n");
        RunGit(src, "hash-object", "probe.txt");
        Assert.True(File.Exists(_marker), "The control filter driver did not run; the test would prove nothing.");
        File.Delete(_marker);
        File.Delete(Path.Combine(src, "probe.txt"));
        foreach (var driver in new[] { "evil", "evil2" })
        {
            RunGit(src, "config", "filter." + driver + ".process", toolPath);
            RunGit(src, "config", "filter." + driver + ".required", "true");
        }

        var task = Task() with { BaseSha = baseSha, WriteTreeId = treeId, PatchSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(patch)) };
        var source = new SourceRepositoryResolution(null, RepoId, src, Path.Combine(src, ".git"), baseSha);

        var result = await Committer().CommitAsync(task, patch, source, static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(File.Exists(_marker), "A repository-local filter driver was executed.");
        Assert.Equal(treeId, RunGit(src, "rev-parse", "rz/" + _taskId + "^{tree}").Trim());
    }

    // ---- 6. failure mid-way: complete cleanup --------------------------------------------------------------------------

    [Theory]
    [InlineData("read-tree")]
    [InlineData("apply")]
    [InlineData("write-tree")]
    [InlineData("commit-tree")]
    [InlineData("update-ref")]
    [InlineData("verify")]
    public async Task Commit_GitFailsMidWay_LeavesTheRepositoryAsItWas(string failing)
    {
        var before = Snapshot();
        var runner = new RecordingRunner { FailWhen = args => Classify(args) == failing };

        var result = await Committer(runner.Run).CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.CommitFailed, result.ErrorCode);
        Assert.Equal(before, Snapshot());
        Assert.DoesNotContain("rz/", RunGit(_source, "branch", "--list"));
        AssertNoScratchLeft();
        Assert.False(Directory.Exists(_paths.TaskRoot(_taskId)));
    }

    [Fact]
    public async Task Commit_UpdateRefLandedButReportsAnError_StillRemovesTheRef()
    {
        // A timeout or crash can report failure although the ref was written: the conditional delete must run regardless.
        var before = Snapshot();
        var runner = new RecordingRunner { FailAfterRunning = args => Classify(args) == "update-ref" };

        var result = await Committer(runner.Run).CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Equal(CodingTaskErrors.CommitFailed, result.ErrorCode);
        Assert.Contains(runner.Calls, c => Classify(c.Args) == "delete");
        Assert.DoesNotContain("rz/", RunGit(_source, "branch", "--list"));
        Assert.Equal(before, Snapshot());
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task Commit_CancelledAfterTheBranchExists_RemovesTheBranchAgain()
    {
        using var cts = new CancellationTokenSource();
        var runner = new RecordingRunner();
        runner.After = args =>
        {
            // Cancel right after the ref was created: the verification call then observes the cancellation.
            if (Classify(args) == "update-ref")
            {
                cts.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Committer(runner.Run).CommitAsync(Task(), _patch, Source(), static () => null, cts.Token));

        Assert.DoesNotContain("rz/", RunGit(_source, "branch", "--list"));
        AssertNoScratchLeft();
    }

    [Fact]
    public async Task DeleteBranch_RemovesOnlyTheBranchPointingAtTheGivenCommit()
    {
        var committer = Committer();
        var result = await committer.CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);
        Assert.Null(result.ErrorCode);

        // The owner moved the branch in the meantime: the rollback must not delete it.
        Assert.False(await committer.DeleteBranchAsync(_taskId, _baseSha, Source()));
        Assert.Equal(result.CommitSha, RunGit(_source, "rev-parse", "rz/" + _taskId).Trim());

        Assert.True(await committer.DeleteBranchAsync(_taskId, result.CommitSha!, Source()));
        Assert.DoesNotContain("rz/", RunGit(_source, "branch", "--list"));
        Assert.False(Directory.Exists(_paths.TaskRoot(_taskId)));
    }

    // ---- 7. every git call is hardened, offline and explicit -----------------------------------------------------------

    [Fact]
    public async Task Commit_EveryGitCall_IsHardened_Offline_AndNeverAddsEverything()
    {
        var runner = new RecordingRunner();

        var result = await Committer(runner.Run).CommitAsync(Task(), _patch, Source(), static () => null, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.NotEmpty(runner.Calls);
        string[] allowedVerbs = ["rev-parse", "show-ref", "read-tree", "apply", "write-tree", "commit-tree", "update-ref"];
        string[] forbiddenArguments =
            ["add", "fetch", "push", "pull", "clone", "remote", "ls-remote", "merge", "rebase", "checkout", "switch", "reset", "worktree", "commit", "stash", "-A", "--all", "."];
        var gitDir = Path.Combine(_source, ".git");
        foreach (var call in runner.Calls)
        {
            Assert.Equal("--git-dir=" + gitDir, call.Args[0]);
            Assert.StartsWith("--work-tree=" + _paths.TaskRoot(_taskId), call.Args[1], StringComparison.Ordinal);
            Assert.Contains(call.Args, a => allowedVerbs.Contains(a, StringComparer.Ordinal));
            Assert.DoesNotContain(call.Args, a => forbiddenArguments.Contains(a, StringComparer.Ordinal));
            Assert.Contains("core.fsmonitor=false", call.Args);
            Assert.Contains("commit.gpgsign=false", call.Args);
            Assert.Contains("credential.helper=", call.Args);
            Assert.Contains("protocol.allow=never", call.Args);
            var hooks = Assert.Single(call.Args, a => a.StartsWith("core.hooksPath=", StringComparison.Ordinal))["core.hooksPath=".Length..];
            Assert.True(Directory.Exists(hooks));
            Assert.Empty(Directory.GetFileSystemEntries(hooks));
            Assert.Equal("0", call.Environment["GIT_TERMINAL_PROMPT"]);
            Assert.Equal("1", call.Environment["GIT_CONFIG_NOSYSTEM"]);
            Assert.Equal("1", call.Environment["GIT_NO_LAZY_FETCH"]);
            Assert.Equal("assistant@ryzhuk.local", call.Environment["GIT_AUTHOR_EMAIL"]);
            Assert.Equal("assistant@ryzhuk.local", call.Environment["GIT_COMMITTER_EMAIL"]);
            // Never inside the owner's repository.
            Assert.False(IsUnder(call.WorkingDirectory, _source), "git ran inside the owner's repository directory");
            Assert.True(IsUnder(call.WorkingDirectory, _paths.Root));
        }

        // The commit is only ever made from the private index, and the ref is created against the all-zero old value.
        Assert.All(
            runner.Calls.Where(c => c.Args.Contains("read-tree") || c.Args.Contains("apply") || c.Args.Contains("write-tree") || c.Args.Contains("commit-tree")),
            c => Assert.True(c.Environment.ContainsKey("GIT_INDEX_FILE") && IsUnder(c.Environment["GIT_INDEX_FILE"], _paths.Root)));
        var create = Assert.Single(runner.Calls, c => c.Args.Contains("update-ref"));
        Assert.Equal(new string('0', 40), create.Args[^1]);
    }

    // ---- subject --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("add the feature", "rz(ct-aaaaaaaaaaaa): add the feature")]
    [InlineData("first line\nsecond line with details", "rz(ct-aaaaaaaaaaaa): first line")]
    [InlineData("tab\tand\rcarriage", "rz(ct-aaaaaaaaaaaa): tab and carriage")]
    [InlineData("", "rz(ct-aaaaaaaaaaaa): coding task")]
    [InlineData("   \n  ", "rz(ct-aaaaaaaaaaaa): coding task")]
    public void Subject_FirstLineOnly_ControlCharactersRemoved(string prompt, string expected) =>
        Assert.Equal(expected, CodingTaskBranchCommitter.Subject("ct-aaaaaaaaaaaa", prompt));

    [Fact]
    public void Subject_IsCutAt72PromptCharacters_AndNeverSplitsASurrogatePair()
    {
        var longLine = new string('x', 200);
        var subject = CodingTaskBranchCommitter.Subject("ct-aaaaaaaaaaaa", longLine);
        Assert.Equal("rz(ct-aaaaaaaaaaaa): ".Length + 72, subject.Length);

        var emoji = new string('x', 71) + "\U0001F600" + "tail";
        var cut = CodingTaskBranchCommitter.Subject("ct-aaaaaaaaaaaa", emoji);
        Assert.Equal("rz(ct-aaaaaaaaaaaa): " + new string('x', 71), cut);
    }

    [Fact]
    public void Subject_RedactsSecretsInThePrompt()
    {
        const string secret = "ghp_abcdefghijklmnopqrstuvwxyz0123456789ABCD";

        var subject = CodingTaskBranchCommitter.Subject("ct-aaaaaaaaaaaa", "use token " + secret + " here");

        Assert.DoesNotContain(secret, subject, StringComparison.Ordinal);
    }

    // ---- helpers --------------------------------------------------------------------------------------------------------

    private CodingTaskBranchCommitter Committer(GitProcessRunner? runner = null) => new(_paths, runner);

    private SourceRepositoryResolution Source() => new(null, RepoId, _source, Path.Combine(_source, ".git"), _baseSha);

    private CodingTaskRecord Task() =>
        CodingTaskRecord.CreatePending(
            _taskId, "add the feature\nand then some secondary details", RepoId, _baseSha, CodingAgentProvider.ClaudeCode,
            new CodingTaskLimits(TimeSpan.FromMinutes(5), 10, null, 1_000_000, 50), "ap-1", DateTimeOffset.UtcNow)
        with
        {
            Status = CodingTaskStatus.PromotionPending,
            WriteTreeId = _treeId,
            PatchSha256 = PatchSha(),
        };

    private string PatchSha() => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(_patch));

    private static string Classify(IReadOnlyList<string> args)
    {
        if (args.Contains("read-tree"))
        {
            return "read-tree";
        }

        if (args.Contains("apply"))
        {
            return "apply";
        }

        if (args.Contains("write-tree"))
        {
            return "write-tree";
        }

        if (args.Contains("commit-tree"))
        {
            return "commit-tree";
        }

        if (args.Contains("update-ref"))
        {
            return args.Contains("-d") ? "delete" : "update-ref";
        }

        if (args.Contains("rev-parse") && args[^1].StartsWith("refs/heads/rz/", StringComparison.Ordinal))
        {
            return "verify";
        }

        return "other";
    }

    private void AssertNoScratchLeft()
    {
        var taskRoot = _paths.TaskRoot(_taskId);
        Assert.True(!Directory.Exists(taskRoot) || Directory.GetFileSystemEntries(taskRoot).Length == 0, "A scratch directory was left behind.");
    }

    private static bool IsUnder(string path, string parent)
    {
        var relative = Path.GetRelativePath(parent, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void InitRepo(string dir)
    {
        RunGit(dir, "init", "-b", "main");
        RunGit(dir, "config", "user.email", "test@example.com");
        RunGit(dir, "config", "user.name", "Test");
        RunGit(dir, "config", "commit.gpgsign", "false");
        RunGit(dir, "config", "core.autocrlf", "false");
    }

    private static void WriteBaseFiles(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "keep.txt"), "keep\n");
        File.WriteAllText(Path.Combine(dir, "edit.txt"), "one\n");
        File.WriteAllText(Path.Combine(dir, "gone.txt"), "bye\n");
    }

    private Snap Snapshot()
    {
        var gitDir = Path.Combine(_source, ".git");
        var files = Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(gitDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(f => Path.GetRelativePath(_source, f) + ":" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
        return new Snap(
            RunGit(_source, "rev-parse", "HEAD").Trim(),
            Convert.ToBase64String(File.ReadAllBytes(Path.Combine(gitDir, "index"))),
            RunGit(_source, "for-each-ref", "--format=%(refname)").ReplaceLineEndings("\n"),
            RunGit(_source, "status", "--porcelain=v1", "--untracked-files=all"),
            string.Join('\n', files),
            File.Exists(Path.Combine(gitDir, "logs", "HEAD")) ? File.ReadAllText(Path.Combine(gitDir, "logs", "HEAD")) : "");
    }

    private sealed record Snap(string Head, string IndexBase64, string Refs, string Status, string WorkTree, string HeadReflog);

    private sealed record Call(IReadOnlyList<string> Args, string WorkingDirectory, IReadOnlyDictionary<string, string> Environment);

    /// <summary>Delegates to the real git (same <see cref="SafeProcessRunner"/> as production), recording each call and failing chosen ones.</summary>
    private sealed class RecordingRunner
    {
        public List<Call> Calls { get; } = [];

        public Func<IReadOnlyList<string>, bool>? FailWhen { get; set; }

        public Action<IReadOnlyList<string>>? After { get; set; }

        /// <summary>Runs the real git for the matching call (so its effect lands), then reports an error as a timeout or crash would.</summary>
        public Func<IReadOnlyList<string>, bool>? FailAfterRunning { get; set; }

        public async Task<SafeProcessResult> Run(IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, CancellationToken ct)
        {
            Calls.Add(new Call(arguments.ToArray(), workingDirectory, environment));
            if (FailWhen?.Invoke(arguments) == true)
            {
                return new SafeProcessResult(false, null, "", "", TimeSpan.Zero, "injected_failure");
            }

            ct.ThrowIfCancellationRequested();
            var result = await SafeProcessRunner.RunAsync("git", arguments, workingDirectory, TimeSpan.FromMinutes(1), ct, environment);
            After?.Invoke(arguments);
            return FailAfterRunning?.Invoke(arguments) == true
                ? new SafeProcessResult(false, null, "", "", TimeSpan.Zero, "injected_failure_after_effect")
                : result;
        }
    }

    private static string RunGit(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var p = Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var stdout = stdoutTask.GetAwaiter().GetResult();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }
}
