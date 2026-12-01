using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Validated filter of GET /events/history (TASK-005 step 4). All text comparisons are ordinal and case-sensitive:
/// event types, correlation ids and actor ids are machine identifiers, not display text.
/// </summary>
public sealed record EventQuery
{
    public const int DefaultLimit = 100;
    public const int MaxLimit = 1000;

    /// <summary>Upper bound for every free-text filter (type, correlation id, actor id).</summary>
    private const int MaxFilterLength = 200;

    private const int MaxTimestampLength = 40;

    public int Limit { get; init; } = DefaultLimit;

    /// <summary>Exact event type, or a prefix when it ends with a single trailing <c>*</c>.</summary>
    public string? Type { get; init; }

    /// <summary>Inclusive lower bound on the event time (UTC).</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>Inclusive upper bound on the event time (UTC).</summary>
    public DateTimeOffset? Until { get; init; }

    public string? CorrelationId { get; init; }

    public string? ActorId { get; init; }

    public bool Matches(EventEnvelope envelope)
    {
        // History is never served for Restricted events (they are neither persisted nor kept in memory); defense in depth.
        if (envelope.RzVisibility == EventVisibility.Restricted) return false;

        if (Type is { } type)
        {
            var matches = type.EndsWith('*')
                ? envelope.Type.StartsWith(type[..^1], StringComparison.Ordinal)
                : string.Equals(envelope.Type, type, StringComparison.Ordinal);
            if (!matches) return false;
        }

        if (CorrelationId is { } correlation && !string.Equals(envelope.CorrelationId, correlation, StringComparison.Ordinal)) return false;
        if (ActorId is { } actor && !string.Equals(envelope.RzActorId, actor, StringComparison.Ordinal)) return false;

        if (Since is not null || Until is not null)
        {
            // An event with an unreadable timestamp cannot be placed in a time range: exclude it.
            if (!TryParseTime(envelope.Time, out var time)) return false;
            if (Since is { } since && time < since) return false;
            if (Until is { } until && time > until) return false;
        }

        return true;
    }

    /// <summary>
    /// Validates the raw query-string values. Blank values mean "not provided". On failure <paramref name="error"/> is a
    /// message that is safe to return to the caller (it never echoes the offending value).
    /// </summary>
    public static bool TryParse(
        string? limit,
        string? type,
        string? since,
        string? until,
        string? correlationId,
        string? actorId,
        [NotNullWhen(true)] out EventQuery? query,
        [NotNullWhen(false)] out string? error)
    {
        query = null;
        error = null;

        var parsedLimit = DefaultLimit;
        if (!string.IsNullOrWhiteSpace(limit)
            && (!int.TryParse(limit.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedLimit) || parsedLimit is < 1 or > MaxLimit))
        {
            error = $"limit must be an integer between 1 and {MaxLimit}.";
            return false;
        }

        string? typeFilter = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            typeFilter = type.Trim();
            if (!IsValidTypeFilter(typeFilter))
            {
                error = "type must be an event type (letters, digits, '.', '_', '-', ':'), optionally ending with a single '*' for a prefix match.";
                return false;
            }
        }

        if (!TryParseBound(since, "since", out var sinceValue, out error)) return false;
        if (!TryParseBound(until, "until", out var untilValue, out error)) return false;
        if (sinceValue is { } s && untilValue is { } u && s > u)
        {
            error = "since must not be later than until.";
            return false;
        }

        if (!TryNormalizeId(correlationId, "correlation_id", out var correlation, out error)) return false;
        if (!TryNormalizeId(actorId, "actor_id", out var actor, out error)) return false;

        query = new EventQuery
        {
            Limit = parsedLimit,
            Type = typeFilter,
            Since = sinceValue,
            Until = untilValue,
            CorrelationId = correlation,
            ActorId = actor,
        };
        return true;
    }

    /// <summary>The event time as UTC; the bus writes a fixed-width ISO-8601 string ending in "Z".</summary>
    public static bool TryParseTime(string? value, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);

    /// <summary>
    /// Merges candidate events: drops duplicate ids (first occurrence wins), orders oldest-to-newest by event time
    /// (ties by id, so the result is deterministic) and keeps the newest <paramref name="limit"/>.
    /// </summary>
    public static IReadOnlyList<EventEnvelope> OrderAndLimit(IEnumerable<EventEnvelope> events, int limit)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<(DateTimeOffset Time, EventEnvelope Event)>();
        foreach (var e in events)
        {
            if (!seen.Add(e.Id)) continue;
            ordered.Add((TryParseTime(e.Time, out var time) ? time : DateTimeOffset.MinValue, e));
        }

        ordered.Sort(static (a, b) =>
        {
            var byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.Event.Id, b.Event.Id);
        });

        var skip = Math.Max(0, ordered.Count - Math.Max(1, limit));
        return ordered.Skip(skip).Select(static x => x.Event).ToArray();
    }

    private static bool IsValidTypeFilter(string value)
    {
        if (value.Length > MaxFilterLength) return false;
        var star = value.IndexOf('*');
        if (star >= 0 && star != value.Length - 1) return false;
        foreach (var c in value)
        {
            if (c != '*' && c != '.' && c != '_' && c != '-' && c != ':' && !char.IsAsciiLetterOrDigit(c)) return false;
        }

        return true;
    }

    private static bool TryNormalizeId(string? value, string name, out string? normalized, [NotNullWhen(false)] out string? error)
    {
        normalized = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value)) return true;

        var trimmed = value.Trim();
        if (trimmed.Length > MaxFilterLength || trimmed.Any(char.IsControl))
        {
            error = $"{name} must be at most {MaxFilterLength} characters with no control characters.";
            return false;
        }

        normalized = trimmed;
        return true;
    }

    private static bool TryParseBound(string? value, string name, out DateTimeOffset? bound, [NotNullWhen(false)] out string? error)
    {
        bound = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value)) return true;

        var trimmed = value.Trim();
        // A leading yyyy-MM-dd is required so that free-form dates ("March 5") are not guessed at; no offset means UTC.
        if (trimmed.Length > MaxTimestampLength
            || trimmed.Length < 10
            || !char.IsAsciiDigit(trimmed[0]) || !char.IsAsciiDigit(trimmed[1]) || !char.IsAsciiDigit(trimmed[2]) || !char.IsAsciiDigit(trimmed[3])
            || trimmed[4] != '-' || trimmed[7] != '-'
            || !TryParseTime(trimmed, out var parsed))
        {
            error = $"{name} must be an ISO-8601 UTC timestamp such as 2026-10-14T09:30:00Z.";
            return false;
        }

        bound = parsed;
        return true;
    }
}
