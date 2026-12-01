using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// Owner-facing operations on coding tasks and the approval wiring behind them (TASK-003c spec §2, §3, §8).
/// <para>
/// Nothing here runs the agent, applies a patch, commits or pushes: the service only moves a task through its
/// state machine, asks the owner for the two approvals (run, promote) and keeps the bytes the owner approved. The one
/// repository-changing step after adoption, the local merge of the task branch (TASK-011b, <c>CodingTaskService.Merge.cs</c>),
/// has its own separate approval and never pushes. A run is
/// approved against the hash of <c>(prompt, repository, base commit, provider, limits)</c>; a promotion against the hash of
/// <c>(patch bytes, tree id, base commit)</c>. Both approval types are strict: a missing or changed hash refuses the
/// approval. "Adopting" a patch means writing the exact approved bytes into the quarantine directory for the owner; the
/// source repository is never written by this code.
/// </para>
/// </summary>
public sealed partial class CodingTaskService
{
    internal const string RunActionKind = "coding_task.run";
    internal const string PromoteActionKind = "coding_task.promote";
    internal const string RunResourceType = "coding_task";
    internal const string PatchResourceType = "coding_task_patch";
    internal const string PatchFileName = "result.patch";
    internal const string OwnerCancelReason = "owner_cancel";

    private const string Actor = "coding_task";
    private const int CancelAttempts = 5;
    private const int MaxRequesterChars = 64;
    private const string DefaultRequester = "owner";

    private static readonly CodingTaskStatus[] OpenStatuses =
    [
        CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued, CodingTaskStatus.Preparing,
        CodingTaskStatus.Running, CodingTaskStatus.Collecting,
    ];

    private static readonly CodingTaskStatus[] InterruptedStatuses =
    [
        CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting,
    ];

    private readonly ICodingTaskStore _store;
    private readonly ApprovalsService _approvals;
    private readonly ApprovalStore _approvalStore;
    private readonly CodingTaskPaths _paths;
    private readonly CodingTaskCancellationRegistry _registry;
    private readonly CodingTaskQueue _queue;
    private readonly ICodingTaskGate _gate;
    private readonly IPermissionCheck _permissionCheck;
    private readonly ICodingTaskSourceRepositoryResolver _resolver;
    private readonly CodingTaskNotifier _notifier;
    private readonly CodingTaskRuntimeOptions _options;
    private readonly TimeProvider _time;
    private readonly CommandAllowlistProvider? _allowlist;
    private readonly CodingTaskBranchCommitter _committer;
    private readonly CodingTaskBranchMerger _merger;
    private readonly IFailureMemoryStore? _failureMemory;
    private readonly object _submitLock = new();

    public CodingTaskService(
        ICodingTaskStore store,
        ApprovalsService approvals,
        ApprovalStore approvalStore,
        CodingTaskPaths paths,
        CodingTaskCancellationRegistry registry,
        CodingTaskQueue queue,
        ICodingTaskGate gate,
        ICodingTaskSourceRepositoryResolver resolver,
        CodingTaskNotifier notifier,
        CodingTaskRuntimeOptions options,
        IPermissionCheck permissionCheck,
        TimeProvider? timeProvider = null,
        CommandAllowlistProvider? allowlist = null,
        IFailureMemoryStore? failureMemory = null)
        : this(store, approvals, approvalStore, paths, registry, queue, gate, resolver, notifier, options, permissionCheck, timeProvider, allowlist, committer: null, failureMemory)
    {
    }

    /// <param name="committer">The TASK-011a branch committer; tests substitute its git runner, production passes null.</param>
    internal CodingTaskService(
        ICodingTaskStore store,
        ApprovalsService approvals,
        ApprovalStore approvalStore,
        CodingTaskPaths paths,
        CodingTaskCancellationRegistry registry,
        CodingTaskQueue queue,
        ICodingTaskGate gate,
        ICodingTaskSourceRepositoryResolver resolver,
        CodingTaskNotifier notifier,
        CodingTaskRuntimeOptions options,
        IPermissionCheck permissionCheck,
        TimeProvider? timeProvider,
        CommandAllowlistProvider? allowlist,
        CodingTaskBranchCommitter? committer,
        IFailureMemoryStore? failureMemory = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(approvalStore);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(permissionCheck);

        _permissionCheck = permissionCheck;
        _store = store;
        _approvals = approvals;
        _approvalStore = approvalStore;
        _paths = paths;
        _registry = registry;
        _queue = queue;
        _gate = gate;
        _resolver = resolver;
        _notifier = notifier;
        _options = options;
        _time = timeProvider ?? TimeProvider.System;
        // Without an allowlist no check id can be resolved: a submit with required checks is refused (fail closed).
        _allowlist = allowlist;
        _committer = committer ?? new CodingTaskBranchCommitter(paths);
        _merger = new CodingTaskBranchMerger(paths);
        _failureMemory = failureMemory;

        // Strict by construction (type prefix "coding_task"): no provider or a changed hash refuses the approval.
        _approvals.RegisterHashProvider(RunResourceType, RunHashFor, strict: true);
        _approvals.RegisterHashProvider(PatchResourceType, PromotionHashFor, strict: true);
        _approvals.RegisterHandler(RunActionKind, RunApprovedAsync);
        _approvals.RegisterHandler(PromoteActionKind, PromoteApprovedAsync);
        _approvals.RegisterDenyHandler(RunActionKind, OnRunDenied);
        _approvals.RegisterDenyHandler(PromoteActionKind, OnPromotionDenied);
        RegisterMergeApproval();
    }

