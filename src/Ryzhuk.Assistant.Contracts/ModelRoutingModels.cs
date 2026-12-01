using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Livello di rischio dell'azione per cui si instrada un modello (`ryzhuk_os/contracts/work_order.py::RiskLevel`, riusato senza ridefinirlo).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelRouteRisk
{
    [JsonStringEnumMemberName("low")]
    Low,

    [JsonStringEnumMemberName("medium")]
    Medium,

    [JsonStringEnumMemberName("high")]
    High,

    [JsonStringEnumMemberName("critical")]
    Critical,
}

/// <summary>Classificazione dei dati coinvolti (`ryzhuk_os/contracts/work_order.py::DataClassification`, riusato senza ridefinirlo).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelRouteDataClassification
{
    [JsonStringEnumMemberName("public")]
    Public,

    [JsonStringEnumMemberName("internal")]
    Internal,

    [JsonStringEnumMemberName("confidential")]
    Confidential,

    [JsonStringEnumMemberName("restricted")]
    Restricted,
}

/// <summary>
/// Da dove viene una <see cref="ModelRouteApiResult"/> (T-018a2, RFC-009 §3.4, incarico
/// requisito 2): mai una terza origine, mai una decisione inventata (nessun candidato ->
/// 409, non un source fasullo).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelRouteSource
{
    [JsonStringEnumMemberName("ryzhuk_os")]
    RyzhukOs,

    [JsonStringEnumMemberName("local_fallback")]
    LocalFallback,
}

/// <summary>Corpo di POST /v1/assistant/models/route (T-018a2, RFC-009 §3.4).</summary>
public sealed record ModelRouteApiRequest
{
    public required ModelRole Role { get; init; }

    public ModelRouteRisk Risk { get; init; } = ModelRouteRisk.Low;

    public ModelRouteDataClassification DataClassification { get; init; } = ModelRouteDataClassification.Internal;

    public decimal? BudgetUsd { get; init; }

    public string? Purpose { get; init; }
}

/// <summary>Esito di POST /v1/assistant/models/route: MAI inventato (source riflette da dove viene davvero).</summary>
public sealed record ModelRouteApiResult
{
    public required string SelectedModel { get; init; }

    public string? FallbackModel { get; init; }

    public required string Reason { get; init; }

    public required ModelRouteSource Source { get; init; }

    public double Confidence { get; init; } = 1.0;

    public string? ExpectedCost { get; init; }
}

/// <summary>Corpo di POST /v1/assistant/context/build (T-018a2, RFC-009 §3.3) - stessi campi dell'Adapter di Ryzhuk OS.</summary>
public sealed record ContextBuildApiRequest
{
    public required string Query { get; init; }

    public IReadOnlyList<IReadOnlyList<string>>? MemoryScopes { get; init; }

    public IReadOnlyList<string>? Constraints { get; init; }

    public int? TokenBudgetMax { get; init; }
}

/// <summary>Esito di POST /v1/assistant/context/build: il run del Context Builder di Ryzhuk OS, cosi' com'e' (mai un contesto finto).</summary>
public sealed record ContextBuildApiResult
{
    public IReadOnlyDictionary<string, object?> Run { get; init; } = new Dictionary<string, object?>();
}
