using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>Outcome of an experiment operation: the experiment, or a fixed error code (never a value taken from the request).</summary>
public sealed record ExperimentResult(ExperimentRecord? Experiment, string? ErrorCode);

/// <summary>
/// Self-improvement experiments (TASK-017, AS-8): a coding task on the assistant's OWN repository is measured before and after, in
/// sandboxed clones, and a pure verdict says whether it is eligible for promotion. The verdict is information: a promotion (a local
/// merge commit on an owner-chosen branch) and its rollback (a NEW revert commit) happen only behind the owner's separate approvals
/// (TASK-018, <c>ExperimentService.Promotion.cs</c>). Every refusal is a fixed code; every state change is a compare-and-set in
/// the store; a measurement runs in the background, one at a time per experiment (a durable marker in the store), and is gated by
/// the emergency stop before it starts and between its checks. As a hosted service it marks the measurements a restart cut off.
/// </summary>
public sealed partial class ExperimentService : IHostedService, IDisposable
{
    private readonly IExperimentStore _store;
    private readonly ICodingTaskStore _tasks;
    private readonly ICodingTaskSourceRepositoryResolver _resolver;
    private readonly ICodingTaskGate _gate;
    private readonly IPermissionCheck _permissionCheck;
    private readonly IExperimentMeasurer _measurer;
    private readonly ExperimentNotifier _notifier;
    private readonly ApprovalsService _approvals;
    private readonly ApprovalStore _approvalStore;
    private readonly CodingTaskBranchMerger _merger;
    private readonly TimeSpan _approvalTtl;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<string, Task> _running = new(StringComparer.Ordinal);

    public ExperimentService(
        IExperimentStore store,
        ICodingTaskStore tasks,
        ICodingTaskSourceRepositoryResolver resolver,
        ICodingTaskGate gate,
        IExperimentMeasurer measurer,
        ExperimentNotifier notifier,
        ApprovalsService approvals,
        ApprovalStore approvalStore,
        CodingTaskPaths paths,
        CodingTaskRuntimeOptions options,
        IPermissionCheck permissionCheck,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(measurer);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(approvalStore);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(permissionCheck);
        _permissionCheck = permissionCheck;
        _store = store;
        _tasks = tasks;
        _resolver = resolver;
        _gate = gate;
        _measurer = measurer;
        _notifier = notifier;
        _approvals = approvals;
        _approvalStore = approvalStore;
        _merger = new CodingTaskBranchMerger(paths);
        _approvalTtl = options.ApprovalTtl;
        _time = timeProvider ?? TimeProvider.System;
        RegisterPromotionApprovals();
    }

    /// <summary>The experiment; a pending approval that was answered or ran out without settling the experiment is settled first.</summary>
    public ExperimentRecord? Get(string id) => ExperimentIds.IsValid(id) ? SettleIfStale(_store.Get(id)) : null;

    public IReadOnlyList<ExperimentRecord> List(int limit) => _store.List(limit).Select(SettleIfStale).OfType<ExperimentRecord>().ToList();

    /// <summary>
    /// Creates the experiment of a coding task. Refused, in this order, with a fixed code: the gate is closed (emergency stop, pause,
    /// offline), the task is unknown, its repository is not the assistant's own (or that cannot be established: fail closed), the
    /// task has no commit to measure, or the task already has an experiment.
    /// </summary>
    public ExperimentResult Create(string? codingTaskId)
    {
        if (_gate.ClosedReason() is { } closed)
        {
            return Refuse("create", ExperimentErrors.FromGate(closed), null, null);
        }

        if (codingTaskId is null || !CodingTaskIds.IsValid(codingTaskId) || _tasks.Get(codingTaskId) is not { } task)
        {
            return Refuse("create", ExperimentErrors.TaskNotFound, null, null);
        }

        if (!IsOwnRepository(task.RepositoryId))
        {
            return Refuse("create", ExperimentErrors.NotOwnRepository, null, task.Id);
        }

        // Only a task whose promotion created the branch commit has something to measure (that is an adopted task); a task that is
        // still quarantined or awaiting its promotion has no commit yet.
        if (task.Status is not (CodingTaskStatus.Quarantined or CodingTaskStatus.PromotionPending or CodingTaskStatus.Adopted)
            || !IsFullSha(task.BaseSha)
            || !IsFullSha(task.CommitSha)
            // The promotion names the branch after the task: a branch of another task (or any other ref) is never measured.
            || !string.Equals(task.CommitBranch, CodingTaskBranchCommitter.BranchName(task.Id), StringComparison.Ordinal))
        {
            return Refuse("create", ExperimentErrors.TaskNotReady, null, task.Id);
        }

        var experiment = new ExperimentRecord(
            ExperimentIds.New(), task.Id, task.RepositoryId, task.BaseSha, task.CommitSha!, ExperimentStatus.Sandbox, _time.GetUtcNow());
        if (!_store.TryInsert(experiment))
        {
            return Refuse("create", ExperimentErrors.Exists, null, task.Id);
        }

        _notifier.Audit("create", "ok", ExperimentStatuses.ToWire(experiment.Status), experiment.Id, task.Id);
        _notifier.Changed(experiment);
        return new ExperimentResult(experiment, null);
    }

