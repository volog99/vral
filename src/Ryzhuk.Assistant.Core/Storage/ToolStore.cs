using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Storage;

public sealed class ToolStore
{
    private readonly string _connectionString;

    public ToolStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS tools (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                provider TEXT NOT NULL,
                source_server TEXT,
                capability TEXT,
                input_schema_json TEXT,
                risk TEXT NOT NULL,
                state TEXT NOT NULL,
                confirmation_required INTEGER NOT NULL,
                last_invoked_at TEXT,
                last_error TEXT,
                created_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        // Additive migrations (MCP1a).
        SqliteColumnMigration.AddColumnIfMissing(connection, "tools", "description", "TEXT");
        SqliteColumnMigration.AddColumnIfMissing(connection, "tools", "definition_sha256", "TEXT");
        SqliteColumnMigration.AddColumnIfMissing(connection, "tools", "change_alarm", "TEXT");
        SqliteColumnMigration.AddColumnIfMissing(connection, "tools", "approved_definition_sha256", "TEXT");

        // MCPPIN1FIX1: the approved hash of a removed MCP tool outlives its row (a NULL hash is an unreadable pin and fails closed).
        using var tombstones = connection.CreateCommand();
        tombstones.CommandText = "CREATE TABLE IF NOT EXISTS mcp_tool_pin_tombstones (tool_id TEXT PRIMARY KEY, source_server TEXT NOT NULL, approved_definition_sha256 TEXT);";
        tombstones.ExecuteNonQuery();
    }

