using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Runs ONE approved coding task from <c>Queued</c> to a terminal status (TASK-003c spec §3.6): isolated clone at the approved
/// commit, pinned Claude Code executable inside a Job Object, then the host-side collection of the result (tripwire,
/// clone scan, patch built by the host's own <c>trusted.git</c>, sensitive-path classification).
/// <para>
/// Invariants this class enforces: the gate (<see cref="ICodingTaskGate"/>) is consulted before EVERY advancing transition;
/// a stop or cancel during <c>Collecting</c> ends as <c>Failed</c>, never as <c>Quarantined</c>; a hard-stop tripwire finding
/// discards the patch; an owner-review finding keeps it but blocks promotion for good; the clone, <c>trusted.git</c> and the
/// git config are deleted on every outcome and only <c>result.patch</c> of a <c>Quarantined</c> task survives. The runner
/// never applies, merges, commits or pushes anything into the source repository.
/// </para>
/// <para>
/// TASK-009: the task's required checks run in containers only (<see cref="CodingTaskCheckRunner"/>), after the patch is built;
/// a check that did not pass is an owner-review finding, a broker security incident a hard stop.
/// </para>
/// </summary>
public sealed class CodingTaskRunner : ICodingTaskRunner
{
    private const string CloneDirectoryName = "repo";
    private const string EmptyGitConfigName = "empty-gitconfig";
    private const string TrustedGitDirectoryName = "trusted.git";
    private const string CheckSecurityIncident = "check_security_incident";

    private readonly ICodingTaskStore _store;
    private readonly CodingTaskPaths _paths;
    private readonly AssistantDataPaths _dataPaths;
    private readonly ApprovalStore _approvals;
    private readonly CodingTaskCancellationRegistry _registry;
    private readonly ICodingTaskGate _gate;
    private readonly ICodingTaskSourceRepositoryResolver _resolver;
    private readonly IsolatedCloneManager _clones;
    private readonly ICodingAgentProcessExecutor _executor;
    private readonly SecretRedactor _redactor;
    private readonly CodingTaskNotifier _notifier;
    private readonly CodingTaskRuntimeOptions _options;
    private readonly CodingTaskCheckRunner? _checks;

    public CodingTaskRunner(
        ICodingTaskStore store,
        CodingTaskPaths paths,
        AssistantDataPaths dataPaths,
        ApprovalStore approvals,
        CodingTaskCancellationRegistry registry,
        ICodingTaskGate gate,
        ICodingTaskSourceRepositoryResolver resolver,
        IsolatedCloneManager clones,
        ICodingAgentProcessExecutor executor,
        SecretRedactor redactor,
        CodingTaskNotifier notifier,
        CodingTaskRuntimeOptions options,
        CodingTaskCheckRunner? checks = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(dataPaths);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(clones);
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(options);

        _store = store;
        _paths = paths;
        _dataPaths = dataPaths;
        _approvals = approvals;
        _registry = registry;
        _gate = gate;
        _resolver = resolver;
        _clones = clones;
        _executor = executor;
        _redactor = redactor;
        _notifier = notifier;
        _options = options;
        // Optional only so that a runner without required-check support can still run tasks that have none; a task that does
        // have required checks never runs them any other way (see RunChecksAsync).
        _checks = checks;
    }

