using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// rz.data.control_plane_decision 1.0 (D2/D9, RFC-008 §4). Esito del motore di regole
/// dello Shared Control Plane per un'azione di Ryzhuk Assistant. Distinto da
/// rz.data.policy_decision (interno a Ryzhuk OS): questo copre solo il Control Plane
/// condiviso Assistant/Ryzhuk OS a 4 esiti (allow|deny|require_approval|sandbox_only).
/// </summary>
public sealed record PolicyDecision
{
    public required PolicyOutcome Decision { get; init; }

    public required string Reason { get; init; }

    public required ActionOriginType Origin { get; init; }

    /// <summary>Presente solo quando Decision == RequireApproval. Sempre "owner" (governor_owner_only, D6).</summary>
    public string? RequiredApproval { get; init; }

    /// <summary>Sempre true: ogni decisione del Control Plane e' loggata, senza eccezioni (D2).</summary>
    public bool Audit { get; init; } = true;

    public required bool SnapshotRequired { get; init; }

    public string? NodeId { get; init; }

    /// <summary>Permesso della matrice D8 valutato (es. write_files, governor_manage).</summary>
    public string? Capability { get; init; }

    public RiskClass? RiskClass { get; init; }

    public AutonomyMode? AutonomyMode { get; init; }

    public bool? IrreversibleExternal { get; init; }

    /// <summary>
    /// true when the owner must be asked on EVERY such step (SEC1 Rule of Two): never covered by a
    /// mission scope or an inherited approval. Serialised only when true (schema stays additive).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AskAlways { get; init; }

    public static PolicyDecision Allow(ActionOriginType origin, string reason, bool snapshotRequired = false) => new()
    {
        Decision = PolicyOutcome.Allow,
        Reason = reason,
        Origin = origin,
        SnapshotRequired = snapshotRequired,
    };

    public static PolicyDecision Deny(ActionOriginType origin, string reason, bool snapshotRequired = false) => new()
    {
        Decision = PolicyOutcome.Deny,
        Reason = reason,
        Origin = origin,
        SnapshotRequired = snapshotRequired,
    };

    public static PolicyDecision RequireApproval(ActionOriginType origin, string reason, bool snapshotRequired = false) => new()
    {
        Decision = PolicyOutcome.RequireApproval,
        Reason = reason,
        Origin = origin,
        RequiredApproval = "owner",
        SnapshotRequired = snapshotRequired,
    };

    public static PolicyDecision SandboxOnly(ActionOriginType origin, string reason, bool snapshotRequired = false) => new()
    {
        Decision = PolicyOutcome.SandboxOnly,
        Reason = reason,
        Origin = origin,
        SnapshotRequired = snapshotRequired,
    };
}
