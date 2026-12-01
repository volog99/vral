using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Storage;

public sealed record SnapshotRecord
{
    public required string Id { get; init; }

    public required string CreatedAt { get; init; }

    public required string Sha256 { get; init; }

    public required string Scope { get; init; }

    public required bool Automatic { get; init; }

    public required string ContentJson { get; init; }

    public SnapshotDto ToDto() => new()
    {
        Id = Id,
        CreatedAt = CreatedAt,
        Sha256 = Sha256,
        Scope = Scope,
        Automatic = Automatic,
    };
}

/// <summary>Persistenza SQLite degli snapshot (T-016, requisito 7): JSON canonico + SHA-256, mai mutato dopo la scrittura.</summary>
public sealed class SnapshotStore
{
    private readonly string _connectionString;

    public SnapshotStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS snapshots (
                id TEXT PRIMARY KEY,
                created_at TEXT NOT NULL,
                sha256 TEXT NOT NULL,
                scope TEXT NOT NULL,
                automatic INTEGER NOT NULL,
                content_json TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public void Insert(SnapshotRecord record)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO snapshots (id, created_at, sha256, scope, automatic, content_json)
            VALUES ($id, $createdAt, $sha256, $scope, $automatic, $content);
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$createdAt", record.CreatedAt);
        command.Parameters.AddWithValue("$sha256", record.Sha256);
        command.Parameters.AddWithValue("$scope", record.Scope);
        command.Parameters.AddWithValue("$automatic", record.Automatic ? 1 : 0);
        command.Parameters.AddWithValue("$content", record.ContentJson);
        command.ExecuteNonQuery();
    }

    public SnapshotRecord? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM snapshots WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<SnapshotRecord> ListAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM snapshots ORDER BY created_at DESC;";
        using var reader = command.ExecuteReader();
        var results = new List<SnapshotRecord>();
        while (reader.Read())
        {
            results.Add(Read(reader));
        }

        return results;
    }

    private static SnapshotRecord Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        Sha256 = reader.GetString(reader.GetOrdinal("sha256")),
        Scope = reader.GetString(reader.GetOrdinal("scope")),
        Automatic = reader.GetInt32(reader.GetOrdinal("automatic")) != 0,
        ContentJson = reader.GetString(reader.GetOrdinal("content_json")),
    };

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
