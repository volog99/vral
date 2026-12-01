using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Approvals;

public enum ApprovalActionOutcome
{
    Approved,
    Denied,
    NotFound,
    AlreadyResolved,
    Expired,
    HashMismatch,
    Forbidden,

    /// <summary>The stored content no longer hashes to the value the owner authorized (TRUST10B2); nothing ran.</summary>
    ContentChanged,
}

public sealed record ApprovalActionResult(ApprovalActionOutcome Outcome, ApprovalItemDto? Item, object? ExecutedResult, string? Reason);

/// <summary>
/// Owner Inbox propria dell'assistente (T-016, requisito 6): stessa semantica di
/// ryzhuk_os/owner_inbox.py (hash della risorsa, scadenza, un solo scrittore per voce),
/// riscritta qui perche' l'Assistant Service e' un processo .NET separato (RFC-008 §5,
/// "i registri restano due"): l'assistente non chiama owner_inbox.py in-process, ne
/// replica la logica; la replica reale verso Ryzhuk OS (quando la risorsa e' sua) resta
/// di AS-5 (Ryzhuk OS Adapter).
///
/// Ogni "kind" di azione pendente (RequireApproval) si registra qui con un handler di
/// esecuzione (RegisterHandler) e, quando serve rivalidare la risorsa all'approvazione,
/// un fornitore di hash corrente (RegisterHashProvider): l'azione stessa e' serializzata
/// (PayloadJson) cosi' la coda sopravvive a un riavvio del servizio.
/// </summary>
public sealed class ApprovalsService
{
    /// <summary>Resource types and action kinds that are strict by construction (coding agent tasks), whatever is registered.</summary>
    private const string FixedStrictTypePrefix = "coding_task";

    private readonly ApprovalStore _store;
    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _events;
    private readonly TimeProvider _time;
    private readonly BackgroundErrorCounter _auditGaps;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Func<ApprovalRecord, CancellationToken, Task<object?>>> _handlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, string?>> _hashProviders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _strictHashTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _claimBeforeExecuteKinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<string, string>> _denyHandlers = new(StringComparer.Ordinal);

