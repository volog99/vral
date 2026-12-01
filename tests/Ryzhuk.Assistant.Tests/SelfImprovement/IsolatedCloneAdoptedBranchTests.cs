using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;
using LocalProcessSandbox = Ryzhuk.Assistant.Tests.Broker.LocalProcessSandbox;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017 on a real temporary git repository: the <c>adoptedBranch</c> option of <see cref="IsolatedCloneManager.CreateAtCommitAsync"/>
/// (the candidate commit lives on a coding task's <c>rz/ct-...</c> branch, not in <c>main</c>), the production
/// <see cref="IsolatedExperimentCloneFactory"/> on top of it, and the changed-path listing of <see cref="GitExperimentHarnessDiff"/>.
/// No network and no container; everything lives under a temp root.
/// </summary>
[Trait("Category", "Slow")]
public sealed class IsolatedCloneAdoptedBranchTests : IDisposable
{
    private const string RepoId = "test-repo";
    private const string TaskBranch = "rz/ct-0123456789ab";
    private const string ExperimentId = "exp-0123456789ab";

    private readonly string _workRoot = Path.Combine(Path.GetTempPath(), "rzt-adopted-" + Guid.NewGuid().ToString("N"));
    private readonly string _sourceRepo;
    private readonly string _baseSha;
    private readonly string _mainSha;
    private readonly string _candidateSha;
    private readonly string _unrelatedSha;
    private readonly CodingTaskPaths _taskPaths;
    private readonly IsolatedCloneManager _manager;

    public IsolatedCloneAdoptedBranchTests()
    {
        _sourceRepo = Path.Combine(_workRoot, "src");
        Directory.CreateDirectory(_sourceRepo);
        RunGit("init", "-b", "main");
        RunGit("config", "user.email", "test@example.com");
        RunGit("config", "user.name", "Test");
        _baseSha = Commit("README.md", "base\n", "base");

        // The coding task's branch: one commit on top of the base, touching a test and a feature file.
        RunGit("checkout", "-b", TaskBranch);
        Commit("src/Feature/Feature.cs", "// candidate\n", "candidate 1");
        _candidateSha = Commit("tests/FeatureTests.cs", "// candidate test\n", "candidate 2");

        // A commit on a branch that is neither main nor the task branch.
        RunGit("checkout", "-b", "feature", _baseSha);
        _unrelatedSha = Commit("feature.txt", "feature\n", "unrelated");

        RunGit("checkout", "main");
        _mainSha = Commit("main-only.txt", "main\n", "main moved on");

        var dataRoot = Path.Combine(_workRoot, "data");
        var dataPaths = new AssistantDataPaths(dataRoot, Path.Combine(dataRoot, "missions"), Path.Combine(_workRoot, "work"));
        _taskPaths = new CodingTaskPaths(dataPaths);
        _manager = new IsolatedCloneManager(
            new CommandAllowlistProvider(new CommandAllowlistConfig
            {
                SchemaVersion = "1.1",
                Repositories =
                [
                    new CommandAllowlistRepository
                    {
                        RepositoryId = RepoId,
                        SourcePath = _sourceRepo,
                        ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                        Commands = [],
                    },
                ],
            }),
            dataPaths,
            new AuditLedger(dataPaths),
            new LocalProcessSandbox(),
            Ryzhuk.Assistant.Tests.Policy.TestPermissionChecks.Allow);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_workRoot);

    private string NewCloneRoot() => Path.Combine(_workRoot, "clones", Guid.NewGuid().ToString("N"));

