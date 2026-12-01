using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>
/// Persistenza SQLite del servizio (contratto T-013, "Dati"): config, stato runtime,
/// decisioni. L'audit a catena hash resta nel proprio file JSONL (AuditLedger):
/// qui le decisioni sono solo una copia interrogabile, non la fonte del tamper-evidence.
/// </summary>
public sealed partial class SqliteAssistantStore
{
    private readonly string _connectionString;

    public SqliteAssistantStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS runtime_state (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                state TEXT NOT NULL,
                autonomy_mode TEXT NOT NULL,
                pre_emergency_mode TEXT,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS config (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                json TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS decisions (
                seq INTEGER PRIMARY KEY AUTOINCREMENT,
                at TEXT NOT NULL,
                action TEXT NOT NULL,
                decision TEXT NOT NULL,
                reason TEXT NOT NULL,
                origin TEXT NOT NULL,
                capability TEXT,
                risk_class TEXT,
                autonomy_mode TEXT,
                snapshot_required INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS policy_versions (
                version INTEGER PRIMARY KEY AUTOINCREMENT,
                created_at TEXT NOT NULL,
                source TEXT NOT NULL,
                origin TEXT NOT NULL,
                correlation_id TEXT NOT NULL,
                approval_id TEXT,
                rolled_back_from INTEGER,
                previous_json TEXT NOT NULL,
                current_json TEXT NOT NULL,
                diff_json TEXT NOT NULL,
                sha256 TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        // Migrazione leggera per un assistant.db creato prima della colonna
        // pre_emergency_mode (revisione T-013 del 2026-09-27): CREATE TABLE IF NOT
        // EXISTS non aggiunge colonne a una tabella gia' esistente.
        try
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE runtime_state ADD COLUMN pre_emergency_mode TEXT;";
            alter.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // Colonna gia' presente: schema aggiornato in una versione precedente.
        }
    }

    /// <summary>
    /// Stato del runtime e modalita' precedente a un emergency_stop, cosi' che nessuna
    /// uscita da una modalita' dipenda da stato non persistito (RFC-008 §4.3): un
    /// riavvio del servizio mentre e' in paused o in emergency_stop non perde la
    /// possibilita' di uscirne con /resume.
    /// </summary>
    public void SaveRuntimeState(AssistantState state, AutonomyMode mode, AutonomyMode? preEmergencyMode)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO runtime_state (id, state, autonomy_mode, pre_emergency_mode, updated_at)
            VALUES (1, $state, $mode, $preEmergencyMode, $updatedAt)
            ON CONFLICT(id) DO UPDATE SET state = $state, autonomy_mode = $mode, pre_emergency_mode = $preEmergencyMode, updated_at = $updatedAt;
            """;
        command.Parameters.AddWithValue("$state", state.ToString());
        command.Parameters.AddWithValue("$mode", mode.ToString());
        command.Parameters.AddWithValue("$preEmergencyMode", (object?)preEmergencyMode?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public (AssistantState State, AutonomyMode Mode, AutonomyMode? PreEmergencyMode)? LoadRuntimeState()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state, autonomy_mode, pre_emergency_mode FROM runtime_state WHERE id = 1;";
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var preEmergencyMode = reader.IsDBNull(2) ? (AutonomyMode?)null : Enum.Parse<AutonomyMode>(reader.GetString(2));
        return (Enum.Parse<AssistantState>(reader.GetString(0)), Enum.Parse<AutonomyMode>(reader.GetString(1)), preEmergencyMode);
    }

    public void SaveConfigJson(string json)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO config (id, json, updated_at)
            VALUES (1, $json, $updatedAt)
            ON CONFLICT(id) DO UPDATE SET json = $json, updated_at = $updatedAt;
            """;
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public string? LoadConfigJson()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT json FROM config WHERE id = 1;";
        return command.ExecuteScalar() as string;
    }

    public void InsertDecision(string action, PolicyDecision decision)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO decisions (at, action, decision, reason, origin, capability, risk_class, autonomy_mode, snapshot_required)
            VALUES ($at, $action, $decision, $reason, $origin, $capability, $riskClass, $mode, $snapshot);
            """;
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$decision", decision.Decision.ToString());
        command.Parameters.AddWithValue("$reason", decision.Reason);
        command.Parameters.AddWithValue("$origin", decision.Origin.ToString());
        command.Parameters.AddWithValue("$capability", (object?)decision.Capability ?? DBNull.Value);
        command.Parameters.AddWithValue("$riskClass", (object?)decision.RiskClass?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$mode", (object?)decision.AutonomyMode?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$snapshot", decision.SnapshotRequired ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
