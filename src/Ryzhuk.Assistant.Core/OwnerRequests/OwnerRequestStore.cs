using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.OwnerRequests;

/// <summary>
/// Owner requests register (TASK-047a2) in the shared <c>assistant.db</c>: <c>owner_requests</c> holds the current row, <c>owner_request_events</c> is
/// append-only (triggers abort UPDATE/DELETE). Every write is one <c>BEGIN IMMEDIATE</c> transaction (row + event + the caller's
/// <c>beforeCommit</c> hook, where the service writes its audit record so a failing audit rolls everything back). The duplicate and
/// "new evidence" checks happen inside the insert transaction, so two concurrent identical asks cannot both open.
/// </summary>
public sealed class OwnerRequestStore
{
    public const int MaxOpen = 50;

    private const string SelectRows = "SELECT id, kind, what, why, steps_json, cost_eur, benefit, deadline, fallback, blocker, mission_id, subject_id, evidence, status, answer_note, budget_zero, created_by, created_at, updated_at, resolved_at, paused_mission FROM owner_requests";

    private readonly string _connectionString;

    public OwnerRequestStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewId() => "req-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    /// <summary>The same ask: same kind, subject (or mission) and what, case and spacing ignored.</summary>
    public static string DedupeKey(OwnerRequestInput input) => Hash(string.Join('\u001f', input.Kind, input.SubjectId ?? input.MissionId ?? string.Empty, Normalize(input.What)));

    public static string EvidenceHash(string? evidence) => Hash(Normalize(evidence ?? string.Empty));

