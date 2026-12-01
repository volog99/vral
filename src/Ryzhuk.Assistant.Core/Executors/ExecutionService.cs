using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Cache;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Security.Grants;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>
/// The single door to every executor (EXEC1a). A run passes, in this order: package validation, executor and capability, the executor's
/// own package check (a key never travels in a prompt), availability, the estimate against the package budget, the policy engine, and
/// for a pay-per-use executor the owner's spend limits under the same spend gate as the strong chat model; a policy or spend limit that
/// asks becomes ONE owner approval. Only then does the executor run, its cost is booked once, its output becomes an artifact and the
/// run is recorded. Nothing here is optional per executor, so a new executor cannot skip a gate. The audit gets ids, codes and cost only.
/// </summary>
public sealed partial class ExecutionService
{
    public const string ApprovalActionKind = "executor.run";

    /// <summary>EXEC2a: the owner is asked because no executor could take the work; approving only acknowledges it (nothing runs).</summary>
    public const string OwnerRequestActionKind = "executor.owner_request";

    /// <summary>The reason code of the result that carries an owner request (nothing ran).</summary>
    public const string OwnerRequestReason = "owner_request";

    public const string SecretReason = "secret_in_package";

    private const string OverPackageBudgetReason = "over_package_budget";
    private const string ExcludedByOwnerReason = "excluded_by_owner";

    public const string RuleOfTwoCode = "rule_of_two";

    /// <summary>EXEC2c: the reason code of a run handed to a provider batch queue (status Submitted until the background poller completes it).</summary>
    public const string DeferredReason = "deferred";

    /// <summary>EXEC2 review: the reason code of a package that asks for the deferred path while it is closed.</summary>
    public const string DeferredDisabledReason = "deferred_disabled";

    private const string NoExecutor = "-";
    private const string ApprovalResourceType = "executor";
    private const int MinSecretLengthToScan = 8;
    private const int MaxTrackedCacheRuns = 1024;
    private const int PreviewChars = 60;
    private const int HashPrefixChars = 12;