    /// <summary>Writes the row and clears its tombstone in one transaction (MCPPIN2): a failed tombstone delete leaves the row unchanged.</summary>
    public void Upsert(ToolDescriptor tool)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO tools (id, name, provider, source_server, capability, input_schema_json, risk, state, confirmation_required, last_invoked_at, last_error, created_at, description, definition_sha256, change_alarm, approved_definition_sha256)
            VALUES ($id, $name, $provider, $sourceServer, $capability, $schema, $risk, $state, $confirm, $lastInvoked, $lastError, $createdAt, $description, $defHash, $alarm, $approvedHash)
            ON CONFLICT(id) DO UPDATE SET
                name=$name, provider=$provider, source_server=$sourceServer, capability=$capability,
                input_schema_json=$schema, risk=$risk, state=$state, confirmation_required=$confirm,
                last_invoked_at=$lastInvoked, last_error=$lastError,
                description=$description, definition_sha256=$defHash, change_alarm=$alarm, approved_definition_sha256=$approvedHash;
            DELETE FROM mcp_tool_pin_tombstones WHERE tool_id = $id;
            """;
        command.Parameters.AddWithValue("$id", tool.Id);
        command.Parameters.AddWithValue("$name", tool.Name);
        command.Parameters.AddWithValue("$provider", tool.Provider.ToString());
        command.Parameters.AddWithValue("$sourceServer", (object?)tool.SourceServer ?? DBNull.Value);
        command.Parameters.AddWithValue("$capability", (object?)tool.Capability ?? DBNull.Value);
        command.Parameters.AddWithValue("$schema", (object?)tool.InputSchemaJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$risk", tool.Risk.ToString());
        command.Parameters.AddWithValue("$state", tool.State.ToString());
        command.Parameters.AddWithValue("$confirm", tool.ConfirmationRequired ? 1 : 0);
        command.Parameters.AddWithValue("$lastInvoked", (object?)tool.LastInvokedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastError", (object?)tool.LastError ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", tool.CreatedAt);
        command.Parameters.AddWithValue("$description", (object?)tool.Description ?? DBNull.Value);
        command.Parameters.AddWithValue("$defHash", (object?)tool.DefinitionSha256 ?? DBNull.Value);
        command.Parameters.AddWithValue("$alarm", (object?)tool.ChangeAlarm ?? DBNull.Value);
        command.Parameters.AddWithValue("$approvedHash", (object?)tool.ApprovedDefinitionSha256 ?? DBNull.Value);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>Narrow write-back after an invocation: only the two bookkeeping columns, so a concurrent state/alarm/definition change is never overwritten with a stale row.</summary>
    public bool RecordInvocation(string id, string lastInvokedAt, string? lastError)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE tools SET last_invoked_at = $lastInvoked, last_error = $lastError WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$lastInvoked", lastInvokedAt);
        command.Parameters.AddWithValue("$lastError", (object?)lastError ?? DBNull.Value);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Deletes a row; an MCP row of a server first leaves a tombstone with its approved hash, so a tool that is dropped and relisted is not a first sight.</summary>
    public bool Delete(string id)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR REPLACE INTO mcp_tool_pin_tombstones (tool_id, source_server, approved_definition_sha256)
                SELECT id, source_server, approved_definition_sha256 FROM tools WHERE id = $id AND provider = 'Mcp' AND source_server IS NOT NULL;
            DELETE FROM tools WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        var deleted = command.ExecuteNonQuery();
        transaction.Commit();
        return deleted > 0;
    }

    /// <summary>The tombstone of a removed MCP tool: Found false when none; a found tombstone with a null Hash is an unreadable pin (callers fail closed).</summary>
    public (bool Found, string? Hash) GetTombstone(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT approved_definition_sha256 FROM mcp_tool_pin_tombstones WHERE tool_id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? (true, reader.IsDBNull(0) ? null : reader.GetString(0)) : (false, null);
    }

    /// <summary>Server deleted by the owner: its tools and their tombstones go together.</summary>
    public void DeleteBySourceServer(string sourceServer)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM tools WHERE source_server = $sourceServer; DELETE FROM mcp_tool_pin_tombstones WHERE source_server = $sourceServer;";
        command.Parameters.AddWithValue("$sourceServer", sourceServer);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public ToolDescriptor? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM tools WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<ToolDescriptor> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM tools ORDER BY id;";
        using var reader = command.ExecuteReader();
        var results = new List<ToolDescriptor>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    private static ToolDescriptor Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Name = reader.GetString(reader.GetOrdinal("name")),
        Provider = Enum.Parse<ToolProvider>(reader.GetString(reader.GetOrdinal("provider"))),
        SourceServer = reader.IsDBNull(reader.GetOrdinal("source_server")) ? null : reader.GetString(reader.GetOrdinal("source_server")),
        Capability = reader.IsDBNull(reader.GetOrdinal("capability")) ? null : reader.GetString(reader.GetOrdinal("capability")),
        InputSchemaJson = reader.IsDBNull(reader.GetOrdinal("input_schema_json")) ? null : reader.GetString(reader.GetOrdinal("input_schema_json")),
        Risk = Enum.Parse<ToolRiskLevel>(reader.GetString(reader.GetOrdinal("risk"))),
        State = Enum.Parse<PermissionToggle>(reader.GetString(reader.GetOrdinal("state"))),
        ConfirmationRequired = reader.GetInt32(reader.GetOrdinal("confirmation_required")) != 0,
        LastInvokedAt = reader.IsDBNull(reader.GetOrdinal("last_invoked_at")) ? null : reader.GetString(reader.GetOrdinal("last_invoked_at")),
        LastError = reader.IsDBNull(reader.GetOrdinal("last_error")) ? null : reader.GetString(reader.GetOrdinal("last_error")),
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString(reader.GetOrdinal("description")),
        DefinitionSha256 = reader.IsDBNull(reader.GetOrdinal("definition_sha256")) ? null : reader.GetString(reader.GetOrdinal("definition_sha256")),
        ChangeAlarm = reader.IsDBNull(reader.GetOrdinal("change_alarm")) ? null : reader.GetString(reader.GetOrdinal("change_alarm")),
        ApprovedDefinitionSha256 = reader.IsDBNull(reader.GetOrdinal("approved_definition_sha256")) ? null : reader.GetString(reader.GetOrdinal("approved_definition_sha256")),
    };

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
