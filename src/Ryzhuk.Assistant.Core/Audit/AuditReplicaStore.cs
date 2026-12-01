using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>Una riga in coda per la replica verso il registro firmato di Ryzhuk OS (T-015 requisito A.2).</summary>
public sealed record AuditReplicaRow
{
    public required string Id { get; init; }

    public required string EnvelopeJson { get; init; }

    public required string EnqueuedAt { get; init; }

    public required int Attempts { get; init; }

    public required string NextAttemptAt { get; init; }

    public string? LastError { get; init; }
}

/// <summary>
/// Coda persistente SQLite (stesso file di SqliteAssistantStore, tabella propria) della
/// replica dell'audit verso Ryzhuk OS: nessuna perdita a Ryzhuk OS spento (T-015
/// requisito A.2, "coda persistente in SQLite"). <c>id</c> = id dell'envelope
/// (rz.event.envelope.id): l'inserimento e' idempotente (INSERT OR IGNORE), cosi' un
/// evento che il bus ripubblica per errore non viene mai accodato due volte.
/// </summary>
public sealed class AuditReplicaStore
{
    private readonly string _connectionString;

    public AuditReplicaStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS audit_replica_queue (
                id TEXT PRIMARY KEY,
                envelope_json TEXT NOT NULL,
                enqueued_at TEXT NOT NULL,
                sent INTEGER NOT NULL DEFAULT 0,
                sent_at TEXT,
                attempts INTEGER NOT NULL DEFAULT 0,
                next_attempt_at TEXT NOT NULL,
                last_error TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_audit_replica_due ON audit_replica_queue (sent, next_attempt_at);
            CREATE INDEX IF NOT EXISTS idx_audit_replica_sent_at ON audit_replica_queue (sent_at);
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Accoda un envelope (idempotente sull'id: un evento gia' in coda o gia' inviato non viene duplicato).</summary>
    public void Enqueue(string id, string envelopeJson, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO audit_replica_queue (id, envelope_json, enqueued_at, sent, attempts, next_attempt_at)
            VALUES ($id, $json, $enqueuedAt, 0, 0, $nextAttempt);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$json", envelopeJson);
        command.Parameters.AddWithValue("$enqueuedAt", now.ToString("O"));
        command.Parameters.AddWithValue("$nextAttempt", now.ToString("O"));
        command.ExecuteNonQuery();
    }

    /// <summary>Le righe non ancora inviate, il cui prossimo tentativo e' gia' dovuto, piu' vecchie prima.</summary>
    public IReadOnlyList<AuditReplicaRow> ListDue(DateTimeOffset now, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, envelope_json, enqueued_at, attempts, next_attempt_at, last_error
            FROM audit_replica_queue
            WHERE sent = 0 AND next_attempt_at <= $now
            ORDER BY enqueued_at ASC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$now", now.ToString("O"));
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<AuditReplicaRow>();
        while (reader.Read())
        {
            rows.Add(new AuditReplicaRow
            {
                Id = reader.GetString(0),
                EnvelopeJson = reader.GetString(1),
                EnqueuedAt = reader.GetString(2),
                Attempts = reader.GetInt32(3),
                NextAttemptAt = reader.GetString(4),
                LastError = reader.IsDBNull(5) ? null : reader.GetString(5),
            });
        }

        return rows;
    }

    public void MarkSent(string id, DateTimeOffset sentAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE audit_replica_queue SET sent = 1, sent_at = $sentAt, last_error = NULL WHERE id = $id;";
        command.Parameters.AddWithValue("$sentAt", sentAt.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void MarkFailed(string id, int attempts, DateTimeOffset nextAttemptAt, string error)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE audit_replica_queue SET attempts = $attempts, next_attempt_at = $next, last_error = $error WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$attempts", attempts);
        command.Parameters.AddWithValue("$next", nextAttemptAt.ToString("O"));
        command.Parameters.AddWithValue("$error", error);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public int CountPending()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM audit_replica_queue WHERE sent = 0;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    /// <summary>How long a SENT row is kept before <see cref="PurgeSentBefore"/> may delete it (QUALFIX1-S7, audit R11).</summary>
    public static readonly TimeSpan DefaultSentRetention = TimeSpan.FromDays(30);

    /// <summary>
    /// Deletes the rows that were SENT before <paramref name="cutoff"/> and returns how many. Rows not yet sent are never touched, however old:
    /// they are the only copy of an audit event Ryzhuk OS has not received. Timestamps are stored as UTC "O" strings, so the cutoff is normalised to UTC.
    /// </summary>
    public int PurgeSentBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM audit_replica_queue WHERE sent = 1 AND sent_at IS NOT NULL AND sent_at < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", cutoff.ToUniversalTime().ToString("O"));
        return command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
