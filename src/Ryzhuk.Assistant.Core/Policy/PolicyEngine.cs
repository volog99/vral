using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// Motore di regole a 4 esiti (RFC-008 §4-§5): funzione pura, nessuno stato nascosto.
/// Stesso input -&gt; stesso output, sempre. L'ordine dei controlli sotto e' quello
/// scelto dal Director per rendere il contratto (in parte discorsivo) implementabile
/// in modo deterministico e testabile; e' descritto per esteso nel resoconto di T-013.
/// </summary>
public static class PolicyEngine
{
    /// <summary>
    /// Capacita' del Control Plane dell'assistente (ciclo di vita e configurazione:
    /// avvio, pausa, ripresa, arresto, cambio di modalita', configurazione, permessi),
    /// distinte dai permessi della matrice D8 (write_files, ecc.). RFC-008 §4.3.
    /// </summary>
    private static readonly HashSet<string> ControlPlaneCapabilities = new(StringComparer.Ordinal)
    {
        "assistant_lifecycle",
        "config_change",
    };

    public static bool IsControlPlaneCapability(string? capability) =>
        capability is not null && ControlPlaneCapabilities.Contains(capability);

    public static PolicyDecision Decide(PolicyEvaluationRequest request) => ApplyOwnerRule(request, DecideCore(request));

    /// <summary>
    /// TASK-047a1: the owner's rule verdict (resolved by the caller from ACTIVE rules only) can only TIGHTEN a decision: deny -> deny,
    /// ask -> require_approval (an allow becomes a question). An 'allow' verdict changes nothing: it never relaxes a require_approval,
    /// a deny, sandbox_only or emergency_stop (the per-action gate of an experiment is where an allow rule is honoured, and only after
    /// this engine did not deny). The owner's own Control Plane operations stay always allowed (invariant 0 of <see cref="DecideCore"/>).
    /// </summary>
    private static PolicyDecision ApplyOwnerRule(PolicyEvaluationRequest request, PolicyDecision decision)
    {
        if (request.OwnerRule is not { } verdict
            || (IsControlPlaneCapability(request.Capability) && request.Origin.Type == ActionOriginType.OwnerCommand))
        {
            return decision;
        }

        var cited = verdict.RuleId is null ? "nessuna regola" : "regola " + verdict.RuleId;
        return verdict.Outcome switch
        {
            OwnerRuleOutcome.Deny when decision.Decision != PolicyOutcome.Deny =>
                PolicyDecision.Deny(decision.Origin, $"regola del proprietario: vietato ({cited})") with { NodeId = decision.NodeId, Capability = decision.Capability, RiskClass = decision.RiskClass, AutonomyMode = decision.AutonomyMode, IrreversibleExternal = decision.IrreversibleExternal, SnapshotRequired = decision.SnapshotRequired },
            OwnerRuleOutcome.Ask when decision.Decision == PolicyOutcome.Allow =>
                PolicyDecision.RequireApproval(decision.Origin, $"regola del proprietario: conferma richiesta ({cited})") with { NodeId = decision.NodeId, Capability = decision.Capability, RiskClass = decision.RiskClass, AutonomyMode = decision.AutonomyMode, IrreversibleExternal = decision.IrreversibleExternal, SnapshotRequired = decision.SnapshotRequired },
            _ => decision,
        };
    }

