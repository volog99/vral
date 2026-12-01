using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Where a model runs (SERVIZI1A): a local provider costs nothing, an external one is paid.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceLocality
{
    [JsonStringEnumMemberName("local")]
    Local,

    [JsonStringEnumMemberName("external")]
    External,
}

/// <summary>
/// One registered model in GET /services (SERVIZI1A). Prices are USD per million tokens; an external model without an owner price
/// has both prices null and <see cref="CostKnown"/> false ("costo ignoto"), never 0. The API key never appears: only <see cref="HasKey"/>.
/// </summary>
public sealed record ServiceEntryDto
{
    public required string ModelId { get; init; }

    public required ModelProvider Provider { get; init; }

    public required ModelRole Role { get; init; }

    public required ModelStatus Status { get; init; }

    public required bool HasKey { get; init; }

    public required ServiceLocality Locality { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public decimal? PriceInputUsdPerMtok { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public decimal? PriceOutputUsdPerMtok { get; init; }

    public required bool CostKnown { get; init; }
}

/// <summary>Response of GET /services: local models first, then by model id; <see cref="PriceListError"/> is generic text, never a path or file content.</summary>
public sealed record ServiceCatalogDto
{
    public required IReadOnlyList<ServiceEntryDto> Items { get; init; }

    public required string PriceListVersion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? PriceListError { get; init; }
}
