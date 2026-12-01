using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Snapshots;

namespace Ryzhuk.Assistant.Core.Runtime;

public enum GateStatus
{
    Executed,
    Pending,
    Denied,
    SandboxOnly,

    /// <summary>The zone rules ask a proof, a phone approval or a wait (VO-10): nothing was executed (428).</summary>
    ProofRequired,

    /// <summary>A trust component is down (engine, TPM, vault): nothing was executed (503).</summary>
    TrustUnavailable,
}

/// <summary><c>Trust</c> is set only for <see cref="GateStatus.ProofRequired"/>; for <see cref="GateStatus.TrustUnavailable"/> <c>Value</c> is the component name. Neither carries the session.</summary>
public sealed record GateResult(PolicyDecision Decision, GateStatus Status, object? Value, string? ApprovalId, ZoneDecision? Trust = null);

/// <summary>
/// Corpo di una richiesta al Control Plane per un'azione che modifica stato (T-016,
/// requisito 2, "esecuzione con decisione"): allow esegue (snapshot automatico prima se
/// snapshot_required), require_approval mette in coda (Approvals) e serializza l'azione
/// per rieseguirla dopo, deny/sandbox_only non eseguono nulla. Un'unica implementazione
/// per tutti gli endpoint di registro (models/tools/mcp/permissions/policies/snapshots/nodes),
/// cosi' nessuno dei due puo' dimenticare l'audit o lo snapshot.
/// </summary>
public sealed record GateRequest
{
    public required ActionOrigin Origin { get; init; }

    public required string Capability { get; init; }

    public required RiskClass RiskClass { get; init; }

    public bool InScope { get; init; } = true;

    public bool IrreversibleExternal { get; init; }

    public bool Destructive { get; init; }

    /// <summary>
    /// Forza require_approval anche quando il motore di regole direbbe allow, qualunque
    /// sia l'origine (T-016 revisione requisito 3: <c>ToolDescriptor.ConfirmationRequired</c>
    /// diventa EFFETTIVO). Non declassa mai un deny/sandbox_only gia' deciso: puo' solo
    /// inasprire un allow, come le regole trasversali di RFC-008 §4.2.
    /// </summary>
    public bool ForceRequireApproval { get; init; }

    /// <summary>Nome breve dell'azione per l'audit (es. "model.create", "tool.patch").</summary>
    public required string ActionName { get; init; }

    public required string CorrelationId { get; init; }

    public ApprovalKind ApprovalKind { get; init; } = ApprovalKind.Approval;

    /// <summary>"tipo:id" della risorsa toccata (es. "model:llama3"), per l'hash e per ResolveCurrentHash in ApprovalsService.</summary>
    public required string ResourceRef { get; init; }

    /// <summary>Hash della risorsa AL MOMENTO di questa richiesta (prima della mutazione): vuoto se non applicabile.</summary>
    public string ResourceHash { get; init; } = "";

    /// <summary>Chiave di dispatch per rieseguire l'azione dopo un'approvazione (ApprovalsService.RegisterHandler).</summary>
    public required string PendingActionKind { get; init; }

    /// <summary>L'azione serializzata (JSON), salvata nella coda se require_approval.</summary>
    public required string PayloadJson { get; init; }
}

public sealed class ControlPlaneGate
{
    private readonly AssistantService _assistant;
    private readonly AuditLedger _audit;
    private readonly ApprovalsService _approvals;
    private readonly SnapshotService _snapshots;
    private readonly AssistantEventBus _events;
    private readonly IZoneAuthorizer? _zones;
    private readonly TimeProvider _time;

    public ControlPlaneGate(AssistantService assistant, AuditLedger audit, ApprovalsService approvals, SnapshotService snapshots, AssistantEventBus events, IZoneAuthorizer? zones = null, TimeProvider? time = null)
    {
        _zones = zones;
        _time = time ?? TimeProvider.System;
        _assistant = assistant;
        _audit = audit;
        _approvals = approvals;
        _snapshots = snapshots;
        _events = events;
    }

    public async Task<GateResult> ExecuteAsync(GateRequest request, Func<Task<object?>> performNow)
    {
        if (CheckZone(request) is { } refused)
        {
            return refused;
        }

        var decision = _assistant.EvaluateForGate(request.Origin, request.Capability, request.RiskClass, request.InScope, request.IrreversibleExternal, request.Destructive);
        if (request.ForceRequireApproval && decision.Decision == PolicyOutcome.Allow)
        {
            decision = decision with
            {
                Decision = PolicyOutcome.RequireApproval,
                Reason = "conferma richiesta esplicitamente per questo tool (confirmation_required), qualunque sia l'origine",
                SnapshotRequired = true,
            };
        }

        var actor = AssistantService.ActorLabelFor(request.Origin);

        switch (decision.Decision)
        {
            case PolicyOutcome.Allow:
                if (decision.SnapshotRequired)
                {
                    await _snapshots.CreateAsync($"pre:{request.ActionName}", automatic: true).ConfigureAwait(false);
                }

                var value = await performNow().ConfigureAwait(false);
                Audit(actor, request, decision, "allow");
                PublishNodeChanged(request);
                return new GateResult(decision, GateStatus.Executed, value, null);

            case PolicyOutcome.Deny:
                Audit(actor, request, decision, "deny");
                return new GateResult(decision, GateStatus.Denied, null, null);

            case PolicyOutcome.SandboxOnly:
                Audit(actor, request, decision, "sandbox_only");
                return new GateResult(decision, GateStatus.SandboxOnly, null, null);

            case PolicyOutcome.RequireApproval:
            default:
                var approval = _approvals.Enqueue(
                    request.ApprovalKind,
                    request.ResourceRef,
                    request.ResourceHash,
                    actor,
                    decision.Reason,
                    request.PendingActionKind,
                    request.PayloadJson,
                    decision.SnapshotRequired,
                    riskClass: request.RiskClass);
                Audit(actor, request, decision, "require_approval", approval.Id);
                return new GateResult(decision, GateStatus.Pending, null, approval.Id);
        }
    }

