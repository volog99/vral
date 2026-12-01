using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalKind
{
    [JsonStringEnumMemberName("approval")]
    Approval,

    [JsonStringEnumMemberName("cost")]
    Cost,

    [JsonStringEnumMemberName("promotion")]
    Promotion,

    [JsonStringEnumMemberName("anomaly")]
    Anomaly,

    [JsonStringEnumMemberName("review")]
    Review,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalState
{
    [JsonStringEnumMemberName("pending")]
    Pending,

    [JsonStringEnumMemberName("approved")]
    Approved,

    [JsonStringEnumMemberName("denied")]
    Denied,

    [JsonStringEnumMemberName("postponed")]
    Postponed,
}

/// <summary>
/// Voce dell'Owner Inbox propria dell'assistente (T-016, requisito 6): stesso modello di
/// ryzhuk_os/owner_inbox.py (InboxItem) — legata all'hash esatto della risorsa e a una
/// scadenza; approve rifiuta se l'hash e' cambiato o la voce e' scaduta (409).
/// </summary>
public sealed record ApprovalItemDto
{
    public required string Id { get; init; }

    public required ApprovalKind Kind { get; init; }

    public required string ResourceRef { get; init; }

    public string ResourceHash { get; init; } = "";

    public required ApprovalState State { get; init; }

    public required string RequestedBy { get; init; }

    public required string Reason { get; init; }

    public required string CreatedAt { get; init; }

    public required string ExpiresAt { get; init; }

    /// <summary>Chiave interna di dispatch (es. "model.patch", "tool_call.execute"): mai esposta a chi non e' l'assistente stesso, ma utile per debug via Developer tab.</summary>
    public string ActionKind { get; init; } = "";
}