    // ------------------------------------------------------------------ submit

    /// <summary>
    /// Creates a task and its run approval. The approval's reason carries lengths and a hash prefix, never the prompt.
    /// Error codes: <c>platform_unsupported</c>, <c>emergency_stop_active</c>, <c>assistant_paused</c>, <c>assistant_not_running</c>, the request
    /// validation codes, <c>paths_invalid</c>, a source-repository code, <c>queue_full</c>.
    /// <paramref name="allowedPaths"/>/<paramref name="forbiddenPaths"/> (TASK-008) are the path scope of the patch: null means
    /// "not set" (no check), an empty allowed list means nothing may change. They are bound into the run hash the owner approves.
    /// <paramref name="requiredChecks"/> (TASK-009) are ids of allowlist entries of the task's repository to run in a container
    /// against the finished patch: null means "not set", an empty list is stored as such, and each id must resolve to a literal,
    /// container-sandboxed, network-free entry (<c>required_checks_invalid</c>, <c>check_unknown</c>, <c>check_not_sandboxed</c>,
    /// <c>check_not_literal</c>). They are bound into the run hash like the path scope.
    /// <paramref name="workOrderId"/> (TASK-012) optionally links the task to the WorkOrder it carries out (null = not linked); it must
    /// follow the WorkOrder id grammar (<c>work_order_id_invalid</c>) and is bound into the run hash like the path scope.
    /// </summary>
    public SubmitResult Submit(
        string prompt,
        bool allowBuildTest,
        string requestedBy,
        IReadOnlyList<string>? allowedPaths = null,
        IReadOnlyList<string>? forbiddenPaths = null,
        IReadOnlyList<string>? requiredChecks = null,
        string? workOrderId = null)
    {
        prompt ??= "";
        if (!_options.IsPlatformSupported())
        {
            return Rejected(CodingTaskErrors.PlatformUnsupported);
        }

        if (_gate.ClosedReason() is { } closed)
        {
            return Rejected(closed);
        }

        var id = CodingTaskIds.New();
        var limits = _options.Limits with { AllowBuildTest = allowBuildTest };
        var request = new CodingAgentTaskRequest(
            id, _paths.TaskRoot(id), prompt, CodingAgentTaskMode.ApprovedCodeChange, limits.Timeout, _options.MaxOutputCharacters);
        if (!CodingAgentTaskRequestValidator.TryValidate(request, out var invalid))
        {
            return Rejected(invalid);
        }

        if (!CodingTaskPathScope.AreValid(allowedPaths, forbiddenPaths))
        {
            return Rejected(CodingTaskErrors.PathsInvalid);
        }

        if (requiredChecks is not null && !AreValidCheckIds(requiredChecks))
        {
            return Rejected(CodingTaskErrors.RequiredChecksInvalid);
        }

        if (workOrderId is not null && !DevelopmentContractValidator.IsWorkOrderId(workOrderId))
        {
            return Rejected(CodingTaskErrors.WorkOrderIdInvalid);
        }

        var source = _resolver.Resolve();
        if (!source.Ok)
        {
            return Rejected(source.ErrorCode!);
        }

        if (requiredChecks is not null && ResolveCheckError(source.RepositoryId, requiredChecks) is { } checkError)
        {
            return Rejected(checkError);
        }

        // Own copies: the stored scope must not change if the caller mutates its lists afterwards.
        allowedPaths = allowedPaths?.ToArray();
        forbiddenPaths = forbiddenPaths?.ToArray();
        requiredChecks = requiredChecks?.ToArray();
        string hash;
        try
        {
            hash = CodingTaskHashing.RunHash(prompt, source.RepositoryId, source.MainSha, CodingAgentProvider.ClaudeCode, limits, allowedPaths, forbiddenPaths, requiredChecks, workOrderId);
        }
        catch (ArgumentException)
        {
            return Rejected("prompt_invalid_text");
        }

        // One submission at a time, so two concurrent submits cannot both pass the open-task cap.
        lock (_submitLock)
        {
            if (CountOpen() >= _options.MaxOpenTasks)
            {
                return Rejected(CodingTaskErrors.QueueFull);
            }

            var reason = $"Run coding task {id}: prompt of {prompt.Length} characters (hash {hash[..12]}), AllowBuildTest={allowBuildTest} (no effect: build/test run only in the container checks)";
            var approval = _approvals.Enqueue(
                ApprovalKind.Approval,
                RunResourceType + ":" + id,
                hash,
                RequesterLabel(requestedBy),
                reason,
                RunActionKind,
                JsonSerializer.Serialize(new { taskId = id, hash }),
                snapshotRequired: false,
                _options.ApprovalTtl);

            CodingTaskRecord record;
            try
            {
                record = CodingTaskRecord.CreatePending(
                    id, prompt, source.RepositoryId, source.MainSha, CodingAgentProvider.ClaudeCode, limits, approval.Id, _time.GetUtcNow(), allowedPaths, forbiddenPaths, requiredChecks, workOrderId);
                // Informational only: stored beside the task, never hashed, never given to the agent.
                record = record with { PriorFailures = PriorFailuresFor(id, source.RepositoryId) };
                _store.Insert(record);
            }
            catch (Exception)
            {
                // Never leave a Pending approval behind for a task that does not exist.
                _approvals.ResolveAsDenied(approval.Id, Actor, "task_not_created");
                throw;
            }

            _notifier.Audit("submit", "allow", id, "submitted", new
            {
                repositoryId = source.RepositoryId,
                baseSha = source.MainSha,
                resourceHash = hash,
                promptLength = prompt.Length,
                allowBuildTest,
                allowedPathCount = allowedPaths?.Count,
                forbiddenPathCount = forbiddenPaths?.Count,
                requiredCheckCount = requiredChecks?.Count,
                workOrderLinked = workOrderId is not null,
                approvalId = approval.Id,
            });
            _notifier.Changed(record);
            return new SubmitResult(record, approval, null);
        }
    }

