using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Implementazione SQLite di <see cref="IMissionQueue"/> (T-019b3 requisito 1): nello
/// STESSO archivio delle missioni (<c>paths.DatabasePath</c>, come <see cref="MissionStore"/>
/// — "un'implementazione SQLite nello stesso archivio delle missioni" del contratto), una
/// tabella nuova (E-09: nessuna migrazione delle tabelle esistenti). "Presa in carico"
/// (<c>leased</c>) e "prendi" sono nella stessa transazione (E-13: due worker non possono
/// prendere in carico la stessa riga — <c>UPDATE ... WHERE status='queued'</c> dentro la
/// transazione che ha appena letto quella riga).
/// </summary>
public sealed class SqliteMissionQueue : IMissionQueue
{
    private const string StatusQueued = "queued";
    private const string StatusLeased = "leased";

    private readonly string _connectionString;

    public SqliteMissionQueue(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS mission_queue (
                mission_id TEXT PRIMARY KEY,
                status TEXT NOT NULL,
                attempts INTEGER NOT NULL DEFAULT 0,
                enqueued_at TEXT NOT NULL,
                leased_at TEXT
            );
            """;
        command.ExecuteNonQuery();

        // E-09 (additiva): segnala una richiesta di riesecuzione arrivata MENTRE la riga e'
        // in carico a un worker. Senza, un /resume che cade fra il salvataggio dello stato
        // "paused" e la conferma del turno veniva ignorato (ON CONFLICT DO NOTHING) e poi
        // cancellato da CompleteAsync: la missione restava "running" per sempre (diagnosi
        // T-061l, 28/09: mai un secondo prelievo dopo /resume).
        using var probe = connection.CreateCommand();
        probe.CommandText = "SELECT COUNT(*) FROM pragma_table_info('mission_queue') WHERE name = 'requeue_requested';";
        if (Convert.ToInt64(probe.ExecuteScalar()) == 0)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE mission_queue ADD COLUMN requeue_requested INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
    }

    public Task EnqueueAsync(string missionId, CancellationToken ct)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        // Riga gia' "queued": no-op (idempotenza, E-13: due accodamenti = una esecuzione).
        // Riga "leased" (un worker la sta eseguendo): si ricorda la richiesta, e
        // CompleteAsync rimette la riga in coda invece di cancellarla — mai una richiesta persa.
        command.CommandText = """
            INSERT INTO mission_queue (mission_id, status, attempts, enqueued_at)
            VALUES ($id, $queued, 0, $now)
            ON CONFLICT(mission_id) DO UPDATE SET
                requeue_requested = CASE WHEN mission_queue.status = 'leased' THEN 1 ELSE mission_queue.requeue_requested END;
            """;
        command.Parameters.AddWithValue("$id", missionId);
        command.Parameters.AddWithValue("$queued", StatusQueued);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task<MissionQueueItem?> DequeueAsync(CancellationToken ct)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // QUALFIX1 (R2): explicit BEGIN IMMEDIATE - the write lock is taken up front, never a read-to-write upgrade (SQLITE_BUSY_SNAPSHOT is not retried by busy_timeout)

        string? missionId = null;
        int attempts = 0;
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT mission_id, attempts FROM mission_queue WHERE status = $queued ORDER BY enqueued_at ASC LIMIT 1;";
            select.Parameters.AddWithValue("$queued", StatusQueued);
            using var reader = select.ExecuteReader();
            if (reader.Read())
            {
                missionId = reader.GetString(0);
                attempts = reader.GetInt32(1);
            }
        }

        if (missionId is null)
        {
            transaction.Commit();
            return Task.FromResult<MissionQueueItem?>(null);
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE mission_queue SET status = $leased, leased_at = $at, attempts = attempts + 1 WHERE mission_id = $id AND status = $queued;";
            update.Parameters.AddWithValue("$leased", StatusLeased);
            update.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            update.Parameters.AddWithValue("$id", missionId);
            update.Parameters.AddWithValue("$queued", StatusQueued);
            update.ExecuteNonQuery();
        }

        transaction.Commit();
        return Task.FromResult<MissionQueueItem?>(new MissionQueueItem(missionId, attempts + 1));
    }

    public Task CompleteAsync(string missionId, CancellationToken ct)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        using var transaction = connection.BeginTransaction(deferred: false); // QUALFIX1 (R2): explicit BEGIN IMMEDIATE - the write lock is taken up front, never a read-to-write upgrade (SQLITE_BUSY_SNAPSHOT is not retried by busy_timeout)
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE mission_queue SET status = $queued, leased_at = NULL, requeue_requested = 0, enqueued_at = $now
            WHERE mission_id = $id AND requeue_requested = 1;
            """;
        command.Parameters.AddWithValue("$id", missionId);
        command.Parameters.AddWithValue("$queued", StatusQueued);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        if (command.ExecuteNonQuery() == 0)
        {
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM mission_queue WHERE mission_id = $id;";
            delete.Parameters.AddWithValue("$id", missionId);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
        return Task.CompletedTask;
    }

    public Task<int> ReclaimLeasedAsync(CancellationToken ct)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE mission_queue SET status = $queued, leased_at = NULL WHERE status = $leased;";
        command.Parameters.AddWithValue("$queued", StatusQueued);
        command.Parameters.AddWithValue("$leased", StatusLeased);
        var affected = command.ExecuteNonQuery();
        return Task.FromResult(affected);
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
