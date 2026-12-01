using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.Observations;

/// <summary>What kind of thing is observed; also the first sort key of the catalog.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObservationCategory>))]
public enum ObservationCategory
{
    [JsonStringEnumMemberName("system")]
    System,

    [JsonStringEnumMemberName("hardware")]
    Hardware,

    [JsonStringEnumMemberName("agents")]
    Agents,

    [JsonStringEnumMemberName("events")]
    Events,

    [JsonStringEnumMemberName("desktop")]
    Desktop,

    [JsonStringEnumMemberName("browser")]
    Browser,

    [JsonStringEnumMemberName("audio")]
    Audio,

    [JsonStringEnumMemberName("video")]
    Video,

    [JsonStringEnumMemberName("screen")]
    Screen
}

/// <summary>
/// Whether a source is really observing right now. <see cref="Active"/> is only ever derived from a real, successful reading;
/// a source whose state cannot be determined is <see cref="Unknown"/>, never <see cref="Active"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObservationStatus>))]
public enum ObservationStatus
{
    [JsonStringEnumMemberName("active")]
    Active,

    [JsonStringEnumMemberName("partial")]
    Partial,

    [JsonStringEnumMemberName("not_connected")]
    NotConnected,

    [JsonStringEnumMemberName("not_active")]
    NotActive,

    [JsonStringEnumMemberName("degraded")]
    Degraded,

    [JsonStringEnumMemberName("unknown")]
    Unknown
}

/// <summary>What the owner must grant before the source may observe anything.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObservationAuthorization>))]
public enum ObservationAuthorization
{
    [JsonStringEnumMemberName("none_required")]
    NoneRequired,

    [JsonStringEnumMemberName("owner_token")]
    OwnerToken,

    [JsonStringEnumMemberName("explicit_consent_required")]
    ExplicitConsentRequired,

    [JsonStringEnumMemberName("not_applicable")]
    NotApplicable
}

/// <summary>
/// One thing the assistant observes (or could observe), with the evidence for its status.
/// <see cref="LastObservedAt"/> is null when the source never observed anything or the time is unknown; it is never invented.
/// <see cref="Evidence"/> and <see cref="DetailReason"/> are short machine/plain texts without secrets or user paths.
/// </summary>
public sealed record ObservationSource(
    string Id,
    string NameIt,
    string ExplanationIt,
    ObservationCategory Category,
    ObservationStatus Status,
    string Source,
    string CoverageIt,
    ObservationAuthorization Authorization,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? LastObservedAt,
    string Evidence,
    string? DetailReason = null);

public sealed record ObservationReport(DateTimeOffset GeneratedAt, IReadOnlyList<ObservationSource> Sources);