    /// <exception cref="OwnerRequestException">An identical request is still open, too many are open, or a refused ask comes back without new evidence.</exception>
    public OwnerRequest Insert(OwnerRequestInput input, string actor, DateTimeOffset now, Action<OwnerRequest>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var key = DedupeKey(input);
        var evidenceHash = EvidenceHash(input.Evidence);

        using (var open = connection.CreateCommand())
        {
            open.Transaction = transaction;
            open.CommandText = "SELECT COUNT(*) FROM owner_requests WHERE status = 'open'";
            if (Convert.ToInt32(open.ExecuteScalar(), CultureInfo.InvariantCulture) >= MaxOpen)
            {
                throw new OwnerRequestException(OwnerRequestCodes.TooManyOpen, "Too many open requests.");
            }
        }

        using (var prior = connection.CreateCommand())
        {
            prior.Transaction = transaction;
            prior.CommandText = "SELECT status, evidence_hash FROM owner_requests WHERE dedupe_key = $key";
            prior.Parameters.AddWithValue("$key", key);
            using var reader = prior.ExecuteReader();
            while (reader.Read())
            {
                var status = reader.GetString(0);
                if (status == OwnerRequestStatuses.Open)
                {
                    throw new OwnerRequestException(OwnerRequestCodes.DuplicateOpen, "The same request is already open.");
                }

                if (OwnerRequestStatuses.IsFallback(status) && (string.IsNullOrWhiteSpace(input.Evidence) || reader.GetString(1) == evidenceHash))
                {
                    throw new OwnerRequestException(OwnerRequestCodes.NoNewEvidence, "A refused or expired request is asked again only with new evidence.");
                }
            }
        }

        var row = new OwnerRequest(
            NewId(), input.Kind, input.What, input.Why, [.. input.Steps], input.CostEur, input.ExpectedBenefit, input.Deadline, input.Fallback, input.Blocker,
            input.MissionId, input.SubjectId, input.Evidence, OwnerRequestStatuses.Open, null, false, actor, now, now, null);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO owner_requests (id, kind, what, why, steps_json, cost_eur, benefit, deadline, fallback, blocker, mission_id, subject_id, evidence, evidence_hash, dedupe_key,
                    status, answer_note, budget_zero, created_by, created_at, updated_at, resolved_at)
                VALUES ($id, $kind, $what, $why, $steps, $cost, $benefit, $deadline, $fallback, $blocker, $mission, $subject, $evidence, $ehash, $key,
                    $status, NULL, 0, $by, $created, $updated, NULL)
                """;
            command.Parameters.AddWithValue("$id", row.Id);
            command.Parameters.AddWithValue("$kind", row.Kind);
            command.Parameters.AddWithValue("$what", row.What);
            command.Parameters.AddWithValue("$why", row.Why);
            command.Parameters.AddWithValue("$steps", JsonSerializer.Serialize(row.Steps));
            command.Parameters.AddWithValue("$cost", row.CostEur);
            command.Parameters.AddWithValue("$benefit", row.ExpectedBenefit);
            command.Parameters.AddWithValue("$deadline", row.Deadline is { } d ? Format(d) : DBNull.Value);
            command.Parameters.AddWithValue("$fallback", row.Fallback);
            command.Parameters.AddWithValue("$blocker", (object?)row.Blocker ?? DBNull.Value);
            command.Parameters.AddWithValue("$mission", (object?)row.MissionId ?? DBNull.Value);
            command.Parameters.AddWithValue("$subject", (object?)row.SubjectId ?? DBNull.Value);
            command.Parameters.AddWithValue("$evidence", (object?)row.Evidence ?? DBNull.Value);
            command.Parameters.AddWithValue("$ehash", evidenceHash);
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$status", row.Status);
            command.Parameters.AddWithValue("$by", actor);
            command.Parameters.AddWithValue("$created", Format(now));
            command.Parameters.AddWithValue("$updated", Format(now));
            command.ExecuteNonQuery();
        }

        AppendEvent(connection, transaction, row, "opened", actor);
        beforeCommit?.Invoke(row);
        transaction.Commit();
        return row;
    }

    /// <summary>
    /// Moves an OPEN request to a final status inside one transaction: false (nothing written) when the id is unknown or it is no longer open,
    /// so the first resolution wins and a double answer changes nothing.
    /// </summary>
    public bool TryResolve(string id, string status, string? note, string actor, DateTimeOffset now, out OwnerRequest? resolved, Action<OwnerRequest>? beforeCommit = null)
    {
        resolved = null;
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = Read(connection, transaction, id);
        if (current is null || current.Status != OwnerRequestStatuses.Open)
        {
            return false;
        }

        var next = current with { Status = status, AnswerNote = note, BudgetZero = OwnerRequestStatuses.IsFallback(status), UpdatedAt = now, ResolvedAt = now };
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE owner_requests SET status = $status, answer_note = $note, budget_zero = $bz, updated_at = $at, resolved_at = $at WHERE id = $id AND status = 'open'";
            command.Parameters.AddWithValue("$status", next.Status);
            command.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
            command.Parameters.AddWithValue("$bz", next.BudgetZero ? 1 : 0);
            command.Parameters.AddWithValue("$at", Format(now));
            command.Parameters.AddWithValue("$id", id);
            if (command.ExecuteNonQuery() != 1)
            {
                return false;
            }
        }

        AppendEvent(connection, transaction, next, status == OwnerRequestStatuses.Expired ? "expired" : status == OwnerRequestStatuses.Done ? "done" : "answered", actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        resolved = next;
        return true;
    }

    /// <summary>Records that this blocker request owns the pause of its mission (its pause changed the mission, or the mission was already paused for another request).</summary>
    public void MarkMissionPaused(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE owner_requests SET paused_mission = 1 WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    /// <summary>True when another blocker request of the mission is still open (the mission must stay paused for it).</summary>
    public bool HasOpenBlocker(string missionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM owner_requests WHERE status = 'open' AND blocker IS NOT NULL AND mission_id = $mission";
        command.Parameters.AddWithValue("$mission", missionId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    public OwnerRequest? Get(string id)
    {
        using var connection = Open();
        return Read(connection, null, id);
    }

    /// <summary>Newest first; a null <paramref name="status"/> lists everything.</summary>
    public IReadOnlyList<OwnerRequest> List(string? status, int limit)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRows + " WHERE ($status IS NULL OR status = $status) ORDER BY created_at DESC, id ASC LIMIT $limit";
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        return ReadAll(command);
    }

    /// <summary>Open requests whose deadline is at or before <paramref name="now"/>.</summary>
    public IReadOnlyList<OwnerRequest> ListOverdue(DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRows + " WHERE status = 'open' AND deadline IS NOT NULL ORDER BY deadline ASC";
        return ReadAll(command).Where(r => r.Deadline <= now).ToList();
    }

    public IReadOnlyList<OwnerRequestEvent> History(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, request_id, at, event, status, actor FROM owner_request_events WHERE request_id = $id ORDER BY id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var rows = new List<OwnerRequestEvent>();
        while (reader.Read())
        {
            rows.Add(new OwnerRequestEvent(reader.GetInt64(0), reader.GetString(1), Parse(reader.GetString(2)), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }

        return rows;
    }

    private static List<OwnerRequest> ReadAll(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var rows = new List<OwnerRequest>();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader));
        }

        return rows;
    }

    private static OwnerRequest? Read(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SelectRows + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    private static void AppendEvent(SqliteConnection connection, SqliteTransaction transaction, OwnerRequest row, string eventName, string actor)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO owner_request_events (request_id, at, event, status, actor) VALUES ($id, $at, $event, $status, $actor)";
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$at", Format(row.UpdatedAt));
        command.Parameters.AddWithValue("$event", eventName);
        command.Parameters.AddWithValue("$status", row.Status);
        command.Parameters.AddWithValue("$actor", actor);
        command.ExecuteNonQuery();
    }

    private static OwnerRequest ReadRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), JsonSerializer.Deserialize<List<string>>(r.GetString(4)) ?? [], r.GetDouble(5), r.GetString(6),
        r.IsDBNull(7) ? null : Parse(r.GetString(7)), r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
        r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetString(13), r.IsDBNull(14) ? null : r.GetString(14),
        r.GetInt32(15) == 1, r.GetString(16), Parse(r.GetString(17)), Parse(r.GetString(18)), r.IsDBNull(19) ? null : Parse(r.GetString(19)), r.GetInt32(20) == 1);

    private static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS owner_requests (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                what TEXT NOT NULL,
                why TEXT NOT NULL,
                steps_json TEXT NOT NULL,
                cost_eur REAL NOT NULL,
                benefit TEXT NOT NULL,
                deadline TEXT,
                fallback TEXT NOT NULL,
                blocker TEXT,
                mission_id TEXT,
                subject_id TEXT,
                evidence TEXT,
                evidence_hash TEXT NOT NULL,
                dedupe_key TEXT NOT NULL,
                status TEXT NOT NULL,
                answer_note TEXT,
                budget_zero INTEGER NOT NULL,
                created_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                resolved_at TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_owner_requests_status ON owner_requests (status, created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_owner_requests_dedupe ON owner_requests (dedupe_key);
            CREATE TABLE IF NOT EXISTS owner_request_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                request_id TEXT NOT NULL,
                at TEXT NOT NULL,
                event TEXT NOT NULL,
                status TEXT NOT NULL,
                actor TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_owner_request_events_req ON owner_request_events (request_id, id);
            CREATE TRIGGER IF NOT EXISTS owner_request_events_no_update BEFORE UPDATE ON owner_request_events
            BEGIN SELECT RAISE(ABORT, 'owner_request_events is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS owner_request_events_no_delete BEFORE DELETE ON owner_request_events
            BEGIN SELECT RAISE(ABORT, 'owner_request_events is append-only'); END;
            """;
        command.ExecuteNonQuery();

        // Added by FIX-047a: whether this request's pause actually changed its mission (databases created before it lack the column).
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('owner_requests') WHERE name = 'paused_mission'";
        if (Convert.ToInt32(columns.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE owner_requests ADD COLUMN paused_mission INTEGER NOT NULL DEFAULT 0";
            alter.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