    private static PolicyDecision DecideCore(PolicyEvaluationRequest request)
    {
        var originType = request.Origin.Type;

        // 0. Il proprietario non resta mai chiuso fuori (RFC-008 §4.3, correzione del
        // 2026-09-27 su revisione di T-013): le operazioni del proprietario sul Control
        // Plane sono SEMPRE consentite, in ogni modalita' (locked/safe_mode/emergency_stop
        // compresi), sempre in audit. Stesso controllo per self_initiative -> require_
        // approval (deny in emergency_stop); untrusted_content -> deny. Questo controllo
        // precede tutto il resto (permesso, modalita'): la matrice D8 non copre il Control
        // Plane, e nessuna modalita' puo' bloccare il proprietario fuori dalla sua stessa
        // configurazione.
        if (IsControlPlaneCapability(request.Capability))
        {
            var controlPlaneDecision = originType switch
            {
                ActionOriginType.OwnerCommand =>
                    PolicyDecision.Allow(originType, "operazione del proprietario sul Control Plane: sempre consentita (RFC-008 §4.3)"),
                ActionOriginType.SelfInitiative when request.Mode == AutonomyMode.EmergencyStop =>
                    PolicyDecision.Deny(originType, "emergency_stop attivo: iniziativa dell'assistente sul Control Plane negata"),
                ActionOriginType.SelfInitiative =>
                    PolicyDecision.RequireApproval(originType, "iniziativa dell'assistente sul Control Plane: conferma sempre richiesta"),
                _ => PolicyDecision.Deny(originType, "contenuto non fidato: nessuna operazione sul Control Plane"),
            };

            // The owner's own Control Plane operations stay always allowed (invariant above);
            // the Rule of Two applies to every other origin.
            var controlPlaneFinal = controlPlaneDecision with { SnapshotRequired = ComputeSnapshotRequired(request, controlPlaneDecision) };
            return Finish(request, originType == ActionOriginType.OwnerCommand ? controlPlaneFinal : ApplyLethalTrifecta(request, controlPlaneFinal));
        }

        // 0.5 - 4: shared with CheckPermissionPrecondition (PERMREAL1B), so the two never drift apart.
        var shared = EvaluateSharedSteps(request);
        switch (shared.Step)
        {
            case SharedStep.Final:
                return Finish(request, shared.Decision!);
            case SharedStep.Locked:
                // locked: the cross-cutting rules of §4.2 do not apply (RFC-008 §4.3); the untrusted_content clamp
                // (never allow, acceptance criterion #2) stays on: it is an invariant of its own.
                return Finish(request, ApplyLethalTrifecta(request, ApplyUntrustedContentClamp(request, shared.Decision!)));
            case SharedStep.SafeMode:
                // safe_mode: unlike locked, the cross-cutting rules of §4.2 DO apply (RFC-008 §4.3).
                var afterCrossCutting = ApplyCrossCuttingRules(request, shared.Decision!);
                return Finish(request, ApplyLethalTrifecta(request, ApplyUntrustedContentClamp(request, afterCrossCutting)));
        }

        // 5. manual/supervised/mission/sandbox: origine effettiva (untrusted_content si
        //    tratta come self_initiative: "al massimo una proposta", RFC-008 §4.1).
        var effectiveOrigin = originType == ActionOriginType.UntrustedContent
            ? ActionOriginType.SelfInitiative
            : originType;

        var baseDecision = request.Mode switch
        {
            AutonomyMode.Manual => DecideManual(request, effectiveOrigin),
            AutonomyMode.Supervised => DecideSupervised(request, effectiveOrigin),
            AutonomyMode.Mission => DecideMission(request, effectiveOrigin),
            AutonomyMode.Sandbox => PolicyDecision.SandboxOnly(originType, "modalita' sandbox: nessun effetto sullo stabile"),
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Mode, "modalita' non gestita"),
        };

