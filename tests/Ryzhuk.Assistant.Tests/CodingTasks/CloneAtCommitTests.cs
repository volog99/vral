using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c step 5 (spec §4.9/§4.10, §8 #16): <see cref="IsolatedCloneManager.CreateAtCommitAsync"/>
/// clones the allowed repository into a caller-chosen directory at EXACTLY the
/// owner-approved SHA, with no origin remote, no trusted-clone registration and nothing
/// written under the missions directory. Temp repositories only.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CloneAtCommitTests : IDisposable
{
    private const string RepoId = "test-repo";
    private const string TaskId = "ct-0001";

    private readonly string _workRoot = Path.Combine(Path.GetTempPath(), "rzt-cac-" + Guid.NewGuid().ToString("N"));
    private readonly string _dataRoot;
    private readonly string _missionsDir;
    private readonly string _sourceRepo;
    private readonly string _sha1;
    private readonly string _sha2;
    private readonly CommandAllowlistProvider _allowlist;
    private readonly AuditLedger _audit;

    public CloneAtCommitTests()
    {
        _dataRoot = Path.Combine(_workRoot, "data");
        _missionsDir = Path.Combine(_dataRoot, "missions");
        _sourceRepo = Path.Combine(_workRoot, "src");
        Directory.CreateDirectory(_sourceRepo);
        RunGit(_sourceRepo, "init", "-b", "main");
        RunGit(_sourceRepo, "config", "user.email", "test@example.com");
        RunGit(_sourceRepo, "config", "user.name", "Test");
        _sha1 = Commit("first.txt", "one\n", "first");
        _sha2 = Commit("second.txt", "two\n", "second");

        var paths = new AssistantDataPaths(_dataRoot, _missionsDir);
        _audit = new AuditLedger(paths);
        _allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = RepoId,
                SourcePath = _sourceRepo,
                ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                Commands = [],
            }],
        });
        Manager = new IsolatedCloneManager(_allowlist, paths, _audit, new LocalProcessSandbox(), Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
    }

    private IsolatedCloneManager Manager { get; }

    public void Dispose() => TestDirectories.DeleteRecursive(_workRoot);

    private string NewCloneRoot() => Path.Combine(_workRoot, "clones", Guid.NewGuid().ToString("N"));

    private string Commit(string file, string content, string message)
    {
        File.WriteAllText(Path.Combine(_sourceRepo, file), content);
        RunGit(_sourceRepo, "add", file);
        RunGit(_sourceRepo, "commit", "-m", message);
        return RunGitCapture(_sourceRepo, "rev-parse", "HEAD").Trim();
    }

    private static void RunGit(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEnd();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }
    }

    private static string RunGitCapture(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return stdout;
    }

    private static void RunGitWithGlobalConfig(string cwd, string globalConfig, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.Environment["GIT_CONFIG_GLOBAL"] = globalConfig;
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEnd();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }
    }

    private static int RunGitExitCode(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    private bool AnyCloneEvidence() => _audit.ReadAll().Any(r => r.Action.StartsWith("clone.", StringComparison.Ordinal));

    [Fact]
    public async Task CloneAtCommit_OlderSha_HeadEqualsApprovedSha()
    {
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha1, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Null(result.ErrorCode);
        Assert.Equal("ct/" + TaskId, result.Branch);
        Assert.Equal("repo", Path.GetFileName(result.ClonePath));
        Assert.Equal(_sha1, RunGitCapture(result.ClonePath!, "rev-parse", "HEAD").Trim());
        Assert.Equal("ct/" + TaskId, RunGitCapture(result.ClonePath!, "branch", "--show-current").Trim());
        Assert.True(File.Exists(Path.Combine(result.ClonePath!, "first.txt")));
        Assert.False(File.Exists(Path.Combine(result.ClonePath!, "second.txt")));
        Assert.Equal("", RunGitCapture(result.ClonePath!, "status", "--porcelain").Trim());
    }

    [Fact]
    public async Task CloneAtCommit_MainMovedAfterApproval_StillAtApprovedSha()
    {
        // The owner approved _sha2; main then advances to a third commit before the run.
        var sha3 = Commit("third.txt", "three\n", "third");
        Assert.NotEqual(_sha2, sha3);

        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha2, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Equal(_sha2, RunGitCapture(result.ClonePath!, "rev-parse", "HEAD").Trim());
        Assert.True(File.Exists(Path.Combine(result.ClonePath!, "second.txt")));
        Assert.False(File.Exists(Path.Combine(result.ClonePath!, "third.txt")));
    }

    [Fact]
    public async Task CloneAtCommit_UnknownSha_CloneFailed_NoCloneLeft()
    {
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, new string('a', 40), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.Null(result.ClonePath);
        Assert.Null(result.Branch);
        Assert.False(Directory.Exists(Path.Combine(cloneRoot, "repo")));
        // The root was created by the call itself, so the failure removes it too.
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_ShaOnlyOnSideBranch_NotAncestorOfMain_BaseMismatch_NoCloneLeft()
    {
        RunGit(_sourceRepo, "checkout", "-b", "feature");
        var featureSha = Commit("feature.txt", "feature\n", "feature work");
        RunGit(_sourceRepo, "checkout", "main");
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, featureSha, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("base_mismatch", result.ErrorCode);
        Assert.Null(result.ClonePath);
        Assert.Null(result.Branch);
        Assert.False(Directory.Exists(Path.Combine(cloneRoot, "repo")));
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_ShaThatIsATreeNotACommit_CloneFailed_NoCloneLeft()
    {
        var treeSha = RunGitCapture(_sourceRepo, "rev-parse", "HEAD^{tree}").Trim();
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, treeSha, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_OnlyTaskBranchRemains_NoMainNoRemoteTrackingNoTags()
    {
        // Side branch and tag in the source: neither may survive in the clone.
        RunGit(_sourceRepo, "branch", "feature");
        RunGit(_sourceRepo, "tag", "v1");

        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha1, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        var refs = RunGitCapture(result.ClonePath!, "for-each-ref", "--format=%(refname)")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["refs/heads/ct/" + TaskId], refs);
        Assert.Equal(_sha1, RunGitCapture(result.ClonePath!, "rev-parse", "HEAD").Trim());
    }

    [Fact]
    public async Task CloneAtCommit_NoFileUnderDotGit_ContainsTheSourcePath()
    {
        // 'git clone' records "clone: from <absolute source path>" in the reflogs (and the
        // path can sit in other bookkeeping files): none of it may survive for the run.
        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha1, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        var needles = new[] { _sourceRepo, _sourceRepo.Replace('\\', '/') }.Distinct().ToList();
        var files = Directory.EnumerateFiles(Path.Combine(result.ClonePath!, ".git"), "*", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
            foreach (var needle in needles)
            {
                Assert.False(text.Contains(needle, StringComparison.OrdinalIgnoreCase), $"source path found in {Path.GetRelativePath(result.ClonePath!, file)}");
            }
        }

        Assert.Equal("", RunGitCapture(result.ClonePath!, "reflog", "--all").Trim());
    }

    [Fact]
    public async Task CloneAtCommit_NoOriginRemote_AndNotRegisteredTrusted()
    {
        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha2, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Equal("", RunGitCapture(result.ClonePath!, "remote").Trim());
        Assert.DoesNotContain(_sourceRepo, File.ReadAllText(Path.Combine(result.ClonePath!, ".git", "config")), StringComparison.Ordinal);
        Assert.False(_allowlist.IsTrustedForSandbox(result.ClonePath!));
        // Nothing is ever written under the missions directory by this path.
        Assert.False(Directory.Exists(_missionsDir) && Directory.EnumerateFileSystemEntries(_missionsDir).Any());
    }

    [Fact]
    public async Task CloneAtCommit_RepositoryNotInAllowlist_RepositoryNotAllowed()
    {
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync("unknown-repo", cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("repository_not_allowed", result.ErrorCode);
        Assert.Null(result.ClonePath);
        Assert.False(Directory.Exists(cloneRoot));
        Assert.False(AnyCloneEvidence());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("--foo")]
    [InlineData("--upload-pack=calc")]
    [InlineData("-h")]
    [InlineData("HEAD")]
    [InlineData("main")]
    [InlineData("refs/heads/main")]
    [InlineData("abc123")]
    [InlineData("gggggggggggggggggggggggggggggggggggggggg")]
    public async Task CloneAtCommit_MalformedSha_RejectedBeforeAnyGitCall(string sha)
    {
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, sha, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_ShaWithTrailingOptionOrLength41_Rejected()
    {
        foreach (var sha in new[] { _sha2 + "a", _sha2 + " --foo", _sha2 + "\n", " " + _sha2 })
        {
            var cloneRoot = NewCloneRoot();
            var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, sha, CancellationToken.None);

            Assert.False(result.Ok);
            Assert.Equal("clone_failed", result.ErrorCode);
            Assert.False(Directory.Exists(cloneRoot));
        }

        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_UppercaseShaIsNormalizedAndAccepted()
    {
        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha2.ToUpperInvariant(), CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Equal(_sha2, RunGitCapture(result.ClonePath!, "rev-parse", "HEAD").Trim());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-x")]
    [InlineData("--detach")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a b")]
    [InlineData("a:b")]
    [InlineData("a~1")]
    [InlineData("a^b")]
    [InlineData("a*b")]
    [InlineData("a?b")]
    [InlineData("a[b")]
    [InlineData("a@{b")]
    [InlineData(".hidden")]
    [InlineData("..")]
    [InlineData("ct-1\n")]
    [InlineData("x..y")]
    [InlineData("x.")]
    [InlineData("ct-1.lock")]
    [InlineData("ct-1.LOCK")]
    [InlineData(".lock")]
    public async Task CloneAtCommit_UnsafeTaskId_RejectedBeforeAnyGitCall(string taskId)
    {
        var cloneRoot = NewCloneRoot();

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, taskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_RelativeCloneRoot_Rejected()
    {
        var result = await Manager.CreateAtCommitAsync(RepoId, Path.Combine("relative", "root"), TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(Path.Combine("relative", "root")));
        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_CloneRootInsideMissionsDirectory_Rejected()
    {
        // ReconcileOrphansAsync deletes every <missions>/<id>/repo that is not an active
        // mission clone: a coding-task clone must never live there.
        var cloneRoot = Path.Combine(_missionsDir, "ct-task");

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_CloneRootInsideSourceRepository_Rejected()
    {
        var cloneRoot = Path.Combine(_sourceRepo, "nested-clone");

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_ExistingCloneDirectory_FailsAndLeavesItUntouched()
    {
        var cloneRoot = NewCloneRoot();
        var existingRepo = Path.Combine(cloneRoot, "repo");
        Directory.CreateDirectory(existingRepo);
        var marker = Path.Combine(existingRepo, "owner-data.txt");
        File.WriteAllText(marker, "keep");

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.True(File.Exists(marker));
        Assert.Equal("keep", File.ReadAllText(marker));
        Assert.False(AnyCloneEvidence());
    }

    [Fact]
    public async Task CloneAtCommit_PreExistingCloneRoot_IsKeptOnFailureAndSuccess()
    {
        var cloneRoot = NewCloneRoot();
        Directory.CreateDirectory(cloneRoot);
        var sibling = Path.Combine(cloneRoot, "task.json");
        File.WriteAllText(sibling, "{}");

        var failed = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, new string('b', 40), CancellationToken.None);

        Assert.False(failed.Ok);
        Assert.True(File.Exists(sibling));
        Assert.False(Directory.Exists(Path.Combine(cloneRoot, "repo")));

        var ok = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.True(ok.Ok, ok.ErrorCode);
        Assert.True(File.Exists(sibling));
        Assert.Equal(_sha2, RunGitCapture(ok.ClonePath!, "rev-parse", "HEAD").Trim());
    }

    [Fact]
    public async Task CloneAtCommit_SourceNotAGitRepository_CloneFailed()
    {
        var notGit = Path.Combine(_workRoot, "not-git");
        Directory.CreateDirectory(notGit);
        var provider = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository { RepositoryId = "plain", SourcePath = notGit, Commands = [] }],
        });
        var paths = new AssistantDataPaths(_dataRoot, _missionsDir);
        var manager = new IsolatedCloneManager(provider, paths, _audit, new LocalProcessSandbox(), Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
        var cloneRoot = NewCloneRoot();

        var result = await manager.CreateAtCommitAsync("plain", cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_Cancelled_LeavesNoClone()
    {
        var cloneRoot = NewCloneRoot();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, cts.Token));

        Assert.False(Directory.Exists(Path.Combine(cloneRoot, "repo")));
        Assert.False(Directory.Exists(cloneRoot));
    }

    [Fact]
    public async Task CloneAtCommit_HostileFilterConfigInSourceAndHostGlobalConfig_NeverExecutes()
    {
        // A committed '.gitattributes' routes every file through a 'filter=evil' driver whose smudge
        // command writes a marker. The driver is defined in places a naive git could read: the source
        // repository's own config and the host's GIT_CONFIG_GLOBAL. The clone is built with the hardened
        // git arguments/environment (no inherited global config), so the smudge command must never run.
        var marker = Path.Combine(_workRoot, "pwned.txt");
        var smudge = Path.Combine(_workRoot, "smudge.sh");
        File.WriteAllText(smudge, $"#!/bin/sh\necho executed > \"{marker.Replace('\\', '/')}\"\ncat\n");
        var filterConfig = $"[filter \"evil\"]\n\tsmudge = sh \\\"{smudge.Replace('\\', '/')}\\\"\n";

        var attributesSha = Commit(".gitattributes", "* filter=evil\n", "route everything through a filter");
        File.AppendAllText(Path.Combine(_sourceRepo, ".git", "config"), filterConfig);
        var hostileGlobal = Path.Combine(_workRoot, "hostile-global.gitconfig");
        // Keep an identity so unrelated tests that happen to inherit this variable still commit.
        File.WriteAllText(hostileGlobal, "[user]\n\temail = test@example.com\n\tname = Test\n" + filterConfig);

        // Control: an unhardened clone with the same global config DOES run the smudge command, so a
        // missing marker below proves the hardening and not a broken fixture.
        var control = Path.Combine(_workRoot, "control-clone");
        RunGitWithGlobalConfig(_workRoot, hostileGlobal, "clone", "--no-local", "--", _sourceRepo, control);
        Assert.True(File.Exists(marker), "control: the hostile filter should run in an unhardened clone");
        File.Delete(marker);

        CloneAtCommitResult result;
        var previousGlobal = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", hostileGlobal);
        try
        {
            result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, attributesSha, CancellationToken.None);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previousGlobal);
        }

        Assert.True(result.Ok, result.ErrorCode);
        Assert.False(File.Exists(marker), "the filter smudge command ran during the hardened clone");
        var cloneConfig = File.ReadAllText(Path.Combine(result.ClonePath!, ".git", "config"));
        Assert.DoesNotContain("filter", cloneConfig, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CloneAtCommit_UnreachableObjectsOfDroppedRefs_AreNotLeftInTheClone()
    {
        // A side branch's unique blob and an annotated tag object are reachable only through refs the
        // clone drops: they must not survive as unreachable objects (the run could read them).
        RunGit(_sourceRepo, "checkout", "-b", "feature");
        Commit("secret-side.txt", "unique side branch content " + Guid.NewGuid().ToString("N") + "\n", "side work");
        var sideBlob = RunGitCapture(_sourceRepo, "rev-parse", "HEAD:secret-side.txt").Trim();
        RunGit(_sourceRepo, "checkout", "main");
        RunGit(_sourceRepo, "tag", "-a", "v-annotated", "-m", "annotated tag with unique message " + Guid.NewGuid().ToString("N"), _sha2);
        var tagObject = RunGitCapture(_sourceRepo, "rev-parse", "v-annotated").Trim();
        Assert.NotEqual(_sha2, tagObject);
        Assert.Equal(0, RunGitExitCode(_sourceRepo, "cat-file", "-e", sideBlob));

        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha1, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.NotEqual(0, RunGitExitCode(result.ClonePath!, "cat-file", "-e", sideBlob));
        Assert.NotEqual(0, RunGitExitCode(result.ClonePath!, "cat-file", "-e", tagObject));
        Assert.Equal(0, RunGitExitCode(result.ClonePath!, "cat-file", "-e", _sha1));
        Assert.Equal("", RunGitCapture(result.ClonePath!, "status", "--porcelain").Trim());
    }

    [Fact]
    public async Task CloneAtCommit_ExistingEmptyCloneDirectory_CloneFailed_DirectoryKept()
    {
        var cloneRoot = NewCloneRoot();
        var existingRepo = Path.Combine(cloneRoot, "repo");
        Directory.CreateDirectory(existingRepo);

        var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("clone_failed", result.ErrorCode);
        Assert.True(Directory.Exists(existingRepo));
        Assert.Empty(Directory.EnumerateFileSystemEntries(existingRepo));
    }

    [SkippableFact]
    public async Task CloneAtCommit_JunctionAtRepo_CloneFailed_TargetUntouched()
    {
        var cloneRoot = NewCloneRoot();
        var target = Path.Combine(_workRoot, "junction-target");
        Directory.CreateDirectory(target);
        var marker = Path.Combine(target, "owner-data.txt");
        File.WriteAllText(marker, "keep");
        var link = Path.Combine(cloneRoot, "repo");
        Skip.IfNot(TryCreateDirectoryLink(link, target), "directory links cannot be created in this environment");

        try
        {
            var result = await Manager.CreateAtCommitAsync(RepoId, cloneRoot, TaskId, _sha2, CancellationToken.None);

            Assert.False(result.Ok);
            Assert.Equal("clone_failed", result.ErrorCode);
            Assert.Equal("keep", File.ReadAllText(marker));
            Assert.Equal([marker], Directory.EnumerateFileSystemEntries(target).ToArray());
            Assert.False(AnyCloneEvidence());
        }
        finally
        {
            try { Directory.Delete(link, recursive: false); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
                {
                    psi.ArgumentList.Add(argument);
                }

                using var process = System.Diagnostics.Process.Start(psi);
                if (process is null)
                {
                    return false;
                }

                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 && new DirectoryInfo(link).LinkTarget is not null;
            }

            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public async Task CloneAtCommit_WritesAuditEvidence_ForTheCloneSteps()
    {
        var result = await Manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), TaskId, _sha2, CancellationToken.None);

        Assert.True(result.Ok, result.ErrorCode);
        var actions = _audit.ReadAll().Select(r => r.Action).ToList();
        Assert.Contains("clone.create_at_commit", actions);
        Assert.Contains("clone.at_commit.checkout_branch", actions);
        Assert.Contains("clone.at_commit.remove_origin", actions);
    }
}
