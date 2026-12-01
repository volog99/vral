using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Observability;

/// <summary>One stored span: ids, kind, timing and the allowlisted attributes only.</summary>
public sealed record SpanRecord(
    string TraceId,
    string SpanId,
    string? ParentSpanId,
    string Kind,
    DateTimeOffset StartedAt,
    long DurationMs,
    IReadOnlyDictionary<string, string> Attributes);

/// <summary>FEATO3B: the part of a span the drift sentinel reads; <c>OutputTokens</c> is 0 when absent or not a number.</summary>
public readonly record struct DriftSample(string Kind, DateTimeOffset StartedAt, long DurationMs, string? Outcome, string? System, long OutputTokens);

/// <summary>A span with its children, ordered by start time.</summary>
public sealed record SpanNode(SpanRecord Span, IReadOnlyList<SpanNode> Children);

/// <summary>One line of the "Tracce" list: a trace with the totals of all its spans.</summary>
public sealed record TraceSummary(
    string TraceId,
    string RootKind,
    string? SubjectId,
    DateTimeOffset StartedAt,
    long DurationMs,
    int SpanCount,
    long InputTokens,
    long OutputTokens,
    decimal CostEur,
    string? Outcome);

/// <summary>
/// OBS1a: the local span store in the shared <c>assistant.db</c> (same pattern as <c>BudgetStore</c>: one connection per call, WAL,
/// <c>CREATE TABLE IF NOT EXISTS</c>). Holds nothing but the allowlisted attributes; the retention run deletes by age.
/// </summary>
public sealed class SpanStore
{
    public const int MaxTraces = 200;

    /// <summary>FEATO3: row cap of <see cref="ListDriftSamplesSince"/> (15 days of spans of the drift sentinel).</summary>
    public const int MaxDriftRows = 100000;

    private readonly string _connectionString;