        baseDecision = baseDecision with { Origin = originType };
        var withCrossCutting = ApplyCrossCuttingRules(request, baseDecision);
        var clamped = ApplyUntrustedContentClamp(request, withCrossCutting);
        return Finish(request, ApplyLethalTrifecta(request, clamped));
    }

    private enum SharedStep { None, Final, Locked, SafeMode }

    /// <summary>
    /// Steps 0.5 - 4 of <see cref="DecideCore"/>, extracted unchanged so <see cref="CheckPermissionPrecondition"/> reuses them.
    /// Final: a terminal deny (unknown capability, not-yet-enforced marker, permission off, emergency_stop). Locked / SafeMode: the
    /// mode's read-only verdict, to which the caller applies its own post-processing. None: continue with the mode table.
    /// </summary>
    private static (SharedStep Step, PolicyDecision? Decision) EvaluateSharedSteps(PolicyEvaluationRequest request)
    {
        var originType = request.Origin.Type;

        // 0.5. Capability sconosciuta: non e' ne' nella matrice D8 (RFC-008 §5) ne' fra
        // le capacita' di Control Plane (§4.3, gia' escluse al punto 0) -> deny sempre,
        // qualunque origine/modalita'/stato del permesso. Prima della correzione del
        // 2026-09-27 (T-016) una capability non registrata risultava "on" di default
        // (ResolvePermission in AssistantService), quindi poteva essere allow: bug di
        // sicurezza, non solo di precisione del messaggio (matrice D8 = whitelist, non
        // blacklist).
        if (!string.IsNullOrEmpty(request.Capability) && !PermissionCatalog.Names.Contains(request.Capability))
        {
            return (SharedStep.Final, PolicyDecision.Deny(originType, "capability sconosciuta"));
        }

        // 0.6. AUDITFIX1C (GAP-S2): a D8 permission with no enforcement site is only a label; allowing it would promise a
        // control that does not exist. Deny for every origin and mode (owner_command included), before the permission state.
        if (!string.IsNullOrEmpty(request.Capability) && PermissionCatalog.NotYetEnforced.Contains(request.Capability))
        {
            return (SharedStep.Final, PolicyDecision.Deny(originType, "permesso non ancora applicato: nessun punto di controllo reale"));
        }

        // 1. Permesso spento = non si puo' fare in assoluto, qualunque origine/modalita'.
        if (request.Permission.State == PermissionToggle.Off)
        {
            return (SharedStep.Final, PolicyDecision.Deny(originType, "permesso disattivato per questa capability"));
        }

        // 2. emergency_stop: nega tutto (le uniche eccezioni sono le operazioni del
        // proprietario sul Control Plane, gia' gestite al punto 0). Le regole
        // trasversali di §4.2 non si applicano qui (lettera di §4.2 e RFC-008 §4.3).
        if (request.Mode == AutonomyMode.EmergencyStop)
        {
            return (SharedStep.Final, PolicyDecision.Deny(originType, "emergency_stop attivo: tutto negato salvo le operazioni del proprietario sul Control Plane"));
        }

        // 3. locked: solo lettura (G0), qualunque origine.
        if (request.Mode == AutonomyMode.Locked)
        {
            var decision = request.RiskClass == RiskClass.G0Observation
                ? PolicyDecision.Allow(originType, "modalita' locked: lettura/osservazione (G0) consentita")
                : PolicyDecision.Deny(originType, "modalita' locked: solo lettura, azione oltre G0 negata");
            return (SharedStep.Locked, decision);
        }

        // 4. safe_mode: solo lettura/diagnosi (G0), qualunque origine.
        if (request.Mode == AutonomyMode.SafeMode)
        {
            var decision = request.RiskClass == RiskClass.G0Observation
                ? PolicyDecision.Allow(originType, "modalita' safe_mode: lettura/diagnosi (G0) consentita")
                : PolicyDecision.Deny(originType, "modalita' safe_mode: solo lettura, azione oltre G0 negata");
            return (SharedStep.SafeMode, decision);
        }

        return (SharedStep.None, null);
    }

    /// <summary>
    /// PERMREAL1B (spec permessi-reali §4.1): "is this permission on, and does the mode allow it?", NOT "who decides" (that stays the
    /// upstream decision of each site). Pure, Allow or Deny only. Shares steps 0.5 - 4 with <see cref="DecideCore"/>; adds only
    /// empty capability, out of scope and untrusted_content (deny). The manual/supervised/mission/sandbox origin table is not applied.
    /// The owner's rule can only tighten: deny -> deny, ask -> deny (nobody can be asked here), allow -> no effect. "paused" is
    /// applied by <c>AssistantService.CheckPermission</c>, like <c>EvaluateForGate</c>.
    /// </summary>
    public static PolicyDecision CheckPermissionPrecondition(PolicyEvaluationRequest request)
    {
        var originType = request.Origin.Type;
        var decision = PreconditionCore(request);
        if (decision.Decision == PolicyOutcome.Allow && request.OwnerRule is { } verdict)
        {
            var cited = verdict.RuleId is null ? "nessuna regola" : "regola " + verdict.RuleId;
            decision = verdict.Outcome switch
            {
                OwnerRuleOutcome.Deny => PolicyDecision.Deny(originType, $"regola del proprietario: vietato ({cited})"),
                OwnerRuleOutcome.Ask => PolicyDecision.Deny(originType, $"regola del proprietario: conferma richiesta ma qui non si puo' chiedere ({cited})"),
                _ => decision,
            };
        }

        return Finish(request, decision);
    }

    private static PolicyDecision PreconditionCore(PolicyEvaluationRequest request)
    {
        var originType = request.Origin.Type;
        if (string.IsNullOrEmpty(request.Capability))
        {
            return PolicyDecision.Deny(originType, "capability vuota");
        }

        var shared = EvaluateSharedSteps(request);
        if (shared.Step == SharedStep.Final)
        {
            return shared.Decision!;
        }

        // Fail closed: only the four modes of the table allow here; an undefined value (e.g. a bad cast) is never an Allow.
        if (shared.Step == SharedStep.None
            && request.Mode is not (AutonomyMode.Manual or AutonomyMode.Supervised or AutonomyMode.Mission or AutonomyMode.Sandbox))
        {
            return PolicyDecision.Deny(originType, "modalita' non gestita");
        }

        if (originType == ActionOriginType.UntrustedContent)
        {
            return PolicyDecision.Deny(originType, "contenuto non fidato: nessun permesso concesso");
        }

        if (!request.Permission.InScope)
        {
            return PolicyDecision.Deny(originType, "fuori dal perimetro del permesso");
        }

        return shared.Decision ?? PolicyDecision.Allow(originType, "permesso acceso e modalita' compatibile");
    }

    private static PolicyDecision DecideManual(PolicyEvaluationRequest request, ActionOriginType effectiveOrigin)
    {
        if (effectiveOrigin == ActionOriginType.OwnerCommand)
        {
            return request.RiskClass == RiskClass.G0Observation
                ? PolicyDecision.Allow(effectiveOrigin, "modalita' manual: lettura (G0) consentita senza conferma")
                : PolicyDecision.RequireApproval(effectiveOrigin, "modalita' manual: conferma richiesta su ogni azione >= G1");
        }

        return PolicyDecision.RequireApproval(effectiveOrigin, "modalita' manual: iniziativa dell'assistente sempre con conferma");
    }

    private static PolicyDecision DecideSupervised(PolicyEvaluationRequest request, ActionOriginType effectiveOrigin)
    {
        if (effectiveOrigin == ActionOriginType.OwnerCommand)
        {
            return request.Permission.InScope
                ? PolicyDecision.Allow(effectiveOrigin, "modalita' supervised: ordine del proprietario nel perimetro")
                : PolicyDecision.RequireApproval(effectiveOrigin, "modalita' supervised: ordine fuori dal perimetro dichiarato");
        }

        return PolicyDecision.RequireApproval(effectiveOrigin, "modalita' supervised (default, ADR-079): iniziativa dell'assistente sempre con conferma");
    }

    private static PolicyDecision DecideMission(PolicyEvaluationRequest request, ActionOriginType effectiveOrigin)
    {
        if (effectiveOrigin == ActionOriginType.OwnerCommand)
        {
            return request.Permission.InScope
                ? PolicyDecision.Allow(effectiveOrigin, "modalita' mission: ordine nel perimetro della missione approvata")
                : PolicyDecision.RequireApproval(effectiveOrigin, "modalita' mission: ordine fuori dal perimetro della missione");
        }

        // La missione approvata vale come ordine per le sue sotto-azioni: solo se questa
        // sotto-azione eredita esplicitamente da un ordine approvato ed e' nel perimetro.
        var inheritsApprovedOrder = !string.IsNullOrEmpty(request.Origin.InheritedFrom) && request.Permission.InScope;
        return inheritsApprovedOrder
            ? PolicyDecision.Allow(effectiveOrigin, "modalita' mission: sotto-azione nel perimetro della missione approvata")
            : PolicyDecision.RequireApproval(effectiveOrigin, "modalita' mission: fuori dal perimetro della missione, conferma richiesta");
    }

    /// <summary>
    /// Regole trasversali di RFC-008 §4.2, valide in ogni modalita' tranne locked ed
    /// emergency_stop (RFC-008 §4.3): possono solo INASPRIRE un allow/sandbox_only
    /// verso require_approval, mai allentare un deny.
    /// </summary>
    private static PolicyDecision ApplyCrossCuttingRules(PolicyEvaluationRequest request, PolicyDecision decision)
    {
        var canEscalate = decision.Decision is PolicyOutcome.Allow or PolicyOutcome.SandboxOnly;
        var result = decision;

        // Voce sotto soglia ASR -> chiarimento richiesto, anche per un owner_command.
        if (canEscalate
            && request.Origin.Type == ActionOriginType.OwnerCommand
            && request.Origin.Channel == OriginChannel.Voice
            && IsBelowAsrThreshold(request))
        {
            result = PolicyDecision.RequireApproval(decision.Origin, "voce sotto la soglia ASR: chiarimento richiesto");
            canEscalate = false;
        }

        // Azione irreversibile verso l'esterno: require_approval anche su owner_command,
        // salvo che la modalita' sia gia' sandbox (nessun effetto reale possibile li').
        if (canEscalate
            && request.IrreversibleExternal
            && request.Authority.ConfirmIrreversibleExternal
            && request.Mode != AutonomyMode.Sandbox)
        {
            result = PolicyDecision.RequireApproval(decision.Origin, "azione irreversibile verso l'esterno: conferma richiesta (authority.confirm_irreversible_external)");
            canEscalate = false;
        }

        // G4 o promozione a stabile: require_approval sempre, snapshot obbligatorio.
        var isCritical = request.RiskClass == RiskClass.G4CriticalAction || request.Capability == "self_improve_stable";
        if (canEscalate && isCritical)
        {
            result = PolicyDecision.RequireApproval(decision.Origin, "classe di rischio G4 o promozione a stabile: conferma sempre richiesta");
        }

        return result with { SnapshotRequired = ComputeSnapshotRequired(request, result) };
    }

    private static bool ComputeSnapshotRequired(PolicyEvaluationRequest request, PolicyDecision decision)
    {
        var isCritical = request.RiskClass == RiskClass.G4CriticalAction || request.Capability == "self_improve_stable";
        return decision.SnapshotRequired
            || isCritical
            || request.RiskClass is RiskClass.G3ControlledChange or RiskClass.G4CriticalAction
            || request.IsDestructive
            || request.IsConfigChange;
    }

    private static bool IsBelowAsrThreshold(PolicyEvaluationRequest request)
    {
        if (request.Origin.BelowConfidenceThreshold == true)
        {
            return true;
        }

        return request.Origin.AsrConfidence is { } confidence && confidence < request.Authority.AsrMinConfidence;
    }

    /// <summary>
    /// Rete di sicurezza: un'azione con origin=untrusted_content non deve MAI risultare
    /// decision=allow (criterio di accettazione T-013 #2), qualunque sia la modalita'.
    /// Non fa parte delle regole trasversali di §4.2: resta attiva anche in locked.
    /// </summary>
    private static PolicyDecision ApplyUntrustedContentClamp(PolicyEvaluationRequest request, PolicyDecision decision)
    {
        if (request.Origin.Type == ActionOriginType.UntrustedContent && decision.Decision == PolicyOutcome.Allow)
        {
            return PolicyDecision.RequireApproval(ActionOriginType.UntrustedContent, "contenuto non fidato: al massimo una proposta, mai un ordine eseguito") with
            {
                SnapshotRequired = decision.SnapshotRequired,
            };
        }

        return decision;
    }

    /// <summary>
    /// Rule of Two (SEC1, lethal trifecta): a step that combines private data (A), untrusted
    /// input (B) and external communication or state change (C) must ask the owner on EVERY
    /// occurrence: never allow, never covered by a mission scope or an inherited approval.
    /// Only tightens: a deny stays a deny, sandbox mode stays sandbox_only (no real effect there).
    /// Any pair alone leaves the decision unchanged.
    /// </summary>
    private static PolicyDecision ApplyLethalTrifecta(PolicyEvaluationRequest request, PolicyDecision decision)
    {
        if (decision.Decision == PolicyOutcome.Deny || request.Mode == AutonomyMode.Sandbox)
        {
            return decision;
        }

        var privateData = request.Taint.HasFlag(StepTaint.PrivateData);
        var untrustedInput = request.Taint.HasFlag(StepTaint.UntrustedInput)
            || request.Origin.Type == ActionOriginType.UntrustedContent
            || request.Arguments.Any(argument => argument.Label == TrustLabel.Untrusted);
        var externalEffect = request.Taint.HasFlag(StepTaint.ExternalEffect) || request.IrreversibleExternal;

        if (!(privateData && untrustedInput && externalEffect))
        {
            return decision;
        }

        return PolicyDecision.RequireApproval(decision.Origin, "regola dei due: dati privati + input non fidato + effetto esterno, conferma sempre richiesta") with
        {
            AskAlways = true,
            SnapshotRequired = decision.SnapshotRequired,
        };
    }

    private static PolicyDecision Finish(PolicyEvaluationRequest request, PolicyDecision decision) => decision with
    {
        Origin = request.Origin.Type,
        NodeId = request.NodeId,
        Capability = request.Capability,
        RiskClass = request.RiskClass,
        AutonomyMode = request.Mode,
        IrreversibleExternal = request.IrreversibleExternal,
        Audit = true,
    };
}
