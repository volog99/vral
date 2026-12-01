using System.Diagnostics;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c Task 8 (spec §3.6 steps 3-5, §4.5, §8 #14/#15): the patch is built by a host-created bare <c>trusted.git</c>
/// whose config is verified byte for byte before every command. The clone's own <c>.git</c> (config, filters, hooks) must
/// have no effect. Temp repositories only; raw git below is test scaffolding, never the code under test.
/// </summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskTrustedGitTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rzt-tg-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;
    private readonly string _taskRoot;
    private readonly string _workTree;
    private readonly string _outside;
    private readonly string _baseSha;
    private readonly string _firstSha;

    private string DataRoot => Path.Combine(_root, "data");

    public CodingTaskTrustedGitTests()
    {
        _source = Path.Combine(_root, "src");
        _taskRoot = Path.Combine(_root, "task");
        _workTree = Path.Combine(_root, "clone");
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(_source);
        Directory.CreateDirectory(_taskRoot);
        Directory.CreateDirectory(_workTree);
        Directory.CreateDirectory(_outside);

        RunGit(_source, "init", "-b", "main");
        RunGit(_source, "config", "user.email", "test@example.com");
        RunGit(_source, "config", "user.name", "Test");
        RunGit(_source, "config", "commit.gpgsign", "false");
        RunGit(_source, "config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(_source, "keep.txt"), "keep\n");
        RunGit(_source, "add", "keep.txt");
        RunGit(_source, "commit", "-m", "first");
        _firstSha = RunGit(_source, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(_source, "edit.txt"), "one\n");
        File.WriteAllText(Path.Combine(_source, "gone.txt"), "bye\n");
        RunGit(_source, "add", "edit.txt", "gone.txt");
        RunGit(_source, "commit", "-m", "second");
        _baseSha = RunGit(_source, "rev-parse", "HEAD").Trim();

        WriteBaseFiles(_workTree);
    }

    public void Dispose()
    {
        SafeTreeDeleter.TryDelete(_root);
        TestDirectories.DeleteRecursive(_root);
    }

    private CodingTaskTrustedGit Create(string? baseSha = null) => new(DataRoot, _taskRoot, _source, baseSha ?? _baseSha);

    private async Task<CodingTaskTrustedGit> CreateInitializedAsync()
    {
        var git = Create();
        Assert.Null(await git.InitAsync(CancellationToken.None));
        return git;
    }

    private static void WriteBaseFiles(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "keep.txt"), "keep\n");
        File.WriteAllText(Path.Combine(dir, "edit.txt"), "one\n");
        File.WriteAllText(Path.Combine(dir, "gone.txt"), "bye\n");
    }

    // ---- Init ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Init_CreatesBareRepoWithHostWrittenConfig()
    {
        var git = Create();

        var error = await git.InitAsync(CancellationToken.None);

        Assert.Null(error);
        Assert.True(git.IntegrityOk());
        Assert.Equal(CodingTaskTrustedGit.BuildExpectedConfig(git.GitDir), File.ReadAllBytes(Path.Combine(git.GitDir, "config")));
        Assert.False(Directory.Exists(Path.Combine(_taskRoot, ".git")));
    }

    [Fact]
    public async Task Init_NonTipBaseCommit_IsFetchedBySha()
    {
        var git = Create(_firstSha);

        Assert.Null(await git.InitAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Init_UnknownSha_Fails_AndLeavesNothingBehind()
    {
        var git = Create(new string('a', 40));

        var error = await git.InitAsync(CancellationToken.None);

        Assert.Equal("trusted_git_failed", error);
        Assert.False(Path.Exists(git.GitDir));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-abcdef0123456789012345678901234567890123")]
    [InlineData("ABCDEF0123456789012345678901234567890123")]
    [InlineData("--upload-pack=calc00000000000000000000000000000")]
    public async Task Init_InvalidSha_Fails_BeforeAnyGit(string sha)
    {
        var git = Create(sha);

        Assert.Equal("trusted_git_failed", await git.InitAsync(CancellationToken.None));
        Assert.Empty(Directory.GetFileSystemEntries(_taskRoot));
    }

    [Fact]
    public async Task Init_ShaWithTrailingNewline_Fails()
    {
        // '$' would accept a trailing '\n'; the validator must use \z.
        var git = Create(_baseSha + "\n");

        Assert.Equal("trusted_git_failed", await git.InitAsync(CancellationToken.None));
        Assert.Empty(Directory.GetFileSystemEntries(_taskRoot));
    }

    [Theory]
    [InlineData("relative/task")]
    [InlineData("-dash")]
    public async Task Init_RelativeTaskRoot_Fails(string taskRoot)
    {
        var git = new CodingTaskTrustedGit(DataRoot, taskRoot, _source, _baseSha);

        Assert.Equal("trusted_git_failed", await git.InitAsync(CancellationToken.None));
        Assert.Equal("", git.GitDir);
        Assert.False(git.Delete());
    }

    [Fact]
    public async Task Init_SourceRepositoryMissing_Fails_WithoutLeakingThePath()
    {
        var missing = Path.Combine(_root, "no-such-repo");
        var git = new CodingTaskTrustedGit(DataRoot, _taskRoot, missing, _baseSha);

        var error = await git.InitAsync(CancellationToken.None);

        Assert.Equal("trusted_git_failed", error);
        Assert.DoesNotContain(missing, error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(_taskRoot));
    }

    [Fact]
    public async Task Init_GitDirAlreadyExists_Fails_AndIsNotTouched()
    {
        var existing = Path.Combine(_taskRoot, "trusted.git");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "sentinel"), "mine");

        var error = await Create().InitAsync(CancellationToken.None);

        Assert.Equal("trusted_git_failed", error);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(existing, "sentinel")));
    }

    [Fact]
    public async Task Init_Cancelled_Throws_AndCreatesNothing()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().InitAsync(cts.Token));

        Assert.Empty(Directory.GetFileSystemEntries(_taskRoot));
    }

    // ---- BuildPatch ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task BuildPatch_ModifiedAddedDeleted_ProducesAnApplicablePatch()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "new\n");
        File.Delete(Path.Combine(_workTree, "gone.txt"));
        Directory.CreateDirectory(Path.Combine(_workTree, "sub", "deep"));
        File.WriteAllText(Path.Combine(_workTree, "sub", "deep", "n.cs"), "class N {}\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["added.txt", "edit.txt", "gone.txt", "sub/deep/n.cs"], result.Files);
        Assert.Equal(git.PatchPath, result.PatchPath);
        Assert.Matches(@"^[0-9a-f]{40}$", result.WriteTreeId);
        Assert.False(result.HasBinary);
        Assert.Equal(new FileInfo(git.PatchPath).Length, result.Bytes);
        var patch = File.ReadAllText(git.PatchPath);
        Assert.Contains("diff --git a/edit.txt b/edit.txt", patch, StringComparison.Ordinal);
        Assert.Contains("deleted file mode", patch, StringComparison.Ordinal);
        Assert.Contains("new file mode", patch, StringComparison.Ordinal);

        // The patch really applies to the base and reproduces the work tree.
        var applyDir = Path.Combine(_root, "apply");
        Directory.CreateDirectory(applyDir);
        WriteBaseFiles(applyDir);
        RunGit(applyDir, "-c", "core.autocrlf=false", "apply", git.PatchPath);
        Assert.Equal("one\ntwo\n", File.ReadAllText(Path.Combine(applyDir, "edit.txt")));
        Assert.Equal("new\n", File.ReadAllText(Path.Combine(applyDir, "added.txt")));
        Assert.False(File.Exists(Path.Combine(applyDir, "gone.txt")));
        Assert.Equal("class N {}\n", File.ReadAllText(Path.Combine(applyDir, "sub", "deep", "n.cs")));
    }

    [Fact]
    public async Task BuildPatch_RenameOutOfForbiddenFile_ListsBothSides_AndTheScopeFlagsTheOldPath()
    {
        var git = await CreateInitializedAsync();
        Directory.CreateDirectory(Path.Combine(_workTree, "docs"));
        File.Move(Path.Combine(_workTree, "edit.txt"), Path.Combine(_workTree, "docs", "edit.txt"));

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["docs/edit.txt", "edit.txt"], result.Files);
        var scope = CodingTaskPathScope.Create(["docs/**"], ["edit.txt"])!;
        var violations = scope.Check(result.Files);
        Assert.Equal([new CodingTaskPathScope.Violation("edit.txt", CodingTaskPathScope.PathForbidden)], violations);
    }

    [Fact]
    public async Task BuildPatch_DeleteOfForbiddenFile_IsListed_AndTheScopeFlagsIt()
    {
        var git = await CreateInitializedAsync();
        File.Delete(Path.Combine(_workTree, "gone.txt"));

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["gone.txt"], result.Files);
        var violations = CodingTaskPathScope.Create(null, ["gone.txt"])!.Check(result.Files);
        Assert.Equal([new CodingTaskPathScope.Violation("gone.txt", CodingTaskPathScope.PathForbidden)], violations);
    }

    [Fact]
    public async Task BuildPatch_NothingChanged_IsSuccessWithoutAPatchFile()
    {
        var git = await CreateInitializedAsync();

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Null(result.PatchPath);
        Assert.Empty(result.Files);
        Assert.Equal(0, result.Bytes);
        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task BuildPatch_BinaryFile_IsFlaggedAndApplies()
    {
        var git = await CreateInitializedAsync();
        var bytes = new byte[2048];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i % 251);
        }

        File.WriteAllBytes(Path.Combine(_workTree, "blob.bin"), bytes);

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.True(result.HasBinary);
        var applyDir = Path.Combine(_root, "apply");
        Directory.CreateDirectory(applyDir);
        WriteBaseFiles(applyDir);
        RunGit(applyDir, "-c", "core.autocrlf=false", "apply", git.PatchPath);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(applyDir, "blob.bin")));
    }

    [Fact]
    public async Task BuildPatch_TextMentioningBinaryMarker_IsNotBinary()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "notes.txt"), "GIT binary patch\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(result.HasBinary);
    }

    [Fact]
    public async Task BuildPatch_TooManyFiles_PatchTooLarge_NoFileLeft()
    {
        var git = await CreateInitializedAsync();
        for (var i = 0; i < 5; i++)
        {
            File.WriteAllText(Path.Combine(_workTree, $"n{i}.txt"), "x\n");
        }

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 4, CancellationToken.None);

        Assert.Equal("patch_too_large", result.ErrorCode);
        Assert.Null(result.PatchPath);
        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task BuildPatch_ExactlyMaxFiles_IsStillOk()
    {
        var git = await CreateInitializedAsync();
        for (var i = 0; i < 4; i++)
        {
            File.WriteAllText(Path.Combine(_workTree, $"n{i}.txt"), "x\n");
        }

        Assert.Null((await git.BuildPatchAsync(_workTree, 1_000_000, 4, CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task BuildPatch_TooManyBytes_PatchTooLarge_NoFileLeft()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "big.txt"), new string('z', 20_000) + "\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000, 100, CancellationToken.None);

        Assert.Equal("patch_too_large", result.ErrorCode);
        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task BuildPatch_ExistingPatchFile_Fails_AndIsNotDeleted()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(git.PatchPath, "not mine");
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Equal("trusted_git_failed", result.ErrorCode);
        Assert.Equal("not mine", File.ReadAllText(git.PatchPath));
    }

    [Theory]
    [InlineData(0L, 10)]
    [InlineData(-1L, 10)]
    [InlineData(1_000L, 0)]
    public async Task BuildPatch_InvalidLimits_Fail(long maxBytes, int maxFiles)
    {
        var git = await CreateInitializedAsync();

        var result = await git.BuildPatchAsync(_workTree, maxBytes, maxFiles, CancellationToken.None);

        Assert.Equal("trusted_git_failed", result.ErrorCode);
    }

    [Fact]
    public async Task BuildPatch_RelativeOrMissingWorkTree_Fails()
    {
        var git = await CreateInitializedAsync();

        Assert.Equal("trusted_git_failed", (await git.BuildPatchAsync("clone", 1_000, 10, CancellationToken.None)).ErrorCode);
        Assert.Equal("trusted_git_failed", (await git.BuildPatchAsync(Path.Combine(_root, "absent"), 1_000, 10, CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task BuildPatch_Cancelled_Throws_AndLeavesNoPatch()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => git.BuildPatchAsync(_workTree, 1_000_000, 100, cts.Token));

        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task BuildPatch_IsReproducible_SameTreeSameBytes()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "changed\n");

        var first = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);
        var firstBytes = File.ReadAllBytes(git.PatchPath);
        File.Delete(git.PatchPath);
        var second = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Equal(first.WriteTreeId, second.WriteTreeId);
        Assert.Equal(firstBytes, File.ReadAllBytes(git.PatchPath));
    }

    [Fact]
    public async Task BuildPatch_TrackedButIgnoredUnchangedFile_IsNotReportedAsDeleted()
    {
        // read-tree <base> first: an ignore rule in the clone must not turn base files into deletions.
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, ".gitignore"), "keep.txt\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal([".gitignore"], result.Files);
        Assert.Empty(result.IgnoredUntracked);
    }

    [Fact]
    public async Task BuildPatch_NewFilesHiddenByAGitignore_AreListedAsIgnoredNotPatched()
    {
        var git = await CreateInitializedAsync();
        Directory.CreateDirectory(Path.Combine(_workTree, "a"));
        File.WriteAllText(Path.Combine(_workTree, "a", ".gitignore"), "*\n");
        File.WriteAllText(Path.Combine(_workTree, "a", "new.txt"), "hidden\n");
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "visible\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["edit.txt"], result.Files);
        Assert.DoesNotContain("new.txt", File.ReadAllText(git.PatchPath), StringComparison.Ordinal);
        Assert.Contains("a/", result.IgnoredUntracked);
        Assert.False(result.IgnoredTruncated);
        Assert.Contains("ignored_files", SensitivePathClassifier.Classify(result.Files, File.ReadAllText(git.PatchPath), result.IgnoredUntracked));
    }

    [Fact]
    public async Task BuildPatch_OnlyIgnoredNewFiles_NoPatchButEvidenceIsReturned()
    {
        var git = await CreateInitializedAsync();
        Directory.CreateDirectory(Path.Combine(_workTree, "a"));
        File.WriteAllText(Path.Combine(_workTree, "a", ".gitignore"), "*\n");
        File.WriteAllText(Path.Combine(_workTree, "a", "new.txt"), "hidden\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Null(result.PatchPath);
        Assert.Empty(result.Files);
        Assert.Contains("a/", result.IgnoredUntracked);
    }

    [Fact]
    public async Task BuildPatch_IgnoredList_IsCappedAt200AndFlaggedTruncated()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, ".gitignore"), "*.log\n");
        for (var i = 0; i < 250; i++)
        {
            File.WriteAllText(Path.Combine(_workTree, $"f{i:D3}.log"), "x\n");
        }

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(200, result.IgnoredUntracked.Count);
        Assert.True(result.IgnoredTruncated);
        Assert.Equal(["f000.log", "f001.log"], result.IgnoredUntracked.Take(2));
    }

    [Fact]
    public async Task BuildPatch_NotableIgnoredEntryBeyondTheCap_IsStillFlagged()
    {
        // 250 individually listed bin/ files (bin/ also holds a non-ignored file, so git cannot collapse it) fill the cap;
        // the hidden directory z/ sorts after them and is cut from the list, yet it must still raise ignored_files.
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, ".gitignore"), "*.o\n");
        Directory.CreateDirectory(Path.Combine(_workTree, "bin"));
        File.WriteAllText(Path.Combine(_workTree, "bin", "keep.txt"), "k\n");
        for (var i = 0; i < 250; i++)
        {
            File.WriteAllText(Path.Combine(_workTree, "bin", $"f{i:D3}.o"), "x\n");
        }

        Directory.CreateDirectory(Path.Combine(_workTree, "z"));
        File.WriteAllText(Path.Combine(_workTree, "z", ".gitignore"), "*\n");
        File.WriteAllText(Path.Combine(_workTree, "z", "secret.txt"), "hidden\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(200, result.IgnoredUntracked.Count);
        Assert.True(result.IgnoredTruncated);
        Assert.All(result.IgnoredUntracked, entry => Assert.StartsWith("bin/", entry, StringComparison.Ordinal));
        Assert.True(result.IgnoredNotable);
        Assert.Contains("ignored_files", SensitivePathClassifier.Classify(result.Files, File.ReadAllText(git.PatchPath), result.IgnoredUntracked, result.IgnoredNotable, result.IgnoredTruncated));
    }

    [Fact]
    public async Task BuildPatch_OnlyBuildOutputIgnored_IsNotNotableNorTruncated()
    {
        var git = await CreateInitializedAsync();
        Directory.CreateDirectory(Path.Combine(_workTree, "bin"));
        File.WriteAllText(Path.Combine(_workTree, "bin", ".gitignore"), "*\n");
        File.WriteAllText(Path.Combine(_workTree, "bin", "x.dll"), "x\n");
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "visible\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(result.IgnoredNotable);
        Assert.False(result.IgnoredTruncated);
        Assert.DoesNotContain("ignored_files", SensitivePathClassifier.Classify(result.Files, File.ReadAllText(git.PatchPath), result.IgnoredUntracked, result.IgnoredNotable, result.IgnoredTruncated));
    }

    [Fact]
    public void ParseIgnored_FullRunnerBuffer_MeansHeadLost_TruncatedAndNotable()
    {
        // The runner keeps only the tail of an over-long output: the visible entries are all build output, yet the lost head is unknown.
        var entry = "bin/" + new string('x', 96) + "\0";
        var output = string.Concat(Enumerable.Repeat(entry, (SafeProcessRunner.DefaultMaxOutputChars / entry.Length) + 1));
        Assert.True(output.Length >= SafeProcessRunner.DefaultMaxOutputChars);

        var (entries, truncated, notable) = CodingTaskTrustedGit.ParseIgnored(output);

        Assert.True(truncated);
        Assert.True(notable);
        Assert.Equal(200, entries.Count);
    }

    [Fact]
    public async Task BuildPatch_NestedRepositoryStagedAsGitlink_GitlinkChanged_NoPatch()
    {
        // The scanner rejects a nested .git before this runs; this is the independent second line: a 160000 entry never ships.
        var git = await CreateInitializedAsync();
        var nested = Path.Combine(_workTree, "vendor");
        Directory.CreateDirectory(nested);
        RunGit(nested, "init", "-b", "main");
        RunGit(nested, "config", "user.email", "n@example.com");
        RunGit(nested, "config", "user.name", "N");
        RunGit(nested, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(nested, "n.txt"), "n\n");
        RunGit(nested, "add", "-A");
        RunGit(nested, "commit", "-m", "nested");
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "changed\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Equal("gitlink_changed", result.ErrorCode);
        Assert.Null(result.PatchPath);
        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task CloneDotGitNeverUsed_GarbageConfigAndHead_PatchStillBuilds()
    {
        var cloneGit = Path.Combine(_workTree, ".git");
        Directory.CreateDirectory(Path.Combine(cloneGit, "objects"));
        File.WriteAllText(Path.Combine(cloneGit, "config"), "[[[ this is not a git config \u0000\n\tcore.worktree = ../../../elsewhere\n[include]\n\tpath = /nonexistent\n");
        File.WriteAllText(Path.Combine(cloneGit, "HEAD"), "garbage\n");
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "changed\n");
        var git = await CreateInitializedAsync();

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["edit.txt"], result.Files);
    }

    [Fact]
    public async Task WriteTreeId_Returned_AndPromotionHashStable()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "edit.txt"), "changed\n");

        var first = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);
        var firstPatch = File.ReadAllBytes(git.PatchPath);
        File.Delete(git.PatchPath);
        var second = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);
        var secondPatch = File.ReadAllBytes(git.PatchPath);

        Assert.Matches(@"^[0-9a-f]{40}$", first.WriteTreeId);
        var hash1 = CodingTaskHashing.PromotionHash(firstPatch, first.WriteTreeId!, _baseSha);
        var hash2 = CodingTaskHashing.PromotionHash(secondPatch, second.WriteTreeId!, _baseSha);
        Assert.Equal(hash1, hash2);

        // A different tree id (or base) must give a different hash: the hash really binds them.
        Assert.NotEqual(hash1, CodingTaskHashing.PromotionHash(firstPatch, new string('1', 40), _baseSha));
        Assert.NotEqual(hash1, CodingTaskHashing.PromotionHash(firstPatch, first.WriteTreeId!, _firstSha));
    }

    // ---- The clone's .git has no effect ------------------------------------------------------------------------------

    [SkippableFact]
    public async Task HostileCloneGitConfig_IsNeverUsed_ControlProvesItWouldRun()
    {
        var canary = Path.Combine(_root, "canary-filter.txt").Replace('\\', '/');
        var controlCanary = Path.Combine(_root, "canary-control.txt").Replace('\\', '/');

        // A clone with its own (attacker-written) repository: a clean filter wired to every .txt file.
        RunGit(_workTree, "init", "-b", "main");
        File.WriteAllText(Path.Combine(_workTree, ".gitattributes"), "*.txt filter=evil\n");
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "payload\n");

        // Control: git trusting the clone's .git runs the filter, so the defence below is what stops it.
        RunGit(_workTree, "config", "filter.evil.clean", $"cat; echo ran > \"{controlCanary}\"");
        RunGit(_workTree, "add", "-A");
        Skip.IfNot(File.Exists(controlCanary), "This git/shell did not run a clean filter, so the control for this attack cannot be established here.");

        RunGit(_workTree, "reset");
        RunGit(_workTree, "config", "filter.evil.clean", $"cat; echo ran > \"{canary}\"");
        RunGit(_workTree, "config", "core.fsmonitor", $"echo ran > \"{canary}\"");
        RunGit(_workTree, "config", "diff.external", $"echo ran > \"{canary}\"");

        var git = await CreateInitializedAsync();
        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.False(File.Exists(canary), "the clone's filter/fsmonitor/diff.external must never run");
        Assert.Contains("added.txt", result.Files);
        Assert.DoesNotContain(result.Files, f => f.StartsWith(".git/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CloneReplaceRefsAndCommits_DoNotInfluenceTheBase()
    {
        // Claude committed in the clone and planted a replace ref: neither exists in trusted.git.
        RunGit(_workTree, "init", "-b", "main");
        RunGit(_workTree, "config", "user.email", "x@example.com");
        RunGit(_workTree, "config", "user.name", "X");
        RunGit(_workTree, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(_workTree, "evil.txt"), "e\n");
        RunGit(_workTree, "add", "-A");
        RunGit(_workTree, "commit", "-m", "claude commit");
        var evilCommit = RunGit(_workTree, "rev-parse", "HEAD").Trim();
        RunGit(_workTree, "update-ref", "refs/replace/" + _baseSha, evilCommit);

        var git = await CreateInitializedAsync();
        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Null(result.ErrorCode);
        Assert.Equal(["evil.txt"], result.Files);
    }

    // ---- Integrity ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task TamperedConfig_NoGitRuns_TrustedGitTampered()
    {
        var git = await CreateInitializedAsync();
        File.AppendAllText(Path.Combine(git.GitDir, "config"), "[filter \"evil\"]\n\tclean = echo hacked\n");
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Equal("trusted_git_tampered", result.ErrorCode);
        Assert.False(git.IntegrityOk());
        // read-tree creates the index: no index means git was never started.
        Assert.False(File.Exists(Path.Combine(git.GitDir, "index")));
        Assert.False(File.Exists(git.PatchPath));
    }

    [Fact]
    public async Task UntamperedConfig_Control_IndexIsCreated()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");

        await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(git.GitDir, "index")));
    }

    [Fact]
    public async Task ConfigWithTrailingByte_IsTampered()
    {
        var git = await CreateInitializedAsync();
        File.AppendAllText(Path.Combine(git.GitDir, "config"), "\n");

        Assert.False(git.IntegrityOk());
    }

    [Theory]
    [InlineData("commondir")]
    [InlineData("gitdir")]
    [InlineData("config.worktree")]
    [InlineData("objects/info/alternates")]
    [InlineData("objects/info/http-alternates")]
    [InlineData("info/attributes")]
    public async Task ForbiddenRedirectingFile_IsTampered(string relative)
    {
        var git = await CreateInitializedAsync();
        var path = Path.Combine(git.GitDir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Path.Combine(_outside, "x") + "\n");
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");

        var result = await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.Equal("trusted_git_tampered", result.ErrorCode);
        Assert.False(File.Exists(Path.Combine(git.GitDir, "index")));
    }

    [Fact]
    public async Task MissingConfig_IsTampered()
    {
        var git = await CreateInitializedAsync();
        File.Delete(Path.Combine(git.GitDir, "config"));

        Assert.False(git.IntegrityOk());
    }

    [SkippableFact]
    public async Task GitDirReplacedByLinkWithIdenticalConfig_IsTampered()
    {
        var git = await CreateInitializedAsync();
        SafeTreeDeleter.TryDelete(git.GitDir);
        File.WriteAllBytes(Path.Combine(_outside, "config"), CodingTaskTrustedGit.BuildExpectedConfig(git.GitDir));
        TryCreateDirectoryLink(git.GitDir, _outside);

        Assert.False(git.IntegrityOk());
    }

    // ---- Delete -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Delete_RemovesEverything_IncludingReadOnlyObjects()
    {
        var git = await CreateInitializedAsync();
        File.WriteAllText(Path.Combine(_workTree, "added.txt"), "x\n");
        await git.BuildPatchAsync(_workTree, 1_000_000, 100, CancellationToken.None);

        Assert.True(git.Delete());

        Assert.False(Directory.Exists(git.GitDir));
        Assert.True(File.Exists(git.PatchPath), "only trusted.git is removed, not the patch");
    }

    [Fact]
    public void Delete_WhenAbsent_IsIdempotent()
    {
        Assert.True(Create().Delete());
    }

    [SkippableFact]
    public async Task Delete_DoesNotFollowALinkPlantedInsideTrustedGit()
    {
        var git = await CreateInitializedAsync();
        var precious = Path.Combine(_outside, "precious.txt");
        File.WriteAllText(precious, "keep me");
        TryCreateDirectoryLink(Path.Combine(git.GitDir, "objects", "link"), _outside);

        Assert.True(git.Delete());

        Assert.False(Directory.Exists(git.GitDir));
        Assert.Equal("keep me", File.ReadAllText(precious));
    }

    [SkippableFact]
    public void Delete_WhenGitDirItselfIsALink_RemovesTheLinkOnly()
    {
        var git = Create();
        var precious = Path.Combine(_outside, "precious.txt");
        File.WriteAllText(precious, "keep me");
        TryCreateDirectoryLink(git.GitDir, _outside);

        Assert.True(git.Delete());

        Assert.False(Path.Exists(git.GitDir));
        Assert.Equal("keep me", File.ReadAllText(precious));
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------------

    private static void TryCreateDirectoryLink(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        if (OperatingSystem.IsWindows())
        {
            // A junction needs no privilege.
            var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(link);
            psi.ArgumentList.Add(target);
            using var process = Process.Start(psi)!;
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "mklink /J failed: " + output);
            return;
        }

        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "Creating a symbolic link is not permitted here: " + ex.GetType().Name);
        }
    }

    private static string RunGit(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr.Result}");
        }

        return stdout.Result;
    }
}