    private string Commit(string file, string content, string message)
    {
        var path = Path.Combine(_sourceRepo, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        RunGit("add", file);
        RunGit("commit", "-m", message);
        return RunGit("rev-parse", "HEAD").Trim();
    }

    private string RunGit(params string[] args) => RunGitIn(_sourceRepo, args);

    private static string RunGitIn(string cwd, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdoutTask.Result;
    }

    // ------------------------------------------------------------------ CreateAtCommitAsync + adoptedBranch

    [Fact]
    public async Task A_commit_on_the_task_branch_is_accepted_with_that_branch()
    {
        var root = NewCloneRoot();

        var result = await _manager.CreateAtCommitAsync(RepoId, root, "exp-0123456789ab-after", _candidateSha, CancellationToken.None, TaskBranch);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Equal(_candidateSha, RunGitIn(result.ClonePath!, "rev-parse", "HEAD").Trim());
        Assert.True(File.Exists(Path.Combine(result.ClonePath!, "src", "Feature", "Feature.cs")));
        Assert.False(File.Exists(Path.Combine(result.ClonePath!, "main-only.txt")));
        // Same isolation as every clone at a commit: one branch, no remote.
        Assert.Equal("refs/heads/ct/exp-0123456789ab-after", RunGitIn(result.ClonePath!, "for-each-ref", "--format=%(refname)").Trim());
        Assert.Equal("", RunGitIn(result.ClonePath!, "remote").Trim());
    }

    [Fact]
    public async Task The_base_commit_is_accepted_with_the_task_branch_too_because_it_is_part_of_its_history()
    {
        var result = await _manager.CreateAtCommitAsync(RepoId, NewCloneRoot(), "exp-0123456789ab-before", _baseSha, CancellationToken.None, TaskBranch);

        Assert.True(result.Ok, result.ErrorCode);
        Assert.Equal(_baseSha, RunGitIn(result.ClonePath!, "rev-parse", "HEAD").Trim());
    }

    [Fact]
    public async Task A_commit_that_is_not_on_the_task_branch_is_base_mismatch_and_leaves_nothing()
    {
        var root = NewCloneRoot();

        var onOtherBranch = await _manager.CreateAtCommitAsync(RepoId, root, "exp-0123456789ab-after", _unrelatedSha, CancellationToken.None, TaskBranch);
        var onMainOnly = await _manager.CreateAtCommitAsync(RepoId, root, "exp-0123456789ab-after", _mainSha, CancellationToken.None, TaskBranch);

        Assert.False(onOtherBranch.Ok);
        Assert.Equal(CloneAtCommitErrors.BaseMismatch, onOtherBranch.ErrorCode);
        Assert.False(onMainOnly.Ok);
        Assert.Equal(CloneAtCommitErrors.BaseMismatch, onMainOnly.ErrorCode);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task Without_a_task_branch_a_commit_that_only_the_task_branch_has_is_still_base_mismatch()
    {
        var root = NewCloneRoot();

        var result = await _manager.CreateAtCommitAsync(RepoId, root, "exp-0123456789ab-after", _candidateSha, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(CloneAtCommitErrors.BaseMismatch, result.ErrorCode);
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("feature")]
    [InlineData("rz/ct-xyz")]
    [InlineData("rz/ct-0123456789AB")]
    [InlineData("rz/ct-0123456789abc")]
    [InlineData("rz/ct-0123456789ab/../main")]
    [InlineData("refs/heads/rz/ct-0123456789ab")]
    [InlineData("--upload-pack=x")]
    [InlineData("rz/ct-0123456789ab\n")]
    [InlineData("")]
    [InlineData("rz/ct-ffffffffffff")]
    public async Task A_malformed_or_foreign_task_branch_is_clone_failed_and_leaves_nothing(string branch)
    {
        var root = NewCloneRoot();

        var result = await _manager.CreateAtCommitAsync(RepoId, root, "exp-0123456789ab-after", _candidateSha, CancellationToken.None, branch);

        Assert.False(result.Ok);
        Assert.Equal(CloneAtCommitErrors.CloneFailed, result.ErrorCode);
        Assert.Null(result.ClonePath);
        Assert.False(Directory.Exists(root));
    }

    // ------------------------------------------------------------------ the production clone factory

    private IsolatedExperimentCloneFactory NewFactory() => new(_manager, _taskPaths);

    [Fact]
    public async Task The_factory_makes_a_clone_per_side_under_the_coding_task_root_and_removes_it_on_dispose()
    {
        var factory = NewFactory();

        var before = await factory.CreateAsync(RepoId, ExperimentId, ExperimentSide.Base, _baseSha, null, CancellationToken.None);
        var after = await factory.CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, TaskBranch, CancellationToken.None);

        Assert.Equal(_baseSha, RunGitIn(before.Path, "rev-parse", "HEAD").Trim());
        Assert.Equal(_candidateSha, RunGitIn(after.Path, "rev-parse", "HEAD").Trim());
        Assert.StartsWith(_taskPaths.Root, before.Path, StringComparison.OrdinalIgnoreCase);
        var beforeRoot = Path.Combine(_taskPaths.Root, ExperimentId + "-before");
        var afterRoot = Path.Combine(_taskPaths.Root, ExperimentId + "-after");
        Assert.True(Directory.Exists(beforeRoot));
        Assert.True(Directory.Exists(afterRoot));

        await before.DisposeAsync();
        await after.DisposeAsync();

        Assert.False(Directory.Exists(beforeRoot));
        Assert.False(Directory.Exists(afterRoot));
    }

    [Fact]
    public async Task The_factory_replaces_a_leftover_of_an_interrupted_measurement()
    {
        var leftover = Path.Combine(_taskPaths.Root, ExperimentId + "-after");
        Directory.CreateDirectory(Path.Combine(leftover, "repo"));
        File.WriteAllText(Path.Combine(leftover, "repo", "stale.txt"), "stale");

        await using var clone = await NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, TaskBranch, CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(clone.Path, "stale.txt")));
        Assert.Equal(_candidateSha, RunGitIn(clone.Path, "rev-parse", "HEAD").Trim());
    }