    /// <summary>
    /// The zone check (VO-10): every request, whatever <c>Origin.Type</c> or channel it declares, before the policy engine. Null means go on:
    /// no authorizer (existing tests), Shadow (audited as <c>trust.shadow</c>) or an Allowed decision. Any exception of the authorizer is
    /// <see cref="GateStatus.TrustUnavailable"/>. The text binds action, resource and the full payload, so a proof for another payload never matches.
    /// </summary>
    private GateResult? CheckZone(GateRequest request)
    {
        if (_zones is null)
        {
            return null;
        }

        var (zone, op) = GateZoneMap.For(request.Capability);
        var actor = AssistantService.ActorLabelFor(request.Origin);
        ZoneAuthorization authorization;
        try
        {
            var text = TrustTransactionText.Build(request.ActionName, request.ResourceRef, request.PayloadJson);
            authorization = _zones.Authorize(zone, op, new AuthorizationContext(text, _time.GetUtcNow()));
        }
        catch (Exception)
        {
            authorization = new ZoneAuthorization.Unavailable(TrustComponent.Engine, TrustEnforcement.Enforce);
        }

        var (mode, kind) = authorization switch
        {
            ZoneAuthorization.Decided d => (d.Mode, d.Decision.GetType().Name),
            ZoneAuthorization.Unavailable u => (u.Mode, "Unavailable:" + u.Component),
            _ => (TrustEnforcement.Enforce, "Unknown"),
        };
        if (mode == TrustEnforcement.Shadow)
        {
            _audit.Write(actor, "trust.shadow", "shadow", "trust zone check not enforced yet", request.Capability, request.RiskClass.ToString(), detail: $"zone={zone} op={op} would={kind} correlation={SafeToken(request.CorrelationId)}");
            return null;
        }

        switch (authorization)
        {
            case ZoneAuthorization.Decided { Decision: ZoneDecision.Allowed }:
                return null;
            case ZoneAuthorization.Decided decided:
                var needed = PolicyDecision.Deny(request.Origin.Type, "trust: proof required");
                Audit(actor, request, needed, "proof_required");
                return new GateResult(needed, GateStatus.ProofRequired, null, null, decided.Decision);
            default:
                var down = PolicyDecision.Deny(request.Origin.Type, "trust: component unavailable");
                Audit(actor, request, down, "trust_unavailable");
                return new GateResult(down, GateStatus.TrustUnavailable, (authorization as ZoneAuthorization.Unavailable)?.Component.ToString().ToLowerInvariant() ?? "engine", null);
        }
    }

    // A client-supplied id never forges a key=value of its own: letters, digits and - _ . : only, at most 64 characters.
    private static string SafeToken(string? value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in (value ?? string.Empty).Take(64))
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' ? c : '_');
        }

        return sb.ToString();
    }

    /// <summary>
    /// T-015 (AS-3, requisito 5): unico punto in cui OGNI mutazione di registro (modelli,
    /// tool, MCP, permessi, policy, snapshot) diventa eseguita davvero — quindi l'unico
    /// punto da cui serve pubblicare "un nodo/arco del grafo e' potenzialmente cambiato",
    /// senza dover toccare ciascun registro uno per uno. `request.ResourceRef` e' gia'
    /// nella forma "tipo:id" (es. "model:m1") che coincide con l'id del nodo nel grafo
    /// (GraphService/NodeService, T-016): il consumatore SSE di GET /graph/events lo
    /// inoltra cosi' com'e', senza bisogno di rifare la mappa qui.
    /// </summary>
    private void PublishNodeChanged(GateRequest request)
    {
        var envelope = _events.BuildEnvelope(
            type: "rz.assistant.graph.node_changed",
            subject: $"ryzhuk-assistant/graph/{request.ResourceRef}",
            data: new { node_id = request.ResourceRef, action = request.ActionName },
            actorType: request.Origin.Type == ActionOriginType.OwnerCommand ? ActorType.Owner : ActorType.Ai,
            actorId: AssistantService.ActorLabelFor(request.Origin),
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: request.CorrelationId);
        _events.Publish(envelope);
    }

    private void Audit(string actor, GateRequest request, PolicyDecision decision, string outcome, string? approvalId = null)
    {
        // The client-supplied correlation id goes last and sanitized: it can never forge a key ahead of the real ones.
        var detail = approvalId is null
            ? $"snapshot_required={decision.SnapshotRequired} correlation={SafeToken(request.CorrelationId)}"
            : $"approval_id={approvalId} correlation={SafeToken(request.CorrelationId)}";
        _audit.Write(
            actor: actor,
            action: request.ActionName,
            outcome: outcome,
            reason: decision.Reason,
            capability: request.Capability,
            riskClass: request.RiskClass.ToString(),
            autonomyMode: decision.AutonomyMode?.ToString() ?? "",
            detail: detail);
    }
}