    private static readonly Regex LongToken = new(@"[A-Za-z0-9_\-\.]{20,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly ExecutorRegistry _registry;
    private readonly ExecutionStore _store;
    private readonly StrongModelGateway _gateway;
    private readonly BudgetService _budget;
    private readonly CallCache? _cache;
    private readonly ApprovalsService _approvals;
    private readonly AuditLedger _audit;
    private readonly IExecutorPolicyGate _policy;
    private readonly InfrastructureCredentialStore _credentials;
    private readonly OwnerTokenStore _ownerToken;
    private readonly ActionGrantService? _grants;
    private readonly AgentMessageStore? _agentMessages;
    private readonly SecretRedactor? _redactor;
    private readonly IDeferredResultSink? _deferredSink;
    private readonly TimeProvider _time;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _cacheKeyByRun = new(StringComparer.Ordinal);

    /// <summary>
    /// Test seam (InternalsVisibleTo), OFF in production and not settable by configuration: the deferred (batch) path is closed until the poller
    /// honours the emergency stop and the policy and the sink delivers over an untrusted channel; see <see cref="DeferredDisabledReason"/>.
    /// </summary>
    internal bool DeferredEnabled { get; set; }

    /// <param name="grants">SEC1-S3b: when set, every run executes inside a single-use grant (production always registers it; the enforcing HTTP decorator refuses a call without one).</param>
    /// <param name="agentMessages">TASK-046a: when set, every run leaves a request and a result line in the agent-message registry (fail-open: a registry error never changes the outcome).</param>
    /// <param name="redactor">The goal summary of a request is stored only after this redactor ran; without it the summary is a fixed placeholder.</param>
    /// <param name="time">The clock for approval expiry (STAB8); production gets <see cref="TimeProvider.System"/>.</param>
    public ExecutionService(
        ExecutorRegistry registry, ExecutionStore store, StrongModelGateway gateway, BudgetService budget, ApprovalsService approvals, AuditLedger audit, IExecutorPolicyGate policy,
        InfrastructureCredentialStore credentials, OwnerTokenStore ownerToken, ActionGrantService? grants = null, CallCache? cache = null,
        AgentMessageStore? agentMessages = null, SecretRedactor? redactor = null, IDeferredResultSink? deferredSink = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _agentMessages = agentMessages;
        _redactor = redactor;
        _grants = grants;
        _deferredSink = deferredSink;
        _cache = cache;
        _registry = registry;
        _store = store;
        _gateway = gateway;
        _budget = budget;
        _approvals = approvals;
        _audit = audit;
        _policy = policy;
        _credentials = credentials;
        _ownerToken = ownerToken;
        // The generic approval check wants a "current" hash for a bound approval; the binding itself is verified in RunApprovedAsync
        // against the payload that is actually executed, so this only lets the two agree for a pending approval of ours.
        _approvals.RegisterHashProvider(ApprovalResourceType, runId => _approvals.ListPending().FirstOrDefault(
            a => a.ActionKind == ApprovalActionKind && string.Equals(a.ResourceRef, ApprovalResourceType + ":" + runId, StringComparison.Ordinal))?.ResourceHash);
        // Claimed before it runs: a paid run happens at most once per approval, whatever fails afterwards.
        _approvals.RegisterIdentifiedHandler(ApprovalActionKind, RunApprovedAsync, claimBeforeExecute: true);
        _approvals.RegisterHandler(OwnerRequestActionKind, (_, _) => Task.FromResult<object?>(null));
    }

    /// <summary>Runs <paramref name="package"/> on the named executor through every gate. Never throws for a refusal; only cancellation propagates.</summary>
    public Task<ExecutionResult> RunAsync(
        string executorId, TaskPackage package, ActionOrigin origin, string correlationId, CancellationToken ct, StepFacts? facts = null) =>
        RunCoreAsync(executorId, package, origin, correlationId, ExecutionStore.NewRunId(), approvalId: null, approvedEstimate: null, facts, ct);

    /// <summary>
    /// EXEC2a: runs <paramref name="package"/> down the chain of its task type (<see cref="ExecutorRegistry.PlanAsync"/>). A refusal, a
    /// failed run or an answer that <paramref name="verify"/> turns down moves on to the next executor, each hop audited with its reason
    /// code. A run that completed (and verified), was handed to a queue or waits for the owner is final. The package budget bounds the
    /// whole chain: what earlier attempts cost is taken off what the next one may spend. When every executor is down the owner is asked;
    /// the work is never attempted locally (the local model is the brain only). A denial by policy or budget is the owner's decision,
    /// not an outage, and stays a refusal.
    /// </summary>
    public async Task<ExecutionResult> RunBestAsync(
        TaskPackage package, ActionOrigin origin, string correlationId, CancellationToken ct, StepFacts? facts = null,
        Func<ExecutionResult, CancellationToken, Task<bool>>? verify = null, bool ownerRequestOnOutage = true)
    {
        // A package that can never run (including a malformed project/activity id) is a refusal about the package, not an outage: it must not turn into an owner request.
        if (!TaskPackageValidator.TryValidate(package, out _))
        {
            var runId = ExecutionStore.NewRunId();
            var refusal = Refuse(runId, NoExecutor, origin, correlationId, "invalid_package", approvalId: null);
            // 046a: every run leaves a pair in the registry, refusals included. Only a package whose registry ids are well formed is recorded (the ids are what the line is filed under).
            if (package is not null && (package.ProjectId is null || TaskPackageValidator.IsGoalId(package.ProjectId)) && (package.ActivityId is null || TaskPackageValidator.IsActivityId(package.ActivityId)))
            {
                RecordRequestMessage(NoExecutor, package, correlationId, runId);
                RecordResultMessage(NoExecutor, package, correlationId, runId, $"{refusal.Status} {refusal.ReasonCode}", AgentCertainty.For(refusal.Status, refusal.Verdict));
            }

            return refusal;
        }

        if (!StepFacts.IsValid(facts))
        {
            return Refuse(ExecutionStore.NewRunId(), NoExecutor, origin, correlationId, "invalid_request", approvalId: null);
        }

        if (DeferredClosed(package))
        {
            return Refuse(ExecutionStore.NewRunId(), NoExecutor, origin, correlationId, DeferredDisabledReason, approvalId: null);
        }

        ExecutorPlan plan;
        try
        {
            plan = await _registry.PlanAsync(package, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Refuse(ExecutionStore.NewRunId(), NoExecutor, origin, correlationId, "rules_error", approvalId: null, error: true, cause: ex.GetType().Name);
        }

        foreach (var (skippedId, skippedReason) in plan.Skipped)
        {
            _audit.Write(actor: AssistantService.ActorLabelFor(origin), action: "executor.skip", outcome: "skip", reason: skippedReason, detail: $"correlation={correlationId} executor={skippedId}");
        }

        ExecutionResult? last = null;
        var lastReason = "no_executor";
        var spent = 0m;
        // True while every candidate so far was left out or refused by a decision of the owner (exclusion, package budget): nothing was down.
        var decisionsOnly = plan.Skipped.All(skip => skip.Reason is OverPackageBudgetReason or ExcludedByOwnerReason);
        for (var i = 0; i < plan.Chain.Count; i++)
        {
            var remaining = package.Budget.MaxEur - spent;
            if (remaining <= 0m)
            {
                lastReason = "chain_budget_exhausted";
                break;
            }

            var attemptPackage = spent == 0m ? package : package with { Budget = package.Budget with { MaxEur = remaining } };
            var candidate = plan.Chain[i];
            last = await RunAsync(candidate.Id, attemptPackage, origin, correlationId, ct, facts).ConfigureAwait(false);
            // A failed hop whose spend is unknown may have been charged: count its estimate so the package budget keeps bounding the chain.
            spent += last.CostEur + (last.SpendUnknown && last.CostEur == 0m ? RoundUpToCent(candidate.EstimateCostEur(attemptPackage)) : 0m);
            lastReason = last.ReasonCode;
            decisionsOnly &= last.Status == ExecutionStatus.Refused && last.ReasonCode is OverPackageBudgetReason or ExcludedByOwnerReason;
            // A secret in the package is about the package, not the executor: the next candidate must not get it either.
            if (last.Status == ExecutionStatus.Refused && last.ReasonCode is SecretReason or "secret_scan_error")
            {
                return last with { ChainCostEur = spent };
            }

            if (last.Status is ExecutionStatus.Submitted or ExecutionStatus.ApprovalRequired)
            {
                return last with { ChainCostEur = spent };
            }

            if (last.Status == ExecutionStatus.Completed)
            {
                if (verify is null || await VerifiedAsync(verify, last, ct).ConfigureAwait(false))
                {
                    return last with { ChainCostEur = spent };
                }

                lastReason = "verification_failed";
                RecordVerdict(last.RunId, ExecutionVerdict.Rejected, origin);
            }

            if (i + 1 < plan.Chain.Count)
            {
                _audit.Write(
                    actor: AssistantService.ActorLabelFor(origin),
                    action: "executor.fallback",
                    outcome: "next",
                    reason: lastReason,
                    detail: $"correlation={correlationId} run={last.RunId} from={candidate.Id} to={plan.Chain[i + 1].Id}");
            }
        }

        // The owner decided these: asking again would only nag.
        if (last is { Status: ExecutionStatus.Refused } && last.ReasonCode is "policy_denied" or "budget_denied" or "policy_error" or "budget_error" or "invalid_package" or "invalid_request")
        {
            return last with { ChainCostEur = spent };
        }

        // Every executor was out of the owner's exclusion or the package budget: a refusal that names the decision, not an outage to ask about.
        if (decisionsOnly && (last is not null || plan.Skipped.Count > 0))
        {
            return last is not null
                ? last with { ChainCostEur = spent }
                : Refuse(
                    ExecutionStore.NewRunId(), NoExecutor, origin, correlationId,
                    plan.Skipped.Any(skip => skip.Reason == OverPackageBudgetReason) ? OverPackageBudgetReason : ExcludedByOwnerReason, approvalId: null);
        }

        if (!ownerRequestOnOutage)
        {
            // The caller cannot wait on an owner request (an approval nobody polls): it gets a refusal and decides itself.
            return Refuse(ExecutionStore.NewRunId(), NoExecutor, origin, correlationId, "executors_unavailable", approvalId: null) with { ChainCostEur = spent };
        }

        return RequestOwnerHelp(package, origin, correlationId, lastReason) with { ChainCostEur = spent };
    }

    /// <summary>A package that asks for a batch or names a mission to resume, while the deferred path is closed.</summary>
    private bool DeferredClosed(TaskPackage package) => !DeferredEnabled && (package.Deferrable || package.ResumeMissionId is not null);

    private static async Task<bool> VerifiedAsync(Func<ExecutionResult, CancellationToken, Task<bool>> verify, ExecutionResult run, CancellationToken ct)
    {
        try
        {
            return await verify(run, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Every executor is down: one owner request (not a local attempt). The same content already waiting is reused. The goal text is not stored, only its hash.</summary>
    private ExecutionResult RequestOwnerHelp(TaskPackage package, ActionOrigin origin, string correlationId, string reason)
    {
        var runId = ExecutionStore.NewRunId();
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(package.Capability + "\n" + package.Goal)));
            var waiting = _approvals.ListPending().FirstOrDefault(a => a.ActionKind == OwnerRequestActionKind && string.Equals(a.ResourceHash, hash, StringComparison.Ordinal) && !IsExpired(a.ExpiresAt));
            var approvalId = waiting?.Id;
            if (waiting is null)
            {
                var text = $"Nessun esecutore ha potuto fare il lavoro ({package.Capability}); l'ultimo motivo è «{reason}». Impronta {hash[..HashPrefixChars]}. Serve una tua decisione: il lavoro non viene tentato dal modello locale.";
                approvalId = _approvals.Enqueue(ApprovalKind.Approval, "executor_chain:" + hash[..HashPrefixChars], hash, AssistantService.ActorLabelFor(origin), text, OwnerRequestActionKind, "{}", snapshotRequired: false).Id;
            }

            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "executor.owner_request",
                outcome: "require_approval",
                reason: reason,
                detail: $"correlation={correlationId} run={runId} capability={package.Capability} approval={approvalId}");
            return new ExecutionResult(runId, NoExecutor, ExecutionStatus.ApprovalRequired, OwnerRequestReason, 0m, null, null, approvalId, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Refuse(runId, NoExecutor, origin, correlationId, "approval_error", approvalId: null, error: true, cause: ex.GetType().Name);
        }
    }

    /// <summary>Where an executor approval stands, for a caller that waits for it (the experiment runner): pending, settled with the approved run's result, or not granted (denied, expired, unknown).</summary>
    public ApprovalPoll PollApproval(string approvalId)
    {
        var approval = _approvals.Get(approvalId);
        var prefix = ApprovalResourceType + ":";
        if (approval is null || approval.ActionKind != ApprovalActionKind || !approval.ResourceRef.StartsWith(prefix, StringComparison.Ordinal))
        {
            return new ApprovalPoll(ApprovalPollState.NotGranted, null);
        }

        switch (approval.State)
        {
            case ApprovalState.Pending or ApprovalState.Postponed:
                return IsExpired(approval.ExpiresAt) ? new ApprovalPoll(ApprovalPollState.NotGranted, null) : new ApprovalPoll(ApprovalPollState.Pending, null);
            case ApprovalState.Approved:
                // Claimed before it runs: no stored run yet means the approved run is still executing.
                return _store.Get(approval.ResourceRef[prefix.Length..]) is { } run ? new ApprovalPoll(ApprovalPollState.Settled, run) : new ApprovalPoll(ApprovalPollState.Pending, null);
            default:
                return new ApprovalPoll(ApprovalPollState.NotGranted, null);
        }
    }

    /// <summary>Denies a still pending executor approval (a caller that no longer wants the run); true only when it is now denied. Anything else, or one already resolved, is left alone (false).</summary>
    public bool DenyApproval(string approvalId)
    {
        var approval = _approvals.Get(approvalId);
        return approval is { State: ApprovalState.Pending } && approval.ActionKind == ApprovalActionKind
            && approval.ResourceRef.StartsWith(ApprovalResourceType + ":", StringComparison.Ordinal)
            && _approvals.Deny(approvalId).Outcome == ApprovalActionOutcome.Denied;
    }

    /// <summary>
    /// Denies every pending executor approval whose stored request deserializes to a package accepted by <paramref name="isOwn"/>, except the ids in
    /// <paramref name="keep"/>; returns the ids now denied. A payload that does not deserialize or has another shape is never denied and never throws.
    /// </summary>
    public IReadOnlyList<string> DenyPendingMatching(Func<TaskPackage, bool> isOwn, IReadOnlyCollection<string> keep) =>
        [.. _approvals.ListPendingPayloads(ApprovalActionKind)
            .Where(a => !keep.Contains(a.Id, StringComparer.Ordinal) && PackageOf(a.PayloadJson) is { } package && IsOwn(isOwn, package) && DenyApproval(a.Id))
            .Select(a => a.Id)];

    // A predicate that throws on a corrupted row must not stop the sweep before the remaining rows: that row is simply not ours.
    private static bool IsOwn(Func<TaskPackage, bool> isOwn, TaskPackage package)
    {
        try
        {
            return isOwn(package);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static TaskPackage? PackageOf(string payloadJson)
    {
        try
        {
            return JsonSerializer.Deserialize<ExecutorApprovalRequest>(payloadJson, RyzhukJson.Options)?.Package;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    // Fail closed: an unparsable expires_at counts as expired.
    private bool IsExpired(string expiresAt) => !DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) || at <= _time.GetUtcNow();

    public ExecutionResult? GetResult(string? runId) => string.IsNullOrEmpty(runId) || runId.Length > 40 ? null : _store.Get(runId);

    /// <summary>TASK-046d: the registry's request message of a run (its goal and activity), read only; null without a registry or for an unknown run.</summary>
    public AgentMessage? FindRunRequest(string runId) => _agentMessages?.FindRequest(runId);

    /// <summary>TASK-046d: the newest request message registered for one goal activity (its current attempt), read only; null when none is found.</summary>
    public AgentMessage? FindLatestActivityRequest(string goalId, string activityId) =>
        _agentMessages?.Query(new AgentMessageFilter(ProjectId: goalId, ActivityId: activityId, Limit: AgentMessageStore.MaxLimit))
            .FirstOrDefault(m => m.Kind == AgentMessageKinds.Request);

    /// <summary>The text an executor answered, from its artifact; null for an id that is not an artifact of ours.</summary>
    public string? ReadArtifact(string? artifactId) => _store.ReadArtifact(artifactId);

    /// <summary>
    /// Records the brain's verdict on a stored run; false for an unknown run or a verdict that is not one of ours. Audited. QA1c: an
    /// Accepted verdict is stored only when the run is Completed and has an artifact (<see cref="CompletionVerifier"/>); otherwise it is
    /// refused and the denial is audited with a reason code only. Rejected and Unverified stay unconditional.
    /// </summary>
    public bool RecordVerdict(string? runId, ExecutionVerdict verdict, ActionOrigin origin)
    {
        if (!Enum.IsDefined(verdict) || string.IsNullOrEmpty(runId) || runId.Length > 40)
        {
            if (verdict == ExecutionVerdict.Accepted)
            {
                AuditVerdictDenied(origin, "no_evidence", run: null);
            }

            return false;
        }

        if (verdict == ExecutionVerdict.Accepted)
        {
            // Status and artifact never change after the run is inserted (only the verdict does), so reading them and then setting the
            // verdict cannot race with a change that would make the evidence stale; two concurrent Accepted calls write the same value.
            var run = _store.Get(runId);
            var evidence = run is null
                ? null
                : new[] { new CompletionEvidence(CompletionVerifier.ExecutionCompleted, run.Status == ExecutionStatus.Completed && !string.IsNullOrEmpty(run.ArtifactId), run.RunId) };
            var decision = CompletionVerifier.Verify(evidence, CompletionVerifier.ProductionKinds);
            if (!decision.Allowed)
            {
                AuditVerdictDenied(origin, decision.Reason, run?.RunId);
                return false;
            }
        }

        if (!_store.SetVerdict(runId, verdict))
        {
            return false;
        }

        if (verdict == ExecutionVerdict.Rejected && _cacheKeyByRun.TryRemove(runId, out var cacheKey))
        {
            // The brain turned this answer down: asking again must run the executor, not replay the answer for free.
            _cache?.Remove(cacheKey);
        }

        _audit.Write(
            actor: AssistantService.ActorLabelFor(origin),
            action: "executor.verdict",
            outcome: "ok",
            detail: $"run={runId} verdict={verdict}");
        RecordVerdictMessage(runId, verdict);
        return true;
    }

    // ---------------------------------------------------------------- agent-message registry (TASK-046a)

    /// <summary>The recipient as the registry knows it: a registered executor id, never the caller's text.</summary>
    private string RegistryRecipient(string executorId) => _registry.Find(executorId)?.Id ?? NoExecutor;

    private void RecordRequestMessage(string recipient, TaskPackage package, string correlationId, string runId) =>
        TryAppendMessage(correlationId, runId, () => new AgentMessage(
            AgentMessageStore.NewId(), DateTimeOffset.UtcNow, AgentIds.Assistant, recipient, AgentMessageKinds.Request, package.ProjectId, package.ActivityId, correlationId, runId,
            Certainty: null, RequestSummary(package),
            string.Create(CultureInfo.InvariantCulture, $"obiettivo {package.Goal.Length} car.; contesto {package.MemoryContext.Length} car.; criteri {package.SuccessCriteria.Length} car.; schema {package.ResultSchema.Length} car.")));

    private void RecordResultMessage(string sender, TaskPackage? package, string correlationId, string runId, string summary, string? certainty) =>
        TryAppendMessage(correlationId, runId, () => new AgentMessage(
            AgentMessageStore.NewId(), DateTimeOffset.UtcNow, sender, AgentIds.Assistant, AgentMessageKinds.Result, package?.ProjectId, package?.ActivityId, correlationId, runId,
            certainty, summary, "solo esito, costo e id; il testo della risposta resta nell'artefatto"));

    /// <summary>An approved run refused before it reached <see cref="RunCoreAsync"/> (bad payload, binding mismatch): the refusal is registered as a result line under the approval's correlation.</summary>
    private ExecutionResult RefuseApproved(TaskPackage? package, string runId, ActionOrigin origin, string approvalId, string reasonCode, bool error = false, string? cause = null)
    {
        var refusal = Refuse(runId, NoExecutor, origin, "approval-" + approvalId, reasonCode, approvalId, error, cause);
        RecordResultMessage(NoExecutor, package, "approval-" + approvalId, refusal.RunId, $"{refusal.Status} {refusal.ReasonCode}", AgentCertainty.For(refusal.Status, refusal.Verdict));
        return refusal;
    }

    /// <summary>The brain's verdict becomes a new line of the same run (same correlation, project and activity); a run the registry never saw gets none.</summary>
    private void RecordVerdictMessage(string runId, ExecutionVerdict verdict) =>
        TryAppendMessage("-", runId, () =>
        {
            var request = _agentMessages?.FindRequest(runId);
            var run = _store.Get(runId);
            return request is null || run is null
                ? null
                : new AgentMessage(
                    AgentMessageStore.NewId(), DateTimeOffset.UtcNow, AgentIds.Assistant, run.ExecutorId, AgentMessageKinds.Verdict, request.ProjectId, request.ActivityId,
                    request.CorrelationId, runId, AgentCertainty.For(run.Status, verdict), $"Verdict {verdict}", "verdetto dell'assistente; nessun testo inviato");
        });

    /// <summary>Redacted first, clipped second (a secret straddling the limit is never half stored); a package that holds a stored credential, or a redaction that did not complete, leaves only a placeholder.</summary>
    private string RequestSummary(TaskPackage package)
    {
        const string Placeholder = "[testo dell'obiettivo non registrato]";
        if (_redactor is null || SecretScan(package) is not null)
        {
            return Placeholder;
        }

        var redacted = _redactor.RedactChunked(package.Goal);
        return redacted.Complete ? AgentMessageStore.Clip(redacted.Text, AgentMessageStore.MaxSummaryChars) : Placeholder;
    }

    /// <summary>Fail-open for the registry only: an error is audited (type name only) and swallowed; the execution gates and outcome are untouched.</summary>
    private void TryAppendMessage(string correlationId, string runId, Func<AgentMessage?> build)
    {
        if (_agentMessages is null)
        {
            return;
        }

        try
        {
            if (build() is { } message)
            {
                _agentMessages.Append(message);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            try
            {
                _audit.Write(
                    actor: "assistant", action: "executor.agent_message", outcome: "error", reason: "record_failed",
                    detail: $"correlation={AgentMessageStore.Clip(correlationId, AgentMessageStore.MaxIdChars)} run={AgentMessageStore.Clip(runId, AgentMessageStore.MaxIdChars)} cause={ex.GetType().Name}");
            }
            catch (Exception inner) when (inner is not OperationCanceledException)
            {
                // The registry is advisory: a failing audit write on top of a failing registry write must not change the run either.
            }
        }
    }

    /// <summary>The run id in the record is only ever the stored one (never the caller's text); a failing audit write cannot turn the refusal into an allow.</summary>
    private void AuditVerdictDenied(ActionOrigin origin, string reason, string? run)
    {
        try
        {
            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "executor.verdict", // one action name for allow and deny; the outcome tells them apart
                outcome: "deny",
                reason: reason,
                detail: run is null ? "verdict=Accepted" : $"run={run} verdict=Accepted");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The refusal already stands; the gap in the ledger is the caller-visible false return.
        }
    }

    /// <summary>TASK-046a: the request is registered before any gate or executor, the result once it is known (refusals included); the registry never decides anything.</summary>
    private async Task<ExecutionResult> RunCoreAsync(
        string executorId, TaskPackage package, ActionOrigin origin, string correlationId, string runId, string? approvalId, decimal? approvedEstimate, StepFacts? facts, CancellationToken ct)
    {
        var recipient = RegistryRecipient(executorId);
        RecordRequestMessage(recipient, package, correlationId, runId);
        ExecutionResult result;
        try
        {
            result = await RunGatedAsync(executorId, package, origin, correlationId, runId, approvalId, approvedEstimate, facts, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The run ledger says Failed/cancelled for a call that started; the registry says the same.
            RecordResultMessage(recipient, package, correlationId, runId, "Failed cancelled", AgentCertainty.Bassa);
            throw;
        }

        // Keyed on the request's run id, never the result's: the approval dedupe hands back the id of an already waiting run, and a result
        // under that id would split the pair. The waiting run is named in the summary instead.
        RecordResultMessage(
            result.ExecutorId, package, correlationId, runId,
            $"{result.Status} {result.ReasonCode}" + (result.ArtifactId is null ? "" : " " + result.ArtifactId) + (string.Equals(result.RunId, runId, StringComparison.Ordinal) ? "" : " waiting " + result.RunId),
            AgentCertainty.For(result.Status, result.Verdict));
        return result;
    }

    private bool MissionKnown(string missionId)
    {
        try
        {
            return _deferredSink?.MissionExists(missionId) == true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<ExecutionResult> RunGatedAsync(
        string executorId, TaskPackage package, ActionOrigin origin, string correlationId, string runId, string? approvalId, decimal? approvedEstimate, StepFacts? facts, CancellationToken ct)
    {
        if (!TaskPackageValidator.TryValidate(package, out _))
        {
            return Refuse(runId, NoExecutor, origin, correlationId, "invalid_package", approvalId);
        }

        // EXEC2 review: fail closed. The deferred path is closed (see DeferredEnabled), so no package may ask for it, whatever the caller or an approval says.
        if (DeferredClosed(package))
        {
            return Refuse(runId, NoExecutor, origin, correlationId, DeferredDisabledReason, approvalId);
        }

        // A mission to resume must exist (the composition without missions knows none): a deferred answer is never queued for a made-up id.
        if (package.ResumeMissionId is { } resumeMission && !MissionKnown(resumeMission))
        {
            return Refuse(runId, NoExecutor, origin, correlationId, "invalid_package", approvalId);
        }

        if (!StepFacts.IsValid(facts))
        {
            return Refuse(runId, NoExecutor, origin, correlationId, "invalid_request", approvalId);
        }

        // ONE scan for every executor, before any of them is even looked at: a fall-through to another executor cannot dodge it.
        if (SecretScan(package) is { } scan)
        {
            return Refuse(runId, NoExecutor, origin, correlationId, scan, approvalId, error: scan != SecretReason, cause: null);
        }

        var executor = _registry.Find(executorId);
        if (executor is null)
        {
            // The id is untrusted text: it is never echoed into the audit or the result.
            return Refuse(runId, NoExecutor, origin, correlationId, "unknown_executor", approvalId);
        }

        if ((executor.Capabilities & package.Capability) != package.Capability)
        {
            return Refuse(runId, executor.Id, origin, correlationId, "capability_mismatch", approvalId);
        }

        // EXEC2a: the owner's exclusion holds on every path, the approved run included; an unreadable rule list fails closed.
        try
        {
            if (_store.ExcludedExecutors().Contains(executor.Id))
            {
                return Refuse(runId, executor.Id, origin, correlationId, ExcludedByOwnerReason, approvalId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Refuse(runId, executor.Id, origin, correlationId, "rules_error", approvalId, error: true, cause: ex.GetType().Name);
        }

        if (executor.RejectPackage(package) is { Length: > 0 } rejection)
        {
            return Refuse(runId, executor.Id, origin, correlationId, rejection, approvalId);
        }

        if (!(await ExecutorRegistry.AvailabilityOfAsync(executor, ct).ConfigureAwait(false)).IsAvailable)
        {
            return Refuse(runId, executor.Id, origin, correlationId, "unavailable", approvalId);
        }

        var perUse = executor.CostModel == ExecutorCostModel.PerUse;
        var estimate = perUse ? RoundUpToCent(executor.EstimateCostEur(package)) : 0m;
        if (perUse && estimate > package.Budget.MaxEur)
        {
            return Refuse(runId, executor.Id, origin, correlationId, OverPackageBudgetReason, approvalId);
        }

        if (approvedEstimate is { } approved && estimate > approved)
        {
            // The owner approved a smaller amount than this executor would now be allowed to charge.
            return Refuse(runId, executor.Id, origin, correlationId, "estimate_changed", approvalId);
        }

        PolicyDecision decision;
        try
        {
            decision = _policy.Evaluate(origin, executor, DerivedFacts(package, facts));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Refuse(runId, executor.Id, origin, correlationId, "policy_error", approvalId, error: true, cause: ex.GetType().Name);
        }

        if (decision.Decision is not (PolicyOutcome.Allow or PolicyOutcome.RequireApproval))
        {
            return Refuse(runId, executor.Id, origin, correlationId, "policy_denied", approvalId);
        }

        // Rule of Two (SEC1): an ask_always decision is never covered by the executor's own approval; only the owner's approval of THIS
        // step (approvalId, bound to the facts by the hash) answers it. An executor that hands the work to a queue with its own owner
        // approval does not need a second one for an ordinary policy ask.
        var ruleOfTwo = decision.AskAlways && approvalId is null;
        var policyAsks = ruleOfTwo || (decision.Decision == PolicyOutcome.RequireApproval && !executor.ApprovesItself && approvalId is null);

        // One paid run at a time from check to booking, shared with the strong chat model: the next evaluation sees this booking.
        using var gate = perUse ? await _gateway.EnterAsync(ct).ConfigureAwait(false) : null;
        var asks = policyAsks;
        var reason = !policyAsks ? "" : ruleOfTwo ? RuleOfTwoReason(decision.Reason) : decision.Reason;
        if (perUse)
        {
            SpendEvaluation? evaluation;
            try
            {
                evaluation = _budget.EvaluateSpend(estimate, _gateway.Settings.BudgetProject, now: null, origin, correlationId,
                    UsageGuard.EstimateTokens((long)package.Goal.Length + package.MemoryContext.Length + package.SuccessCriteria.Length + package.ResultSchema.Length), executor.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Refuse(runId, executor.Id, origin, correlationId, "budget_error", approvalId, error: true, cause: ex.GetType().Name);
            }

            if (evaluation.Decision == SpendDecision.Denied)
            {
                return Refuse(runId, executor.Id, origin, correlationId, "budget_denied", approvalId);
            }

            if (evaluation.Decision == SpendDecision.RequiresApproval && approvalId is null)
            {
                asks = true;
                reason = string.IsNullOrEmpty(reason) ? evaluation.Reason : $"{reason} {evaluation.Reason}";
            }
        }

        if (asks)
        {
            return RequestApproval(runId, executor, package, estimate, reason, origin, correlationId, facts, ruleOfTwo);
        }

        return await ExecuteAsync(executor, package, runId, estimate, origin, correlationId, approvalId, facts, ct).ConfigureAwait(false);
    }

    private ExecutionResult RequestApproval(
        string runId, IExecutor executor, TaskPackage package, decimal estimate, string reason, ActionOrigin origin, string correlationId, StepFacts? facts, bool ruleOfTwo)
    {
        try
        {
            var request = new ExecutorApprovalRequest(runId, executor.Id, package, estimate, facts, UsageScope.Current);
            var hash = BindingHash(request);
            // The same content (executor, amount, package, facts) already waits for the owner: one approval per step, however often the caller asks again.
            if (_approvals.ListPending().FirstOrDefault(a => a.ActionKind == ApprovalActionKind && string.Equals(a.ResourceHash, hash, StringComparison.Ordinal) && !IsExpired(a.ExpiresAt)) is { } waiting)
            {
                // The waiting run keeps its own id: a fresh one would never be stored.
                var waitingPrefix = ApprovalResourceType + ":";
                var waitingRunId = waiting.ResourceRef.StartsWith(waitingPrefix, StringComparison.Ordinal) ? waiting.ResourceRef[waitingPrefix.Length..] : runId;
                return new ExecutionResult(waitingRunId, executor.Id, ExecutionStatus.ApprovalRequired, "approval_required", 0m, null, null, waiting.Id, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow);
            }

            // What the owner reads says who asks, how big the request is and which exact content the approval is bound to; the preview is masked.
            var text = $"Esecuzione con {executor.DisplayName}" + (estimate > 0m ? $" (spesa stimata {BudgetMoney.Format(decimal.ToInt64(estimate * 100m))})" : "")
                + string.Create(CultureInfo.InvariantCulture, $". Origine: {origin.Type}; obiettivo di {package.Goal.Length} caratteri; impronta {hash[..HashPrefixChars]}; anteprima: \"{Preview(package.Goal)}\". ")
                + reason;
            var approval = _approvals.Enqueue(
                ApprovalKind.Cost,
                ApprovalResourceType + ":" + runId,
                resourceHash: hash,
                AssistantService.ActorLabelFor(origin),
                text.Trim(),
                ApprovalActionKind,
                JsonSerializer.Serialize(request, RyzhukJson.Options),
                snapshotRequired: false);
            _audit.Write(
                actor: AssistantService.ActorLabelFor(origin),
                action: "executor.run",
                outcome: "require_approval",
                reason: ruleOfTwo ? RuleOfTwoCode : "",
                detail: Detail(correlationId, runId, executor.Id, 0m, artifactId: null, approval.Id));
            return new ExecutionResult(runId, executor.Id, ExecutionStatus.ApprovalRequired, "approval_required", 0m, null, null, approval.Id, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Refuse(runId, executor.Id, origin, correlationId, "approval_error", approvalId: null, error: true, cause: ex.GetType().Name);
        }
    }

    /// <summary>
    /// Runs after the owner approved: the same gates again (the world may have changed), minus the questions the approval answers. The approval is
    /// claimed before this runs, so whatever happens here is stored under the approval's run id: a waiting caller (the experiment runner) settles on it
    /// instead of polling a claimed approval for ever, and the claim is never repeated.
    /// </summary>
    private async Task<object?> RunApprovedAsync(string approvalId, string payloadJson, CancellationToken ct)
    {
        var prefix = ApprovalResourceType + ":";
        var resourceRef = _approvals.Get(approvalId)?.ResourceRef;
        var waitingRunId = resourceRef is not null && resourceRef.StartsWith(prefix, StringComparison.Ordinal) ? resourceRef[prefix.Length..] : null;
        ExecutionResult result;
        try
        {
            result = await RunApprovedCoreAsync(approvalId, payloadJson, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A handler that throws after the claim (a cancelled call included) leaves a terminal marker; the exception still propagates.
            StoreTerminal(waitingRunId, ex is OperationCanceledException ? "cancelled" : "run_error", approvalId, ex.GetType().Name);
            throw;
        }

        if (waitingRunId is not null && result.Status == ExecutionStatus.Refused && _store.Get(waitingRunId) is null)
        {
            // A refusal is audited by Refuse but never stored: keep it under the run id the approval was enqueued with.
            StoreTerminalResult(result with { RunId = waitingRunId }, approvalId);
        }

        return result;
    }

    private void StoreTerminal(string? runId, string reasonCode, string approvalId, string cause)
    {
        if (runId is null || _store.Get(runId) is not null)
        {
            return;
        }

        // The marker first: a failing audit write must not leave the waiting caller polling a claimed approval for ever.
        StoreTerminalResult(new ExecutionResult(runId, NoExecutor, ExecutionStatus.Failed, reasonCode, 0m, null, null, null, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow), approvalId);
        try
        {
            _audit.Write(actor: "assistant", action: "executor.run", outcome: "error", reason: reasonCode, detail: $"run={runId} approval={approvalId} cause={cause}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The marker stands and the original exception still propagates; only this notice is lost.
        }
    }

    private void StoreTerminalResult(ExecutionResult result, string approvalId)
    {
        try
        {
            _store.Insert(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: "assistant", action: "executor.run", outcome: "error", reason: "record_failed", detail: $"run={result.RunId} approval={approvalId} cause={ex.GetType().Name}");
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectIdPattern();

    private async Task<ExecutionResult> RunApprovedCoreAsync(string approvalId, string payloadJson, CancellationToken ct)
    {
        ExecutorApprovalRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<ExecutorApprovalRequest>(payloadJson, RyzhukJson.Options);
        }
        catch (JsonException)
        {
            request = null;
        }

        // Only the owner resolves an approval, so the approved run is the owner's.
        var origin = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        if (request?.Package is null || string.IsNullOrWhiteSpace(request.RunId) || request.EstimateEur < 0m || !StepFacts.IsValid(request.Facts))
        {
            return RefuseApproved(request?.Package, ExecutionStore.NewRunId(), origin, approvalId, "invalid_request");
        }

        // OBS1 review fix: the approved run is booked against the mission/experiment that asked (the handler runs in the owner's request, outside its scope).
        if (request.SubjectId is { } subject && !SubjectIdPattern().IsMatch(subject))
        {
            return RefuseApproved(request.Package, request.RunId, origin, approvalId, "invalid_request");
        }

        using var usageScope = request.SubjectId is { } subjectId ? UsageScope.Enter(subjectId) : null;

        // The owner approved a specific content: what runs must hash to what the approval was stored with.
        string stored;
        string actual;
        try
        {
            stored = _approvals.Get(approvalId)?.ResourceHash ?? "";
            actual = BindingHash(request);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return RefuseApproved(request.Package, request.RunId, origin, approvalId, "approval_mismatch", error: true, cause: ex.GetType().Name);
        }

        if (stored.Length == 0 || !string.Equals(stored, actual, StringComparison.Ordinal))
        {
            return RefuseApproved(request.Package, request.RunId, origin, approvalId, "approval_mismatch");
        }

        return await RunCoreAsync(request.ExecutorId, request.Package, origin, "approval-" + approvalId, request.RunId, approvalId, request.EstimateEur, request.Facts, ct).ConfigureAwait(false);
    }

    /// <summary>SHA-256 (hex) of the executor, the approved amount and the package exactly as they will run.</summary>
    internal static string BindingHash(ExecutorApprovalRequest request)
    {
        var canonical = request.ExecutorId + "\n" + request.EstimateEur.ToString("0.######", CultureInfo.InvariantCulture) + "\n" + JsonSerializer.Serialize(request.Package, RyzhukJson.Options)
            + StepFacts.Canonical(request.Facts)
            + (request.SubjectId is null ? "" : "\nsubject:" + request.SubjectId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>
    /// The facts the policy sees: the caller's, plus what an executor run always is. The package leaves this process (external effect) and
    /// a non-empty memory context is private data; the untrusted leg comes from the caller's facts and the origin (the engine derives it).
    /// </summary>
    private static StepFacts DerivedFacts(TaskPackage package, StepFacts? facts) =>
        new((facts?.Taint ?? StepTaint.None) | StepTaint.ExternalEffect | (package.MemoryContext.Length > 0 ? StepTaint.PrivateData : StepTaint.None), facts?.Arguments);

    private static string RuleOfTwoReason(string policyReason) =>
        policyReason.Contains("regola dei due", StringComparison.OrdinalIgnoreCase) ? policyReason : "Regola dei due: " + policyReason;

    /// <summary>The first characters of the goal on one line, anything token-like masked: a hint for the owner, never a place for a secret.</summary>
    private static string Preview(string goal)
    {
        var head = goal.Length <= PreviewChars ? goal : goal[..PreviewChars];
        if (head.Length > 0 && char.IsHighSurrogate(head[^1]))
        {
            head = head[..^1];
        }

        var line = new string([.. head.Select(c => char.IsControl(c) ? ' ' : c)]);
        try
        {
            line = LongToken.Replace(line, "[...]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[...]";
        }

        return line.Trim() + (goal.Length > PreviewChars ? "..." : "");
    }

    /// <summary>A reason code when any text of the package contains a stored credential or the owner token; null when clean. An unreadable store fails closed.</summary>
    private string? SecretScan(TaskPackage package)
    {
        try
        {
            var secrets = _credentials.Values().Append(_ownerToken.EnsureToken()).Where(v => v.Length >= MinSecretLengthToScan);
            foreach (var secret in secrets)
            {
                if (package.TextParts().Any(part => part.Contains(secret, StringComparison.Ordinal)))
                {
                    return SecretReason;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "secret_scan_error";
        }
    }

    /// <summary>OBS1a: one <c>executor_call</c> span around the run: executor id, tokens, cost and outcome only, never the package or the answer.</summary>
    private async Task<ExecutionResult> ExecuteAsync(
        IExecutor executor, TaskPackage package, string runId, decimal estimate, ActionOrigin origin, string correlationId, string? approvalId, StepFacts? facts, CancellationToken ct)
    {
        using var span = AssistantTelemetry.Start(SpanKinds.ExecutorCall);
        AssistantTelemetry.Set(span, SpanAttributes.ExecutorId, executor.Id);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var result = await ExecuteCoreAsync(executor, package, runId, estimate, origin, correlationId, approvalId, facts, span, ct).ConfigureAwait(false);
            if (result.Status is ExecutionStatus.Completed or ExecutionStatus.Submitted or ExecutionStatus.Failed)
            {
                try
                {
                    _store.RecordRunMeta(result, package.Capability, (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _audit.Write(actor: "assistant", action: "executor.run", outcome: "error", reason: "stats_failed", detail: $"run={result.RunId} cause={ex.GetType().Name}");
                }
            }

            AssistantTelemetry.Set(span, SpanAttributes.CostEur, result.CostEur);
            AssistantTelemetry.Set(span, SpanAttributes.Outcome, result.Status == ExecutionStatus.Completed ? "completed" : result.ReasonCode);
            return result;
        }
        catch (OperationCanceledException)
        {
            AssistantTelemetry.Set(span, SpanAttributes.Outcome, "cancelled");
            throw;
        }
    }

    private async Task<ExecutionResult> ExecuteCoreAsync(
        IExecutor executor, TaskPackage package, string runId, decimal estimate, ActionOrigin origin, string correlationId, string? approvalId, StepFacts? facts, System.Diagnostics.Activity? span, CancellationToken ct)
    {
        var actor = AssistantService.ActorLabelFor(origin);
        var perUse = executor.CostModel == ExecutorCostModel.PerUse;
        ExecutorOutput output;
        // The package budget bounds the wall-clock time too: the caller's token and the timeout cancel the same call.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(package.Budget.MaxDuration);
        // SEC1-S3b: issued after every gate passed, just before the side effect; an unused grant is revoked below, never leaked.
        string? grantId = null;
        if (_grants is not null)
        {
            try
            {
                grantId = _grants.Issue(new GrantScope(GrantEnforcingExecutorHttp.RunAction, executor.EgressHost, estimate, null, runId));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Refuse(runId, executor.Id, origin, correlationId, "grant_error", approvalId, error: true, cause: ex.GetType().Name);
            }
        }

        IDisposable? ambient = grantId is null ? null : GrantScopeContext.Enter(grantId);
        // OBS1c: only a package declared idempotent, with no external effect, may reuse an earlier answer; every gate above already passed.
        var cacheKey = CacheKeyFor(executor, package, facts);
        var cacheLabel = facts is not null && (facts.Taint.HasFlag(StepTaint.UntrustedInput) || (facts.Arguments?.Any(a => a.Label == TrustLabel.Untrusted) ?? false))
            ? TrustLabel.Untrusted
            : TrustLabel.Trusted;
        try
        {
            if (package.Deferrable && executor is IBatchExecutor batchExecutor)
            {
                // EXEC2c: a non-urgent job goes to the provider's batch queue (cheaper); the background poller completes the run later.
                var submission = await batchExecutor.SubmitBatchAsync(package, new ExecutorRunContext(runId, correlationId, estimate, actor), limit.Token).ConfigureAwait(false);
                output = submission.BatchRef is { } batchRef
                    ? new ExecutorOutput(ExecutionStatus.Submitted, DeferredReason, "", 0m, ExternalRef: batchRef)
                    : ExecutorOutput.Fail(submission.ReasonCode, spendUnknown: submission.SpendUnknown);
            }
            else if (cacheKey is not null && _cache!.TryGet(cacheKey, cacheLabel) is { } cached)
            {
                AssistantTelemetry.Set(span, SpanAttributes.CacheStatus, "hit");
                RememberCacheKey(runId, cacheKey);
                output = ExecutorOutput.Done(cached.Value, 0m);
            }
            else
            {
                if (cacheKey is not null)
                {
                    AssistantTelemetry.Set(span, SpanAttributes.CacheStatus, "miss");
                }

                output = await executor.ExecuteAsync(package, new ExecutorRunContext(runId, correlationId, estimate, actor), limit.Token).ConfigureAwait(false);
                if (cacheKey is not null && output.Status == ExecutionStatus.Completed && output.Text.Length > 0)
                {
                    _cache!.Put(cacheKey, output.Text, cacheLabel);
                    RememberCacheKey(runId, cacheKey);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The request may have reached the provider: the owner must be able to see that a charge can exist.
            WriteSpendUnknown(executor, correlationId, "cancelled");
            Record(runId, executor.Id, ExecutionStatus.Failed, "cancelled", 0m, null, null, null, actor, correlationId, approvalId);
            throw;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            WriteSpendUnknown(executor, correlationId, "timeout");
            return Record(runId, executor.Id, ExecutionStatus.Failed, "timeout", 0m, null, null, null, actor, correlationId, approvalId, spendUnknown: perUse);
        }
        catch (Exception ex)
        {
            WriteSpendUnknown(executor, correlationId, ex.GetType().Name);
            return Record(runId, executor.Id, ExecutionStatus.Failed, "executor_error", 0m, null, null, null, actor, correlationId, approvalId, spendUnknown: perUse);
        }
        finally
        {
            ambient?.Dispose();
            if (grantId is not null)
            {
                _grants!.Revoke(grantId);
            }
        }

        var cost = Math.Round(Math.Max(0m, output.CostEur), 6, MidpointRounding.AwayFromZero);
        if (output.InputTokens is { } inputTokens)
        {
            AssistantTelemetry.Set(span, SpanAttributes.InputTokens, inputTokens);
        }

        if (output.OutputTokens is { } outputTokens)
        {
            AssistantTelemetry.Set(span, SpanAttributes.OutputTokens, outputTokens);
        }

        // EXEC2c: cache writes and reads are visible in the trace next to the plain tokens (the cost above already prices them).
        if (output.CacheWriteTokens is { } cacheWrite)
        {
            AssistantTelemetry.Set(span, SpanAttributes.CacheWriteTokens, cacheWrite);
        }

        if (output.CacheReadTokens is { } cacheRead)
        {
            AssistantTelemetry.Set(span, SpanAttributes.CacheReadTokens, cacheRead);
        }

        // OBS1 follow-up: a subscription executor books no EUR, but its tokens still count against the owner's token caps.
        if (!perUse)
        {
            _budget.RecordTokenUsage(executor.Id, (output.InputTokens ?? 0L) + (output.CacheWriteTokens ?? 0L) + (output.CacheReadTokens ?? 0L), output.OutputTokens ?? 0L);
        }

        if (output.SpendUnknown)
        {
            WriteSpendUnknown(executor, correlationId, output.ReasonCode);
        }

        // A received answer is booked before anything else looks at it, so no later failure can skip the booking.
        if (perUse && !output.SpendBooked && cost > 0m)
        {
            try
            {
                _budget.RecordModelSpend(executor.Id, cost, _gateway.Settings.BudgetProject, _gateway.Settings.BudgetCategory, correlationId, inputTokens: (output.InputTokens ?? 0L) + (output.CacheWriteTokens ?? 0L) + (output.CacheReadTokens ?? 0L), outputTokens: output.OutputTokens ?? 0L);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _audit.Write(actor: "assistant", action: "budget.model_spend_unknown", outcome: "error", detail: $"correlation={correlationId} executor={executor.Id} cause={ex.GetType().Name} stage=record");
            }
        }

        if (_grants is not null && cost > estimate)
        {
            try
            {
                _audit.Write(actor: "assistant", action: "executor.cost_over_grant", outcome: "error", detail: $"correlation={correlationId} executor={executor.Id} cost={cost} cap={estimate}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The booking above is done; a failed advisory audit must not undo or hide the run.
            }
        }

        string? artifactId = null;
        var status = output.Status;
        var reasonCode = output.ReasonCode;
        if (output.Status == ExecutionStatus.Completed && output.Text.Length > 0)
        {
            try
            {
                artifactId = _store.WriteArtifact(output.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The work and its cost exist; only its text could not be kept. Say so instead of reporting a clean success.
                status = ExecutionStatus.Failed;
                reasonCode = "artifact_error";
            }
        }

        if (status == ExecutionStatus.Submitted && reasonCode == DeferredReason && output.ExternalRef is { } batchReference)
        {
            // The batch exists at the provider: it must be tracked or it would run (and be charged) with nobody to collect it.
            try
            {
                _store.AddDeferred(new DeferredRun(runId, executor.Id, batchReference, package.ResumeMissionId, correlationId, actor, DateTimeOffset.UtcNow));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WriteSpendUnknown(executor, correlationId, "deferred_untracked");
                (status, reasonCode) = (ExecutionStatus.Failed, "deferred_untracked");
                _audit.Write(actor: actor, action: "executor.deferred", outcome: "error", reason: "untracked", detail: $"correlation={correlationId} run={runId} cause={ex.GetType().Name}");
            }
        }

        return Record(runId, executor.Id, status, reasonCode, cost, artifactId, output.ExternalRef, output.ApprovalId, actor, correlationId, approvalId, spendUnknown: perUse && output.SpendUnknown);
    }

    /// <summary>
    /// OBS1 follow-up (6): where a package may be declared <see cref="TaskPackage.Idempotent"/>. Research, planning, review and writing hand back a text
    /// and change nothing outside; code work (a coding task in a worktree) always has an effect and never qualifies. A step with an external effect is
    /// never reused whatever this says (<see cref="CacheKeyFor"/>).
    /// </summary>
    public static bool CanBeIdempotent(ExecutorCapabilities capability) =>
        capability != ExecutorCapabilities.None && (capability & ExecutorCapabilities.Code) == 0;

    /// <summary>Remembers which cache entry a run was served from or stored in, so a Rejected verdict can drop it. Bounded: past the cap the oldest knowledge is dropped (the entry then expires with its TTL).</summary>
    private void RememberCacheKey(string runId, string cacheKey)
    {
        if (_cacheKeyByRun.Count >= MaxTrackedCacheRuns)
        {
            _cacheKeyByRun.Clear();
        }

        _cacheKeyByRun[runId] = cacheKey;
    }

    /// <summary>The cache key of an idempotent, effect-free package on this executor, or null when this run must not be cached.</summary>
    private string? CacheKeyFor(IExecutor executor, TaskPackage package, StepFacts? facts)
    {
        // OBS1 follow-up (6): the flag alone is not enough. Only answer-only task types on an executor that does not start work elsewhere may be reused, whatever the caller says.
        if (_cache is not { Enabled: true } || !package.Idempotent || !CanBeIdempotent(package.Capability) || executor.Kind == ExecutorKind.CodingCli || (facts?.Taint.HasFlag(StepTaint.ExternalEffect) ?? false))
        {
            return null;
        }

        return CallCache.KeyFor(
            "executor",
            executor.Id,
            package.Capability.ToString(),
            package.Goal,
            package.MemoryContext,
            package.SuccessCriteria,
            package.ResultSchema,
            package.Budget.MaxTurns.ToString(CultureInfo.InvariantCulture),
            StepFacts.Canonical(facts));
    }

    private ExecutionResult Record(
        string runId, string executorId, ExecutionStatus status, string reasonCode, decimal cost, string? artifactId, string? externalRef, string? resultApprovalId,
        string actor, string correlationId, string? approvalId, bool spendUnknown = false)
    {
        var result = new ExecutionResult(runId, executorId, status, reasonCode, cost, artifactId, externalRef, resultApprovalId, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow) { SpendUnknown = spendUnknown };
        try
        {
            _store.Insert(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _audit.Write(actor: actor, action: "executor.run", outcome: "error", reason: "record_failed", detail: Detail(correlationId, runId, executorId, cost, artifactId, approvalId) + $" cause={ex.GetType().Name}");
            return result;
        }

        _audit.Write(
            actor: actor,
            action: "executor.run",
            outcome: status switch
            {
                ExecutionStatus.Completed => "ok",
                ExecutionStatus.Submitted => "submitted",
                _ => "error",
            },
            reason: reasonCode,
            detail: Detail(correlationId, runId, executorId, cost, artifactId, approvalId ?? resultApprovalId));
        return result;
    }

    private ExecutionResult Refuse(string runId, string executorId, ActionOrigin origin, string correlationId, string reasonCode, string? approvalId, bool error = false, string? cause = null)
    {
        _audit.Write(
            actor: AssistantService.ActorLabelFor(origin),
            action: "executor.run",
            outcome: error ? "error" : "deny",
            reason: reasonCode,
            detail: Detail(correlationId, runId, executorId, 0m, artifactId: null, approvalId) + (cause is null ? "" : $" cause={cause}"));
        return new ExecutionResult(runId, executorId, ExecutionStatus.Refused, reasonCode, 0m, null, null, null, ExecutionVerdict.Unverified, DateTimeOffset.UtcNow);
    }

    /// <summary>A request that may have been charged but whose cost is unknown: nothing to book, but visible to the owner. Gateways audit their own.</summary>
    private void WriteSpendUnknown(IExecutor executor, string correlationId, string cause)
    {
        if (executor.CostModel == ExecutorCostModel.PerUse && executor.Kind != ExecutorKind.Gateway)
        {
            _audit.Write(actor: "assistant", action: "budget.model_spend_unknown", outcome: "error", detail: $"correlation={correlationId} executor={executor.Id} cause={cause}");
        }
    }

    private static string Detail(string correlationId, string runId, string executorId, decimal cost, string? artifactId, string? approvalId) =>
        string.Create(CultureInfo.InvariantCulture, $"correlation={correlationId} run={runId} executor={executorId} cost={cost:0.######}")
        + (artifactId is null ? "" : $" artifact={artifactId}")
        + (approvalId is null ? "" : $" approval={approvalId}");

    private static decimal RoundUpToCent(decimal eur) => eur <= 0m ? 0m : Math.Max(0.01m, Math.Ceiling(eur * 100m) / 100m);
}

/// <summary>What an approval of <c>executor.run</c> stores: the run, the executor, the package, the amount the owner approved and the step facts (null in a payload stored before SEC1).</summary>
internal sealed record ExecutorApprovalRequest(string RunId, string ExecutorId, TaskPackage Package, decimal EstimateEur, StepFacts? Facts = null, string? SubjectId = null);

public enum ApprovalPollState
{
    Pending,
    Settled,
    NotGranted,
}

/// <summary>The state of an executor approval; <see cref="Result"/> is the approved run's stored result once it settled.</summary>
public sealed record ApprovalPoll(ApprovalPollState State, ExecutionResult? Result);
