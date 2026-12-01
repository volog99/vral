using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>Closed list of journal event names (COORD3).</summary>
public static class JournalEvents
{
    public const string RunCreated = "run_created";
    public const string PlanProposed = "plan_proposed";
    public const string PlanApproved = "plan_approved";
    public const string PlanRejected = "plan_rejected";
    public const string StepStarted = "step_started";
    public const string StepFinished = "step_finished";
    public const string NodeState = "node_state";
    public const string RunState = "run_state";
    public const string Notice = "notice";
    public const string SettingsUnreadable = "settings_unreadable";

    public static IReadOnlyList<string> All { get; } =
    [
        RunCreated, PlanProposed, PlanApproved, PlanRejected, StepStarted, StepFinished, NodeState, RunState, Notice, SettingsUnreadable,
    ];
}

/// <summary>Closed schema of a journal row payload: ids, codes and numbers only, never free text.</summary>
public sealed record JournalData(string? Code = null, string? Ref = null, long? Cents = null, int? Attempt = null, int? PlanVersion = null);

public sealed record JournalEntry(long Seq, string RunId, string? NodeId, string Event, JournalData Data, DateTimeOffset At);

public sealed record ChainCheck(bool Ok, long? BrokenAtSeq);

/// <summary>
/// COORD3: append-only, hash-chained journal of coordinator decisions (table <c>coord_journal</c> in the shared assistant database).
/// UPDATE and DELETE are refused by triggers; every row hashes its predecessor, and <c>coord_journal_head</c> (written in the same
/// transaction) pins the last hash and the row count of each run so a deleted tail is detected. The payload is a closed schema of
/// ids, codes and numbers: no free text, no provider text, no paths, no tokens.
/// </summary>
public sealed partial class CoordinatorJournal
{
    private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";
    private const int MaxReadLimit = 1000;

