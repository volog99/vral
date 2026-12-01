using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>An approval or mission waiting for the owner: its id, the moment it started waiting and, for approvals, when it expires. Never any payload content.</summary>
public sealed record WaitingItem(string Id, DateTimeOffset Since, DateTimeOffset? ExpiresAt = null);

/// <summary>Outcome of <c>PRAGMA quick_check</c> on one database file.</summary>
public enum SqliteIntegrity
{
    Ok,
    Corrupt,
}

/// <summary>Read-only probes of the data directory for the owner checks (HEALTH2): nothing here creates, locks for writing or modifies a file.</summary>
public static class HealthDataProbes
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    /// <summary>The SQLite files of the assistant, all below the data root (files that do not exist yet are skipped by the check).</summary>
    public static IReadOnlyList<string> AssistantDatabasePaths(string dataRoot) =>
    [
        Path.Combine(dataRoot, Storage.AssistantDataPaths.DatabaseFileName),
        Path.Combine(dataRoot, Research.ResearchStore.DatabaseFileName),
        Path.Combine(dataRoot, "agent-activity.db"),
        Path.Combine(dataRoot, "trust", "trust.db"),
        Path.Combine(dataRoot, "identity", "identity.db"),
    ];

    /// <summary>
    /// Opens the file read-only and runs <c>PRAGMA quick_check</c>. Corruption (a result other than "ok", or the engine
    /// reporting a malformed or non-database file) is <see cref="SqliteIntegrity.Corrupt"/>; any other failure (locked, I/O) throws,
    /// so the check becomes Unknown instead of a false alarm.
    /// </summary>
    public static SqliteIntegrity QuickCheck(string databasePath, TimeSpan timeout)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        try
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check;";
            command.CommandTimeout = Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
            var result = command.ExecuteScalar() as string;
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase) ? SqliteIntegrity.Ok : SqliteIntegrity.Corrupt;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            return SqliteIntegrity.Corrupt;
        }
    }

    /// <summary>Pending approvals and missions awaiting approval in the main database: ids and start times only. Empty when the file does not exist.</summary>
    public static IReadOnlyList<WaitingItem> ReadWaitingItems(string databasePath)
    {
        if (!File.Exists(databasePath)) return [];

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        var items = new List<WaitingItem>();
        if (TableExists(connection, "approvals"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, created_at, expires_at FROM approvals WHERE state = $value;";
            command.Parameters.AddWithValue("$value", nameof(ApprovalState.Pending));
            ReadRows(command, items, withExpiry: true);
        }

        if (TableExists(connection, "missions"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, updated_at FROM missions WHERE status = $value;";
            command.Parameters.AddWithValue("$value", nameof(MissionStatus.AwaitingApproval));
            ReadRows(command, items, withExpiry: false);
        }

        return items;
    }

    private static bool TableExists(SqliteConnection connection, string table)
    {
        using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        exists.Parameters.AddWithValue("$name", table);
        return exists.ExecuteScalar() is not null;
    }

    private static void ReadRows(SqliteCommand command, List<WaitingItem> items, bool withExpiry)
    {
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!DateTimeOffset.TryParse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since))
            {
                continue;
            }

            DateTimeOffset? expiresAt = null;
            if (withExpiry)
            {
                // An unreadable expiry fails closed like DecisionQueue: the row is not shown to the owner, so it is not counted either.
                if (!DateTimeOffset.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                {
                    continue;
                }

                expiresAt = parsed;
            }

            items.Add(new WaitingItem(reader.GetString(0), since, expiresAt));
        }
    }
}
