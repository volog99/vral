using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Orchestration;

/// <summary>
/// The append-only registry of agent messages (table <c>agent_messages</c> in the shared <c>assistant.db</c>, one connection per
/// call like <c>ExecutionStore</c>). A trigger aborts every UPDATE; rows leave only through <see cref="DeleteBefore"/>, which the
/// retention centre calls (category <c>agent_messages</c>). Text is clipped and stripped of control characters on the way in, so a
/// row can never hold a NUL, a line break or an unbounded value.
/// </summary>
public sealed class AgentMessageStore
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const int MaxSummaryChars = 300;
    public const int MaxIdChars = 64;

    private readonly string _connectionString;

    public AgentMessageStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewId() => "amsg-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>One line, no control characters, at most <paramref name="max"/> characters (never splits a surrogate pair).</summary>
    public static string Clip(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var length = Math.Min(text.Length, max);
        if (length < text.Length && length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return string.Create(length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = char.IsControl(source[i]) ? ' ' : source[i];
            }
        });
    }

    public void Append(AgentMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_messages (id, created_at, sender, recipient, kind, project_id, activity_id, correlation_id, run_id, certainty, summary, visibility)
            VALUES ($id, $created, $sender, $recipient, $kind, $project, $activity, $correlation, $run, $certainty, $summary, $visibility)
            """;
        command.Parameters.AddWithValue("$id", Clip(message.Id, MaxIdChars));
        command.Parameters.AddWithValue("$created", message.CreatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$sender", Clip(message.Sender, MaxIdChars));
        command.Parameters.AddWithValue("$recipient", Clip(message.Recipient, MaxIdChars));
        command.Parameters.AddWithValue("$kind", Clip(message.Kind, MaxIdChars));
        command.Parameters.AddWithValue("$project", NullableId(message.ProjectId));
        command.Parameters.AddWithValue("$activity", NullableId(message.ActivityId));
        command.Parameters.AddWithValue("$correlation", Clip(message.CorrelationId, MaxIdChars));
        command.Parameters.AddWithValue("$run", Clip(message.RunId, MaxIdChars));
        command.Parameters.AddWithValue("$certainty", NullableId(message.Certainty));
        command.Parameters.AddWithValue("$summary", Clip(message.Summary, MaxSummaryChars));
        command.Parameters.AddWithValue("$visibility", Clip(message.Visibility, MaxSummaryChars));
        command.ExecuteNonQuery();
    }

    /// <summary>Newest first. Filters are exact matches on bound parameters; the limit is clamped to 1..<see cref="MaxLimit"/>.</summary>
    public IReadOnlyList<AgentMessage> Query(AgentMessageFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, created_at, sender, recipient, kind, project_id, activity_id, correlation_id, run_id, certainty, summary, visibility
            FROM agent_messages
            WHERE ($project IS NULL OR project_id = $project)
              AND ($activity IS NULL OR activity_id = $activity)
              AND ($agent IS NULL OR sender = $agent OR recipient = $agent)
              AND ($correlation IS NULL OR correlation_id = $correlation)
            ORDER BY created_at DESC, rowid DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$project", (object?)filter.ProjectId ?? DBNull.Value);
        command.Parameters.AddWithValue("$activity", (object?)filter.ActivityId ?? DBNull.Value);
        command.Parameters.AddWithValue("$agent", (object?)filter.Agent ?? DBNull.Value);
        command.Parameters.AddWithValue("$correlation", (object?)filter.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", Math.Clamp(filter.Limit, 1, MaxLimit));
        return ReadAll(command);
    }

    /// <summary>The request message of a run (its project and activity), or null; the latest one when an approved run was recorded again.</summary>
    public AgentMessage? FindRequest(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, created_at, sender, recipient, kind, project_id, activity_id, correlation_id, run_id, certainty, summary, visibility
            FROM agent_messages WHERE run_id = $run AND kind = 'request' ORDER BY created_at DESC, rowid DESC LIMIT 1
            """;
        command.Parameters.AddWithValue("$run", runId);
        return ReadAll(command).FirstOrDefault();
    }

    /// <summary>Rows created strictly before <paramref name="cutoff"/> (what a purge would delete).</summary>
    public int CountBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM agent_messages WHERE created_at < $cutoff";
        command.Parameters.AddWithValue("$cutoff", cutoff.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>The only delete: rows created strictly before <paramref name="cutoff"/>. Returns how many went.</summary>
    public int DeleteBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM agent_messages WHERE created_at < $cutoff";
        command.Parameters.AddWithValue("$cutoff", cutoff.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return command.ExecuteNonQuery();
    }

    private static object NullableId(string? value) => value is null ? DBNull.Value : Clip(value, MaxIdChars);

    private static List<AgentMessage> ReadAll(SqliteCommand command)
    {
        var rows = new List<AgentMessage>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new AgentMessage(
                reader.GetString(0),
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetString(10),
                reader.GetString(11)));
        }

        return rows;
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS agent_messages (
                id TEXT PRIMARY KEY,
                created_at TEXT NOT NULL,
                sender TEXT NOT NULL,
                recipient TEXT NOT NULL,
                kind TEXT NOT NULL,
                project_id TEXT,
                activity_id TEXT,
                correlation_id TEXT NOT NULL,
                run_id TEXT NOT NULL,
                certainty TEXT,
                summary TEXT NOT NULL,
                visibility TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_agent_messages_project ON agent_messages (project_id, created_at);
            CREATE INDEX IF NOT EXISTS ix_agent_messages_activity ON agent_messages (activity_id);
            CREATE INDEX IF NOT EXISTS ix_agent_messages_correlation ON agent_messages (correlation_id);
            CREATE INDEX IF NOT EXISTS ix_agent_messages_run ON agent_messages (run_id);
            CREATE TRIGGER IF NOT EXISTS trg_agent_messages_append_only BEFORE UPDATE ON agent_messages
            BEGIN
                SELECT RAISE(ABORT, 'agent_messages is append-only');
            END;
            """;
        command.ExecuteNonQuery();
    }
}
