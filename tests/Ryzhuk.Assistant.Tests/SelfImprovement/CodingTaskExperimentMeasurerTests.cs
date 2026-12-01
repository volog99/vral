using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>
/// TASK-017: the default measurer runs the task's required checks (and the self-assessment check, when configured) through the
/// real check runner over a stub broker, on a fresh clone per side that is removed in EVERY outcome. No container, no git, no network.
/// </summary>
public sealed class CodingTaskExperimentMeasurerTests : IDisposable
{
    private const string Repo = "ryzhuk-assistant";
    private const string Gate = "unit-tests";
    private const string Assessment = "self-assessment";
    private const string Report = """{"results":[{"benchmark_id":"core.policy.deny-dangerous","status":"pass"},{"benchmark_id":"perf.parse","status":"pass","metric_name":"latency","metric_value":4.5,"unit":"ms"}]}""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-expmeasure-" + Guid.NewGuid().ToString("N"));
    private readonly CodingTaskPaths _paths;
    private readonly SqliteCodingTaskStore _tasks;
    private readonly StubBroker _broker = new();
    private readonly SwitchGate _gate = new();
    private readonly FakeCloneFactory _clones;
    private readonly FakeHarnessDiff _harness;
    private readonly CommandAllowlistProvider _allowlist;

    public CodingTaskExperimentMeasurerTests()
    {
        var data = Path.Combine(_root, "data");
        var dataPaths = new AssistantDataPaths(data, Path.Combine(data, "missions"), Path.Combine(_root, "work"));
        _paths = new CodingTaskPaths(dataPaths);
        Directory.CreateDirectory(_paths.Root);
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        _tasks = new SqliteCodingTaskStore(dataPaths);
        _clones = new FakeCloneFactory(_paths);
        _harness = new FakeHarnessDiff(() => _broker.Requests.Count);
        _allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories =
            [
                new CommandAllowlistRepository
                {
                    RepositoryId = Repo,
                    SourcePath = Path.Combine(_root, "src"),
                    ContainerImage = "rz-mission-test@sha256:" + new string('0', 64),
                    Commands =
                    [
                        new CommandAllowlistEntry { Id = Gate, Program = "dotnet", Args = ["test", "--no-build"], Sandbox = "container" },
                        new CommandAllowlistEntry { Id = Assessment, Program = "dotnet", Args = ["run", "--no-build"], Sandbox = "container" },
                    ],
                },
            ],
        });
    }

    public void Dispose()
    {
        SafeTreeDeleter.TryDelete(_root);
        TestDirectories.DeleteRecursive(_root);
    }

    private CodingTaskExperimentMeasurer NewMeasurer(string? assessmentId = null) =>
        new(_tasks, _clones, new CodingTaskCheckRunner(_broker, _allowlist, _paths, CodingTaskRedactor.Default), _gate,
            new SelfImprovementOptions { SelfAssessmentCheckId = assessmentId }, _harness);

    private (ExperimentRecord Experiment, CodingTaskRecord Task) Seed(IReadOnlyList<string>? checks = null, string repository = Repo)
    {
        var task = ExperimentTestSupport.SeedTask(_tasks, repository, checks ?? [Gate]);
        var experiment = new ExperimentRecord(
            ExperimentIds.New(), task.Id, task.RepositoryId, task.BaseSha, task.CommitSha!, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);
        return (experiment, task);
    }

    private static CommandExecutionResult Result(int exitCode = 0, string output = "ok", bool started = true) => new()
    {
        Allowed = true,
        Success = exitCode == 0,
        ExitCode = exitCode,
        Duration = TimeSpan.FromMilliseconds(7),
        EvidenceLine = "evidence",
        Started = started,
        OutputTail = output,
    };

    private void AssertEveryCloneWasRemoved()
    {
        Assert.NotEmpty(_clones.Created);
        Assert.Equal(_clones.Created.Count, _clones.Disposed);
        Assert.All(_clones.Created, c => Assert.False(Directory.Exists(c.Root), "A clone was left behind."));
        Assert.All(_clones.Created, c => Assert.False(_allowlist.IsTrustedForSandbox(c.TreePath)));
    }

    [Fact]
    public async Task The_gate_is_the_required_checks_and_each_side_runs_on_its_own_clone_that_is_removed()
    {
        var (experiment, task) = Seed();
        var measurer = NewMeasurer();

        var before = await measurer.MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);
        var after = await measurer.MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        Assert.Equal(new ExperimentGateCheck(Gate, "passed", 0, 7), Assert.Single(before.Gate));
        Assert.Equal("passed", Assert.Single(after.Gate).Status);
        Assert.Empty(before.Benchmarks);
        Assert.Equal(
            [(ExperimentSide.Base, experiment.BaseCommit, (string?)null), (ExperimentSide.Candidate, experiment.CandidateCommit, task.CommitBranch)],
            _clones.Created.Select(c => (c.Side, c.Commit, c.AdoptedBranch)));
        Assert.All(_clones.Created, c => Assert.Equal(experiment.Id, c.ExperimentId));
        Assert.Equal([Gate, Gate], _broker.Requests.Select(r => r.EntryId));
        Assert.All(_broker.Requests, r => Assert.StartsWith(_paths.Root, r.WorktreePath, StringComparison.OrdinalIgnoreCase));
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_failing_check_is_a_measurement_not_an_error()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (_, _) => Task.FromResult(Result(exitCode: 1, output: "SECRET-OUTPUT-TEXT"));

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        var check = Assert.Single(side.Gate);
        Assert.Equal("failed", check.Status);
        Assert.Equal(1, check.ExitCode);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task The_self_assessment_check_supplies_the_benchmarks_and_is_not_part_of_the_gate()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (request, _) => Task.FromResult(Result(output: request.EntryId == Assessment ? "building...\n" + Report : "tests ok"));

        var side = await NewMeasurer(Assessment).MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Equal([Gate], side.Gate.Select(g => g.CheckId));
        Assert.Equal(["core.policy.deny-dangerous", "perf.parse"], side.Benchmarks.Select(b => b.Id));
        Assert.Equal(4.5, side.Benchmarks[1].MetricValue);
        Assert.Equal([Gate, Assessment], _broker.Requests.Select(r => r.EntryId));
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_self_assessment_check_that_is_also_required_is_run_once_and_is_in_the_gate()
    {
        var (experiment, _) = Seed([Gate, Assessment]);
        _broker.OnExecute = (request, _) => Task.FromResult(Result(output: request.EntryId == Assessment ? Report : "tests ok"));

        var side = await NewMeasurer(Assessment).MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Equal([Gate, Assessment], side.Gate.Select(g => g.CheckId));
        Assert.Equal(2, side.Benchmarks.Count);
        Assert.Equal([Gate, Assessment], _broker.Requests.Select(r => r.EntryId));
    }

    [Fact]
    public async Task An_unreadable_report_means_no_benchmarks_never_a_pass()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (request, _) => Task.FromResult(Result(output: request.EntryId == Assessment ? "{\"results\":[{\"benchmark_id\":\"has space\",\"status\":\"pass\"}]}" : "ok"));

        var side = await NewMeasurer(Assessment).MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Empty(side.Benchmarks);
        Assert.Equal("passed", Assert.Single(side.Gate).Status);
    }

    [Fact]
    public async Task Benchmarks_are_read_only_from_a_self_assessment_check_that_passed()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (request, _) => Task.FromResult(request.EntryId == Assessment ? Result(exitCode: 1, output: Report) : Result());

        var side = await NewMeasurer(Assessment).MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        // A crashed or failing self-assessment may still print a plausible report: it proves nothing.
        Assert.Empty(side.Benchmarks);
        Assert.Equal([Gate], side.Gate.Select(g => g.CheckId));
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_task_with_nothing_to_run_is_an_empty_measurement_and_the_base_side_makes_no_clone()
    {
        var task = ExperimentTestSupport.SeedTask(_tasks, Repo, requiredChecks: null);
        var experiment = new ExperimentRecord(ExperimentIds.New(), task.Id, Repo, task.BaseSha, task.CommitSha!, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Empty(side.Gate);
        Assert.Empty(side.Benchmarks);
        Assert.Null(side.Harness);
        Assert.Empty(_clones.Created);
        Assert.Empty(_harness.Calls);
        Assert.Empty(_broker.Requests);
    }

    [Fact]
    public async Task A_task_with_nothing_to_run_still_assesses_the_harness_of_the_candidate_on_a_clone_that_is_removed()
    {
        var task = ExperimentTestSupport.SeedTask(_tasks, Repo, requiredChecks: null);
        var experiment = new ExperimentRecord(ExperimentIds.New(), task.Id, Repo, task.BaseSha, task.CommitSha!, ExperimentStatus.Sandbox, DateTimeOffset.UtcNow);

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        Assert.Empty(side.Gate);
        Assert.Equal(ExperimentHarnessStates.Unchanged, side.Harness);
        Assert.Empty(_broker.Requests);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task The_candidate_harness_diff_is_taken_on_its_clone_against_the_base_before_any_check_runs()
    {
        var (experiment, _) = Seed();

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        var call = Assert.Single(_harness.Calls);
        Assert.Equal(_clones.Created.Single().TreePath, call.TreePath);
        Assert.Equal(experiment.BaseCommit, call.Base);
        Assert.Equal(experiment.CandidateCommit, call.Candidate);
        Assert.Equal(0, call.BrokerRequestsSoFar);
        Assert.Equal(ExperimentHarnessStates.Unchanged, side.Harness);
        Assert.Single(_broker.Requests);
    }

    [Fact]
    public async Task The_base_side_is_not_assessed_for_the_harness()
    {
        var (experiment, _) = Seed();

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Null(side.Harness);
        Assert.Empty(_harness.Calls);
    }

    [Theory]
    [InlineData("src/Ryzhuk.Assistant.Core/Benchmarks/CoreSafetyBenchmarks.cs", ExperimentHarnessStates.Modified)]
    [InlineData("tests/Ryzhuk.Assistant.Tests/AnyTests.cs", ExperimentHarnessStates.Modified)]
    [InlineData("src/Ryzhuk.Assistant.Core/Feature/Feature.cs", ExperimentHarnessStates.Unchanged)]
    public async Task The_candidate_harness_state_follows_the_changed_paths(string path, string expected)
    {
        var (experiment, _) = Seed();
        _harness.Paths = ["README.md", path];

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        Assert.Equal(expected, side.Harness);
        AssertEveryCloneWasRemoved();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_harness_diff_that_cannot_be_computed_is_unavailable_never_unchanged(bool throws)
    {
        var (experiment, _) = Seed();
        _harness.Paths = null;
        _harness.Throw = throws;

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None);

        Assert.Equal(ExperimentHarnessStates.Unavailable, side.Harness);
        Assert.Equal("passed", Assert.Single(side.Gate).Status);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_cancelled_harness_diff_is_a_cancellation_and_leaves_no_clone()
    {
        var (experiment, _) = Seed();
        _harness.ThrowCancelled = true;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None));

        Assert.Empty(_broker.Requests);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_check_that_did_not_start_is_no_measurement()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (_, _) => Task.FromResult(Result(started: false));

        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.ChecksNotRun, ex.Reason);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_closed_gate_stops_the_checks_and_is_no_measurement()
    {
        var (experiment, _) = Seed();
        _gate.Closed = "emergency_stop_active";

        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.ChecksNotRun, ex.Reason);
        Assert.Empty(_broker.Requests);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_broker_security_incident_is_reported_with_a_fixed_reason()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (_, _) => Task.FromResult(new CommandExecutionResult
        {
            Allowed = false,
            Success = false,
            Duration = TimeSpan.Zero,
            EvidenceLine = "denied",
            SecurityIncident = true,
            OutputTail = "LEAKED-PATH C:\\secret",
        });

        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Candidate, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.SecurityIncident, ex.Reason);
        Assert.DoesNotContain("LEAKED", ex.Message, StringComparison.Ordinal);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_broker_that_throws_still_leaves_no_clone()
    {
        var (experiment, _) = Seed();
        _broker.OnExecute = (_, _) => throw new InvalidOperationException("boom");

        await Assert.ThrowsAsync<InvalidOperationException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None));

        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_cancelled_measurement_still_leaves_no_clone()
    {
        var (experiment, _) = Seed();
        using var cts = new CancellationTokenSource();
        _broker.OnExecute = (_, ct) =>
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Result());
        };

        var result = await Record.ExceptionAsync(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, cts.Token));

        Assert.NotNull(result);
        AssertEveryCloneWasRemoved();
    }

    [Fact]
    public async Task A_clone_that_cannot_be_made_runs_nothing()
    {
        var (experiment, _) = Seed();
        _clones.Fail = true;

        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.CloneFailed, ex.Reason);
        Assert.Empty(_broker.Requests);
    }

    [Fact]
    public async Task A_missing_task_or_another_repository_is_refused_before_any_clone()
    {
        var (experiment, _) = Seed();
        var missing = experiment with { CodingTaskId = CodingTaskIds.New() };
        var elsewhere = experiment with { RepositoryId = "another-repository" };

        var first = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(missing, ExperimentSide.Base, CancellationToken.None));
        var second = await Assert.ThrowsAsync<ExperimentMeasureException>(() => NewMeasurer().MeasureAsync(elsewhere, ExperimentSide.Base, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.TaskMissing, first.Reason);
        Assert.Equal(ExperimentMeasureReasons.RepositoryMismatch, second.Reason);
        Assert.Empty(_clones.Created);
        Assert.Empty(_broker.Requests);
    }

    [Fact]
    public async Task A_check_the_allowlist_does_not_know_is_denied_not_run()
    {
        var (experiment, _) = Seed(["not-in-the-allowlist"]);

        var side = await NewMeasurer().MeasureAsync(experiment, ExperimentSide.Base, CancellationToken.None);

        Assert.Equal("denied", Assert.Single(side.Gate).Status);
        Assert.Empty(_broker.Requests);
        AssertEveryCloneWasRemoved();
    }

    // ---------------------------------------------------------------- fakes

    private sealed class SwitchGate : ICodingTaskGate
    {
        public string? Closed { get; set; }

        public string? ClosedReason() => Closed;
    }

    private sealed record HarnessCall(string TreePath, string Base, string Candidate, int BrokerRequestsSoFar);

    private sealed class FakeHarnessDiff(Func<int> brokerRequests) : IExperimentHarnessDiff
    {
        private readonly object _lock = new();
        private readonly List<HarnessCall> _calls = [];

        public IReadOnlyList<string>? Paths { get; set; } = [];

        public bool Throw { get; set; }

        public bool ThrowCancelled { get; set; }

        public IReadOnlyList<HarnessCall> Calls
        {
            get
            {
                lock (_lock)
                {
                    return [.. _calls];
                }
            }
        }

        public Task<IReadOnlyList<string>?> ChangedPathsAsync(string treePath, string baseCommit, string candidateCommit, CancellationToken ct)
        {
            lock (_lock)
            {
                _calls.Add(new HarnessCall(treePath, baseCommit, candidateCommit, brokerRequests()));
            }

            if (ThrowCancelled)
            {
                throw new OperationCanceledException();
            }

            return Throw ? throw new InvalidOperationException("git broke at C:\\somewhere") : Task.FromResult(Paths);
        }
    }

    private sealed record CreatedClone(string ExperimentId, ExperimentSide Side, string Commit, string? AdoptedBranch, string Root, string TreePath);

    private sealed class FakeCloneFactory(CodingTaskPaths paths) : IExperimentCloneFactory
    {
        private readonly object _lock = new();
        private readonly List<CreatedClone> _created = [];
        private int _disposed;

        public bool Fail { get; set; }

        public IReadOnlyList<CreatedClone> Created
        {
            get
            {
                lock (_lock)
                {
                    return [.. _created];
                }
            }
        }

        public int Disposed => Volatile.Read(ref _disposed);

        public Task<IExperimentClone> CreateAsync(string repositoryId, string experimentId, ExperimentSide side, string commit, string? adoptedBranch, CancellationToken ct)
        {
            if (Fail)
            {
                throw new ExperimentMeasureException(ExperimentMeasureReasons.CloneFailed);
            }

            var root = Path.Combine(paths.Root, experimentId + (side == ExperimentSide.Base ? "-before" : "-after"));
            var clone = Path.Combine(root, "repo");
            Directory.CreateDirectory(Path.Combine(clone, ".git", "objects"));
            File.WriteAllText(Path.Combine(clone, ".git", "HEAD"), "ref: refs/heads/main\n");
            lock (_lock)
            {
                _created.Add(new CreatedClone(experimentId, side, commit, adoptedBranch, root, clone));
            }

            return Task.FromResult<IExperimentClone>(new FakeClone(clone, root, () => Interlocked.Increment(ref _disposed)));
        }
    }

    private sealed class FakeClone(string path, string root, Action onDispose) : IExperimentClone
    {
        public string Path { get; } = path;

        public ValueTask DisposeAsync()
        {
            TestDirectories.DeleteRecursive(root);
            onDispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubBroker : ICommandBroker
    {
        private readonly object _lock = new();
        private readonly List<CommandExecutionRequest> _requests = [];

        public Func<CommandExecutionRequest, CancellationToken, Task<CommandExecutionResult>> OnExecute { get; set; } =
            (_, _) => Task.FromResult(Result());

        public IReadOnlyList<CommandExecutionRequest> Requests
        {
            get
            {
                lock (_lock)
                {
                    return [.. _requests];
                }
            }
        }

        public Task<CommandExecutionResult> ExecuteAsync(CommandExecutionRequest request, CancellationToken ct)
        {
            lock (_lock)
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
    }
}
