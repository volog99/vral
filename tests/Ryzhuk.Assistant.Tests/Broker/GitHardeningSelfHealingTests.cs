using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// The empty hooks directory lives under the data root of the host that launches git (STAB5-a2: never process-wide) while tests
/// delete their data roots on dispose: a later git call must re-create it instead of depending on a deleted directory, and must
/// fail closed when it cannot.
/// </summary>
public sealed class GitHardeningSelfHealingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rzt-githard-" + Guid.NewGuid());

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Hooks_directory_deleted_between_creation_and_verification_is_healed_and_stays_empty()
    {
        var dir = GitHardening.EnsureEmptyHooksDirectory(_root, afterCreate: () => Directory.Delete(_root, recursive: true));

        Assert.Equal(Path.Combine(_root, "git-hardening", "empty-hooks"), dir);
        Assert.True(Directory.Exists(dir));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public void Planted_hook_files_are_removed_never_left_for_git_to_run()
    {
        var dir = GitHardening.EnsureEmptyHooksDirectory(_root);
        File.WriteAllText(Path.Combine(dir, "pre-commit"), "#!/bin/sh\nexit 0\n");
        Directory.CreateDirectory(Path.Combine(dir, "nested"));

        Assert.Empty(Directory.EnumerateFileSystemEntries(GitHardening.EnsureEmptyHooksDirectory(_root)));
    }

    [Fact]
    public void Hooks_directory_that_cannot_be_created_fails_closed()
    {
        Directory.CreateDirectory(Path.Combine(_root, "git-hardening"));
        File.WriteAllText(Path.Combine(_root, "git-hardening", "empty-hooks"), "not a directory");

        Assert.ThrowsAny<IOException>(() => GitHardening.EnsureEmptyHooksDirectory(_root));
    }

    [Fact]
    public void Env_overrides_and_dash_c_options_come_from_the_same_list()
    {
        // SECFIX1 F5: one source of truth for the keys that make git run a program.
        var overrides = GitHardening.ExecutionConfigOverrides(_root);
        var environment = GitHardening.ExtraEnvironment(_root);
        var hardened = GitHardening.HardenArgs(_root, ["status"]);

        Assert.Equal(overrides.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), environment["GIT_CONFIG_COUNT"]);
        for (var i = 0; i < overrides.Count; i++)
        {
            Assert.Equal(overrides[i].Key, environment[$"GIT_CONFIG_KEY_{i}"]);
            Assert.Equal(overrides[i].Value, environment[$"GIT_CONFIG_VALUE_{i}"]);
            Assert.Contains($"{overrides[i].Key}={overrides[i].Value}", hardened);
        }

        foreach (var key in new[] { "core.fsmonitor", "core.hooksPath", "diff.external", "core.sshCommand", "core.pager", "core.editor" })
        {
            Assert.Contains(overrides, o => o.Key == key);
        }

        Assert.Equal("1", environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.True(File.Exists(environment["GIT_CONFIG_GLOBAL"]));
        Assert.Equal(0, new FileInfo(environment["GIT_CONFIG_GLOBAL"]).Length);
        Assert.Equal("0", environment["GIT_OPTIONAL_LOCKS"]);
    }

    [Fact]
    public void TwoDataRoots_InOneProcess_EachUseTheirOwn()
    {
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        _ = new AssistantDataPaths(rootA);
        _ = new AssistantDataPaths(rootB);

        var envA = GitHardening.ExtraEnvironment(rootA);
        var envB = GitHardening.ExtraEnvironment(rootB);

        Assert.StartsWith(rootA + Path.DirectorySeparatorChar, envA["GIT_CONFIG_GLOBAL"], StringComparison.Ordinal);
        Assert.StartsWith(rootB + Path.DirectorySeparatorChar, envB["GIT_CONFIG_GLOBAL"], StringComparison.Ordinal);
        foreach (var root in new[] { rootA, rootB })
        {
            var hooksPath = GitHardening.HardenArgs(root, ["status"]).First(a => a.StartsWith("core.hooksPath=", StringComparison.Ordinal));
            Assert.StartsWith("core.hooksPath=" + Path.Combine(root, "git-hardening") + Path.DirectorySeparatorChar, hooksPath, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyDataRoot_IsRefused(string? dataRoot)
    {
        // Fail closed: no fallback folder (the old default was %TEMP%) and no relative folder in the working directory.
        // A machine where the old code already created one keeps it, so compare the state before and after the calls.
        var tempFolder = Path.Combine(Path.GetTempPath(), "git-hardening");
        var cwdFolder = Path.GetFullPath("git-hardening");
        var tempBefore = SnapshotFolder(tempFolder);
        var cwdBefore = SnapshotFolder(cwdFolder);

        Assert.ThrowsAny<ArgumentException>(() => GitHardening.HardenArgs(dataRoot!, ["status"]));
        Assert.ThrowsAny<ArgumentException>(() => GitHardening.ExtraEnvironment(dataRoot!));
        Assert.ThrowsAny<ArgumentException>(() => GitHardening.ConfigOverrideEnvironment(dataRoot!));
        Assert.ThrowsAny<ArgumentException>(() => GitHardening.ExecutionConfigOverrides(dataRoot!));
        Assert.ThrowsAny<ArgumentException>(() => GitHardening.EnsureEmptyHooksDirectory(dataRoot!));

        var tempAfter = SnapshotFolder(tempFolder);
        var cwdAfter = SnapshotFolder(cwdFolder);
        Assert.True(tempBefore == tempAfter, $"temp fallback folder changed: before=[{tempBefore}] after=[{tempAfter}]");
        Assert.True(cwdBefore == cwdAfter, $"working-directory folder changed: before=[{cwdBefore}] after=[{cwdAfter}]");
    }

    private static string SnapshotFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return "absent";
        }

        var entries = Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)
            .Select(e => Path.GetRelativePath(path, e) + "@" + File.GetLastWriteTimeUtc(e).Ticks)
            .Order(StringComparer.Ordinal);
        return "present@" + Directory.GetLastWriteTimeUtc(path).Ticks + ":" + string.Join("|", entries);
    }

    [Fact]
    public async Task TwoHosts_GitEnvironment_UsesOwnDataRoot()
    {
        var worktree = Path.Combine(_root, "wt");
        Directory.CreateDirectory(worktree);
        var rootA = Path.Combine(_root, "a");
        var rootB = Path.Combine(_root, "b");
        var sandboxA = new RecordingSandbox();
        var sandboxB = new RecordingSandbox();
        var brokerA = BuildBroker(rootA, worktree, sandboxA);
        var brokerB = BuildBroker(rootB, worktree, sandboxB);

        await brokerA.ExecuteAsync(GitStatus(worktree), CancellationToken.None);
        await brokerB.ExecuteAsync(GitStatus(worktree), CancellationToken.None);

        Assert.StartsWith(rootA + Path.DirectorySeparatorChar, sandboxA.Last!.Environment["GIT_CONFIG_GLOBAL"], StringComparison.Ordinal);
        Assert.StartsWith(rootB + Path.DirectorySeparatorChar, sandboxB.Last!.Environment["GIT_CONFIG_GLOBAL"], StringComparison.Ordinal);
        Assert.Contains(Path.Combine(rootB, "git-hardening"), sandboxB.Last.Environment["GIT_CONFIG_VALUE_1"], StringComparison.Ordinal);
    }

    private static CommandBroker BuildBroker(string dataRoot, string worktree, IExecutionSandbox sandbox)
    {
        var provider = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository
            {
                RepositoryId = "test-repo",
                ContainerImage = "node@sha256:4444444444444444444444444444444444444444444444444444444444444444",
                Commands = [new CommandAllowlistEntry { Program = "git", Args = ["status"], Sandbox = "container" }],
            }],
        });
        provider.RegisterTrustedClone(worktree);
        var redactor = SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));
        var paths = new AssistantDataPaths(dataRoot);
        return new CommandBroker(provider, redactor, new AuditLedger(paths), paths, sandbox);
    }

    private static CommandExecutionRequest GitStatus(string worktree) => new()
    {
        RepositoryId = "test-repo",
        WorktreePath = worktree,
        Program = "git",
        Arguments = ["status"],
    };

    private sealed class RecordingSandbox : IExecutionSandbox
    {
        public SandboxExecutionRequest? Last { get; private set; }

        public Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct)
        {
            Last = request;
            return Task.FromResult(new SandboxExecutionResult(true, 0, "ok", "", TimeSpan.FromSeconds(1), null, ["run"]));
        }
    }
}
