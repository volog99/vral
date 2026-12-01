using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>One owner feedback per action card type (FEATP1B): the type, the value and when it was given. Never card text or a card id.</summary>
public sealed record CardFeedbackEntry(ActionCardType Type, string Value, string UpdatedAt);

/// <summary>The three fixed feedback values.</summary>
public static class CardFeedbackValues
{
    public const string Useful = "utile";
    public const string NotUseful = "non_utile";
    public const string Hide = "nascondi";

    public static bool IsKnown(string? value) => value is Useful or NotUseful or Hide;
}

/// <summary>
/// SQLite store of the owner feedback on the morning action cards (FEATP1B): one row per card type, the last feedback wins.
/// Only the type, the value and the time are stored, never a card text or id. A row with a type or value this build does not
/// know is ignored on read. One connection per operation, parameterized SQL.
/// </summary>
public sealed class CardFeedbackStore
{
    private readonly string _connectionString;

    public CardFeedbackStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS summary_card_feedback (
                type TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Stores <paramref name="value"/> for <paramref name="type"/>, replacing the previous one. An unknown type or value is refused and nothing is stored.</summary>
    public CardFeedbackEntry Set(ActionCardType type, string value, DateTimeOffset at)
    {
        if (!CardFeedbackValues.IsKnown(value))
        {
            throw new ArgumentException("Unknown card feedback value.", nameof(value));
        }

        // ToWire throws ArgumentOutOfRangeException (an ArgumentException) for a type outside the enum.
        var wire = ActionCardTypeNames.ToWire(type);
        var updatedAt = at.ToString("O", CultureInfo.InvariantCulture);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO summary_card_feedback (type, value, updated_at) VALUES ($type, $value, $updatedAt)
            ON CONFLICT(type) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$type", wire);
        command.Parameters.AddWithValue("$value", value);
        command.Parameters.AddWithValue("$updatedAt", updatedAt);
        command.ExecuteNonQuery();
        return new CardFeedbackEntry(type, value, updatedAt);
    }

    /// <summary>The known rows, ordered by type name.</summary>
    public IReadOnlyList<CardFeedbackEntry> List()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, value, updated_at FROM summary_card_feedback ORDER BY type;";
        using var reader = command.ExecuteReader();
        var rows = new List<CardFeedbackEntry>();
        while (reader.Read())
        {
            if (ActionCardTypeNames.TryParse(reader.GetString(0), out var type) && CardFeedbackValues.IsKnown(reader.GetString(1)))
            {
                rows.Add(new CardFeedbackEntry(type, reader.GetString(1), reader.GetString(2)));
            }
        }

        return rows;
    }

    /// <summary>How many rows exist (what <see cref="Reset"/> would remove).</summary>
    public int Count()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM summary_card_feedback;";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Deletes every row and returns how many were removed.</summary>
    public int Reset()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM summary_card_feedback;";
        return command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        // The shared opener: WAL, busy_timeout and no pooled handle that keeps assistant.db locked after Dispose.
        return SqliteConnectionFactory.Open(_connectionString);
    }
}