    /// <summary>
    /// TASK-016: the failures remembered for the repository, newest first, snapshotted into the new task. Null when there is no
    /// failure memory or it cannot be read: a broken memory must never stop a task from being submitted (the error is audited
    /// by exception type only). Infrastructure failures (host restart, full queue) stay searchable but say nothing about the
    /// repository, so they are not part of the snapshot.
    /// </summary>
    private IReadOnlyList<PriorFailure>? PriorFailuresFor(string taskId, string repositoryId)
    {
        if (_failureMemory is null)
        {
            return null;
        }

        try
        {
            // One row per (repository, code): reading this many extra rows always leaves MaxPerTask meaningful ones.
            return _failureMemory.Recent(repositoryId, PriorFailure.MaxPerTask + InfrastructureFailureCodes.Length)
                .Where(entry => !InfrastructureFailureCodes.Contains(entry.Code, StringComparer.Ordinal))
                .Take(PriorFailure.MaxPerTask)
                .Select(PriorFailure.From)
                .ToArray();
        }
        catch (Exception ex)
        {
            _notifier.Audit("failure_memory_error", "error", taskId, "prior_failures_unavailable", new { exceptionType = ex.GetType().Name });
            return null;
        }
    }

    private static readonly string[] InfrastructureFailureCodes = [CodingTaskErrors.HostRestarted, CodingTaskErrors.QueueFull];

    private static SubmitResult Rejected(string errorCode) => new(null, null, errorCode);

    /// <summary>The ids follow the 007 check-id grammar and are unique (a repeated id would run the same container twice).</summary>
    private static bool AreValidCheckIds(IReadOnlyList<string> ids)
    {
        var errors = new List<string>();
        DevelopmentContractValidator.CheckCheckIds(ids, "required_checks", errors);
        return errors.Count == 0 && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count;
    }

    /// <summary>The error code of the first id that is not a usable check of <paramref name="repositoryId"/>, or null when all are.</summary>
    private string? ResolveCheckError(string repositoryId, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        if (_allowlist is null || !_allowlist.TryGetRepository(repositoryId, out var repository))
        {
            return CodingTaskErrors.CheckUnknown;
        }

        foreach (var id in ids)
        {
            var resolution = RequiredCheckResolver.Resolve(repository, id, out _);
            if (resolution != RequiredCheckResolution.Resolved)
            {
                return resolution switch
                {
                    RequiredCheckResolution.NotSandboxed => CodingTaskErrors.CheckNotSandboxed,
                    RequiredCheckResolution.NotLiteral => CodingTaskErrors.CheckNotLiteral,
                    _ => CodingTaskErrors.CheckUnknown,
                };
            }
        }

        return null;
    }

    private int CountOpen() =>
        _store.List(int.MaxValue).Count(t => Array.IndexOf(OpenStatuses, t.Status) >= 0);

    // ------------------------------------------------------------------ cancel

