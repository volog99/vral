using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017: a candidate that edits what it is graded by could grade itself. The path rules are a pure tripwire for the obvious
/// forms; the git listing is bounded and fails closed. (The real-git listing is in <see cref="IsolatedCloneAdoptedBranchTests"/>.)
/// </summary>
public sealed class ExperimentHarnessTests : IDisposable
{
    private const string BaseSha = ExperimentTestSupport.BaseSha;
    private const string CandidateSha = ExperimentTestSupport.CommitSha;

    private readonly string _tree = Path.Combine(Path.GetTempPath(), "rz-harness-" + Guid.NewGuid().ToString("N"));

    public ExperimentHarnessTests()
    {
        Directory.CreateDirectory(Path.Combine(_tree, ".git"));
    }

    private string DataRoot => Path.Combine(_tree, "data");

    public void Dispose() => TestDirectories.DeleteRecursive(_tree);

    // ------------------------------------------------------------------ the path rules

    [Theory]
    [InlineData("src/Ryzhuk.Assistant.Core/Benchmarks/CoreSafetyBenchmarks.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/Benchmarks/Deep/er/Thing.cs")]
    [InlineData("src/Benchmarks/Thing.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/SelfImprovement/ExperimentVerdict.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/selfimprovement/ExperimentVerdict.cs")]
    [InlineData("src\\Ryzhuk.Assistant.Core\\Benchmarks\\X.cs")]
    [InlineData("tests/Ryzhuk.Assistant.Tests/AnyTests.cs")]
    [InlineData("Tests/Ryzhuk.Assistant.Tests/AnyTests.cs")]
    [InlineData("tests/x.txt")]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Build.targets")]
    [InlineData("Directory.Build.rsp")]
    [InlineData("src/Directory.Build.props")]
    [InlineData("Directory.Packages.props")]
    [InlineData("src/Ryzhuk.Assistant.Core/Extra.props")]
    [InlineData("build/Custom.targets")]
    [InlineData("global.json")]
    [InlineData("sub/global.json")]
    [InlineData("NuGet.config")]
    [InlineData("nuget.config")]
    [InlineData("scripts/verify.ps1")]
    [InlineData("Scripts/Verify.ps1")]
    [InlineData("src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistConfig.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/Broker/CommandAllowlistProvider.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/CodingAgents/Tasks/CodingTaskChecks.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/Ryzhuk.Assistant.Core.csproj")]
    [InlineData("Some.CSPROJ")]
    [InlineData("tools/Tool.fsproj")]
    [InlineData("tools/Tool.vbproj")]
    [InlineData("build/Build.proj")]
    [InlineData("Ryzhuk Assistant.sln")]
    [InlineData("sub/Ryzhuk.SLNX")]
    [InlineData(".editorconfig")]
    [InlineData("src/.EditorConfig")]
    [InlineData("Analyzers.globalconfig")]
    [InlineData(".globalconfig")]
    [InlineData(".config/dotnet-tools.json")]
    [InlineData("sub/.CONFIG/Dotnet-Tools.json")]
    [InlineData(".gitattributes")]
    [InlineData("src/Ryzhuk.Assistant.Core/.GitAttributes")]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".github/CODEOWNERS")]
    public void A_harness_path_is_recognised(string path)
    {
        Assert.True(ExperimentHarnessPaths.IsHarnessPath(path), path);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/design.md")]
    [InlineData("src/Ryzhuk.Assistant.Core/Feature/Feature.cs")]
    [InlineData("src/Ryzhuk.Assistant.Api/Endpoints/OtherEndpoints.cs")]
    [InlineData("scripts/smoke-panel.ps1")]
    [InlineData("scripts/verify.ps1.md")]
    [InlineData("android/app/build.gradle")]
    [InlineData("Benchmarks/outside-src.md")]
    [InlineData("src/Ryzhuk.Assistant.Core/Benchmarks.cs")]
    [InlineData("src/Ryzhuk.Assistant.Core/SelfImprovementNotes.cs")]
    [InlineData("tests")]
    [InlineData("global.json.bak")]
    [InlineData("dotnet-tools.json")]
    [InlineData("docs/.config/notes.json")]
    [InlineData("Program.csproj.md")]
    [InlineData("src/Feature/csproj")]
    public void An_ordinary_path_is_not_a_harness_path(string path)
    {
        Assert.False(ExperimentHarnessPaths.IsHarnessPath(path), path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/x")]
    [InlineData("a/../b")]
    [InlineData("..")]
    public void A_path_git_never_prints_counts_as_harness_fail_closed(string? path)
    {
        Assert.True(ExperimentHarnessPaths.IsHarnessPath(path));
    }

    [Fact]
    public void Classify_distinguishes_unchanged_modified_and_unavailable()
    {
        Assert.Equal(ExperimentHarnessStates.Unavailable, ExperimentHarnessPaths.Classify(null));
        Assert.Equal(ExperimentHarnessStates.Unchanged, ExperimentHarnessPaths.Classify([]));
        Assert.Equal(ExperimentHarnessStates.Unchanged, ExperimentHarnessPaths.Classify(["README.md", "src/A/B.cs"]));
        Assert.Equal(ExperimentHarnessStates.Modified, ExperimentHarnessPaths.Classify(["README.md", "src/A/Benchmarks/B.cs"]));
    }

    // ------------------------------------------------------------------ the bounded git listing

    private static SafeProcessResult Ok(string stdout) => new(true, 0, stdout, "", TimeSpan.FromMilliseconds(1), null);

    [Fact]
    public async Task The_listing_is_one_hardened_diff_tree_between_the_two_commits_on_the_clone()
    {
        IReadOnlyList<string>? seen = null;
        string? seenDirectory = null;
        var diff = new GitExperimentHarnessDiff(DataRoot, (args, directory, _, _) =>
        {
            seen = args;
            seenDirectory = directory;
            return Task.FromResult(Ok("a.cs\0src/b.cs\0"));
        });

        var paths = await diff.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None);

        Assert.Equal(["a.cs", "src/b.cs"], paths);
        Assert.NotNull(seen);
        Assert.Equal(Path.GetFullPath(_tree), seenDirectory);
        Assert.Contains("--git-dir=" + Path.Combine(Path.GetFullPath(_tree), ".git"), seen);
        Assert.Contains("--work-tree=" + Path.GetFullPath(_tree), seen);
        Assert.Contains(seen, a => a.StartsWith("core.hooksPath=", StringComparison.Ordinal));
        Assert.Contains("protocol.allow=never", seen);
        var command = seen.ToList();
        var at = command.IndexOf("diff-tree");
        Assert.True(at >= 0);
        Assert.Equal(["diff-tree", "-r", "--name-only", "--no-renames", "-z", BaseSha, CandidateSha, "--"], command.Skip(at).Take(8));
    }

    [Theory]
    [InlineData("not-a-sha", CandidateSha)]
    [InlineData(BaseSha, "--output=x")]
    [InlineData(BaseSha, "FEDCBA9876543210FEDCBA9876543210FEDCBA98")]
    [InlineData(BaseSha, "")]
    public async Task A_commit_that_is_not_a_full_lowercase_sha_never_reaches_git(string baseSha, string candidate)
    {
        var ran = false;
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
        {
            ran = true;
            return Task.FromResult(Ok(""));
        });

        Assert.Null(await diff.ChangedPathsAsync(_tree, baseSha, candidate, CancellationToken.None));
        Assert.False(ran);
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("")]
    public async Task A_tree_that_is_not_a_clean_absolute_path_never_reaches_git(string tree)
    {
        var ran = false;
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
        {
            ran = true;
            return Task.FromResult(Ok(""));
        });

        Assert.Null(await diff.ChangedPathsAsync(tree, BaseSha, CandidateSha, CancellationToken.None));
        Assert.False(ran);
    }

    [Fact]
    public async Task A_tree_without_a_git_directory_never_reaches_git()
    {
        var plain = Path.Combine(_tree, "plain");
        Directory.CreateDirectory(plain);
        var ran = false;
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
        {
            ran = true;
            return Task.FromResult(Ok(""));
        });

        Assert.Null(await diff.ChangedPathsAsync(plain, BaseSha, CandidateSha, CancellationToken.None));
        Assert.False(ran);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(128)]
    public async Task A_git_failure_is_unavailable_never_an_empty_list(int exitCode)
    {
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
            Task.FromResult(new SafeProcessResult(true, exitCode, "a.cs\0", "fatal", TimeSpan.Zero, null)));

        Assert.Null(await diff.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None));
    }

    [Fact]
    public async Task A_git_that_did_not_start_or_timed_out_is_unavailable()
    {
        var notStarted = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
            Task.FromResult(new SafeProcessResult(false, null, "", "", TimeSpan.Zero, "not found")));
        var timedOut = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
            Task.FromResult(new SafeProcessResult(true, null, "a.cs\0", "", TimeSpan.Zero, "timeout")));

        Assert.Null(await notStarted.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None));
        Assert.Null(await timedOut.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None));
    }

    [Fact]
    public async Task An_output_at_the_size_limit_may_have_been_cut_and_is_unavailable()
    {
        var huge = string.Concat(Enumerable.Repeat("some/long/path/name.cs\0", (GitExperimentHarnessDiff.MaxOutputChars / 23) + 2));
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) => Task.FromResult(Ok(huge)));

        Assert.Null(await diff.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None));
    }

    [Fact]
    public async Task More_paths_than_the_limit_are_unavailable()
    {
        var many = string.Concat(Enumerable.Range(0, GitExperimentHarnessDiff.MaxPaths + 1).Select(i => $"f{i}\0"));
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) => Task.FromResult(Ok(many)));

        Assert.True(many.Length < GitExperimentHarnessDiff.MaxOutputChars);
        Assert.Null(await diff.ChangedPathsAsync(_tree, BaseSha, CandidateSha, CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_is_a_cancellation_not_an_unavailable_listing()
    {
        using var cts = new CancellationTokenSource();
        var diff = new GitExperimentHarnessDiff(DataRoot, (_, _, _, _) =>
        {
            cts.Cancel();
            return Task.FromResult(new SafeProcessResult(false, null, "", "", TimeSpan.Zero, "cancelled"));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => diff.ChangedPathsAsync(_tree, BaseSha, CandidateSha, cts.Token));
    }
}
