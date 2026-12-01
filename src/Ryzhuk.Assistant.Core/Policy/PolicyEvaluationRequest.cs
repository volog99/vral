using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>
/// Stato del permesso della matrice D8 gia' risolto dal chiamante per questa azione:
/// on/off (RFC-008 §5) e se l'azione ricade nello scope/perimetro concesso. Concetto
/// interno del motore, non sul filo (il corpo JSON di /policy/evaluate e' PolicyRequest,
/// in Contracts): l'Assistant Service lo risolve dalla configurazione corrente.
/// </summary>
public sealed record PermissionState
{
    public required PermissionToggle State { get; init; }

    /// <summary>true se l'azione ricade nel perimetro dell'ordine (owner_command) o della missione approvata.</summary>
    public bool InScope { get; init; }

    public static PermissionState On(bool inScope = true) => new() { State = PermissionToggle.On, InScope = inScope };

    public static PermissionState Off() => new() { State = PermissionToggle.Off, InScope = false };
}

/// <summary>
/// Input completo della funzione pura PolicyEngine.Decide (RFC-008 §4-§5): nessuno
/// stato nascosto, tutto cio' che serve per decidere e' qui. Distinto dal PolicyRequest
/// di Contracts (il corpo JSON di /policy/evaluate, piu' piccolo): questo e' cio' che
/// l'Assistant Service costruisce internamente per ogni chiamata al motore, unendo
/// i campi dell'azione a modalita'/permesso/autorita' correnti del servizio.
/// </summary>
public sealed record PolicyEvaluationRequest
{
    public required ActionOrigin Origin { get; init; }

    public required AutonomyMode Mode { get; init; }

    public required RiskClass RiskClass { get; init; }

    public required PermissionState Permission { get; init; }

    public AuthorityConfig Authority { get; init; } = AuthorityConfig.Default;

    /// <summary>Permesso della matrice D8 (es. write_files, governor_manage, self_improve_stable) o capacita' di Control Plane (assistant_lifecycle, config_change).</summary>
    public string? Capability { get; init; }

    public string? NodeId { get; init; }

    /// <summary>Cancellazione definitiva, pagamenti, messaggi a terzi, pubblicazione, modifica credenziali (RFC-008 §4.2).</summary>
    public bool IrreversibleExternal { get; init; }

    /// <summary>Azione distruttiva (RFC-008 §4.2): forza snapshot_required.</summary>
    public bool IsDestructive { get; init; }

    /// <summary>Modifica di configurazione (RFC-008 §4.2): forza snapshot_required.</summary>
    public bool IsConfigChange { get; init; }

    /// <summary>Declared taint of the step (SEC1 Rule of Two). Default None keeps every existing decision.</summary>
    public StepTaint Taint { get; init; } = StepTaint.None;

    /// <summary>Trust labels of the step's arguments (names only). Any Untrusted label counts as untrusted input.</summary>
    public IReadOnlyList<LabeledArgument> Arguments { get; init; } = [];

    /// <summary>
    /// Verdict of the owner's ACTIVE rules for this action (TASK-047a1), resolved by the caller with <c>OwnerRuleEvaluator</c>. Null (default)
    /// keeps every existing decision. It can only tighten a decision (deny / ask), never relax one.
    /// </summary>
    public OwnerRuleVerdict? OwnerRule { get; init; }
}
