using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>Una riga del registro append-only proprio dell'Assistant (non il ledger.py di Ryzhuk OS).</summary>
public sealed record AuditRecord
{
    [JsonPropertyName("seq")]
    public required long Seq { get; init; }

    [JsonPropertyName("at")]
    public required string At { get; init; }

    [JsonPropertyName("actor")]
    public required string Actor { get; init; }

    [JsonPropertyName("action")]
    public required string Action { get; init; }

    [JsonPropertyName("outcome")]
    public required string Outcome { get; init; }

    [JsonPropertyName("reason")]
    public string Reason { get; init; } = "";

    [JsonPropertyName("capability")]
    public string Capability { get; init; } = "";

    [JsonPropertyName("risk_class")]
    public string RiskClass { get; init; } = "";

    [JsonPropertyName("autonomy_mode")]
    public string AutonomyMode { get; init; } = "";

    [JsonPropertyName("node_id")]
    public string NodeId { get; init; } = "";

    [JsonPropertyName("detail")]
    public string Detail { get; init; } = "";

    [JsonPropertyName("prev")]
    public required string Prev { get; init; }

    [JsonPropertyName("mac")]
    public string Mac { get; init; } = "";

    /// <summary>Ed25519 receipt (base64) over this record's canonical text and <see cref="Mac"/>; null on records written before the receipt key existed.</summary>
    [JsonPropertyName("sig")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sig { get; init; }
}
