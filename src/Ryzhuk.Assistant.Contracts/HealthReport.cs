using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Outcome of one health check (<c>ok</c>, <c>warn</c>, <c>fail</c>) or <c>unknown</c> when it could not be determined.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HealthStatus
{
    [JsonStringEnumMemberName("ok")]
    Ok,

    [JsonStringEnumMemberName("warn")]
    Warn,

    [JsonStringEnumMemberName("fail")]
    Fail,

    [JsonStringEnumMemberName("unknown")]
    Unknown,
}

/// <summary>
/// One line of the health report (<c>doctor</c> and <c>GET /health</c>). The Italian texts are written for the owner:
/// <see cref="DetailIt"/> says what was found, <see cref="ActionIt"/> (when something needs attention) says what to do.
/// They never carry exception messages, tokens or paths outside the data directory.
/// </summary>
public sealed record HealthCheckResult(string Id, string TitleIt, HealthStatus Status, string DetailIt, string? ActionIt = null);

/// <summary>Read-only health report. <see cref="Overall"/> is the worst check status and is never <see cref="HealthStatus.Unknown"/>.</summary>
public sealed record HealthReport(DateTimeOffset CheckedAtUtc, HealthStatus Overall, IReadOnlyList<HealthCheckResult> Checks);