    /// <summary>
    /// The provider adapter seam. A coding task only ever runs from an owner-approved, persisted task
    /// (<see cref="RunAsync"/>); a direct request has no approval behind it, so it is refused without starting anything.
    /// </summary>
    public Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new CodingAgentTaskResult(
            request?.TaskId ?? string.Empty,
            CodingAgentProvider.ClaudeCode,
            Started: false,
            Completed: false,
            Cancelled: false,
            ExitCode: null,
            Output: string.Empty,
            ErrorCode: CodingTaskErrors.DirectRunUnsupported,
            Duration: TimeSpan.Zero));

    /// <summary>
    /// Runs a task that is <c>Queued</c> (anything else is a no-op). Settles the task itself in every case, including a
    /// stop, a cancel and a host shutdown, and throws only for a programming error such as a duplicate registration.
    /// </summary>
    /// <exception cref="InvalidOperationException">The task is already registered for cancellation (another run owns it).</exception>
    public async Task RunAsync(string taskId, CancellationToken hostToken)
    {
        var task = _store.Get(taskId);
        if (task is null || task.Status != CodingTaskStatus.Queued)
        {
            return;
        }

        // Outside the try/finally on purpose: a duplicate registration throws here and must never run the cleanup below,
        // which would unregister (and cancel the cleanup of) the run that really owns this id.
        var registered = _registry.Register(taskId);
        Run? run = null;
        CancellationTokenSource? linked = null;
        try
        {
            linked = CancellationTokenSource.CreateLinkedTokenSource(registered, hostToken);
            run = new Run(task, linked.Token, hostToken);
            await ExecuteAsync(run).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (run is not null)
                {
                    Cleanup(run);
                }
            }
            finally
            {
                // The cancel reason was read (while the entry existed) by every settle above; only now is it forgotten.
                _registry.Unregister(taskId);
                linked?.Dispose();
            }
        }
    }

    // ------------------------------------------------------------------ the run

    private async Task ExecuteAsync(Run run)
    {
        try
        {
            if (Stopped(run))
            {
                return;
            }

            if (!run.Task.HasConsistentResourceHash())
            {
                Fail(run, CodingTaskErrors.HashChanged);
                return;
            }

            if (!_options.IsPlatformSupported())
            {
                Fail(run, CodingTaskErrors.PlatformUnsupported);
                return;
            }

            if (!Advance(run, CodingTaskStatus.Preparing))
            {
                return;
            }

            if (!await PrepareAsync(run).ConfigureAwait(false))
            {
                return;
            }

            if (!await LaunchAsync(run).ConfigureAwait(false))
            {
                return;
            }

            await CollectAsync(run).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (ex.CancellationToken == run.Token || run.Token.IsCancellationRequested)
        {
            // This run's own token (or a token linked to it) tripped: cancel / stop / shutdown, with the recorded reason.
            Abort(run, CancelCode(run));
        }
        catch (OperationCanceledException)
        {
            // A cancellation that is NOT ours (a callee's own timeout or token): never reported as an owner cancel, and the
            // task must not stay in its running status, so it settles as a failure with a distinct code.
            // A launched agent may already have touched the host, so these exits compare the tripwire too (SettleStopped).
            SettleStopped(run, CodingTaskStatus.Failed, CodingTaskErrors.OperationAborted);
        }
        catch (Exception ex)
        {
            // The exception text is never persisted or audited: it can carry paths or output.
            SettleStopped(run, CodingTaskStatus.Failed, CodingTaskErrors.RunnerFailed, new Dictionary<string, object?> { ["exception"] = ex.GetType().Name });
        }
        finally
        {
            PublishAgentCompleted(run);
        }
    }

    /// <summary>
    /// <c>coding_agent.completed</c>, once per launched agent, after the task is settled. The outcome was recorded where the
    /// result became known; a run that ended any other way (a stop during collection, a runner failure) is derived from how it settled.
    /// </summary>
    private void PublishAgentCompleted(Run run)
    {
        if (!run.AgentLaunched)
        {
            return;
        }

        var outcome = run.AgentOutcome ?? (run.Token.IsCancellationRequested || run.Status == CodingTaskStatus.Cancelled
            ? CodingTaskNotifier.AgentOutcome.Cancelled
            : run.Status == CodingTaskStatus.TimedOut
                ? CodingTaskNotifier.AgentOutcome.TimedOut
                : CodingTaskNotifier.AgentOutcome.Failed);
        _notifier.AgentCompleted(run.Task, outcome, run.Process?.ExitCode, run.Process?.Duration, run.AgentSummary);
    }

    /// <summary>Queued -> Preparing is done; builds the task root, the clone, the pin and the tripwire baseline. False when the task was settled.</summary>
    private async Task<bool> PrepareAsync(Run run)
    {
        var task = run.Task;

        // Clone root: the canonical <work>/coding-tasks (outside the denied data directory), a real directory, and a task
        // directory this run creates itself.
        Directory.CreateDirectory(_paths.Root);
        if (LocalPathGuard.IsReparsePoint(_paths.Root)
            || !PathScope.TryResolveRealPath(Path.GetFullPath(_paths.Root), out var realRoot)
            || !SamePath(realRoot, Path.GetFullPath(_paths.Root)))
        {
            Fail(run, CodingTaskErrors.TaskRootUnsafe);
            return false;
        }

        var taskRoot = Path.Combine(realRoot, task.Id);
        if (Path.Exists(taskRoot) || new DirectoryInfo(taskRoot).LinkTarget is not null)
        {
            // Not ours to delete: the startup reconcile removes leftovers, this run does not touch them.
            Fail(run, CodingTaskErrors.TaskRootUnsafe);
            return false;
        }

        Directory.CreateDirectory(taskRoot);
        run.TaskRoot = taskRoot;
        run.OwnsRoot = true;
        run.EmptyGitConfig = Path.Combine(taskRoot, EmptyGitConfigName);
        await File.WriteAllBytesAsync(run.EmptyGitConfig, [], run.Token).ConfigureAwait(false);

        var source = _resolver.Resolve();
        if (!source.Ok)
        {
            Fail(run, source.ErrorCode!);
            return false;
        }

        if (!string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal))
        {
            Fail(run, CodingTaskErrors.SourceRepositoryInvalid);
            return false;
        }

        var pin = ClaudeCodeExecutablePin.Verify(_options.Executable, out var held);
        run.PinHandle = held;
        if (!pin.Ok || pin.ExecutablePath is null)
        {
            Fail(run, pin.ErrorCode ?? PinCheckResult.CliBinaryUntrusted);
            return false;
        }

        run.Executable = pin.ExecutablePath;

        var clone = await _clones.CreateAtCommitAsync(task.RepositoryId, taskRoot, task.Id, task.BaseSha, run.Token).ConfigureAwait(false);
        if (!clone.Ok || clone.ClonePath is null)
        {
            Fail(run, clone.ErrorCode ?? CloneAtCommitErrors.CloneFailed);
            return false;
        }

        if (!SamePath(clone.ClonePath, Path.Combine(taskRoot, CloneDirectoryName)))
        {
            // The clone manager resolved the root to somewhere else (a link on the path): never run an agent there.
            Fail(run, CodingTaskErrors.TaskRootUnsafe);
            return false;
        }

        run.ClonePath = clone.ClonePath;
        run.SourcePath = source.SourcePath;

        // SECFIX1 F5: the host git directory the agent's own allowed git reads (GIT_DIR) exists BEFORE the agent starts, and is the
        // same one that later builds the patch. The clone's .git is therefore never read by any git the agent can run.
        run.TrustedGit = new CodingTaskTrustedGit(_dataPaths.RootDirectory, taskRoot, run.SourcePath, task.BaseSha);
        var trustedError = await run.TrustedGit.InitAsync(run.Token).ConfigureAwait(false)
            ?? await run.TrustedGit.PrepareAgentViewAsync(run.ClonePath, run.Token).ConfigureAwait(false);
        if (trustedError is not null)
        {
            Fail(run, trustedError);
            return false;
        }

        var targets = _options.TripwireTargetsFactory is { } factory
            ? factory(_dataPaths, source.GitDir, run.ClonePath)
            : TripwireTargets.ForHost(_dataPaths, source.GitDir, run.ClonePath);
        run.Tripwire = new CodingTaskTripwire(targets, _approvals);
        run.Baseline = run.Tripwire.Take();
        return true;
    }

    /// <summary>Preparing -> Running and the agent process. False when the task was settled (and then it is not a success).</summary>
    private async Task<bool> LaunchAsync(Run run)
    {
        var task = run.Task;
        var limits = task.Limits;

        // No run without an audit trail: the start record is written (hashes and sizes only) before anything is launched.
        var audited = _notifier.Audit("start", "allow", task.Id, "run_started", new
        {
            repositoryId = task.RepositoryId,
            baseSha = task.BaseSha,
            resourceHash = task.ResourceHash,
            approvalId = task.RunApprovalId,
            promptLength = task.Prompt.Length,
            allowBuildTest = limits.AllowBuildTest,
            timeoutSeconds = (int)limits.Timeout.TotalSeconds,
            maxTurns = limits.MaxTurns,
            executableSha256 = _options.Executable.ExpectedSha256?.ToLowerInvariant(),
        });
        if (!audited)
        {
            Fail(run, CodingTaskErrors.AuditUnavailable);
            return false;
        }

        var settings = ClaudeCodeInvocation.BuildSettingsJson(limits, _dataPaths.RootDirectory);
        var arguments = ClaudeCodeInvocation.BuildArguments(limits, settings, _options.Model);
        var environment = CodingAgentTaskEnvironment.Build(_dataPaths.RootDirectory, run.EmptyGitConfig, run.TrustedGit!.GitDir, run.ClonePath, task.BaseSha);

        if (!Advance(run, CodingTaskStatus.Running))
        {
            return false;
        }

        // Running is persisted (and announced) before the process exists: a cancel, a stop or a closed gate that landed in that
        // window must keep the process from ever starting, so the token and the gate are consulted once more right here.
        if (Stopped(run))
        {
            return false;
        }

        // From here on the agent may have touched the host: every way out compares the tripwire (see SettleStopped).
        run.AgentLaunched = true;
        _notifier.AgentStarted(task);

        // The prompt goes through stdin only: it is in neither the arguments nor the environment.
        var result = await _executor.RunAsync(
            run.Executable,
            arguments,
            run.ClonePath,
            limits.Timeout,
            run.Token,
            _options.MaxOutputCharacters,
            CodingAgentTaskEnvironment.RealUserProfile(),
            task.Prompt,
            environment,
            requireJob: true).ConfigureAwait(false);
        run.Process = result;

        if (!result.Started)
        {
            run.AgentOutcome = CodingTaskNotifier.AgentOutcome.Failed;

            // The agent is marked as launched, so even a start failure compares the tripwire before the cleanup erases the evidence.
            SettleStopped(
                run,
                CodingTaskStatus.Failed,
                string.Equals(result.Error, "job_assignment_failed", StringComparison.Ordinal)
                    ? "job_assignment_failed"
                    : CodingTaskErrors.ProcessStartFailed);
            return false;
        }

        if (run.Token.IsCancellationRequested || string.Equals(result.Error, "annullato", StringComparison.Ordinal))
        {
            run.AgentOutcome = CodingTaskNotifier.AgentOutcome.Cancelled;
            Abort(run, CancelCode(run));
            return false;
        }

        if (result.Error is { } error && error.StartsWith("timeout", StringComparison.Ordinal))
        {
            run.AgentOutcome = CodingTaskNotifier.AgentOutcome.TimedOut;
            SettleStopped(run, CodingTaskStatus.TimedOut, CodingTaskErrors.Timeout);
            return false;
        }

        return true;
    }

    /// <summary>Running -> Collecting and everything the host does with the finished run. Ends in exactly one terminal status.</summary>
    private async Task CollectAsync(Run run)
    {
        var task = run.Task;
        var process = run.Process!;
        var ct = run.Token;

        if (!Advance(run, CodingTaskStatus.Collecting, t => t with { ExitCode = process.ExitCode, Duration = process.Duration }))
        {
            return;
        }

        // 1. Tripwire. Hard stop: nothing of this run survives. Owner review: keep the patch, never promote it.
        var (hard, review) = EvaluateTripwire(run);
        if (hard.Count > 0)
        {
            FailTampered(run, hard, review);
            return;
        }

        ct.ThrowIfCancellationRequested();

        // 2. What the agent says about its own run (untrusted, redacted, bounded).
        var summary = ClaudeCodeResultParser.Parse(process.Stdout, process.Stderr, _redactor);
        run.AgentSummary = summary;

        // The outcome of the AGENT run (what coding_agent.completed reports). It can differ from the final task status:
        // a cancel during collection, or a later host-side failure (patch, checks), settles the task another way.
        run.AgentOutcome = !summary.Parsed
            ? CodingTaskNotifier.AgentOutcome.ParseFailed
            : summary.IsError || process.ExitCode is not 0
                ? CodingTaskNotifier.AgentOutcome.Failed
                : CodingTaskNotifier.AgentOutcome.Succeeded;
        if (!summary.Parsed)
        {
            Fail(run, CodingTaskErrors.AgentOutputUnparseable);
            return;
        }

        var excerpt = Redact(summary.ResultExcerpt);
        if (summary.IsError || process.ExitCode is not 0)
        {
            Fail(run, CodingTaskErrors.AgentReportedError, t => t with { ResultExcerpt = excerpt });
            return;
        }

        // 3. The clone tree is scanned after the process tree is gone and before any git command looks at it.
        var scan = await Task.Run(() => CloneTreeScanner.Scan(run.ClonePath, _options.MaxScanEntries, _options.MaxScanTime), ct).ConfigureAwait(false);
        if (scan.ErrorCode is not null)
        {
            Fail(run, scan.ErrorCode);
            return;
        }

        // 4. The host's own git (trusted.git) builds the patch; the clone's .git is never used.
        var git = run.TrustedGit!;

        var patch = await git.BuildPatchAsync(run.ClonePath, task.Limits.MaxPatchBytes, task.Limits.MaxFilesChanged, ct).ConfigureAwait(false);
        if (patch.ErrorCode is not null)
        {
            Fail(run, patch.ErrorCode);
            return;
        }

        // 4b. The patch must stay inside the task's path scope (TASK-008). A violation is an owner-review finding like the
        // tripwire's: the patch is kept for inspection, but promotion is blocked for good.
        var pathViolations = CheckPathScope(task, patch.Files, out var invalidScope);
        if (invalidScope)
        {
            Fail(run, CodingTaskErrors.PathsInvalid);
            return;
        }

        if (pathViolations.Count > 0)
        {
            // A file name can look like a secret: redact each finding before it reaches the stored list and the audit copy of it.
            run.ReviewFindings = [.. run.ReviewFindings, .. CodingTaskPathScope.ToFindings(pathViolations).Select(Redact)];
        }

        var reviewFindings = run.ReviewFindings.Count == 0 ? null : Redact(string.Join(',', run.ReviewFindings));
        var blocked = run.ReviewFindings.Count > 0;
        string? reviewCode = review.Count > 0
            ? CodingTaskErrors.HostTamperSuspected
            : pathViolations.Count > 0 ? CodingTaskErrors.PatchPathsViolation : null;

        if (patch.PatchPath is null)
        {
            // Nothing changed: there is nothing to promote, and an empty patch can never be approved.
            Terminal(
                run,
                CodingTaskStatus.Quarantined,
                reviewCode ?? CodingTaskErrors.PatchEmpty,
                t => t with
                {
                    PatchBytes = 0,
                    FilesChanged = 0,
                    WriteTreeId = patch.WriteTreeId,
                    PromotionBlocked = true,
                    TripwireFindings = reviewFindings,
                    InputTokens = summary.InputTokens,
                    OutputTokens = summary.OutputTokens,
                    EstimatedCostUsd = summary.CostUsd,
                    NumTurns = summary.NumTurns,
                    ResultExcerpt = excerpt,
                },
                new Dictionary<string, object?> { ["patchBytes"] = 0, ["filesChanged"] = 0 });
            return;
        }

        run.PatchWritten = true;
        var bytes = ReadPatchOnce(patch.PatchPath, task.Limits.MaxPatchBytes);
        if (bytes is null)
        {
            Fail(run, CodingTaskErrors.PatchMissing);
            return;
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var flags = SensitivePathClassifier.Classify(
            patch.Files, Encoding.UTF8.GetString(bytes), patch.IgnoredUntracked, patch.IgnoredNotable, patch.IgnoredTruncated, _redactor);

        // 4c. The required checks (TASK-009), unless the task is already hard-stopped (that returned above). The patch is final
        // at this point: whatever a check does to the clone cannot change it.
        if (task.RequiredChecks is { Count: > 0 })
        {
            if (!await RunChecksAsync(run).ConfigureAwait(false))
            {
                return;
            }

            reviewFindings = run.ReviewFindings.Count == 0 ? null : Redact(string.Join(',', run.ReviewFindings));
            blocked = run.ReviewFindings.Count > 0;
            reviewCode ??= run.ReviewFindings.Any(CodingTaskCheckFindings.IsFinding) ? CodingTaskErrors.CheckNotPassed : null;
        }

        // 5. The last gate check, then Quarantined with everything recorded in the same compare-and-set.
        Terminal(
            run,
            CodingTaskStatus.Quarantined,
            reviewCode,
            t => t with
            {
                PatchSha256 = sha,
                PatchBytes = bytes.Length,
                FilesChanged = patch.Files.Count,
                PatchFiles = [.. patch.Files],
                WriteTreeId = patch.WriteTreeId,
                SensitiveFlags = flags,
                PromotionBlocked = blocked,
                TripwireFindings = reviewFindings,
                InputTokens = summary.InputTokens,
                OutputTokens = summary.OutputTokens,
                EstimatedCostUsd = summary.CostUsd,
                NumTurns = summary.NumTurns,
                ResultExcerpt = excerpt,
            },
            new Dictionary<string, object?>
            {
                ["patchSha256"] = sha,
                ["patchBytes"] = bytes.Length,
                ["filesChanged"] = patch.Files.Count,
                ["sensitiveFlagCount"] = flags.Count,
                ["promotionBlocked"] = blocked,
            },
            gated: true);
    }

    /// <summary>
    /// Runs the required checks in the finished clone and records their results on the run. False when the task was settled:
    /// a broker security incident discards the patch like a tripwire hard stop, a stop or cancel during a check fails the task
    /// (the results gathered so far, the interrupted one <c>cancelled</c>, are stored with it). A check that did not pass adds a
    /// <c>check_not_passed:&lt;id&gt;</c> owner-review finding: the patch is kept, promotion is blocked for good.
    /// </summary>
    private async Task<bool> RunChecksAsync(Run run)
    {
        if (_checks is null)
        {
            // Fail closed: never "no runner, so no checks, so promotable".
            Fail(run, CodingTaskErrors.RunnerFailed, detail: new Dictionary<string, object?> { ["reason"] = "checks_unavailable" });
            return false;
        }

        var outcome = await _checks.RunAsync(run.Task, run.ClonePath, () => _gate.ClosedReason() is not null, run.Token).ConfigureAwait(false);
        run.Checks = outcome.Results;

        if (outcome.SecurityIncident)
        {
            FailTampered(run, [outcome.HardStopFinding ?? CheckSecurityIncident], run.ReviewFindings);
            return false;
        }

        if (Stopped(run))
        {
            return false;
        }

        var notPassed = outcome.Results
            .Where(r => !string.Equals(r.Status, CodingTaskCheckStatuses.Passed, StringComparison.Ordinal))
            .Select(r => CodingTaskCheckFindings.NotPassed(r.CheckId));
        run.ReviewFindings = [.. run.ReviewFindings, .. notPassed];
        return true;
    }

    /// <summary>
    /// The files of the patch that leave the task's path scope; empty when the task has no scope. <paramref name="invalidScope"/>
    /// is true when the stored lists are not valid: the run must fail closed instead of going unchecked.
    /// </summary>
    private static IReadOnlyList<CodingTaskPathScope.Violation> CheckPathScope(CodingTaskRecord task, IReadOnlyList<string> files, out bool invalidScope)
    {
        invalidScope = false;
        if (task.AllowedPaths is null && task.ForbiddenPaths is null)
        {
            return [];
        }

        if (!CodingTaskPathScope.AreValid(task.AllowedPaths, task.ForbiddenPaths))
        {
            invalidScope = true;
            return [];
        }

        return CodingTaskPathScope.Create(task.AllowedPaths, task.ForbiddenPaths)!.Check(files);
    }

    // ------------------------------------------------------------------ tripwire

    /// <summary>
    /// Compares the tripwire and sorts the findings into the policy tiers. Log-only ones are kept for the finish audit and the
    /// owner-review ones on the run, so that <see cref="Terminal"/> records them whatever ends the run afterwards.
    /// </summary>
    private (List<string> Hard, List<string> Review) EvaluateTripwire(Run run)
    {
        var findings = CompareTripwire(run);
        run.TripwireCompared = true;
        run.InfoFindings = findings.Where(f => CodingTaskTripwirePolicy.TierOf(f) == CodingTaskTripwirePolicy.Tier.LogOnly).ToList();
        var review = findings.Where(f => CodingTaskTripwirePolicy.TierOf(f) == CodingTaskTripwirePolicy.Tier.OwnerReview).ToList();
        run.ReviewFindings = review;
        return (
            findings.Where(f => CodingTaskTripwirePolicy.TierOf(f) == CodingTaskTripwirePolicy.Tier.HardStop).ToList(),
            review);
    }

    /// <summary>A hard-stop finding: nothing of this run survives, promotion is blocked for good, the findings are recorded.</summary>
    private void FailTampered(Run run, List<string> hard, IReadOnlyList<string> review)
    {
        var all = hard.Concat(review).ToArray();
        var recorded = Redact(string.Join(',', all));
        Fail(
            run,
            CodingTaskErrors.HostTamperSuspected,
            t => t with { TripwireFindings = recorded, PromotionBlocked = true },
            new Dictionary<string, object?> { ["tripwire"] = all });
    }

    private List<string> CompareTripwire(Run run)
    {
        var raw = run.Tripwire!.Compare(run.Baseline!, run.Task.RunApprovalId);

        // The tripwire's own approvals finding is broader than needed: any owner action on another approval while a run is in
        // flight would trip it. Replace it with the narrower check below (fail closed on anything unreadable).
        var findings = raw.Where(f => !string.Equals(f, CodingTaskTripwire.ApprovalsChanged, StringComparison.Ordinal)).ToList();
        if (ApprovalsTampered(run))
        {
            findings.Add(CodingTaskTripwire.ApprovalsChanged);
        }

        findings.Sort(StringComparer.Ordinal);
        return findings;
    }

    /// <summary>
    /// True when approvals changed in a way the run cannot explain: a row disappeared, ANY coding_task row other than this
    /// run's own (its run approval and its own promotion approval) is new or changed, or another row became (or was created)
    /// Approved. New Pending rows of other kinds and Pending to Denied/Postponed changes of them are normal.
    /// Deliberately conservative: the owner approving (or cancelling) ANOTHER coding task while this run is in flight also
    /// blocks this patch's promotion, because that cannot be told apart from an agent forging an approval; the owner resubmits.
    /// </summary>
    private bool ApprovalsTampered(Run run)
    {
        var before = run.Baseline!.Approvals;
        if (before is null)
        {
            return true;
        }

        try
        {
            var own = new HashSet<string>(StringComparer.Ordinal) { run.Task.RunApprovalId };
            if (!string.IsNullOrEmpty(run.Task.PromotionApprovalId))
            {
                own.Add(run.Task.PromotionApprovalId);
            }

            var now = _approvals.ListAll();
            var currentIds = now.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);

            if (before.Keys.Any(id => !currentIds.Contains(id)))
            {
                return true;
            }

            foreach (var row in now)
            {
                if (own.Contains(row.Id))
                {
                    continue;
                }

                var known = before.TryGetValue(row.Id, out var was);
                if (known && string.Equals(was, row.State.ToString(), StringComparison.Ordinal))
                {
                    continue;
                }

                // New or changed, and not this run's own: any coding_task row at all is a finding.
                if (row.ActionKind.StartsWith("coding_task.", StringComparison.Ordinal))
                {
                    return true;
                }

                if (row.State == ApprovalState.Pending)
                {
                    continue;
                }

                if (known && row.State != ApprovalState.Approved
                    && !string.Equals(was, nameof(ApprovalState.Approved), StringComparison.Ordinal))
                {
                    continue;
                }

                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            return true;
        }
    }

    // ------------------------------------------------------------------ transitions

    /// <summary>True (and the task is settled) when a stop, a cancel or a closed gate forbids moving on.</summary>
    private bool Stopped(Run run)
    {
        if (run.Token.IsCancellationRequested)
        {
            Abort(run, CancelCode(run));
            return true;
        }

        if (_gate.ClosedReason() is { } closed)
        {
            Abort(run, closed);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The only way forward. The gate and the cancellation token are consulted FIRST, every time; a refused or lost transition
    /// leaves the task settled (or already settled by someone else) and returns false.
    /// </summary>
    private bool Advance(Run run, CodingTaskStatus to, Func<CodingTaskRecord, CodingTaskRecord>? mutate = null)
    {
        if (Stopped(run))
        {
            return false;
        }

        if (!_store.TryTransition(run.Task.Id, run.Status, to, mutate))
        {
            // Someone else settled it first (an owner cancel of a queued task): nothing more to do here.
            run.Status = _store.Get(run.Task.Id)?.Status ?? run.Status;
            return false;
        }

        run.Status = to;
        Notify(run);
        return true;
    }

    /// <summary>Ends the run because it was stopped: Failed from Collecting (a result must not outlive a stop), Cancelled before.</summary>
    private void Abort(Run run, string errorCode) =>
        SettleStopped(run, run.Status == CodingTaskStatus.Collecting ? CodingTaskStatus.Failed : CodingTaskStatus.Cancelled, errorCode);

    /// <summary>
    /// Ends a run that never produced a result (stopped, cancelled, timed out). A launched agent may have touched the host
    /// before it was stopped, and the cleanup that follows would hide it, so the tripwire is compared HERE, before cleanup:
    /// a hard-stop finding wins over the stop reason (Failed, <c>host_tamper_suspected</c>, promotion blocked, audited);
    /// anything else keeps the stop status, and <see cref="Terminal"/> records the owner-review findings (also those of a compare
    /// made earlier in the run) in the record and the finish audit.
    /// </summary>
    private void SettleStopped(Run run, CodingTaskStatus to, string errorCode, IReadOnlyDictionary<string, object?>? baseDetail = null)
    {
        List<string> hard = [];
        if (run.AgentLaunched && !run.TripwireCompared && run.Tripwire is not null && run.Baseline is not null)
        {
            try
            {
                (hard, _) = EvaluateTripwire(run);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The host cannot be vouched for: fail closed instead of reporting a clean stop.
                Fail(run, CodingTaskErrors.RunnerFailed, detail: new Dictionary<string, object?> { ["exception"] = ex.GetType().Name });
                return;
            }
        }

        if (hard.Count > 0)
        {
            FailTampered(run, hard, run.ReviewFindings);
            return;
        }

        Terminal(run, to, errorCode, detail: baseDetail);
    }

    private void Fail(Run run, string errorCode, Func<CodingTaskRecord, CodingTaskRecord>? mutate = null, IReadOnlyDictionary<string, object?>? detail = null) =>
        Terminal(run, CodingTaskStatus.Failed, errorCode, mutate, detail);

    /// <summary>
    /// One compare-and-set to a terminal (or Quarantined) status with the finish audit record and the change event. Whatever the
    /// status, the owner-review findings of the tripwire compare (if one ran) are merged, redacted, into the record's
    /// <c>TripwireFindings</c> and into the audit's <c>tripwire</c>: a failing or cancelled run must not hide them.
    /// </summary>
    private void Terminal(
        Run run,
        CodingTaskStatus to,
        string? errorCode,
        Func<CodingTaskRecord, CodingTaskRecord>? mutate = null,
        IReadOnlyDictionary<string, object?>? detail = null,
        bool gated = false)
    {
        // Quarantined is the one non-terminal outcome that must not follow a stop, hence the gate check right before the
        // compare-and-set. A stop that lands in the few microseconds between the two finds a Quarantined task, which is safe:
        // everything it holds (the patch, its hash) was complete and verified before this point, nothing is applied by it, and
        // promoting it needs a NEW owner approval whose handler refuses (and reverts) while the gate is closed.
        if (gated && Stopped(run))
        {
            return;
        }

        var code = errorCode is null ? null : Redact(errorCode);
        var from = run.Status;
        var moved = _store.TryTransition(
            run.Task.Id,
            from,
            to,
            t =>
            {
                var next = t with { ErrorCode = code };
                var settled = WithReviewFindings(mutate is null ? next : mutate(next) with { ErrorCode = code }, run.ReviewFindings);
                return run.Checks is null ? settled : settled with { Checks = run.Checks };
            });
        if (!moved)
        {
            run.Status = _store.Get(run.Task.Id)?.Status ?? run.Status;
            return;
        }

        run.Status = to;
        var finish = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["status"] = to.ToString(),
            ["from"] = from.ToString(),
            ["errorCode"] = code,
            ["informational"] = run.InfoFindings.ToArray(),
        };
        if (run.ReviewFindings.Count > 0)
        {
            finish["tripwire"] = run.ReviewFindings.ToArray();
        }

        if (run.Checks is not null)
        {
            // Id, status, exit code and duration only: the output never reaches the audit trail.
            finish["checks"] = run.Checks
                .Select(c => new { checkId = c.CheckId, status = c.Status, exitCode = c.ExitCode, durationMs = c.DurationMs })
                .ToArray();
        }

        if (detail is not null)
        {
            foreach (var (key, value) in detail)
            {
                finish[key] = value;
            }
        }

        var outcome = to switch
        {
            CodingTaskStatus.Quarantined => "allow",
            CodingTaskStatus.Cancelled => "denied",
            _ => "error",
        };
        _notifier.Audit("finish", outcome, run.Task.Id, code ?? to.ToString(), finish);
        Notify(run);
    }

    /// <summary>The record with the owner-review findings added (redacted, in order, no duplicates) to what it already lists.</summary>
    private CodingTaskRecord WithReviewFindings(CodingTaskRecord record, IReadOnlyList<string> review)
    {
        if (review.Count == 0)
        {
            return record;
        }

        var merged = (record.TripwireFindings ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        foreach (var finding in review.Select(Redact))
        {
            if (!merged.Contains(finding, StringComparer.Ordinal))
            {
                merged.Add(finding);
            }
        }

        return record with { TripwireFindings = string.Join(',', merged) };
    }

    /// <summary>
    /// The error code of a cancelled run: the reason recorded by whoever tripped the token (read while the registry entry still
    /// exists), else a host shutdown, else whatever the gate says.
    /// </summary>
    private string CancelCode(Run run)
    {
        var reason = _registry.GetReason(run.Task.Id);
        return reason switch
        {
            CodingTaskCancellationRegistry.EmergencyStopReason => CodingTaskErrors.EmergencyStopActive,
            "assistant_stop" => CodingTaskErrors.AssistantStop,
            "assistant_paused" => CodingTaskErrors.AssistantPaused,
            CodingTaskService.OwnerCancelReason => CodingTaskErrors.CancelledByOwner,
            not null => CodingTaskErrors.Cancelled,
            _ when run.HostToken.IsCancellationRequested => CodingTaskErrors.HostShutdown,
            _ => _gate.ClosedReason() ?? CodingTaskErrors.Cancelled,
        };
    }

    private void Notify(Run run)
    {
        if (_store.Get(run.Task.Id) is { } current)
        {
            _notifier.Changed(current);
        }
    }

    // ------------------------------------------------------------------ cleanup and helpers

    /// <summary>
    /// Deletes what the run created. A Quarantined task with a patch keeps only <c>result.patch</c>; every other outcome loses
    /// the whole task directory. Links are removed, never followed. A directory this run did not create is left alone.
    /// </summary>
    private void Cleanup(Run run)
    {
        try
        {
            run.PinHandle?.Dispose();
            if (!run.OwnsRoot)
            {
                return;
            }

            var ok = true;
            if (run.Status == CodingTaskStatus.Quarantined && run.PatchWritten)
            {
                ok &= SafeTreeDeleter.TryDelete(Path.Combine(run.TaskRoot, CloneDirectoryName));
                ok &= SafeTreeDeleter.TryDelete(Path.Combine(run.TaskRoot, TrustedGitDirectoryName));
                ok &= SafeTreeDeleter.TryDelete(run.EmptyGitConfig);
            }
            else
            {
                ok = SafeTreeDeleter.TryDelete(run.TaskRoot);
            }

            if (!ok)
            {
                // The startup reconcile removes whatever is left; the audit trail records that it happened.
                _notifier.Audit("finish", "error", run.Task.Id, "cleanup_incomplete", new { phase = "cleanup" });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _notifier.Audit("finish", "error", run.Task.Id, "cleanup_incomplete", new { phase = "cleanup" });
        }
    }

    private string Redact(string text) => string.IsNullOrEmpty(text) ? text : _redactor.Redact(text);

    private static byte[]? ReadPatchOnce(string path, long maxBytes)
    {
        try
        {
            if (LocalPathGuard.IsReparsePoint(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 0 || stream.Length > maxBytes)
            {
                return null;
            }

            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(a),
            Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Mutable state of one run; never shared between runs.</summary>
    private sealed class Run(CodingTaskRecord task, CancellationToken token, CancellationToken hostToken)
    {
        public CodingTaskRecord Task { get; } = task;

        public CancellationToken Token { get; } = token;

        public CancellationToken HostToken { get; } = hostToken;

        public CodingTaskStatus Status { get; set; } = CodingTaskStatus.Queued;

        public string TaskRoot { get; set; } = "";

        public bool OwnsRoot { get; set; }

        public string EmptyGitConfig { get; set; } = "";

        public string ClonePath { get; set; } = "";

        public string SourcePath { get; set; } = "";

        public CodingTaskTrustedGit? TrustedGit { get; set; }

        public string Executable { get; set; } = "";

        public FileStream? PinHandle { get; set; }

        public CodingTaskTripwire? Tripwire { get; set; }

        public TripwireSnapshot? Baseline { get; set; }

        public SafeProcessResult? Process { get; set; }

        /// <summary>How the agent run ended (a <see cref="CodingTaskNotifier.AgentOutcome"/>), once known; null derives it from the final status.</summary>
        public string? AgentOutcome { get; set; }

        /// <summary>What the agent reported about itself; only counts and sanitized tool names reach the event.</summary>
        public ClaudeRunSummary? AgentSummary { get; set; }

        public bool PatchWritten { get; set; }

        /// <summary>The executor is about to be (or was) called: from here the agent may have touched the host.</summary>
        public bool AgentLaunched { get; set; }

        /// <summary>The tripwire was already compared (and evaluated) for this run; a later stop does not repeat it.</summary>
        public bool TripwireCompared { get; set; }

        public IReadOnlyList<string> InfoFindings { get; set; } = [];

        /// <summary>Owner-review findings of the tripwire compare; empty until it ran. Terminal merges them into every ending.</summary>
        public IReadOnlyList<string> ReviewFindings { get; set; } = [];

        /// <summary>Results of the required checks; null until that phase ran. Terminal stores and audits them with every ending.</summary>
        public IReadOnlyList<CodingTaskCheckResult>? Checks { get; set; }
    }
}