    public SpanStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public void Insert(SpanRecord span)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO trace_spans (trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json)
            VALUES ($trace, $span, $parent, $kind, $started, $duration, $attrs)
            """;
        command.Parameters.AddWithValue("$trace", span.TraceId);
        command.Parameters.AddWithValue("$span", span.SpanId);
        command.Parameters.AddWithValue("$parent", (object?)span.ParentSpanId ?? DBNull.Value);
        command.Parameters.AddWithValue("$kind", span.Kind);
        command.Parameters.AddWithValue("$started", span.StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$duration", span.DurationMs);
        command.Parameters.AddWithValue("$attrs", JsonSerializer.Serialize(span.Attributes));
        command.ExecuteNonQuery();
    }

    /// <summary>The spans of one trace as a tree rooted at its root span; null when the trace is unknown.</summary>
    public SpanNode? GetTree(string traceId)
    {
        var spans = ReadTrace(traceId);
        if (spans.Count == 0)
        {
            return null;
        }

        var ids = spans.Select(s => s.SpanId).ToHashSet(StringComparer.Ordinal);
        var root = spans.FirstOrDefault(s => s.ParentSpanId is null || !ids.Contains(s.ParentSpanId)) ?? spans[0];
        return Build(root, spans, new HashSet<string>(StringComparer.Ordinal));
    }

    private static SpanNode Build(SpanRecord span, List<SpanRecord> all, HashSet<string> seen)
    {
        seen.Add(span.SpanId);
        var children = all
            .Where(s => string.Equals(s.ParentSpanId, span.SpanId, StringComparison.Ordinal) && !seen.Contains(s.SpanId))
            .OrderBy(s => s.StartedAt)
            .Select(s => Build(s, all, seen))
            .ToList();
        return new SpanNode(span, children);
    }

    /// <summary>The most recent traces (newest first) with their totals.</summary>
    public IReadOnlyList<TraceSummary> ListTraces(int limit)
    {
        var take = Math.Clamp(limit, 1, MaxTraces);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT trace_id FROM trace_spans GROUP BY trace_id ORDER BY MIN(started_at) DESC LIMIT $take
            """;
        command.Parameters.AddWithValue("$take", take);
        var ids = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                ids.Add(reader.GetString(0));
            }
        }

        var summaries = new List<TraceSummary>();
        foreach (var id in ids)
        {
            var spans = ReadTrace(id, connection);
            var root = GetTree(id)?.Span ?? spans[0];
            long input = 0, output = 0;
            decimal cost = 0m;
            foreach (var span in spans)
            {
                input += Long(span, SpanAttributes.InputTokens);
                output += Long(span, SpanAttributes.OutputTokens);
                cost += Dec(span, SpanAttributes.CostEur);
            }

            summaries.Add(new TraceSummary(
                id,
                root.Kind,
                root.Attributes.GetValueOrDefault(SpanAttributes.SubjectId),
                spans.Min(s => s.StartedAt),
                spans.Max(s => s.DurationMs),
                spans.Count,
                input,
                output,
                cost,
                root.Attributes.GetValueOrDefault(SpanAttributes.Outcome)));
        }

        return summaries;
    }

    /// <summary>
    /// OBS1d: the spans since <paramref name="since"/> whose outcome says they did not go well (anything but ok, completed, running,
    /// paused, draft, awaiting the owner's approval or handed to a queue), newest first, at most <paramref name="limit"/>.
    /// </summary>
    public IReadOnlyList<SpanRecord> ListFailedSince(DateTimeOffset since, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json FROM trace_spans WHERE started_at >= $since ORDER BY started_at DESC LIMIT 5000";
        command.Parameters.AddWithValue("$since", since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        var failed = new List<SpanRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read() && failed.Count < limit)
        {
            var attrs = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(6)) ?? [];
            if (!attrs.TryGetValue(SpanAttributes.Outcome, out var outcome) || outcome is "ok" or "completed" or "running" or "paused" or "draft" or "awaitingapproval" or "approval_required" or "submitted")
            {
                continue;
            }

            failed.Add(new SpanRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetInt64(5),
                attrs));
        }

        return failed;
    }

    /// <summary>
    /// FEATO3B: lean read for the drift sentinel, streamed (no list of rows): the spans of the given kinds with <c>started_at &gt;= since</c>, newest first, at most
    /// <see cref="MaxDriftRows"/>. Only the columns and the three attributes the sentinel uses are read (the attributes are extracted in SQL, no
    /// dictionary per row). A row whose attributes are not valid JSON or whose start time cannot be parsed is skipped, never an exception. An
    /// attribute counts only when it is a JSON string; any other value (number, boolean, null, object) or a non-object document reads as absent.
    /// </summary>
    public IEnumerable<DriftSample> ListDriftSamplesSince(DateTimeOffset since, IReadOnlyCollection<string> kinds)
    {
        if (kinds.Count == 0)
        {
            yield break;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT kind, started_at, duration_ms,
                   CASE json_type(attrs_json, $outcomePath) WHEN 'text' THEN json_extract(attrs_json, $outcomePath) END,
                   CASE json_type(attrs_json, $systemPath) WHEN 'text' THEN json_extract(attrs_json, $systemPath) END,
                   CASE json_type(attrs_json, $tokensPath) WHEN 'text' THEN json_extract(attrs_json, $tokensPath) END
            FROM trace_spans
            WHERE started_at >= $since AND kind IN (SELECT value FROM json_each($kinds)) AND json_valid(attrs_json)
            ORDER BY started_at DESC LIMIT $limit
            """;
        command.Parameters.AddWithValue("$outcomePath", JsonPath(SpanAttributes.Outcome));
        command.Parameters.AddWithValue("$systemPath", JsonPath(SpanAttributes.GenAiSystem));
        command.Parameters.AddWithValue("$tokensPath", JsonPath(SpanAttributes.OutputTokens));
        command.Parameters.AddWithValue("$since", since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$kinds", JsonSerializer.Serialize(kinds));
        command.Parameters.AddWithValue("$limit", MaxDriftRows);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!DateTimeOffset.TryParse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startedAt))
            {
                continue;
            }

            yield return new DriftSample(
                reader.GetString(0),
                startedAt,
                reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                !reader.IsDBNull(5) && long.TryParse(reader.GetString(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tokens) ? tokens : 0);
        }
    }

    /// <summary>A SQLite JSON path to one top-level key (quoted: attribute names contain dots).</summary>
    private static string JsonPath(string key) => "$.\"" + key + "\"";

    /// <summary>Retention: deletes the spans that started before <paramref name="cutoff"/>; returns how many.</summary>
    public int DeleteStartedBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM trace_spans WHERE started_at < $cutoff";
        command.Parameters.AddWithValue("$cutoff", cutoff.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return command.ExecuteNonQuery();
    }

    private static long Long(SpanRecord span, string key) =>
        span.Attributes.TryGetValue(key, out var v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static decimal Dec(SpanRecord span, string key) =>
        span.Attributes.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : 0m;

    private List<SpanRecord> ReadTrace(string traceId)
    {
        using var connection = Open();
        return ReadTrace(traceId, connection);
    }

    private static List<SpanRecord> ReadTrace(string traceId, SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json FROM trace_spans WHERE trace_id = $trace ORDER BY started_at, rowid";
        command.Parameters.AddWithValue("$trace", traceId);
        var spans = new List<SpanRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var attrs = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(6)) ?? [];
            spans.Add(new SpanRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetInt64(5),
                attrs));
        }

        return spans;
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS trace_spans (
                trace_id TEXT NOT NULL,
                span_id TEXT NOT NULL,
                parent_id TEXT,
                kind TEXT NOT NULL,
                started_at TEXT NOT NULL,
                duration_ms INTEGER NOT NULL,
                attrs_json TEXT NOT NULL,
                PRIMARY KEY (trace_id, span_id)
            );
            CREATE INDEX IF NOT EXISTS ix_trace_spans_started ON trace_spans (started_at);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
