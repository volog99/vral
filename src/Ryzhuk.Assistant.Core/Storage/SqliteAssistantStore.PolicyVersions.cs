using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>TASK-028: policy versions live in assistant.db next to the config row, so both are written in ONE transaction.</summary>
public sealed partial class SqliteAssistantStore
{
    /// <summary>The newest versions kept; older rows are pruned in the same transaction that inserts a new one.</summary>
    public const int MaxPolicyVersions = 1000;

    /// <summary>
    /// Persists the configuration and its policy version atomically (both or neither): if either write fails the
    /// transaction is rolled back, the stored config is unchanged and a <see cref="PolicyVersionWriteException"/> is
    /// thrown (fail closed, never a changed config without its version). Returns the new version number.
    /// </summary>
    public int SaveConfigWithPolicyVersion(string configJson, PolicyVersionWrite version)
    {
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            using var config = connection.CreateCommand();
            config.Transaction = transaction;
            config.CommandText = """
                INSERT INTO config (id, json, updated_at)
                VALUES (1, $json, $updatedAt)
                ON CONFLICT(id) DO UPDATE SET json = $json, updated_at = $updatedAt;
                """;
            var now = DateTimeOffset.UtcNow.ToString("O");
            config.Parameters.AddWithValue("$json", configJson);
            config.Parameters.AddWithValue("$updatedAt", now);
            config.ExecuteNonQuery();

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO policy_versions (created_at, source, origin, correlation_id, approval_id, rolled_back_from, previous_json, current_json, diff_json, sha256)
                VALUES ($createdAt, $source, $origin, $correlationId, $approvalId, $rolledBackFrom, $previous, $current, $diff, $sha256);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$createdAt", now);
            insert.Parameters.AddWithValue("$source", version.Source);
            insert.Parameters.AddWithValue("$origin", version.Origin);
            insert.Parameters.AddWithValue("$correlationId", version.CorrelationId);
            insert.Parameters.AddWithValue("$approvalId", (object?)version.ApprovalId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$rolledBackFrom", (object?)version.RolledBackFrom ?? DBNull.Value);
            insert.Parameters.AddWithValue("$previous", version.PreviousJson);
            insert.Parameters.AddWithValue("$current", version.CurrentJson);
            insert.Parameters.AddWithValue("$diff", version.DiffJson);
            insert.Parameters.AddWithValue("$sha256", version.Sha256);
            var newVersion = Convert.ToInt32(insert.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);

            using var prune = connection.CreateCommand();
            prune.Transaction = transaction;
            prune.CommandText = """
                DELETE FROM policy_versions
                WHERE version NOT IN (SELECT version FROM policy_versions ORDER BY version DESC LIMIT $max);
                """;
            prune.Parameters.AddWithValue("$max", MaxPolicyVersions);
            prune.ExecuteNonQuery();

            transaction.Commit();
            return newVersion;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException)
        {
            throw new PolicyVersionWriteException(ex);
        }
    }

    /// <summary>Newest first; <paramref name="before"/> returns only versions strictly older than it.</summary>
    public IReadOnlyList<PolicyVersionRecord> ListPolicyVersions(int limit, int? before)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT version, created_at, source, origin, correlation_id, approval_id, rolled_back_from, previous_json, current_json, diff_json, sha256
            FROM policy_versions
            WHERE $before IS NULL OR version < $before
            ORDER BY version DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$before", (object?)before ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<PolicyVersionRecord>();
        while (reader.Read())
        {
            rows.Add(ReadPolicyVersion(reader));
        }

        return rows;
    }

    public PolicyVersionRecord? GetPolicyVersion(int version)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT version, created_at, source, origin, correlation_id, approval_id, rolled_back_from, previous_json, current_json, diff_json, sha256
            FROM policy_versions
            WHERE version = $version;
            """;
        command.Parameters.AddWithValue("$version", version);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadPolicyVersion(reader) : null;
    }

    private static PolicyVersionRecord ReadPolicyVersion(SqliteDataReader reader) => new(
        Version: reader.GetInt32(0),
        CreatedAt: reader.GetString(1),
        Source: reader.GetString(2),
        Origin: reader.GetString(3),
        CorrelationId: reader.GetString(4),
        ApprovalId: reader.IsDBNull(5) ? null : reader.GetString(5),
        RolledBackFrom: reader.IsDBNull(6) ? null : reader.GetInt32(6),
        PreviousJson: reader.GetString(7),
        CurrentJson: reader.GetString(8),
        DiffJson: reader.GetString(9),
        Sha256: reader.GetString(10));
}
