using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Worktree;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>
/// Measures ONE side (one commit) of an experiment. Implementations must never execute anything from the commit on the host, and
/// must throw <see cref="ExperimentMeasureException"/> when the commit could not be measured (a partial result is never returned).
/// </summary>
public interface IExperimentMeasurer
{
    Task<ExperimentMeasurement> MeasureAsync(ExperimentRecord experiment, ExperimentSide side, CancellationToken ct);
}

/// <summary>A side could not be measured. <see cref="Reason"/> is a fixed code (it is also the exception message); never a path or an output.</summary>
public sealed class ExperimentMeasureException : Exception
{
    public ExperimentMeasureException(string reason)
        : base(reason)
    {
        Reason = reason;
    }

    public string Reason { get; }
}

/// <summary>Fixed reasons of <see cref="ExperimentMeasureException"/>.</summary>
public static class ExperimentMeasureReasons
{
    public const string TaskMissing = "task_missing";
    public const string RepositoryMismatch = "repository_mismatch";
    public const string CloneFailed = "clone_failed";
    public const string PermissionDenied = "permission_denied";
    public const string ChecksNotRun = "checks_not_run";
    public const string SecurityIncident = "security_incident";
}

/// <summary>A disposable, fresh clone pinned at one commit. Disposing it removes the whole tree.</summary>
public interface IExperimentClone : IAsyncDisposable
{
    /// <summary>The working tree: the directory the checks run on.</summary>
    string Path { get; }
}

/// <summary>Creates the sandbox clones an experiment is measured on.</summary>
public interface IExperimentCloneFactory
{
    /// <summary>
    /// A fresh clone of <paramref name="repositoryId"/> at EXACTLY <paramref name="commit"/>. <paramref name="adoptedBranch"/> is
    /// the coding task's <c>rz/ct-...</c> branch when the commit is not in <c>main</c> (the candidate side), else null.
    /// Throws <see cref="ExperimentMeasureException"/> when the clone cannot be made; nothing is left behind then.
    /// </summary>
    Task<IExperimentClone> CreateAsync(string repositoryId, string experimentId, ExperimentSide side, string commit, string? adoptedBranch, CancellationToken ct);
}

/// <summary>
/// The production clone factory: the hardened <see cref="IsolatedCloneManager.CreateAtCommitAsync"/> (host git with no hooks, no
/// origin left, only the pinned branch) under <see cref="CodingTaskPaths.Root"/>, the one place the required-check runner accepts
/// a clone from. The clone is named after the experiment and the side, so a leftover of an interrupted measurement is replaced.
/// </summary>
public sealed class IsolatedExperimentCloneFactory : IExperimentCloneFactory
{
    private readonly IsolatedCloneManager _clones;
    private readonly CodingTaskPaths _paths;

    public IsolatedExperimentCloneFactory(IsolatedCloneManager clones, CodingTaskPaths paths)
    {
        ArgumentNullException.ThrowIfNull(clones);
        ArgumentNullException.ThrowIfNull(paths);
        _clones = clones;
        _paths = paths;
    }

    public async Task<IExperimentClone> CreateAsync(string repositoryId, string experimentId, ExperimentSide side, string commit, string? adoptedBranch, CancellationToken ct)
    {
        if (!ExperimentIds.IsValid(experimentId))
        {
            throw new ExperimentMeasureException(ExperimentMeasureReasons.CloneFailed);
        }

        var name = experimentId + (side == ExperimentSide.Base ? "-before" : "-after");
        var root = System.IO.Path.Combine(_paths.Root, name);
        // Only this factory creates a directory with this name: one left by a measurement that was interrupted is replaced.
        if (!SafeTreeDeleter.TryDelete(root))
        {
            throw new ExperimentMeasureException(ExperimentMeasureReasons.CloneFailed);
        }

        CloneAtCommitResult result;
        try
        {
            result = await _clones.CreateAtCommitAsync(repositoryId, root, name, commit, ct, adoptedBranch).ConfigureAwait(false);
        }
        catch
        {
            SafeTreeDeleter.TryDelete(root);
            throw;
        }

        if (!result.Ok || result.ClonePath is null)
        {
            SafeTreeDeleter.TryDelete(root);
            throw new ExperimentMeasureException(result.ErrorCode == CloneAtCommitErrors.PermissionDenied
                ? ExperimentMeasureReasons.PermissionDenied
                : ExperimentMeasureReasons.CloneFailed);
        }

        return new Clone(result.ClonePath, root);
    }

    private sealed class Clone : IExperimentClone
    {
        private readonly string _root;

        public Clone(string path, string root)
        {
            Path = path;
            _root = root;
        }

        public string Path { get; }