    [Fact]
    public async Task The_factory_refuses_a_commit_that_is_not_on_the_branch_and_leaves_nothing()
    {
        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() =>
            NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _unrelatedSha, TaskBranch, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.CloneFailed, ex.Reason);
        Assert.False(Directory.Exists(Path.Combine(_taskPaths.Root, ExperimentId + "-after")));
    }

    [Theory]
    [InlineData("exp-0123456789AB")]
    [InlineData("../exp-0123456789ab")]
    [InlineData("exp-0123456789ab\n")]
    [InlineData("")]
    public async Task The_factory_refuses_an_experiment_id_that_could_name_another_directory(string id)
    {
        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() =>
            NewFactory().CreateAsync(RepoId, id, ExperimentSide.Base, _baseSha, null, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.CloneFailed, ex.Reason);
    }

    [Fact]
    public async Task The_factory_refuses_a_branch_that_is_not_a_task_branch()
    {
        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() =>
            NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, "main", CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.CloneFailed, ex.Reason);
        Assert.False(Directory.Exists(Path.Combine(_taskPaths.Root, ExperimentId + "-after")));
    }

    // ------------------------------------------------------------------ the production harness diff

    [Fact]
    public async Task The_harness_diff_lists_what_the_candidate_changes_against_its_base_and_flags_the_tests()
    {
        await using var clone = await NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, TaskBranch, CancellationToken.None);

        var changed = await new GitExperimentHarnessDiff(Path.Combine(_workRoot, "data")).ChangedPathsAsync(clone.Path, _baseSha, _candidateSha, CancellationToken.None);

        Assert.NotNull(changed);
        Assert.Equal(["src/Feature/Feature.cs", "tests/FeatureTests.cs"], changed.Order(StringComparer.Ordinal));
        Assert.Equal(ExperimentHarnessStates.Modified, ExperimentHarnessPaths.Classify(changed));
    }

    [Fact]
    public async Task The_harness_diff_of_a_commit_against_itself_is_empty_and_unchanged()
    {
        await using var clone = await NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, TaskBranch, CancellationToken.None);

        var changed = await new GitExperimentHarnessDiff(Path.Combine(_workRoot, "data")).ChangedPathsAsync(clone.Path, _candidateSha, _candidateSha, CancellationToken.None);

        Assert.NotNull(changed);
        Assert.Empty(changed);
        Assert.Equal(ExperimentHarnessStates.Unchanged, ExperimentHarnessPaths.Classify(changed));
    }

    [Fact]
    public async Task The_harness_diff_is_unavailable_for_a_commit_the_clone_does_not_have()
    {
        await using var clone = await NewFactory().CreateAsync(RepoId, ExperimentId, ExperimentSide.Candidate, _candidateSha, TaskBranch, CancellationToken.None);

        // The unrelated commit exists in the source, but the clone keeps only the task branch's history.
        var changed = await new GitExperimentHarnessDiff(Path.Combine(_workRoot, "data")).ChangedPathsAsync(clone.Path, _unrelatedSha, _candidateSha, CancellationToken.None);

        Assert.Null(changed);
        Assert.Equal(ExperimentHarnessStates.Unavailable, ExperimentHarnessPaths.Classify(changed));
    }

    [Fact]
    public async Task The_harness_diff_is_unavailable_for_a_directory_that_is_not_a_clone()
    {
        var notAClone = Path.Combine(_workRoot, "plain");
        Directory.CreateDirectory(notAClone);

        var changed = await new GitExperimentHarnessDiff(Path.Combine(_workRoot, "data")).ChangedPathsAsync(notAClone, _baseSha, _candidateSha, CancellationToken.None);

        Assert.Null(changed);
    }
}
