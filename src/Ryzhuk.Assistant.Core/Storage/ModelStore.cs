using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>Riga persistita del Model Registry: la chiave API (se presente) e' protetta come il token del proprietario.</summary>
public sealed record ModelRow
{
    public required string Id { get; init; }

    public required ModelProvider Provider { get; init; }

    public required ModelRole Role { get; init; }

    public required ModelStatus Status { get; init; }

    public required bool IsPrimaryForRole { get; init; }

    public required bool IsFallbackForRole { get; init; }

    public required string BaseUrl { get; init; }

    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? MaxTokens { get; init; }

    public int? ContextWindow { get; init; }

    /// <summary>Mai in chiaro fuori da questa riga: null = nessuna chiave configurata.</summary>
    public byte[]? ApiKeyProtected { get; init; }

    public required string CreatedAt { get; init; }

    public required string UpdatedAt { get; init; }

    public string? LastTestJson { get; init; }

    public ModelConfig ToDto(ModelTestResult? lastTest) => new()
    {
        Id = Id,
        Provider = Provider,
        Role = Role,
        Status = Status,
        IsPrimaryForRole = IsPrimaryForRole,
        IsFallbackForRole = IsFallbackForRole,
        BaseUrl = BaseUrl,
        Temperature = Temperature,
        TopP = TopP,
        MaxTokens = MaxTokens,
        ContextWindow = ContextWindow,
        HasKey = ApiKeyProtected is { Length: > 0 },
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        LastTest = lastTest,
    };

    /// <summary>Chiave in chiaro, solo per l'uso immediato (chiamata al provider): mai loggata, mai serializzata.</summary>
    public string? DecryptApiKey() => ApiKeyProtected is { Length: > 0 } bytes
        ? System.Text.Encoding.UTF8.GetString(LocalSecretBox.Unprotect(bytes))
        : null;
}

public sealed class ModelStore
{
    private readonly string _connectionString;

    public ModelStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
        if (File.Exists(paths.DatabasePath))
        {
            // La chiave API vive in questo stesso file (T-016 requisito 3): stessa
            // alternativa dichiarata a DPAPI usata per owner.token e audit.key.
            LocalSecretBox.RestrictToOwner(paths.DatabasePath);
        }
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS models (
                id TEXT PRIMARY KEY,
                provider TEXT NOT NULL,
                role TEXT NOT NULL,
                status TEXT NOT NULL,
                is_primary_for_role INTEGER NOT NULL,
                is_fallback_for_role INTEGER NOT NULL,
                base_url TEXT NOT NULL,
                temperature REAL,
                top_p REAL,
                max_tokens INTEGER,
                context_window INTEGER,
                api_key_protected BLOB,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                last_test_json TEXT
            );
            """;
        command.ExecuteNonQuery();
    }

    public void Upsert(ModelRow row)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO models (id, provider, role, status, is_primary_for_role, is_fallback_for_role, base_url, temperature, top_p, max_tokens, context_window, api_key_protected, created_at, updated_at, last_test_json)
            VALUES ($id, $provider, $role, $status, $primary, $fallback, $baseUrl, $temp, $topP, $maxTokens, $contextWindow, $key, $createdAt, $updatedAt, $lastTest)
            ON CONFLICT(id) DO UPDATE SET
                provider=$provider, role=$role, status=$status, is_primary_for_role=$primary,
                is_fallback_for_role=$fallback, base_url=$baseUrl, temperature=$temp, top_p=$topP,
                max_tokens=$maxTokens, context_window=$contextWindow, api_key_protected=$key,
                updated_at=$updatedAt, last_test_json=$lastTest;
            """;
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$provider", row.Provider.ToString());
        command.Parameters.AddWithValue("$role", row.Role.ToString());
        command.Parameters.AddWithValue("$status", row.Status.ToString());
        command.Parameters.AddWithValue("$primary", row.IsPrimaryForRole ? 1 : 0);
        command.Parameters.AddWithValue("$fallback", row.IsFallbackForRole ? 1 : 0);
        command.Parameters.AddWithValue("$baseUrl", row.BaseUrl);
        command.Parameters.AddWithValue("$temp", (object?)row.Temperature ?? DBNull.Value);
        command.Parameters.AddWithValue("$topP", (object?)row.TopP ?? DBNull.Value);
        command.Parameters.AddWithValue("$maxTokens", (object?)row.MaxTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$contextWindow", (object?)row.ContextWindow ?? DBNull.Value);
        command.Parameters.AddWithValue("$key", (object?)row.ApiKeyProtected ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", row.CreatedAt);
        command.Parameters.AddWithValue("$updatedAt", row.UpdatedAt);
        command.Parameters.AddWithValue("$lastTest", (object?)row.LastTestJson ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public bool Delete(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM models WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public ModelRow? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM models WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<ModelRow> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM models ORDER BY id;";
        using var reader = command.ExecuteReader();
        var results = new List<ModelRow>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    /// <summary>Toglie il primato dagli altri modelli dello stesso ruolo (al piu' un primario per ruolo).</summary>
    public void ClearPrimaryForRole(ModelRole role, string exceptId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE models SET is_primary_for_role = 0 WHERE role = $role AND id <> $id;";
        command.Parameters.AddWithValue("$role", role.ToString());
        command.Parameters.AddWithValue("$id", exceptId);
        command.ExecuteNonQuery();
    }

    private static ModelRow Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Provider = Enum.Parse<ModelProvider>(reader.GetString(reader.GetOrdinal("provider"))),
        Role = Enum.Parse<ModelRole>(reader.GetString(reader.GetOrdinal("role"))),
        Status = Enum.Parse<ModelStatus>(reader.GetString(reader.GetOrdinal("status"))),
        IsPrimaryForRole = reader.GetInt32(reader.GetOrdinal("is_primary_for_role")) != 0,
        IsFallbackForRole = reader.GetInt32(reader.GetOrdinal("is_fallback_for_role")) != 0,
        BaseUrl = reader.GetString(reader.GetOrdinal("base_url")),
        Temperature = reader.IsDBNull(reader.GetOrdinal("temperature")) ? null : reader.GetDouble(reader.GetOrdinal("temperature")),
        TopP = reader.IsDBNull(reader.GetOrdinal("top_p")) ? null : reader.GetDouble(reader.GetOrdinal("top_p")),
        MaxTokens = reader.IsDBNull(reader.GetOrdinal("max_tokens")) ? null : reader.GetInt32(reader.GetOrdinal("max_tokens")),
        ContextWindow = reader.IsDBNull(reader.GetOrdinal("context_window")) ? null : reader.GetInt32(reader.GetOrdinal("context_window")),
        ApiKeyProtected = reader.IsDBNull(reader.GetOrdinal("api_key_protected")) ? null : (byte[])reader["api_key_protected"],
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        UpdatedAt = reader.GetString(reader.GetOrdinal("updated_at")),
        LastTestJson = reader.IsDBNull(reader.GetOrdinal("last_test_json")) ? null : reader.GetString(reader.GetOrdinal("last_test_json")),
    };

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