        public ValueTask DisposeAsync()
        {
            // Best effort: a tree that cannot be removed now is replaced the next time the same name is used.
            SafeTreeDeleter.TryDelete(_root);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// The default measurer (TASK-017): the task's required checks run on a fresh sandboxed clone of the commit, through the same
/// <see cref="CodingTaskCheckRunner"/> as a coding task (container-only, literal and network-free allowlist entries, trusted-clone
/// registration only for the run). The gate is the task's own required checks. When <see cref="SelfImprovementOptions.SelfAssessmentCheckId"/>
/// names a check, it runs too and its output tail is read as a self-assessment report (bounded, untrusted: see
/// <see cref="ExperimentBenchmarkReport"/>); the self-assessment is NEVER run in this process, which would measure the running
/// binary instead of the candidate. The clone is removed in every outcome.
/// <para>
/// Trust: the checks run the CANDIDATE'S code, so its gate and benchmarks are not independent evidence. Two guards: the benchmark
/// output is read only from a self-assessment check that PASSED (a failing or timed-out one yields no benchmarks), and the candidate
/// side records whether its diff against the base touches the harness (<see cref="ExperimentHarnessPaths"/>), computed with the
/// host's hardened git before any check runs on the clone. The verdict stays advisory either way.
/// </para>
/// </summary>
public sealed class CodingTaskExperimentMeasurer : IExperimentMeasurer
{
    private readonly ICodingTaskStore _tasks;
    private readonly IExperimentCloneFactory _clones;
    private readonly CodingTaskCheckRunner _runner;
    private readonly ICodingTaskGate _gate;
    private readonly SelfImprovementOptions _options;
    private readonly IExperimentHarnessDiff _harness;

    public CodingTaskExperimentMeasurer(
        ICodingTaskStore tasks,
        IExperimentCloneFactory clones,
        CodingTaskCheckRunner runner,
        ICodingTaskGate gate,
        SelfImprovementOptions options,
        IExperimentHarnessDiff harness)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(clones);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(harness);
        _tasks = tasks;
        _clones = clones;
        _runner = runner;
        _gate = gate;
        _options = options;
        _harness = harness;
    }

    public async Task<ExperimentMeasurement> MeasureAsync(ExperimentRecord experiment, ExperimentSide side, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(experiment);

        var task = _tasks.Get(experiment.CodingTaskId) ?? throw new ExperimentMeasureException(ExperimentMeasureReasons.TaskMissing);
        if (!string.Equals(task.RepositoryId, experiment.RepositoryId, StringComparison.Ordinal))
        {
            throw new ExperimentMeasureException(ExperimentMeasureReasons.RepositoryMismatch);
        }

        var gateIds = task.RequiredChecks ?? [];
        var assessmentId = _options.SelfAssessmentCheckId;
        var runIds = assessmentId is null || gateIds.Contains(assessmentId, StringComparer.Ordinal) ? gateIds : [.. gateIds, assessmentId];
        var commit = side == ExperimentSide.Base ? experiment.BaseCommit : experiment.CandidateCommit;
        var adoptedBranch = side == ExperimentSide.Base ? null : task.CommitBranch;

        // Nothing to run on the base side: no clone is made for it. The candidate side always needs one, for the harness diff.
        if (runIds.Count == 0 && side == ExperimentSide.Base)
        {
            return new ExperimentMeasurement([], []);
        }

        await using var clone = await _clones.CreateAsync(experiment.RepositoryId, experiment.Id, side, commit, adoptedBranch, ct).ConfigureAwait(false);

        // BEFORE any check touches the clone: the diff reads objects only, through the hardened host git.
        string? harness = null;
        if (side == ExperimentSide.Candidate)
        {
            IReadOnlyList<string>? changed;
            try
            {
                changed = await _harness.ChangedPathsAsync(clone.Path, experiment.BaseCommit, experiment.CandidateCommit, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                changed = null;
            }

            harness = ExperimentHarnessPaths.Classify(changed);
        }

        if (runIds.Count == 0)
        {
            return new ExperimentMeasurement([], [], harness);
        }

        var outcome = await _runner.RunAsync(task with { RequiredChecks = runIds }, clone.Path, () => _gate.ClosedReason() is not null, ct).ConfigureAwait(false);
        if (outcome.SecurityIncident)
        {
            throw new ExperimentMeasureException(ExperimentMeasureReasons.SecurityIncident);
        }

        // Nothing ran (no container runtime) or the run was stopped: that is no measurement, it is not a failing one.
        if (outcome.Results.Any(r => r.Status is CodingTaskCheckStatuses.Unavailable or CodingTaskCheckStatuses.Cancelled))
        {
            throw new ExperimentMeasureException(ExperimentMeasureReasons.ChecksNotRun);
        }

        var gate = outcome.Results
            .Where(r => gateIds.Contains(r.CheckId, StringComparer.Ordinal))
            .Select(r => new ExperimentGateCheck(r.CheckId, r.Status, r.ExitCode, r.DurationMs))
            .ToList();
        var report = assessmentId is null
            ? null
            : outcome.Results.FirstOrDefault(r => string.Equals(r.CheckId, assessmentId, StringComparison.Ordinal));
        // Output of a check that did not pass is not a report: a crash or a timeout proves nothing about the benchmarks.
        var benchmarks = report is { Status: CodingTaskCheckStatuses.Passed } ? ExperimentBenchmarkReport.TryParse(report.OutputTail) : null;
        return new ExperimentMeasurement(gate, benchmarks ?? [], harness);
    }
}