    /// <summary>
    /// Owner cancel. Before the run started the task is settled here; once it started the cancellation token of its run is
    /// tripped and the runner settles it. False when there is nothing left to cancel.
    /// </summary>
    public bool Cancel(string id)
    {
        for (var attempt = 0; attempt < CancelAttempts; attempt++)
        {
            var task = _store.Get(id);
            if (task is null)
            {
                return false;
            }

            switch (task.Status)
            {
                case CodingTaskStatus.PendingApproval:
                    // Settle the task first, then close the approval: an approve racing in between finds a task that
                    // is no longer pending (hash provider -> mismatch, handler -> no-op).
                    if (Settle(task, CodingTaskStatus.Cancelled, CodingTaskErrors.CancelledByOwner, "cancel"))
                    {
                        _approvals.ResolveAsDenied(task.RunApprovalId, Actor, "task_cancelled");
                        return true;
                    }

                    break;
                case CodingTaskStatus.Queued:
                    if (Settle(task, CodingTaskStatus.Cancelled, CodingTaskErrors.CancelledByOwner, "cancel"))
                    {
                        return true;
                    }

                    break;
                case CodingTaskStatus.Preparing:
                case CodingTaskStatus.Running:
                case CodingTaskStatus.Collecting:
                    if (_registry.Cancel(id, OwnerCancelReason))
                    {
                        _notifier.Audit("cancel", "denied", id, CodingTaskErrors.CancelledByOwner, new { phase = task.Status.ToString() });
                        return true;
                    }

                    if (_store.Get(id)?.Status == task.Status)
                    {
                        // Not running in this process (or already being cancelled): nothing more to do.
                        return false;
                    }

                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    /// <summary>Cancels every task still waiting in the queue (an emergency stop); running tasks are cancelled by the registry.</summary>
    public int CancelQueued(string errorCode)
    {
        var count = 0;
        foreach (var task in _store.List(int.MaxValue).Where(t => t.Status == CodingTaskStatus.Queued))
        {
            if (Settle(task, CodingTaskStatus.Cancelled, errorCode, "cancel"))
            {
                count++;
            }
        }

        return count;
    }

    // ------------------------------------------------------------------ run approval

    private string? RunHashFor(string taskId)
    {
        try
        {
            // Any known task, whatever its status: a concurrent second approve of the same approval must lose on the
            // approval's own compare-and-set (AlreadyResolved), not on a missing hash. The handler re-checks the status,
            // and an approval that is no longer Pending can never start a run.
            var task = _store.Get(taskId);
            if (task is null)
            {
                return null;
            }

            var source = _resolver.Resolve();
            if (!source.Ok || !string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal))
            {
                return null;
            }

            // The CURRENT tip of main: if it moved since the owner was asked, the hash differs and the approval refuses.
            return CodingTaskHashing.RunHash(task.Prompt, source.RepositoryId, source.MainSha, task.Provider, task.Limits, task.AllowedPaths, task.ForbiddenPaths, task.RequiredChecks, task.WorkOrderId);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException or SqliteException)
        {
            return null;
        }
    }

    /// <summary>The <c>coding_task.run</c> handler: runs only after the approval layer verified the hash and won the approve race.</summary>
    private Task<object?> RunApprovedAsync(string payloadJson, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out var payloadHash))
        {
            throw new InvalidOperationException("The coding_task.run payload is invalid.");
        }

        var task = _store.Get(taskId);
        if (task is null || task.Status != CodingTaskStatus.PendingApproval)
        {
            // Cancelled or expired between the hash check and here: nothing to start.
            return Task.FromResult<object?>(new { taskId, started = false });
        }

        if (!ConstantTimeEquals(payloadHash, task.ResourceHash) || !task.HasConsistentResourceHash())
        {
            Settle(task, CodingTaskStatus.Cancelled, CodingTaskErrors.HashChanged, "cancel");
            return Task.FromResult<object?>(new { taskId, started = false });
        }

        if (_gate.ClosedReason() is { } closed)
        {
            Settle(task, CodingTaskStatus.Cancelled, closed, "cancel");
            return Task.FromResult<object?>(new { taskId, started = false });
        }

        if (!_store.TryTransition(taskId, CodingTaskStatus.PendingApproval, CodingTaskStatus.Queued))
        {
            return Task.FromResult<object?>(new { taskId, started = false });
        }

        var queued = _store.Get(taskId) ?? task;
        _notifier.Audit("approve", "approved", taskId, "run_approved", new { approvalId = task.RunApprovalId, resourceHash = task.ResourceHash });
        _notifier.Changed(queued);

        // Ids of tasks cancelled while queued linger in the channel until the worker skips them: a full channel is
        // drained of those before it is called full, so stale ids can never turn a legitimate approval into queue_full.
        if (!_queue.TryEnqueue(taskId, IsStillQueued))
        {
            Settle(queued, CodingTaskStatus.Failed, CodingTaskErrors.QueueFull, "finish");
        }

        return Task.FromResult<object?>(new { taskId, started = true });
    }

    /// <summary>
    /// The caller's name as it is persisted in the approval row: redacted (a caller must never get a secret stored through
    /// this field), control characters dropped and bounded. Empty or unredactable input becomes the default owner label.
    /// </summary>
    private static string RequesterLabel(string? requestedBy)
    {
        if (string.IsNullOrWhiteSpace(requestedBy))
        {
            return DefaultRequester;
        }

        var redacted = CodingTaskRedactor.Default.RedactChunked(requestedBy.Trim());
        if (!redacted.Complete)
        {
            return DefaultRequester;
        }

        var text = new string(redacted.Text.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length > MaxRequesterChars)
        {
            text = char.IsHighSurrogate(text[MaxRequesterChars - 1]) ? text[..(MaxRequesterChars - 1)] : text[..MaxRequesterChars];
        }

        return text.Length == 0 ? DefaultRequester : text;
    }

    private bool IsStillQueued(string taskId) => _store.Get(taskId)?.Status == CodingTaskStatus.Queued;

    /// <summary>True while the task is approved and waiting for the worker (used by the worker to hold it back during a pause).</summary>
    internal bool IsQueued(string taskId) => IsStillQueued(taskId);

