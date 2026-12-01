using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.Explain;

/// <summary>One verified audit record that refers to the explained item; text fields are data (cut to <see cref="ExplanationService.MaxTextChars"/>), never HTML.</summary>
public sealed record ExplanationStep
{
    [JsonPropertyName("at")]
    public required string At { get; init; }

    [JsonPropertyName("action")]
    public required string Action { get; init; }

    [JsonPropertyName("outcome")]
    public required string Outcome { get; init; }

    [JsonPropertyName("reason_it")]
    public required string ReasonIt { get; init; }

    [JsonPropertyName("capability")]
    public required string Capability { get; init; }

    [JsonPropertyName("risk_class")]
    public required string RiskClass { get; init; }
}

/// <summary>The «Perché?» answer for one mission or approval. Never carries a MAC, a signature or a token.</summary>
public sealed record Explanation
{
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("found")]
    public required bool Found { get; init; }

    [JsonPropertyName("summary_it")]
    public required string SummaryIt { get; init; }

    [JsonPropertyName("steps")]
    public required IReadOnlyList<ExplanationStep> Steps { get; init; }

    [JsonPropertyName("approved_by")]
    public required string? ApprovedBy { get; init; }

    [JsonPropertyName("ledger_verified")]
    public required bool LedgerVerified { get; init; }

    [JsonPropertyName("truncated")]
    public required bool Truncated { get; init; }
}
