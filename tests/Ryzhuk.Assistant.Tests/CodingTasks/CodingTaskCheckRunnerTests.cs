using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using TestDirectories = Ryzhuk.Assistant.Tests.TestDirectories;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-009: the check runner on its own, over a stub broker: which clones it accepts, that the clone is trusted for the sandbox
/// only while the checks run (whatever ends them), that the clone's <c>.git</c> (mounted into the container) is scanned before
/// it is trusted, and that a failing sandbox cleanup never costs the results.
/// </summary>
public sealed class CodingTaskCheckRunnerTests : IDisposable
{
    private const string Check = "unit-tests";
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-ckr-" + Guid.NewGuid().ToString("N"));
    private readonly CodingTaskPaths _paths;
    private readonly CommandAllowlistProvider _allowlist;
    private readonly StubBroker _broker = new();

    public CodingTaskCheckRunnerTests()
    {
        var data = Path.Combine(_root, "data");
        _paths = new CodingTaskPaths(new AssistantDataPaths(data, Path.Combine(data, "missions"), Path.Combine(_root, "work")));
        Directory.CreateDirectory(_paths.Root);
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        _allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories =
            [
                new CommandAllowlistRepository
                {
                    RepositoryId = "repo-1",
                    SourcePath = Path.Combine(_root, "src"),
                    ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                    Commands = [new CommandAllowlistEntry { Id = Check, Program = "dotnet", Args = ["test", "--no-build"], Sandbox = "container" }],
                },
            ],
        });
    }

    public void Dispose()
    {
        // Links are removed as links (their targets are not followed).
        SafeTreeDeleter.TryDelete(_root);
        TestDirectories.DeleteRecursive(_root);
    }

    private CodingTaskCheckRunner NewRunner(int maxGitScanEntries = CodingTaskCheckRunner.DefaultMaxGitScanEntries) =>
        new(_broker, _allowlist, _paths, CodingTaskRedactor.Default, maxGitScanEntries);

    private static CodingTaskRecord NewTask() =>
        CodingTaskRecord.CreatePending(
            CodingTaskIds.New(), "prompt", "repo-1", Sha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, "ap-1", DateTimeOffset.UtcNow,
            requiredChecks: [Check]);

    /// <summary>A clone directory with a minimal <c>.git</c>, at <paramref name="parent"/> (default: under the coding-task root).</summary>
    private string NewClone(string? parent = null)
    {
        var clone = Path.Combine(parent ?? _paths.TaskRoot(CodingTaskIds.New()), "clone");
        Directory.CreateDirectory(Path.Combine(clone, ".git", "objects"));
        File.WriteAllText(Path.Combine(clone, ".git", "HEAD"), "ref: refs/heads/main\n");
        return clone;
    }

    private static CommandExecutionResult Passed() => new()
    {
        Allowed = true,
        Success = true,
        ExitCode = 0,
        Duration = TimeSpan.FromMilliseconds(5),
        EvidenceLine = "ok",
        Started = true,
    };

    private static void CreateDirectoryLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            LinkTestHelpers.CreateJunction(link, target);
            return;
        }

        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Skip.If(true, "Creating a symbolic link is not possible in this environment: " + ex.GetType().Name);
        }
    }

    private void AssertRejectedWithoutRunning(CodingTaskCheckOutcome outcome, string clone)
    {
        Assert.False(outcome.SecurityIncident);
        Assert.Null(outcome.HardStopFinding);
        Assert.Equal([CodingTaskCheckStatuses.Denied], outcome.Results.Select(r => r.Status));
        Assert.Empty(_broker.Requests);
        Assert.False(_allowlist.IsTrustedForSandbox(clone));
    }

    // ---------------------------------------------------------------- which clones are accepted

    [Fact]
    public async Task CloneOutsideTheWorkRoot_IsRefused_NothingRuns_NeverTrusted()
    {
        var clone = NewClone(Path.Combine(_root, "elsewhere"));

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertRejectedWithoutRunning(outcome, clone);
    }

    [Fact]
    public async Task CloneEqualToTheWorkRootItself_IsRefused()
    {
        Directory.CreateDirectory(Path.Combine(_paths.Root, ".git"));

        var outcome = await NewRunner().RunAsync(NewTask(), _paths.Root, () => false, CancellationToken.None);

        AssertRejectedWithoutRunning(outcome, _paths.Root);
    }

    [SkippableFact]
    public async Task CloneThatIsItselfALink_IsRefused_NothingRuns_NeverTrusted()
    {
        var real = NewClone(Path.Combine(_root, "real"));
        var link = Path.Combine(_paths.TaskRoot(CodingTaskIds.New()), "clone");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        CreateDirectoryLink(link, real);

        var outcome = await NewRunner().RunAsync(NewTask(), link, () => false, CancellationToken.None);

        AssertRejectedWithoutRunning(outcome, link);
    }

    [SkippableFact]
    public async Task CloneBehindALinkedParent_IsRefused_NothingRuns_NeverTrusted()
    {
        var real = NewClone(Path.Combine(_root, "real-task"));
        var linkedTask = _paths.TaskRoot(CodingTaskIds.New());
        CreateDirectoryLink(linkedTask, Path.GetDirectoryName(real)!);
        var viaLink = Path.Combine(linkedTask, "clone");
        Assert.True(Directory.Exists(Path.Combine(viaLink, ".git")));

        var outcome = await NewRunner().RunAsync(NewTask(), viaLink, () => false, CancellationToken.None);

        AssertRejectedWithoutRunning(outcome, viaLink);
    }

    [Fact]
    public async Task CloneWithoutAGitDirectory_IsRefused()
    {
        var clone = Path.Combine(_paths.TaskRoot(CodingTaskIds.New()), "clone");
        Directory.CreateDirectory(clone);

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertRejectedWithoutRunning(outcome, clone);
    }

    // ---------------------------------------------------------------- the clone is trusted only while the checks run

    [Fact]
    public async Task NormalEnd_CloneIsTrustedDuringTheCheck_AndNoLongerAfterIt_AndReleased()
    {
        var clone = NewClone();
        var trustedDuringCheck = false;
        _broker.OnExecute = (_, _) =>
        {
            trustedDuringCheck = _allowlist.IsTrustedForSandbox(clone);
            return Task.FromResult(Passed());
        };

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        Assert.True(trustedDuringCheck);
        Assert.False(_allowlist.IsTrustedForSandbox(clone));
        Assert.Equal([CodingTaskCheckStatuses.Passed], outcome.Results.Select(r => r.Status));
        Assert.Equal(Check, Assert.Single(_broker.Requests).EntryId);
        Assert.Equal(clone, Assert.Single(_broker.Released));
    }

    [Fact]
    public async Task Cancel_CloneIsNoLongerTrusted_AndReleased()
    {
        var clone = NewClone();
        using var cts = new CancellationTokenSource();
        _broker.OnExecute = (_, ct) =>
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Passed());
        };

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, cts.Token);

        Assert.Equal([CodingTaskCheckStatuses.Cancelled], outcome.Results.Select(r => r.Status));
        Assert.False(_allowlist.IsTrustedForSandbox(clone));
        Assert.Equal(clone, Assert.Single(_broker.Released));
    }

    [Fact]
    public async Task BrokerThrows_ExceptionPropagates_CloneIsNoLongerTrusted_AndReleased()
    {
        var clone = NewClone();
        _broker.OnExecute = (_, _) => throw new InvalidOperationException("broker failed");

        await Assert.ThrowsAsync<InvalidOperationException>(() => NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None));

        Assert.False(_allowlist.IsTrustedForSandbox(clone));
        Assert.Equal(clone, Assert.Single(_broker.Released));
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task ReleaseThrows_ResultsAreKept_NothingEscapes_CloneIsNoLongerTrusted(Type exceptionType)
    {
        var clone = NewClone();
        _broker.OnExecute = (_, _) => Task.FromResult(Passed());
        _broker.OnRelease = _ => throw (Exception)Activator.CreateInstance(exceptionType, "release failed")!;

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        Assert.False(outcome.SecurityIncident);
        Assert.Equal([CodingTaskCheckStatuses.Passed], outcome.Results.Select(r => r.Status));
        Assert.False(_allowlist.IsTrustedForSandbox(clone));
        Assert.Single(_broker.Released);
    }

    // ---------------------------------------------------------------- the clone's .git is scanned before the clone is trusted

    [Fact]
    public async Task GitDirectoryOverTheScanLimit_HardStop_PathEscape_NothingRuns_NeverTrusted()
    {
        var clone = NewClone();
        File.WriteAllText(Path.Combine(clone, ".git", "objects", "a"), "x");
        File.WriteAllText(Path.Combine(clone, ".git", "objects", "b"), "x");

        var outcome = await NewRunner(maxGitScanEntries: 2).RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertGitHardStop(outcome, clone);
    }

    [SkippableFact]
    public async Task GitDirectoryHoldingAHardLink_HardStop_PathEscape_NothingRuns_NeverTrusted()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Hard-link detection uses GetFileInformationByHandle (Windows only).");
        var clone = NewClone();
        var outside = Path.Combine(_root, "outside.txt");
        File.WriteAllText(outside, "outside");
        Assert.True(LinkTestHelpers.CreateHardLink(Path.Combine(clone, ".git", "objects", "planted"), outside), "CreateHardLink failed");

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertGitHardStop(outcome, clone);
    }

    [SkippableFact]
    public async Task GitDirectoryHoldingALink_HardStop_PathEscape_NothingRuns_NeverTrusted()
    {
        var clone = NewClone();
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside");
        CreateDirectoryLink(Path.Combine(clone, ".git", "objects", "planted"), outside);

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertGitHardStop(outcome, clone);
        Assert.True(File.Exists(Path.Combine(outside, "secret.txt")), "The link target must be untouched.");
    }

    [SkippableFact]
    public async Task GitDirectoryThatIsItselfALink_HardStop_PathEscape_NothingRuns_NeverTrusted()
    {
        var clone = Path.Combine(_paths.TaskRoot(CodingTaskIds.New()), "clone");
        Directory.CreateDirectory(clone);
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside-git")).FullName;
        CreateDirectoryLink(Path.Combine(clone, ".git"), outside);

        var outcome = await NewRunner().RunAsync(NewTask(), clone, () => false, CancellationToken.None);

        AssertGitHardStop(outcome, clone);
    }

    private void AssertGitHardStop(CodingTaskCheckOutcome outcome, string clone)
    {
        Assert.True(outcome.SecurityIncident);
        Assert.Equal("path_escape", outcome.HardStopFinding);
        Assert.Equal([CodingTaskCheckStatuses.Denied], outcome.Results.Select(r => r.Status));
        Assert.Empty(_broker.Requests);
        Assert.Empty(_broker.Released);
        Assert.False(_allowlist.IsTrustedForSandbox(clone));
    }

    // ---------------------------------------------------------------- stub

    private sealed class StubBroker : ICommandBroker
    {
        private readonly object _gate = new();
        private readonly List<CommandExecutionRequest> _requests = [];
        private readonly List<string> _released = [];

        public Func<CommandExecutionRequest, CancellationToken, Task<CommandExecutionResult>> OnExecute { get; set; } =
            (_, _) => Task.FromResult(Passed());

        public Action<string>? OnRelease { get; set; }

        public IReadOnlyList<CommandExecutionRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        public IReadOnlyList<string> Released
        {
            get
            {
                lock (_gate)
                {
                    return [.. _released];
                }
            }
        }

        public Task<CommandExecutionResult> ExecuteAsync(CommandExecutionRequest request, CancellationToken ct)
        {
            lock (_gate)
            {
                _requests.Add(request);
            }

            return OnExecute(request, ct);
        }

        public bool TryResolveRepository(string realWorkingFolderPath, out string repositoryId)
        {
            repositoryId = "";
            return false;
        }

        public Task ReleaseAsync(string worktreePath, CancellationToken ct)
        {
            lock (_gate)
            {
                _released.Add(worktreePath);
            }

            OnRelease?.Invoke(worktreePath);
            return Task.CompletedTask;
        }
    }
}