    public ApprovalsService(ApprovalStore store, AuditLedger audit, AssistantEventBus events, TimeProvider? time = null, BackgroundErrorCounter? auditGaps = null)
    {
        _auditGaps = auditGaps ?? BackgroundErrors.AuditGaps;
        _store = store;
        _audit = audit;
        _events = events;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Un registro (ModelRegistry, ToolRegistry, ...) si registra qui per rieseguire un'azione approvata.</summary>
    public void RegisterHandler(string actionKind, Func<string, CancellationToken, Task<object?>> handler)
    {
        lock (_lock)
        {
            _handlers[actionKind] = (record, ct) => handler(record.PayloadJson, ct);
        }
    }

    /// <summary>
    /// Like <see cref="RegisterHandler"/>, but the handler also receives the persisted <c>resource_ref</c> the
    /// approval was bound to, so it can refuse a payload that no longer agrees with what the owner approved.
    /// </summary>
    public void RegisterBoundHandler(string actionKind, Func<string, string, CancellationToken, Task<object?>> handler)
    {
        lock (_lock)
        {
            _handlers[actionKind] = (record, ct) => handler(record.ResourceRef, record.PayloadJson, ct);
        }
    }

    /// <summary>
    /// Like <see cref="RegisterHandler"/>, but the handler also receives the id of the approval being executed, so it can refuse
    /// to run for an approval that is not the one the resource is currently waiting for (TASK-011b: a merge commit names the
    /// approval it was made under).
    /// </summary>
    /// <param name="claimBeforeExecute">
    /// For an action that spends money and must run at most once: the entry is claimed (Pending -> Approved, atomic and persisted)
    /// BEFORE the handler runs, the handler gets a token the HTTP request cannot cancel, and it is never run again (not after a
    /// failure, not after a restart). Only the kinds that ask for it behave this way: every other kind keeps the legacy order.
    /// </param>
    public void RegisterIdentifiedHandler(string actionKind, Func<string, string, CancellationToken, Task<object?>> handler, bool claimBeforeExecute = false)
    {
        lock (_lock)
        {
            _handlers[actionKind] = (record, ct) => handler(record.Id, record.PayloadJson, ct);
            if (claimBeforeExecute)
            {
                _claimBeforeExecuteKinds.Add(actionKind);
            }
            else
            {
                _claimBeforeExecuteKinds.Remove(actionKind);
            }
        }
    }

    private bool IsClaimBeforeExecute(string actionKind)
    {
        lock (_lock)
        {
            return _claimBeforeExecuteKinds.Contains(actionKind);
        }
    }

    /// <summary>
    /// Un registro si registra qui per dare l'hash corrente di una risorsa (prefisso di resource_ref prima di ':').
    /// Con <paramref name="strict"/> l'approvazione ignora l'eco del client: l'hash fresco deve esistere
    /// ed essere uguale a quello registrato, e la voce si rivendica prima di eseguire l'handler.
    /// La rigidita' puo' solo aumentare: <c>strict: false</c> non declassa mai un tipo gia' strict, e i tipi
    /// <c>coding_task*</c> sono sempre strict (anche senza provider registrato: in tal caso fail-closed).
    /// </summary>
    public void RegisterHashProvider(string resourceType, Func<string, string?> provider, bool strict = false)
    {
        lock (_lock)
        {
            _hashProviders[resourceType] = provider;
            if (strict)
            {
                _strictHashTypes.Add(resourceType);
            }
        }
    }

    /// <summary>
    /// Deny hook di un "kind" di azione: chiamato (id voce, payload) quando una voce di tipo strict
    /// passa a Denied, per Deny e per ResolveAsDenied. Le voci non strict non lo usano. Il hook gira
    /// DOPO la transizione di stato e non puo' annullarla: le eccezioni sono catturate e verbalizzate
    /// (<c>approval_deny_hook_failed</c>), quindi il hook deve essere idempotente (un riconciliatore
    /// puo' rieseguire la pulizia).
    /// </summary>
    public void RegisterDenyHandler(string actionKind, Action<string, string> onDenied)
    {
        lock (_lock)
        {
            _denyHandlers[actionKind] = onDenied;
        }
    }

    public ApprovalItemDto Enqueue(
        ApprovalKind kind,
        string resourceRef,
        string resourceHash,
        string requestedBy,
        string reason,
        string actionKind,
        string payloadJson,
        bool snapshotRequired,
        TimeSpan? ttl = null,
        RiskClass? riskClass = null)
    {
        var now = _time.GetUtcNow();
        var record = new ApprovalRecord
        {
            Id = "appr-" + Guid.NewGuid().ToString("n"),
            Kind = kind,
            ResourceRef = resourceRef,
            ResourceHash = resourceHash,
            State = ApprovalState.Pending,
            RequestedBy = requestedBy,
            Reason = reason,
            CreatedAt = now.ToString("O"),
            ExpiresAt = now.Add(ttl ?? TimeSpan.FromHours(24)).ToString("O"),
            ActionKind = actionKind,
            PayloadJson = payloadJson,
            SnapshotRequired = snapshotRequired,
            RiskClass = riskClass,
        };
        _store.Insert(record);
        PublishChanged(record);
        return record.ToDto();
    }

    /// <summary>Id and stored payload of every pending item of one action kind; for an internal sweep that must recognise its own requests (the DTO does not carry the payload).</summary>
    public IReadOnlyList<(string Id, string PayloadJson)> ListPendingPayloads(string actionKind) =>
        _store.ListAll().Where(r => r.State == ApprovalState.Pending && r.ActionKind == actionKind).Select(r => (r.Id, r.PayloadJson)).ToList();

    public IReadOnlyList<ApprovalItemDto> ListPending() =>
        _store.ListAll().Where(r => r.State == ApprovalState.Pending).Select(r => r.ToDto()).ToList();

    /// <summary>QUALFIX1 S6 (R12): bounded newest-first page of the pending items for GET /approvals; <see cref="ListPending"/> stays unbounded for internal callers.</summary>
    public Page<ApprovalItemDto> ListPendingPage(PageRequest page) => _store.ListPage(page, ApprovalState.Pending).Map(r => r.ToDto());

    public IReadOnlyList<ApprovalItemDto> ListAll() => _store.ListAll().Select(r => r.ToDto()).ToList();

    public ApprovalItemDto? Get(string id) => _store.Get(id)?.ToDto();

    /// <summary>The kind and stored payload of an item, for the zone check of its approve route (TRUST10B2); the DTO carries neither. Null when there is no such item.</summary>
    public (string ActionKind, string PayloadJson)? GetContent(string id) => _store.Get(id) is { } r ? (r.ActionKind, r.PayloadJson) : null;

    /// <summary>Approva ed esegue l'azione (RFC-008 §11: solo owner_command puo' approvare/negare, verificato dal chiamante). 409 su hash cambiato o scadenza (owner_inbox.py.act).</summary>
    public async Task<ApprovalActionResult> ApproveAsync(string id, string? currentHash, Func<bool, Task>? beforeExecute, CancellationToken ct, string? expectedPayloadSha256 = null)
    {
        var record = _store.Get(id);
        if (record is null)
        {
            return new ApprovalActionResult(ApprovalActionOutcome.NotFound, null, null, "voce non trovata");
        }

        // FEATS2-FIX1: the owner's decision instant is read once, here, before any snapshot or handler can take time; every approve path logs this instant.
        var decidedAt = _time.GetUtcNow();

        if (record.State != ApprovalState.Pending)
        {
            return new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, record.ToDto(), null, "voce gia' risolta");
        }

        // TRUST10B2: with an authorized content hash the stored payload must still be that content; every transition below is a compare-and-swap on the exact text hashed here.
        string? casPayload = null;
        if (expectedPayloadSha256 is not null)
        {
            if (!string.Equals(ContentHash.Sha256Hex(record.PayloadJson), expectedPayloadSha256, StringComparison.Ordinal))
            {
                return ContentChanged(record);
            }

            casPayload = record.PayloadJson;
        }

        // STAB3-B: one fail-closed, culture-independent expiry check on every path (an unreadable expires_at is refused as expired).
        if (IsExpiredOrUnparsable(record.ExpiresAt, _time.GetUtcNow()))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.Expired, record.ToDto(), null, "voce scaduta");
        }

        // Il provider si legge sotto lock ma si invoca fuori: puo' fare I/O lento e non deve
        // bloccare RegisterHandler/RegisterHashProvider ne' altre approvazioni.
        var binding = FindHashProvider(record);
        if (binding.Strict)
        {
            return await ApproveStrictAsync(record, binding, currentHash, beforeExecute, decidedAt, ct, casPayload).ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(record.ResourceHash))
        {
            // SECFIX1 F6: with a provider bound the server's fresh hash ALWAYS decides (null = resource gone = mismatch); a client-supplied
            // hash is only an additional check, so echoing the stored hash can never approve a changed resource. Without a provider the
            // client hash is the only evidence there is (null = mismatch).
            var mismatch = binding.Provider is { } provider
                ? !string.Equals(provider(binding.ResourceId), record.ResourceHash, StringComparison.Ordinal)
                    || (currentHash is not null && !string.Equals(currentHash, record.ResourceHash, StringComparison.Ordinal))
                : !string.Equals(currentHash, record.ResourceHash, StringComparison.Ordinal);
            if (mismatch)
            {
                return new ApprovalActionResult(ApprovalActionOutcome.HashMismatch, record.ToDto(), null, "hash della risorsa cambiato dopo la richiesta");
            }
        }

        if (IsClaimBeforeExecute(record.ActionKind))
        {
            return await ClaimAndExecuteAsync(record, beforeExecute, decidedAt, casPayload).ConfigureAwait(false);
        }

        // Atomic claim (A-004): Pending -> Approved before the handler runs, so a concurrent approve gets AlreadyResolved and a
        // concurrent deny can no longer be overwritten. A failed handler hands the entry back (Approved -> Pending): same retry
        // semantics as before the claim existed.
        // The hash provider may have been slow: re-check expiry right before the claim and make the claim itself expiry-aware
        // (same UPDATE, injected clock), so an entry that lapsed meanwhile is never approved. An unparsable expires_at fails closed.
        if (IsExpiredOrUnparsable(record.ExpiresAt, _time.GetUtcNow()))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.Expired, record.ToDto(), null, "voce scaduta");
        }

        if (!_store.TryTransitionState(record.Id, ApprovalState.Pending, ApprovalState.Approved, _time.GetUtcNow(), casPayload))
        {
            var lost = _store.Get(record.Id);
            if (casPayload is not null && lost is { State: ApprovalState.Pending } && lost.PayloadJson != casPayload)
            {
                return ContentChanged(lost);
            }

            // Expired only when the row really is: a Pending row that is still live (entry handed back by another approve whose handler failed) is a lost race.
            return lost is { State: ApprovalState.Pending } && IsExpiredOrUnparsable(lost.ExpiresAt, _time.GetUtcNow())
                ? new ApprovalActionResult(ApprovalActionOutcome.Expired, lost.ToDto(), null, "voce scaduta")
                : new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, (lost ?? record).ToDto(), null, "voce gia' risolta");
        }

        object? executedResult = null;
        try
        {
            var handler = FindHandler(record.ActionKind);
            if (handler is not null)
            {
                if (beforeExecute is not null)
                {
                    await beforeExecute(record.SnapshotRequired).ConfigureAwait(false);
                }

                executedResult = await handler(record, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            _store.TryTransitionState(record.Id, ApprovalState.Approved, ApprovalState.Pending);
            throw;
        }

        var approved = record with { State = ApprovalState.Approved };
        _audit.Write("owner", "approval_approve", "approved", reason: record.Reason, capability: record.ActionKind, riskClass: RiskLabel(record), detail: DecisionDetail(record, decidedAt));
        PublishChanged(approved);
        return new ApprovalActionResult(ApprovalActionOutcome.Approved, approved.ToDto(), executedResult, null);
    }

    public ApprovalActionResult Deny(string id)
    {
        var record = _store.Get(id);
        if (record is null)
        {
            return new ApprovalActionResult(ApprovalActionOutcome.NotFound, null, null, "voce non trovata");
        }

        var decidedAt = _time.GetUtcNow();
        if (record.State != ApprovalState.Pending)
        {
            return new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, record.ToDto(), null, "voce gia' risolta");
        }

        var denied = record with { State = ApprovalState.Denied };
        if (FindHashProvider(record).Strict)
        {
            // Strict: claim Pending -> Denied atomically so a concurrent approve cannot also win.
            if (!_store.TryTransitionState(id, ApprovalState.Pending, ApprovalState.Denied))
            {
                return new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, _store.Get(id)?.ToDto() ?? record.ToDto(), null, "voce gia' risolta");
            }

            RecordBestEffort("approvals.deny_audit", () => _audit.Write("owner", "approval_deny", "denied", reason: record.Reason, capability: record.ActionKind, riskClass: RiskLabel(record), detail: DecisionDetail(record, decidedAt)));
            RecordBestEffort("approvals.deny_event", () => PublishChanged(denied));
            RunDenyHandler(record);
            return new ApprovalActionResult(ApprovalActionOutcome.Denied, denied.ToDto(), null, null);
        }

        // Every kind claims Pending -> Denied atomically: an Approve that already claimed the entry (claim-before-execute money kinds and
        // the legacy handler path alike) must not be overwritten with Denied while its run is in flight, nor 'denied' be published for it.
        if (!_store.TryTransitionState(id, ApprovalState.Pending, ApprovalState.Denied))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, _store.Get(id)?.ToDto() ?? record.ToDto(), null, "voce gia' risolta");
        }

        _audit.Write("owner", "approval_deny", "denied", reason: record.Reason, capability: record.ActionKind, riskClass: RiskLabel(record), detail: DecisionDetail(record, decidedAt));
        PublishChanged(denied);
        return new ApprovalActionResult(ApprovalActionOutcome.Denied, denied.ToDto(), null, null);
    }

    /// <summary>
    /// Risoluzione di sistema (annullamento/scadenza) delle sole voci strict: Pending -> Denied con
    /// transizione condizionata, poi audit <c>approval_auto_deny</c> e deny hook. false se la voce non
    /// esiste, non e' strict o non era piu' Pending (un'altra risoluzione ha vinto: il hook non parte).
    /// Dopo la transizione non lancia mai: un hook che fallisce e' solo verbalizzato.
    /// </summary>
    public bool ResolveAsDenied(string approvalId, string actor, string reason)
    {
        var record = _store.Get(approvalId);
        if (record is null || record.State != ApprovalState.Pending || !FindHashProvider(record).Strict)
        {
            return false;
        }

        if (!_store.TryTransitionState(approvalId, ApprovalState.Pending, ApprovalState.Denied))
        {
            return false;
        }

        var denied = record with { State = ApprovalState.Denied };
        RecordBestEffort("approvals.auto_deny_audit", () => _audit.Write(actor, "approval_auto_deny", "denied", reason: reason, capability: record.ActionKind, detail: $"id={approvalId} resource={record.ResourceRef}"));
        RecordBestEffort("approvals.auto_deny_event", () => PublishChanged(denied));
        RunDenyHandler(record);
        return true;
    }

    /// <summary>
    /// Strict: l'hash fresco (mai l'eco del client) deve esistere ed essere uguale a quello
    /// registrato; la voce si rivendica (Pending -> Approved) PRIMA di eseguire l'handler, cosi'
    /// l'azione parte al piu' una volta. Se l'handler lancia, la voce resta Approved (nessun
    /// secondo tentativo) e l'eccezione si propaga.
    /// </summary>
    private async Task<ApprovalActionResult> ApproveStrictAsync(
        ApprovalRecord record,
        HashProviderBinding binding,
        string? currentHash,
        Func<bool, Task>? beforeExecute,
        DateTimeOffset decidedAt,
        CancellationToken ct,
        string? casPayload = null)
    {
        if (IsExpiredOrUnparsable(record.ExpiresAt, _time.GetUtcNow()))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.Expired, record.ToDto(), null, "voce scaduta");
        }

        var freshHash = binding.Provider?.Invoke(binding.ResourceId);
        var stored = record.ResourceHash;
        if (string.IsNullOrEmpty(stored)
            || freshHash is null
            || !string.Equals(freshHash, stored, StringComparison.Ordinal)
            || (currentHash is not null && !string.Equals(currentHash, stored, StringComparison.Ordinal)))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.HashMismatch, record.ToDto(), null, "hash della risorsa cambiato dopo la richiesta");
        }

        return await ClaimAndExecuteAsync(record, beforeExecute, decidedAt, casPayload).ConfigureAwait(false);
    }

    private static ApprovalActionResult ContentChanged(ApprovalRecord record) =>
        new(ApprovalActionOutcome.ContentChanged, record.ToDto(), null, "contenuto cambiato dopo l'autorizzazione");

    /// <summary>
    /// The claim-then-run tail shared by the strict path and by the action kinds registered with claim-before-execute:
    /// Pending -> Approved first (atomic, expiry-aware), then the handler runs at most once with a token the request cannot cancel.
    /// </summary>
    private async Task<ApprovalActionResult> ClaimAndExecuteAsync(ApprovalRecord record, Func<bool, Task>? beforeExecute, DateTimeOffset decidedAt, string? casPayload = null)
    {
        // The provider may have been slow: re-check expiry right before the claim, and make the claim
        // itself expiry-aware (same UPDATE), so an approval that lapsed meanwhile is never executed.
        if (IsExpiredOrUnparsable(record.ExpiresAt, _time.GetUtcNow()))
        {
            return new ApprovalActionResult(ApprovalActionOutcome.Expired, record.ToDto(), null, "voce scaduta");
        }

        if (!_store.TryTransitionState(record.Id, ApprovalState.Pending, ApprovalState.Approved, _time.GetUtcNow(), casPayload))
        {
            var current = _store.Get(record.Id);
            if (casPayload is not null && current is { State: ApprovalState.Pending } && current.PayloadJson != casPayload)
            {
                return ContentChanged(current);
            }

            // Expired only when the row really is: a Pending row that is still live (entry handed back by another approve whose handler failed) is a current race.
            return current is { State: ApprovalState.Pending } && IsExpiredOrUnparsable(current.ExpiresAt, _time.GetUtcNow())
                ? new ApprovalActionResult(ApprovalActionOutcome.Expired, current.ToDto(), null, "voce scaduta")
                : new ApprovalActionResult(ApprovalActionOutcome.AlreadyResolved, (current ?? record).ToDto(), null, "voce gia' risolta");
        }

        var approved = record with { State = ApprovalState.Approved };
        // The claim is final: audit/event failures must not stop the approved action from running.
        RecordBestEffort("approvals.approve_audit", () => _audit.Write("owner", "approval_approve", "approved", reason: record.Reason, capability: record.ActionKind, riskClass: RiskLabel(record), detail: DecisionDetail(record, decidedAt)));
        RecordBestEffort("approvals.approve_event", () => PublishChanged(approved));

        object? executedResult = null;
        try
        {
            var handler = FindHandler(record.ActionKind);
            if (handler is not null)
            {
                // The claim is final: the approved action no longer belongs to the request, so an aborted
                // request token must not abort it half-way.
                if (beforeExecute is not null)
                {
                    await beforeExecute(record.SnapshotRequired).ConfigureAwait(false);
                }

                executedResult = await handler(record, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // The claim is final (no re-run): leave a trace that the approved action did not complete.
            // Only the exception type is recorded; messages may embed payload content.
            RecordBestEffort("approvals.execute_failed_audit", () => _audit.Write("ryzhuk-assistant", "approval_execute_failed", "error", reason: ex.GetType().Name, capability: record.ActionKind, detail: $"id={record.Id} resource={record.ResourceRef}"));
            throw;
        }

        return new ApprovalActionResult(ApprovalActionOutcome.Approved, approved.ToDto(), executedResult, null);
    }

    /// <summary>
    /// Audit detail of an owner decision: <c>id=&lt;id&gt; decide_ms=&lt;n&gt; resource=&lt;ref&gt;</c> (FEATS2-A, FIX1). The timing token is the SECOND token, after the
    /// server-generated id and before any external text, so the ledger's 600-char cut can never reach it and a forged resource cannot precede it.
    /// </summary>
    private static string DecisionDetail(ApprovalRecord record, DateTimeOffset decidedAt) =>
        $"id={record.Id} {DecisionTiming.FormatIso(record.CreatedAt, decidedAt)} resource={record.ResourceRef}";

    private static string RiskLabel(ApprovalRecord record) => record.RiskClass is { } risk ? RyzhukJson.EnumLabel(risk) : "";

    /// <summary>Strict paths fail closed: an unparsable <c>expires_at</c> counts as expired.</summary>
    private static bool IsExpiredOrUnparsable(string expiresAt, DateTimeOffset now) =>
        !DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
        || parsed <= now;

    /// <summary>
    /// Bookkeeping after a state transition that is already final (audit, event, failure trace):
    /// a failure here must not turn a completed transition into an exception nor skip the deny hook.
    /// </summary>
    private void RecordBestEffort(string siteId, Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Intentionally swallowed: see summary. The gap stays visible as a count and a constant site id (STAB6), never the exception text.
            _auditGaps.Record(siteId);
        }
    }

    private void RunDenyHandler(ApprovalRecord record)
    {
        Action<string, string>? onDenied;
        lock (_lock)
        {
            _denyHandlers.TryGetValue(record.ActionKind, out onDenied);
        }

        if (onDenied is null)
        {
            return;
        }

        try
        {
            onDenied(record.Id, record.PayloadJson);
        }
        catch (Exception ex)
        {
            // The state transition already happened and must not be reported as failed. Only the
            // exception type is recorded: hook messages may embed payload content.
            RecordBestEffort("approvals.deny_hook_failed_audit", () => _audit.Write("ryzhuk-assistant", "approval_deny_hook_failed", "error", reason: ex.GetType().Name, capability: record.ActionKind, detail: $"id={record.Id} resource={record.ResourceRef}"));
        }
    }

    private Func<ApprovalRecord, CancellationToken, Task<object?>>? FindHandler(string actionKind)
    {
        lock (_lock)
        {
            return _handlers.TryGetValue(actionKind, out var handler) ? handler : null;
        }
    }

    /// <summary>
    /// Strictness is a property of the entry, never of provider registration: fixed
    /// <c>coding_task*</c> resource types (case-insensitive, ref without ':' included), a
    /// <c>coding_task*</c> action kind (whatever the resource ref says, so a coding task action cannot
    /// fall back to the legacy echo path through an empty or foreign ref), plus types registered with
    /// <c>strict: true</c>. A strict ref without a registered provider yields a null provider, which the
    /// strict path turns into HashMismatch.
    /// </summary>
    private HashProviderBinding FindHashProvider(ApprovalRecord record)
    {
        var resourceRef = record.ResourceRef;
        var separator = resourceRef.IndexOf(':');
        var type = separator < 0 ? resourceRef : resourceRef[..separator];
        var id = separator < 0 ? "" : resourceRef[(separator + 1)..];
        var fixedStrict = type.AsSpan().Trim().StartsWith(FixedStrictTypePrefix, StringComparison.OrdinalIgnoreCase)
            || record.ActionKind.AsSpan().Trim().StartsWith(FixedStrictTypePrefix, StringComparison.OrdinalIgnoreCase);
        lock (_lock)
        {
            var strict = fixedStrict || _strictHashTypes.Contains(type);
            Func<string, string?>? provider = null;
            if (separator >= 0)
            {
                _hashProviders.TryGetValue(type, out provider);
            }

            return new HashProviderBinding(provider, id, strict);
        }
    }

    private readonly record struct HashProviderBinding(Func<string, string?>? Provider, string ResourceId, bool Strict);

    private void PublishChanged(ApprovalRecord record)
    {
        var envelope = _events.BuildEnvelope(
            type: "rz.assistant.approval_changed",
            subject: $"ryzhuk-assistant/approvals/{record.Id}",
            data: record.ToDto(),
            actorType: ActorType.Owner,
            actorId: "owner",
            visibility: EventVisibility.Owner,
            risk: EventRisk.Medium,
            correlationId: record.Id);
        _events.Publish(envelope);
    }
}