    /// <summary>
    /// Starts the measurement of a <c>Sandbox</c> experiment in the background and returns at once (the experiment is then marked as
    /// being measured). Refused with a fixed code: the gate is closed, unknown experiment, not in <c>Sandbox</c>, the repository
    /// is no longer the assistant's own, or a measurement of this experiment is already running.
    /// </summary>
    public ExperimentResult StartMeasure(string? id)
    {
        if (_gate.ClosedReason() is { } closed)
        {
            return Refuse("measure", ExperimentErrors.FromGate(closed), null, null);
        }

        if (!ExperimentIds.IsValid(id) || _store.Get(id) is not { } experiment)
        {
            return Refuse("measure", ExperimentErrors.NotFound, null, null);
        }

        if (!ExperimentTransitions.IsAllowed(experiment.Status, ExperimentStatus.Measured))
        {
            return Refuse("measure", ExperimentErrors.TransitionInvalid, experiment.Id, experiment.CodingTaskId);
        }

        if (!IsOwnRepository(experiment.RepositoryId))
        {
            return Refuse("measure", ExperimentErrors.NotOwnRepository, experiment.Id, experiment.CodingTaskId);
        }

        if (!_store.TryBeginMeasure(experiment.Id))
        {
            var current = _store.Get(experiment.Id);
            var code = current is { Status: ExperimentStatus.Sandbox, ErrorCode: ExperimentErrors.Measuring }
                ? ExperimentErrors.Busy
                : ExperimentErrors.TransitionInvalid;
            return Refuse("measure", code, experiment.Id, experiment.CodingTaskId);
        }

        _notifier.Audit("measure_started", "ok", "accepted", experiment.Id, experiment.CodingTaskId);

        // Published before the run starts so the "measuring" event can never follow (and so hide) the run's own final event.
        var started = _store.Get(experiment.Id) ?? experiment;
        _notifier.Changed(started);
        var run = Task.Run(async () =>
        {
            try
            {
                await MeasureAsync(experiment, _shutdown.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The store itself failed: nothing more can be recorded here, and the marker it left is cleared by the next start.
            }
        });
        _running[experiment.Id] = run;

        // Deregistered only once the whole run has ended, final notification included: WhenIdleAsync must not report idle while the
        // last "measured" event is still being published. The pair match leaves a newer run of the same experiment registered.
        var experimentId = experiment.Id;
        _ = run.ContinueWith(
            finished => _running.TryRemove(KeyValuePair.Create(experimentId, finished)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return new ExperimentResult(started, null);
    }

    /// <summary>Completes when every measurement that is running now has ended (shutdown and tests).</summary>
    public Task WhenIdleAsync() => Task.WhenAll(_running.Values);

    /// <summary>Startup (D6): a measurement that was running when the host stopped left its marker; the experiment stays <c>Sandbox</c> with <c>experiment_interrupted</c>.</summary>
    public async Task<int> ReconcileOnStartupAsync(CancellationToken ct)
    {
        await SettlePromotionsOnStartupAsync(ct).ConfigureAwait(false);
        var interrupted = _store.InterruptMeasuring();
        if (interrupted > 0)
        {
            _notifier.Audit("reconcile", "ok", ExperimentErrors.Interrupted, null, null);
        }

        return interrupted;
    }

    public async Task StartAsync(CancellationToken cancellationToken) => await ReconcileOnStartupAsync(cancellationToken).ConfigureAwait(false);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _shutdown.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The container disposed this service before the host called StopAsync: Dispose already cancelled.
        }

        try
        {
            await WhenIdleAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The host's own shutdown grace ended: the markers that are left are cleared by the next start.
        }
    }

    public void Dispose()
    {
        try
        {
            _shutdown.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Disposed twice (the container tracks the singleton and its hosted-service registration separately).
        }

        _shutdown.Dispose();
    }

    private async Task MeasureAsync(ExperimentRecord experiment, CancellationToken ct)
    {
        try
        {
            var before = await _measurer.MeasureAsync(experiment, ExperimentSide.Base, ct).ConfigureAwait(false);
            var after = await _measurer.MeasureAsync(experiment, ExperimentSide.Candidate, ct).ConfigureAwait(false);
            var verdict = ExperimentVerdict.Compute(before, after, SecurityBenchmarkIds.All);
            if (_store.TryTransition(
                    experiment.Id, ExperimentStatus.Sandbox, ExperimentStatus.Measured, new ExperimentMeasurementPair(before, after), verdict))
            {
                _notifier.Audit("measure", "ok", verdict.PromotionEligible ? "eligible" : "blocked", experiment.Id, experiment.CodingTaskId);
            }
            else
            {
                End(experiment, ExperimentErrors.MeasureFailed, "state_changed");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            End(experiment, ExperimentErrors.Interrupted, "host_shutdown");
        }
        catch (ExperimentMeasureException ex)
        {
            End(experiment, ExperimentErrors.MeasureFailed, ex.Reason);
        }
        catch (Exception)
        {
            // Only the fixed code is kept: the exception text could carry a path or an output.
            End(experiment, ExperimentErrors.MeasureFailed, "measurer_error");
        }

        if (_store.Get(experiment.Id) is { } current)
        {
            _notifier.Changed(current);
        }
    }

    private void End(ExperimentRecord experiment, string errorCode, string reason)
    {
        _store.TryEndMeasure(experiment.Id, errorCode);
        _notifier.Audit("measure", "failed", reason, experiment.Id, experiment.CodingTaskId);
    }

    /// <summary>Fail closed: a repository that cannot be resolved is not "own".</summary>
    private bool IsOwnRepository(string repositoryId)
    {
        try
        {
            var identity = _resolver.Resolve();
            return identity.Ok && string.Equals(identity.RepositoryId, repositoryId, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private ExperimentResult Refuse(string action, string code, string? experimentId, string? codingTaskId)
    {
        _notifier.Audit(action, "denied", code, experimentId, codingTaskId);
        return new ExperimentResult(null, code);
    }

    private static bool IsFullSha(string? value) => value is not null && FullSha().IsMatch(value);

    [GeneratedRegex(@"^[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FullSha();
}
