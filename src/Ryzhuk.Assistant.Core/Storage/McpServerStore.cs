using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Storage;

public sealed class McpServerStore
{
    private readonly string _connectionString;

    public McpServerStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS mcp_servers (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                transport TEXT NOT NULL,
                command TEXT,
                arguments_json TEXT,
                url TEXT,
                enabled INTEGER NOT NULL,
                tool_count INTEGER NOT NULL,
                last_refresh_at TEXT,
                last_error TEXT,
                created_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        // Additive migrations (MCP1a): CREATE TABLE IF NOT EXISTS leaves an older table untouched.
        SqliteColumnMigration.AddColumnIfMissing(connection, "mcp_servers", "pin_fingerprint", "TEXT");
        SqliteColumnMigration.AddColumnIfMissing(connection, "mcp_servers", "pin_exe_sha256", "TEXT");
        SqliteColumnMigration.AddColumnIfMissing(connection, "mcp_servers", "tool_allowlist_json", "TEXT");
    }

    public void Upsert(McpServerDescriptor server)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO mcp_servers (id, name, transport, command, arguments_json, url, enabled, tool_count, last_refresh_at, last_error, created_at, pin_fingerprint, pin_exe_sha256, tool_allowlist_json)
            VALUES ($id, $name, $transport, $command, $args, $url, $enabled, $toolCount, $lastRefresh, $lastError, $createdAt, $pinFp, $pinExe, $allow)
            ON CONFLICT(id) DO UPDATE SET
                name=$name, transport=$transport, command=$command, arguments_json=$args, url=$url,
                enabled=$enabled, tool_count=$toolCount, last_refresh_at=$lastRefresh, last_error=$lastError,
                pin_fingerprint=$pinFp, pin_exe_sha256=$pinExe, tool_allowlist_json=$allow;
            """;
        command.Parameters.AddWithValue("$id", server.Id);
        command.Parameters.AddWithValue("$name", server.Name);
        command.Parameters.AddWithValue("$transport", server.Transport.ToString());
        command.Parameters.AddWithValue("$command", (object?)server.Command ?? DBNull.Value);
        command.Parameters.AddWithValue("$args", server.Arguments is null ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(server.Arguments));
        command.Parameters.AddWithValue("$url", (object?)server.Url ?? DBNull.Value);
        command.Parameters.AddWithValue("$enabled", server.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$toolCount", server.ToolCount);
        command.Parameters.AddWithValue("$lastRefresh", (object?)server.LastRefreshAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastError", (object?)server.LastError ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", server.CreatedAt);
        command.Parameters.AddWithValue("$pinFp", (object?)server.PinFingerprint ?? DBNull.Value);
        command.Parameters.AddWithValue("$pinExe", (object?)server.PinExecutableSha256 ?? DBNull.Value);
        command.Parameters.AddWithValue("$allow", server.ToolAllowlist is null ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(server.ToolAllowlist));
        command.ExecuteNonQuery();
    }

    /// <summary>Insert-only (MCP1FIX-B LOW-6): false and nothing written when a server with this id already exists, so a second create never replaces command, arguments or pin.</summary>
    public bool TryInsert(McpServerDescriptor server)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO mcp_servers (id, name, transport, command, arguments_json, url, enabled, tool_count, last_refresh_at, last_error, created_at, pin_fingerprint, pin_exe_sha256, tool_allowlist_json)
            VALUES ($id, $name, $transport, $command, $args, $url, $enabled, $toolCount, $lastRefresh, $lastError, $createdAt, $pinFp, $pinExe, $allow)
            ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", server.Id);
        command.Parameters.AddWithValue("$name", server.Name);
        command.Parameters.AddWithValue("$transport", server.Transport.ToString());
        command.Parameters.AddWithValue("$command", (object?)server.Command ?? DBNull.Value);
        command.Parameters.AddWithValue("$args", server.Arguments is null ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(server.Arguments));
        command.Parameters.AddWithValue("$url", (object?)server.Url ?? DBNull.Value);
        command.Parameters.AddWithValue("$enabled", server.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$toolCount", server.ToolCount);
        command.Parameters.AddWithValue("$lastRefresh", (object?)server.LastRefreshAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastError", (object?)server.LastError ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", server.CreatedAt);
        command.Parameters.AddWithValue("$pinFp", (object?)server.PinFingerprint ?? DBNull.Value);
        command.Parameters.AddWithValue("$pinExe", (object?)server.PinExecutableSha256 ?? DBNull.Value);
        command.Parameters.AddWithValue("$allow", server.ToolAllowlist is null ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(server.ToolAllowlist));
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Narrow write-back of a refresh outcome (tool_count, last_refresh_at, last_error) by id: never touches enabled, pin,
    /// allowlist or launch fields, so a concurrent owner edit is not rolled back. False when the server no longer exists.
    /// </summary>
    public bool UpdateRefreshState(string id, int toolCount, string? lastRefreshAt, string? lastError)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE mcp_servers SET tool_count=$toolCount, last_refresh_at=$lastRefresh, last_error=$lastError WHERE id=$id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$toolCount", toolCount);
        command.Parameters.AddWithValue("$lastRefresh", (object?)lastRefreshAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastError", (object?)lastError ?? DBNull.Value);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Narrow first-pin write (MCP1AFIX3): sets only pin_fingerprint and pin_exe_sha256, and only while the server is still unpinned,
    /// so an owner edit (disable, allowlist, delete) made while the pin was being computed is never rolled back and an existing
    /// pin is never replaced. False when the server is gone or already pinned.
    /// </summary>
    public bool SetPinIfUnset(string id, string fingerprint, string? executableSha256)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE mcp_servers SET pin_fingerprint=$fp, pin_exe_sha256=$exe WHERE id=$id AND pin_fingerprint IS NULL;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$fp", fingerprint);
        command.Parameters.AddWithValue("$exe", (object?)executableSha256 ?? DBNull.Value);
        return command.ExecuteNonQuery() > 0;
    }

    public bool Delete(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM mcp_servers WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public McpServerDescriptor? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM mcp_servers WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<McpServerDescriptor> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM mcp_servers ORDER BY id;";
        using var reader = command.ExecuteReader();
        var results = new List<McpServerDescriptor>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    private static McpServerDescriptor Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Name = reader.GetString(reader.GetOrdinal("name")),
        Transport = Enum.Parse<McpTransportKind>(reader.GetString(reader.GetOrdinal("transport"))),
        Command = reader.IsDBNull(reader.GetOrdinal("command")) ? null : reader.GetString(reader.GetOrdinal("command")),
        Arguments = reader.IsDBNull(reader.GetOrdinal("arguments_json"))
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(reader.GetOrdinal("arguments_json"))),
        Url = reader.IsDBNull(reader.GetOrdinal("url")) ? null : reader.GetString(reader.GetOrdinal("url")),
        Enabled = reader.GetInt32(reader.GetOrdinal("enabled")) != 0,
        ToolCount = reader.GetInt32(reader.GetOrdinal("tool_count")),
        LastRefreshAt = reader.IsDBNull(reader.GetOrdinal("last_refresh_at")) ? null : reader.GetString(reader.GetOrdinal("last_refresh_at")),
        LastError = reader.IsDBNull(reader.GetOrdinal("last_error")) ? null : reader.GetString(reader.GetOrdinal("last_error")),
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        PinFingerprint = reader.IsDBNull(reader.GetOrdinal("pin_fingerprint")) ? null : reader.GetString(reader.GetOrdinal("pin_fingerprint")),
        PinExecutableSha256 = reader.IsDBNull(reader.GetOrdinal("pin_exe_sha256")) ? null : reader.GetString(reader.GetOrdinal("pin_exe_sha256")),
        ToolAllowlist = reader.IsDBNull(reader.GetOrdinal("tool_allowlist_json"))
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<List<string>>(reader.GetString(reader.GetOrdinal("tool_allowlist_json"))),
    };

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