    private void OnRunDenied(string approvalId, string payloadJson)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out _))
        {
            return;
        }

        var task = _store.Get(taskId);
        if (task is not null && task.Status == CodingTaskStatus.PendingApproval
            && string.Equals(task.RunApprovalId, approvalId, StringComparison.Ordinal))
        {
            Settle(task, CodingTaskStatus.Denied, null, "cancel");
        }
    }

    // ------------------------------------------------------------------ promotion

    /// <summary>
    /// Puts the quarantined patch up for the owner's promotion approval. The patch is read once and its SHA-256 must still
    /// match the one recorded when it was produced. No promotion approval is created while the gate is closed (emergency
    /// stop, paused or offline assistant). Error codes (in this order): <c>task_not_found</c>; for a task that is not
    /// quarantined <c>promotion_blocked</c> (when its promotion was blocked for good) or else <c>not_quarantined</c>;
    /// then <c>patch_empty</c>, <c>promotion_blocked</c>, <c>patch_missing</c>, the gate's stop code
    /// (<c>emergency_stop_active</c> / <c>assistant_paused</c> / <c>assistant_not_running</c>), <c>patch_missing</c> (file unreadable) and
    /// <c>patch_tampered</c>.
    /// </summary>
    public PromotionRequestResult RequestPromotion(string id)
    {
        var task = _store.Get(id);
        if (task is null)
        {
            return new PromotionRequestResult(null, CodingTaskErrors.TaskNotFound);
        }

        if (task.Status != CodingTaskStatus.Quarantined)
        {
            // A task whose promotion was blocked for good (a hard-stop tripwire failure keeps the flag) says so directly.
            return new PromotionRequestResult(
                task, task.PromotionBlocked ? CodingTaskErrors.PromotionBlocked : CodingTaskErrors.NotQuarantined);
        }

        if (task.PatchBytes is null or 0)
        {
            return new PromotionRequestResult(task, CodingTaskErrors.PatchEmpty);
        }

        if (task.PromotionBlocked)
        {
            return new PromotionRequestResult(task, CodingTaskErrors.PromotionBlocked);
        }

        if (task.PatchSha256 is null || task.WriteTreeId is null)
        {
            return new PromotionRequestResult(task, CodingTaskErrors.PatchMissing);
        }

        if (_gate.ClosedReason() is { } closed)
        {
            // Stopped: no approval row is created (the handler would refuse it anyway, but a stop leaves nothing behind).
            return new PromotionRequestResult(task, closed);
        }

        var bytes = ReadPatchOnce(task);
        if (bytes is null)
        {
            return new PromotionRequestResult(task, CodingTaskErrors.PatchMissing);
        }

        if (!ConstantTimeEquals(Convert.ToHexStringLower(SHA256.HashData(bytes)), task.PatchSha256))
        {
            return new PromotionRequestResult(task, CodingTaskErrors.PatchTampered);
        }

        var hash = CodingTaskHashing.PromotionHash(bytes, task.WriteTreeId, task.BaseSha);
        var flags = task.SensitiveFlags.Count == 0 ? "none" : string.Join(',', task.SensitiveFlags);
        var reason = $"Adopt the patch of coding task {task.Id}: {bytes.Length} bytes, {task.FilesChanged ?? 0} files, sensitive flags: {flags}";
        var approval = _approvals.Enqueue(
            ApprovalKind.Promotion,
            PatchResourceType + ":" + task.Id,
            hash,
            Actor,
            reason,
            PromoteActionKind,
            JsonSerializer.Serialize(new { taskId = task.Id, hash }),
            snapshotRequired: false,
            _options.ApprovalTtl);

        if (!_store.TryTransition(task.Id, CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, t => t with { PromotionApprovalId = approval.Id }))
        {
            _approvals.ResolveAsDenied(approval.Id, Actor, "task_not_promotable");
            var current = _store.Get(id);
            return new PromotionRequestResult(
                current,
                current?.PromotionBlocked == true ? CodingTaskErrors.PromotionBlocked : CodingTaskErrors.NotQuarantined);
        }

        var pending = _store.Get(id) ?? task;
        _notifier.Audit("promote", "allow", task.Id, "promotion_requested", new
        {
            phase = "requested",
            approvalId = approval.Id,
            patchSha256 = task.PatchSha256,
            patchBytes = bytes.Length,
            resourceHash = hash,
        });
        _notifier.Changed(pending);
        return new PromotionRequestResult(pending, null);
    }

    private string? PromotionHashFor(string taskId)
    {
        try
        {
            var task = _store.Get(taskId);
            if (task is null || task.Status != CodingTaskStatus.PromotionPending || task.PromotionBlocked
                || task.PatchSha256 is null || task.WriteTreeId is null)
            {
                return null;
            }

            var bytes = ReadPatchOnce(task);
            if (bytes is null || !ConstantTimeEquals(Convert.ToHexStringLower(SHA256.HashData(bytes)), task.PatchSha256))
            {
                return null;
            }

            return CodingTaskHashing.PromotionHash(bytes, task.WriteTreeId, task.BaseSha);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException or SqliteException)
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>coding_task.promote</c> handler. The approval layer already verified the hash, but the bytes are read ONCE here
    /// and re-hashed; exactly those bytes are committed on the new branch <c>rz/&lt;id&gt;</c> of the source repository
    /// (<see cref="CodingTaskBranchCommitter"/>: the tree must equal the approved write-tree id, otherwise nothing is kept) and
    /// written to the quarantine directory, so what the owner approved is what is adopted even if the file changes between the
    /// check and now. The branch is the ONLY change to the source repository: no merge, no push, the owner's branch and work
    /// tree are untouched. Any failure puts the task back to Quarantined (blocked when the patch itself was altered or does not
    /// give the approved tree) and throws, so the approval is reported as failed; a branch this call created is removed again.
    /// </summary>
    public async Task<object?> PromoteApprovedAsync(string payloadJson, CancellationToken cancellationToken)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out var payloadHash))
        {
            throw new InvalidOperationException("The coding_task.promote payload is invalid.");
        }

        var task = _store.Get(taskId);
        if (task is null || task.Status != CodingTaskStatus.PromotionPending || task.PromotionBlocked
            || task.PatchSha256 is null || task.WriteTreeId is null)
        {
            throw new InvalidOperationException("The coding task is not awaiting a promotion.");
        }

        if (_gate.ClosedReason() is { } closed)
        {
            Revert(task, closed);
            throw new InvalidOperationException("Promotion refused: " + closed);
        }

        var bytes = ReadPatchOnce(task);
        if (bytes is null)
        {
            Block(task, CodingTaskErrors.PatchMissing);
            throw new InvalidOperationException("The quarantined patch is missing.");
        }

        var rehashed = CodingTaskHashing.PromotionHash(bytes, task.WriteTreeId, task.BaseSha);
        if (!ConstantTimeEquals(Convert.ToHexStringLower(SHA256.HashData(bytes)), task.PatchSha256)
            || !ConstantTimeEquals(rehashed, payloadHash))
        {
            Block(task, CodingTaskErrors.PatchTampered);
            throw new InvalidOperationException("The quarantined patch changed after it was approved.");
        }

        // The source repository is resolved again now (never remembered from the run); an unknown or different one is refused.
        var source = _resolver.Resolve();
        if (!source.Ok || !string.Equals(source.RepositoryId, task.RepositoryId, StringComparison.Ordinal))
        {
            Revert(task, CodingTaskErrors.RepositoryUnavailable);
            throw new InvalidOperationException("Promotion refused: " + CodingTaskErrors.RepositoryUnavailable);
        }

        // The gate is checked once more right before the branch is created: the approval may have waited a while.
        if (_gate.ClosedReason() is { } closedNow)
        {
            Revert(task, closedNow);
            throw new InvalidOperationException("Promotion refused: " + closedNow);
        }

        // PERMREAL1F: git_commit is asked before anything is committed (the committer asks again right before the ref moves). Off: the task goes back to
        // quarantine with a visible code, no ref moves; the denial itself is audited by the permission check.
        var gitCommit = GitCommitGate.CheckSelfInitiative(_permissionCheck, "git_commit.promote", task.Id);
        if (!gitCommit.Allowed)
        {
            Revert(task, CodingTaskErrors.GitCommitDenied);
            throw new InvalidOperationException("Promotion refused: " + GitCommitGate.DeniedText(gitCommit));
        }

        BranchCommitResult commit;
        try
        {
            commit = await _committer.CommitAsync(
                task, bytes, source, () => GitCommitGate.DeniedCodeOrNull(_permissionCheck, "git_commit.promote", task.Id), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Revert(task, CodingTaskErrors.OperationAborted);
            throw;
        }

        if (!commit.Ok)
        {
            var code = commit.ErrorCode!;
            if (code is CodingTaskErrors.BaseMissing or CodingTaskErrors.CommitTreeMismatch)
            {
                Block(task, code);
            }
            else
            {
                Revert(task, code);
            }

            throw new InvalidOperationException("The approved patch could not be committed: " + code);
        }

        var target = Path.Combine(_paths.QuarantineDir(taskId), PatchFileName);
        var created = false;
        var adoptedNow = false;
        try
        {
            try
            {
                WriteQuarantineCopy(taskId, target, bytes, out created);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Revert(task, "quarantine_write_failed");
                throw new InvalidOperationException("The patch could not be written to quarantine.", ex);
            }

            try
            {
                adoptedNow = _store.TryTransition(
                    taskId, CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted,
                    t => t with { CommitBranch = commit.Branch, CommitSha = commit.CommitSha });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or SqliteException)
            {
                throw new InvalidOperationException("The coding task could not be marked as adopted.", ex);
            }

            if (!adoptedNow)
            {
                throw new InvalidOperationException("The coding task changed during the promotion.");
            }
        }
        finally
        {
            if (!adoptedNow)
            {
                // ANY exit that did not adopt the task (also an unexpected exception or a cancellation) takes the branch back.
                if (created)
                {
                    SafeTreeDeleter.TryDelete(target);
                }

                await RollBackBranchAsync(task, commit, source).ConfigureAwait(false);
            }
        }

        SafeTreeDeleter.TryDelete(_paths.TaskRoot(taskId));
        _notifier.Audit("adopt", "approved", taskId, "adopted", new
        {
            approvalId = task.PromotionApprovalId,
            patchSha256 = task.PatchSha256,
            patchBytes = bytes.Length,
            resourceHash = rehashed,
            branch = commit.Branch,
            commitSha = commit.CommitSha,
        });
        if (_store.Get(taskId) is { } adopted)
        {
            _notifier.Changed(adopted);
        }

        return new { taskId, adopted = true, commitBranch = commit.Branch, commitSha = commit.CommitSha };
    }

    /// <summary>Removes the branch this promotion created when a later step failed (only while it still points at that commit).</summary>
    private async Task RollBackBranchAsync(CodingTaskRecord task, BranchCommitResult commit, SourceRepositoryResolution source)
    {
        if (await _committer.DeleteBranchAsync(task.Id, commit.CommitSha!, source).ConfigureAwait(false))
        {
            return;
        }

        _notifier.Audit("promote", "error", task.Id, "branch_rollback_failed", new { branch = commit.Branch, commitSha = commit.CommitSha });
    }

    private void WriteQuarantineCopy(string taskId, string target, byte[] bytes, out bool created)
    {
        created = false;
        var directory = _paths.QuarantineDir(taskId);
        Directory.CreateDirectory(directory);

        // The directory and its two parents (coding-tasks, quarantine) must be real directories, not planted links.
        var current = directory;
        for (var i = 0; i < 3 && current is not null; i++)
        {
            if (LocalPathGuard.IsReparsePoint(current))
            {
                throw new IOException("The quarantine directory is not a plain directory.");
            }

            current = Path.GetDirectoryName(current);
        }

        // CreateNew: an existing file (or link) is never overwritten or followed.
        try
        {
            CreateQuarantineFile(target, bytes, out created);
        }
        catch (IOException) when (!created && Path.Exists(target) && HoldsExactly(target, bytes))
        {
            // A leftover of an earlier promotion that failed after this write: the very bytes the owner approved, so it is
            // accepted as is (and, not created by this call, never deleted by it).
        }
        catch (IOException) when (!created && File.Exists(target) && !LocalPathGuard.IsReparsePoint(target))
        {
            // A different plain file already sits where the patch goes (a truncated or altered leftover). It is moved aside,
            // never overwritten, deleted or followed, so the promotion is not stuck forever; the rename is audited. Anything
            // else (a link, a directory) is not handled here and still refuses the promotion.
            var stale = target + ".stale-" + Guid.NewGuid().ToString("N");
            File.Move(target, stale, overwrite: false);
            _notifier.Audit("promote", "allow", taskId, "stale_quarantine_renamed", new { staleName = Path.GetFileName(stale) });
            CreateQuarantineFile(target, bytes, out created);
        }
    }

    private static void CreateQuarantineFile(string target, byte[] bytes, out bool created)
    {
        created = false;
        using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        created = true;
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>True when <paramref name="path"/> is a plain file (not a link) whose content equals <paramref name="expected"/>.</summary>
    private static bool HoldsExactly(string path, byte[] expected)
    {
        try
        {
            if (LocalPathGuard.IsReparsePoint(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != expected.Length)
            {
                return false;
            }

            var actual = new byte[expected.Length];
            stream.ReadExactly(actual);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void OnPromotionDenied(string approvalId, string payloadJson)
    {
        if (!TryParsePayload(payloadJson, out var taskId, out _))
        {
            return;
        }

        var task = _store.Get(taskId);
        if (task is not null && task.Status == CodingTaskStatus.PromotionPending
            && string.Equals(task.PromotionApprovalId, approvalId, StringComparison.Ordinal))
        {
            Settle(task, CodingTaskStatus.Quarantined, task.ErrorCode, "promote");
        }
    }

    /// <summary>PromotionPending back to Quarantined, keeping the patch promotable (a transient refusal).</summary>
    private void Revert(CodingTaskRecord task, string code)
    {
        // PERMREAL1F: a permission refusal is shown on the task (the code, never text); every other revert keeps its record as before.
        Func<CodingTaskRecord, CodingTaskRecord>? mutate = code == CodingTaskErrors.GitCommitDenied ? t => t with { ErrorCode = code } : null;
        if (_store.TryTransition(task.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Quarantined, mutate))
        {
            _notifier.Audit("promote", "error", task.Id, code, new { phase = "reverted" });
            if (_store.Get(task.Id) is { } reverted)
            {
                _notifier.Changed(reverted);
            }
        }
    }

    /// <summary>PromotionPending back to Quarantined with promotion blocked for good: the patch can no longer be trusted.</summary>
    private void Block(CodingTaskRecord task, string code)
    {
        if (_store.TryTransition(
                task.Id, CodingTaskStatus.PromotionPending, CodingTaskStatus.Quarantined,
                t => t with { PromotionBlocked = true, ErrorCode = code }))
        {
            if (task.PromotionApprovalId is { } approvalId)
            {
                _approvals.ResolveAsDenied(approvalId, Actor, code);
            }

            _notifier.Audit("promote", "error", task.Id, code, new { phase = "blocked" });
            if (_store.Get(task.Id) is { } blocked)
            {
                _notifier.Changed(blocked);
            }
        }
    }

    // ------------------------------------------------------------------ discard

    /// <summary>Discards a quarantined patch and deletes its files. False when the task is not (or no longer) Quarantined.</summary>
    public bool Discard(string id)
    {
        var task = _store.Get(id);
        if (task is null || !_store.TryTransition(id, CodingTaskStatus.Quarantined, CodingTaskStatus.Discarded))
        {
            return false;
        }

        SafeTreeDeleter.TryDelete(_paths.TaskRoot(id));
        _notifier.Audit("discard", "allow", id, "discarded", new { patchSha256 = task.PatchSha256 });
        if (_store.Get(id) is { } discarded)
        {
            _notifier.Changed(discarded);
        }

        return true;
    }

    // ------------------------------------------------------------------ restart and expiry

    /// <summary>
    /// Run once at host start, before the worker takes work: a task that was in flight when the host died has no process any
    /// more and must not be resumed, so it fails with <c>host_restarted</c>. Every directory under the task root that does not
    /// belong to a task still holding a patch (Quarantined, PromotionPending) is deleted; links are removed, never followed.
    /// </summary>
    public void ReconcileOnStartup()
    {
        foreach (var task in _store.List(int.MaxValue).Where(t => Array.IndexOf(InterruptedStatuses, t.Status) >= 0))
        {
            Settle(task, CodingTaskStatus.Failed, CodingTaskErrors.HostRestarted, "finish");
        }

        var root = _paths.Root;
        if (!Directory.Exists(root) || LocalPathGuard.IsReparsePoint(root))
        {
            return;
        }

        // A link anywhere in the path of the root (the work directory included) would turn the deletion below into a delete
        // inside the link target: refuse and leave a trace instead.
        if (!_paths.IsRootLinkFree())
        {
            _notifier.Audit("reconcile", "error", "-", CodingTaskErrors.TaskRootUnsafe, new { phase = "root_linked" });
            return;
        }

        var keep = _store.List(int.MaxValue)
            .Where(t => t.Status is CodingTaskStatus.Quarantined or CodingTaskStatus.PromotionPending)
            .Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            var name = Path.GetFileName(entry);
            if (keep.Contains(name) && Directory.Exists(entry) && !LocalPathGuard.IsReparsePoint(entry))
            {
                continue;
            }

            SafeTreeDeleter.TryDelete(entry);
        }
    }

    /// <summary>
    /// Settles tasks whose approval can no longer be answered: an expired (or lost) run approval ends the task as Expired,
    /// an expired or closed promotion approval returns the task to Quarantined so it can be offered again. The task is moved
    /// first and the approval closed second, so the deny hook finds nothing left to do. Returns how many tasks were settled.
    /// </summary>
    public int ExpireDue(DateTimeOffset now)
    {
        var settled = 0;
        foreach (var task in _store.List(int.MaxValue))
        {
            if (task.Status == CodingTaskStatus.PendingApproval)
            {
                settled += ExpireRunApproval(task, now) ? 1 : 0;
            }
            else if (task.Status == CodingTaskStatus.PromotionPending)
            {
                settled += ExpirePromotionApproval(task, now) ? 1 : 0;
            }
            else if (task.Status == CodingTaskStatus.Adopted && task.Merge?.State == CodingTaskMergeStates.PendingApproval)
            {
                settled += ExpireMergeApproval(task, now) ? 1 : 0;
            }
        }

        return settled;
    }

    private bool ExpireRunApproval(CodingTaskRecord task, DateTimeOffset now)
    {
        var approval = _approvalStore.Get(task.RunApprovalId);
        if (approval is { State: ApprovalState.Denied })
        {
            // The deny hook was lost (crash between the state change and the hook): reconcile.
            return Settle(task, CodingTaskStatus.Denied, null, "cancel");
        }

        if (approval is not null && !(approval.State is ApprovalState.Pending or ApprovalState.Approved && IsExpired(approval, now)))
        {
            return false;
        }

        var moved = Settle(task, CodingTaskStatus.Expired, CodingTaskErrors.ApprovalExpired, "cancel");
        if (moved)
        {
            _approvals.ResolveAsDenied(task.RunApprovalId, Actor, "expired");
        }

        return moved;
    }

    private bool ExpirePromotionApproval(CodingTaskRecord task, DateTimeOffset now)
    {
        var approval = task.PromotionApprovalId is { } id ? _approvalStore.Get(id) : null;
        if (approval is { State: ApprovalState.Pending or ApprovalState.Approved } && !IsExpired(approval, now))
        {
            return false;
        }

        var resolved = approval is { State: ApprovalState.Pending } && _approvals.ResolveAsDenied(approval.Id, Actor, "expired");
        var reverted = Settle(task, CodingTaskStatus.Quarantined, task.ErrorCode, "promote");
        return resolved || reverted;
    }

    private static bool IsExpired(ApprovalRecord approval, DateTimeOffset now) =>
        !DateTimeOffset.TryParse(approval.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt)
        || expiresAt <= now;

    // ------------------------------------------------------------------ helpers

    /// <summary>One compare-and-set transition from the task's current status, with the audit record and the change event.</summary>
    private bool Settle(CodingTaskRecord task, CodingTaskStatus to, string? errorCode, string auditAction)
    {
        if (!_store.TryTransition(task.Id, task.Status, to, t => t with { ErrorCode = errorCode }))
        {
            return false;
        }

        var outcome = to is CodingTaskStatus.Failed or CodingTaskStatus.Expired ? "error" : "denied";
        _notifier.Audit(auditAction, to == CodingTaskStatus.Quarantined ? "allow" : outcome, task.Id, errorCode ?? to.ToString(), new { from = task.Status.ToString(), to = to.ToString() });
        if (_store.Get(task.Id) is { } updated)
        {
            _notifier.Changed(updated);
        }

        return true;
    }

    private byte[]? ReadPatchOnce(CodingTaskRecord task)
    {
        try
        {
            var taskRoot = _paths.TaskRoot(task.Id);
            var path = Path.Combine(taskRoot, PatchFileName);
            // The work directory anchors the check, exactly like CodingTaskPatchReader: every directory between it and the patch
            // (coding-tasks, the task root) must be a real one, or a swapped link could serve another file as the patch.
            if (!_paths.IsRootLinkFree() || LocalPathGuard.HasLinkedAncestor(_paths.WorkDirectory, Path.GetFullPath(path)))
            {
                return null;
            }

            // IsReparsePoint is true for a missing path, so a missing patch is refused here too.
            if (LocalPathGuard.IsReparsePoint(taskRoot) || LocalPathGuard.IsReparsePoint(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 || stream.Length > task.Limits.MaxPatchBytes)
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

    private static bool TryParsePayload(string json, out string taskId, out string hash)
    {
        taskId = "";
        hash = "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            taskId = document.RootElement.GetProperty("taskId").GetString() ?? "";
            hash = document.RootElement.GetProperty("hash").GetString() ?? "";
            return CodingTaskIds.IsValid(taskId) && hash.Length > 0;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool ConstantTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