    private readonly string _connectionString;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    public CoordinatorJournal(AssistantDataPaths paths, TimeProvider time)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _time = time;
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        EnsureSchema(connection);
    }

    [GeneratedRegex(@"^[a-z0-9_]{1,40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[A-Za-z0-9:_.-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RefPattern();

    /// <summary>Appends one row. Validation runs before any write; a value outside the closed schema throws <see cref="ArgumentException"/>.</summary>
    public JournalEntry Append(string runId, string? nodeId, string evt, JournalData data) => AppendCore(runId, nodeId, evt, data, null)!;

    /// <summary>
    /// COORD8: appends the row and runs <paramref name="apply"/> (a compare-and-set on the store) in ONE transaction: the row is written only when
    /// <paramref name="apply"/> returns true, and any failure of either side rolls both back. Null when <paramref name="apply"/> refused.
    /// </summary>
    internal JournalEntry? AppendIf(string runId, string? nodeId, string evt, JournalData data, Func<SqliteConnection, SqliteTransaction, bool> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return AppendCore(runId, nodeId, evt, data, apply);
    }

    private JournalEntry? AppendCore(string runId, string? nodeId, string evt, JournalData data, Func<SqliteConnection, SqliteTransaction, bool>? apply)
    {
        ArgumentNullException.ThrowIfNull(data);
        Validate(runId, nodeId, evt, data);
        var at = _time.GetUtcNow();
        var atText = at.ToString("O", CultureInfo.InvariantCulture);
        var dataJson = Serialize(data);

        lock (_gate)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction(deferred: false);
            if (apply is not null && !apply(connection, transaction))
            {
                return null; // disposing the transaction rolls it back
            }

            var prevHash = GenesisHash;
            long rowCount = 0;
            using (var head = connection.CreateCommand())
            {
                head.Transaction = transaction;
                head.CommandText = "SELECT head_hash, row_count FROM coord_journal_head WHERE run_id = $run";
                head.Parameters.AddWithValue("$run", runId);
                using var reader = head.ExecuteReader();
                if (reader.Read())
                {
                    prevHash = reader.GetString(0);
                    rowCount = reader.GetInt64(1);
                }
            }

            long seq;
            using (var next = connection.CreateCommand())
            {
                next.Transaction = transaction;
                next.CommandText = "SELECT COALESCE(MAX(seq), 0) + 1 FROM coord_journal";
                seq = (long)next.ExecuteScalar()!;
            }

            var hash = ComputeHash(prevHash, seq, runId, nodeId, evt, dataJson, atText);

            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO coord_journal (seq, run_id, node_id, event, data_json, at, prev_hash, hash)
                    VALUES ($seq, $run, $node, $evt, $data, $at, $prev, $hash)
                    """;
                insert.Parameters.AddWithValue("$seq", seq);
                insert.Parameters.AddWithValue("$run", runId);
                insert.Parameters.AddWithValue("$node", (object?)nodeId ?? DBNull.Value);
                insert.Parameters.AddWithValue("$evt", evt);
                insert.Parameters.AddWithValue("$data", dataJson);
                insert.Parameters.AddWithValue("$at", atText);
                insert.Parameters.AddWithValue("$prev", prevHash);
                insert.Parameters.AddWithValue("$hash", hash);
                insert.ExecuteNonQuery();
            }

            using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    INSERT INTO coord_journal_head (run_id, head_hash, row_count) VALUES ($run, $hash, $count)
                    ON CONFLICT(run_id) DO UPDATE SET head_hash = $hash, row_count = $count
                    """;
                upsert.Parameters.AddWithValue("$run", runId);
                upsert.Parameters.AddWithValue("$hash", hash);
                upsert.Parameters.AddWithValue("$count", rowCount + 1);
                upsert.ExecuteNonQuery();
            }

            transaction.Commit();
            return new JournalEntry(seq, runId, nodeId, evt, data, at);
        }
    }

    /// <summary>Rows of one run with <c>seq</c> greater than <paramref name="afterSeq"/>, ascending, at most <paramref name="limit"/> (1..1000).</summary>
    public IReadOnlyList<JournalEntry> Read(string runId, long afterSeq, int limit)
    {
        RequireRunId(runId);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT seq, run_id, node_id, event, data_json, at FROM coord_journal
            WHERE run_id = $run AND seq > $after ORDER BY seq ASC LIMIT $limit
            """;
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$after", afterSeq);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, MaxReadLimit));
        using var reader = command.ExecuteReader();
        var rows = new List<JournalEntry>();
        while (reader.Read())
        {
            rows.Add(new JournalEntry(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                Deserialize(reader.GetString(4)),
                DateTimeOffset.ParseExact(reader.GetString(5), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return rows;
    }

    public IReadOnlyList<JournalEntry> All(string runId)
    {
        var rows = new List<JournalEntry>();
        long after = 0;
        while (true)
        {
            var page = Read(runId, after, MaxReadLimit);
            rows.AddRange(page);
            if (page.Count < MaxReadLimit)
            {
                return rows;
            }

            after = page[^1].Seq;
        }
    }

    /// <summary>
    /// Walks the chain of one run. Fail closed: no rows is never valid (every run starts with <c>run_created</c>), and the head row
    /// must name the last hash and the exact row count, so deleting the tail is detected.
    /// </summary>
    public ChainCheck Verify(string runId)
    {
        RequireRunId(runId);
        using var connection = Open();
        using var snapshot = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = snapshot;
        command.CommandText = """
            SELECT seq, node_id, event, data_json, at, prev_hash, hash FROM coord_journal
            WHERE run_id = $run ORDER BY seq ASC
            """;
        command.Parameters.AddWithValue("$run", runId);

        var expectedPrev = GenesisHash;
        long rows = 0;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var seq = reader.GetInt64(0);
                var prev = reader.GetString(5);
                var computed = ComputeHash(prev, seq, runId, reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4));
                if (!string.Equals(prev, expectedPrev, StringComparison.Ordinal) || !string.Equals(computed, reader.GetString(6), StringComparison.Ordinal))
                {
                    return new ChainCheck(false, seq);
                }

                expectedPrev = computed;
                rows++;
            }
        }

        if (rows == 0)
        {
            return new ChainCheck(false, null);
        }

        using var headCommand = connection.CreateCommand();
        headCommand.Transaction = snapshot;
        headCommand.CommandText = "SELECT head_hash, row_count FROM coord_journal_head WHERE run_id = $run";
        headCommand.Parameters.AddWithValue("$run", runId);
        using var head = headCommand.ExecuteReader();
        if (!head.Read() || !string.Equals(head.GetString(0), expectedPrev, StringComparison.Ordinal) || head.GetInt64(1) != rows)
        {
            return new ChainCheck(false, null);
        }

        return new ChainCheck(true, null);
    }

    private SqliteConnection Open()
    {
        return SqliteConnectionFactory.Open(_connectionString);
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS coord_journal (
                seq INTEGER PRIMARY KEY,
                run_id TEXT NOT NULL,
                node_id TEXT NULL,
                event TEXT NOT NULL,
                data_json TEXT NOT NULL,
                at TEXT NOT NULL,
                prev_hash TEXT NOT NULL,
                hash TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_coord_journal_run ON coord_journal (run_id, seq);
            CREATE TABLE IF NOT EXISTS coord_journal_head (
                run_id TEXT PRIMARY KEY,
                head_hash TEXT NOT NULL,
                row_count INTEGER NOT NULL
            );
            CREATE TRIGGER IF NOT EXISTS coord_journal_no_update BEFORE UPDATE ON coord_journal
            BEGIN SELECT RAISE(ABORT, 'coord_journal is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS coord_journal_no_delete BEFORE DELETE ON coord_journal
            BEGIN SELECT RAISE(ABORT, 'coord_journal is append-only'); END;
            """;
        command.ExecuteNonQuery();
    }

    private static void RequireRunId(string runId)
    {
        if (!CoordinatorIds.IsRunId(runId))
        {
            throw new ArgumentException("Malformed run id.", nameof(runId));
        }
    }

    private static void Validate(string runId, string? nodeId, string evt, JournalData data)
    {
        RequireRunId(runId);
        if (nodeId is not null && !CoordinatorIds.IsNodeId(nodeId))
        {
            throw new ArgumentException("Malformed node id.", nameof(nodeId));
        }

        if (evt is null || !JournalEvents.All.Contains(evt, StringComparer.Ordinal))
        {
            throw new ArgumentException("Unknown journal event.", nameof(evt));
        }

        if (data.Code is not null && !CodePattern().IsMatch(data.Code))
        {
            throw new ArgumentException("Code is outside the closed schema.", nameof(data));
        }

        if (data.Ref is not null && !RefPattern().IsMatch(data.Ref))
        {
            throw new ArgumentException("Ref is outside the closed schema.", nameof(data));
        }

        if (data.Cents is < 0 or > BudgetMoney.MaxCents)
        {
            throw new ArgumentException("Cents is outside the closed schema.", nameof(data));
        }

        if (data.Attempt is < 0 or > 100)
        {
            throw new ArgumentException("Attempt is outside the closed schema.", nameof(data));
        }

        if (data.PlanVersion is < 1 or > 10000)
        {
            throw new ArgumentException("PlanVersion is outside the closed schema.", nameof(data));
        }
    }

    /// <summary>Fixed property order, snake_case, nulls omitted: the exact text that is hashed and stored.</summary>
    private static string Serialize(JournalData data)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            if (data.Code is not null) { writer.WriteString("code", data.Code); }
            if (data.Ref is not null) { writer.WriteString("ref", data.Ref); }
            if (data.Cents is { } cents) { writer.WriteNumber("cents", cents); }
            if (data.Attempt is { } attempt) { writer.WriteNumber("attempt", attempt); }
            if (data.PlanVersion is { } planVersion) { writer.WriteNumber("plan_version", planVersion); }
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static JournalData Deserialize(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return new JournalData(
                root.TryGetProperty("code", out var code) ? code.GetString() : null,
                root.TryGetProperty("ref", out var reference) ? reference.GetString() : null,
                root.TryGetProperty("cents", out var cents) ? cents.GetInt64() : null,
                root.TryGetProperty("attempt", out var attempt) ? attempt.GetInt32() : null,
                root.TryGetProperty("plan_version", out var planVersion) ? planVersion.GetInt32() : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("A journal row holds an unreadable payload.");
        }
    }

    private static string ComputeHash(string prevHash, long seq, string runId, string? nodeId, string evt, string dataJson, string atText)
    {
        var text = string.Join(
            '\n', prevHash, seq.ToString(CultureInfo.InvariantCulture), runId, nodeId ?? string.Empty, evt, dataJson, atText);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
