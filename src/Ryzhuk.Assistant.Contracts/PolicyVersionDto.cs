using System.Text.Json;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>The three policy values a policy version captures (and nothing else from the configuration).</summary>
public sealed record PolicyValuesDto
{
    public required bool ConfirmIrreversibleExternal { get; init; }

    public required double AsrMinConfidence { get; init; }

    /// <summary>Autonomy mode label (supervised, ..., emergency_stop), as in the rest of the JSON contract.</summary>
    public required string AutonomyMode { get; init; }
}

/// <summary>One changed policy rule inside a version: <c>id</c> is the policy rule id, <c>from</c>/<c>to</c> the JSON values.</summary>
public sealed record PolicyDiffEntryDto
{
    public required string Id { get; init; }

    public required JsonElement From { get; init; }

    public required JsonElement To { get; init; }
}

/// <summary>
/// TASK-028: an immutable record of an effective change of the stored policy values (GET /policies/versions).
/// <c>source</c> is policy_patch|config_patch|approval|snapshot_restore|resume|emergency_stop|rollback.
/// </summary>
public sealed record PolicyVersionDto
{
    public required int Version { get; init; }

    public required string CreatedAt { get; init; }

    public required string Source { get; init; }

    /// <summary>Origin type of the action that applied the change (owner_command, self_initiative, ...).</summary>
    public required string Origin { get; init; }

    public required string CorrelationId { get; init; }

    public string? ApprovalId { get; init; }

    /// <summary>Set when the version was produced by rolling back to another version.</summary>
    public int? RolledBackFrom { get; init; }

    public required PolicyValuesDto Previous { get; init; }

    public required PolicyValuesDto Current { get; init; }

    public required IReadOnlyList<PolicyDiffEntryDto> Diff { get; init; }

    /// <summary>SHA-256 (hex) of the canonical JSON of <see cref="Current"/>.</summary>
    public required string Sha256 { get; init; }
}
