using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EventSource
{
    [JsonStringEnumMemberName("ryzhukai.net/api")]
    RyzhukAiNetApi,

    [JsonStringEnumMemberName("ryzhuk-os")]
    RyzhukOs,

    [JsonStringEnumMemberName("ryzhuk-assistant")]
    RyzhukAssistant,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ActorType
{
    [JsonStringEnumMemberName("client")]
    Client,

    [JsonStringEnumMemberName("ai")]
    Ai,

    [JsonStringEnumMemberName("owner")]
    Owner,

    [JsonStringEnumMemberName("tool")]
    Tool,

    [JsonStringEnumMemberName("system")]
    System,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EventVisibility
{
    [JsonStringEnumMemberName("client")]
    Client,

    [JsonStringEnumMemberName("owner")]
    Owner,

    [JsonStringEnumMemberName("ai")]
    Ai,

    [JsonStringEnumMemberName("restricted")]
    Restricted,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EventRisk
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

/// <summary>
/// rz.event.envelope 1.1 (CloudEvents 1.0 + estensioni RYZHUK, contracts/data/event-envelope.schema.json).
/// Gli eventi di Ryzhuk Assistant usano questo stesso envelope con source=ryzhuk-assistant (RFC-008 §2.3).
/// additionalProperties:false nello schema: solo le proprieta' qui sotto, nient'altro.
/// </summary>
public sealed record EventEnvelope
{
    [JsonPropertyName("specversion")]
    public string SpecVersion { get; init; } = "1.0";

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("source")]
    public EventSource Source { get; init; } = EventSource.RyzhukAssistant;

    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("time")]
    public required string Time { get; init; }

    [JsonPropertyName("subject")]
    public required string Subject { get; init; }

    [JsonPropertyName("datacontenttype")]
    public string DataContentType { get; init; } = "application/json";

    [JsonPropertyName("dataschema")]
    public required string DataSchema { get; init; }

    [JsonPropertyName("data")]
    public required object Data { get; init; }

    [JsonPropertyName("correlationid")]
    public required string CorrelationId { get; init; }

    [JsonPropertyName("causationid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CausationId { get; init; }

    [JsonPropertyName("rzactortype")]
    public required ActorType RzActorType { get; init; }

    [JsonPropertyName("rzactorid")]
    public required string RzActorId { get; init; }

    [JsonPropertyName("rzvisibility")]
    public required EventVisibility RzVisibility { get; init; }

    [JsonPropertyName("rzrisk")]
    public required EventRisk RzRisk { get; init; }

    [JsonPropertyName("rzproject")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RzProject { get; init; }

    [JsonPropertyName("rzdivision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RzDivision { get; init; }

    [JsonPropertyName("rzschemaversion")]
    public string RzSchemaVersion { get; init; } = "1.1";
}
