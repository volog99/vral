using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>Answers and redone answers of one router reason in a window.</summary>
public sealed record RoutingReasonCount(string Reason, int Answers, int Redone);

/// <summary>The weekly trend: per reason (ordered by reason, ordinal) and in total.</summary>
public sealed record RoutingWeek(IReadOnlyList<RoutingReasonCount> Reasons, int Answers, int Redone);

/// <summary>
/// FEATR3: "answer redone" signal per routed chat turn, in the shared <c>assistant.db</c> (one connection per call). An answer counts as redone
/// when the owner's very next message in the same conversation starts with a correction marker within <see cref="CorrectionWindow"/>, or when
/// the owner approved the climb to the strong model. Only the turn id, a closed reason label, the flag, the instant and the approval id reach
/// the disk: never a message, an answer or a conversation id (the latest turn per conversation is kept in memory only).
/// </summary>
public sealed class RoutingRegretStore
{
    /// <summary>A correction counts when it comes at most this long after the answer (the boundary included).</summary>
    public static readonly TimeSpan CorrectionWindow = TimeSpan.FromMinutes(2);

    private const int MaxPendingConversations = 512;
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private readonly string _connectionString;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, (string TurnId, DateTimeOffset At)> _lastTurn = new(StringComparer.Ordinal);

    public RoutingRegretStore(AssistantDataPaths paths, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    /// <summary>Stores an answer (not redone) and remembers it as the conversation's latest turn. A reason outside <see cref="RouteReasons.All"/> is ignored.</summary>
    public void RecordAnswer(string conversationId, string turnId, string reason, string? approvalId)
    {
        if (string.IsNullOrEmpty(turnId) || !RouteReasons.All.Contains(reason, StringComparer.Ordinal))
        {
            return;
        }

        var now = _time.GetUtcNow();
        using (var connection = Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT OR IGNORE INTO chat_route_regret (turn_id, reason, redone, answered_at, approval_id)
                VALUES ($turn, $reason, 0, $at, $approval)
                """;
            command.Parameters.AddWithValue("$turn", turnId);
            command.Parameters.AddWithValue("$reason", reason);
            command.Parameters.AddWithValue("$at", Instant(now));
            command.Parameters.AddWithValue("$approval", string.IsNullOrEmpty(approvalId) ? DBNull.Value : approvalId);
            command.ExecuteNonQuery();
        }

        if (_lastTurn.Count >= MaxPendingConversations)
        {
            foreach (var stale in _lastTurn.Where(entry => now - entry.Value.At > CorrectionWindow).Select(entry => entry.Key).ToList())
            {
                _lastTurn.TryRemove(stale, out _);
            }
        }

        _lastTurn[conversationId] = (turnId, now);
    }

    /// <summary>
    /// Called with the owner's next message of a conversation, before it is handled. The remembered turn is consumed whatever the text is: only
    /// the message right after an answer can correct it. The text itself is never stored.
    /// </summary>
    public void ObserveOwnerMessage(string conversationId, string text)
    {
        if (!_lastTurn.TryRemove(conversationId, out var last))
        {
            return;
        }

        if (_time.GetUtcNow() - last.At > CorrectionWindow || !CorrectionMarkers.StartsWithCorrection(text))
        {
            return;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE chat_route_regret SET redone = 1 WHERE turn_id = $turn";
        command.Parameters.AddWithValue("$turn", last.TurnId);
        command.ExecuteNonQuery();
    }

    /// <summary>The owner approved the climb to the strong model for the answer that waited on <paramref name="approvalId"/>: redone, whatever the time.</summary>
    public void MarkEscalated(string approvalId)
    {
        if (string.IsNullOrEmpty(approvalId))
        {
            return;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE chat_route_regret SET redone = 1 WHERE approval_id = $approval";
        command.Parameters.AddWithValue("$approval", approvalId);
        command.ExecuteNonQuery();
    }

    /// <summary>Counts per reason of the answers given in (<paramref name="since"/>, <paramref name="until"/>].</summary>
    public RoutingWeek Aggregate(DateTimeOffset since, DateTimeOffset until)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT reason, COUNT(*), COALESCE(SUM(redone), 0) FROM chat_route_regret
            WHERE answered_at > $since AND answered_at <= $until GROUP BY reason
            """;
        command.Parameters.AddWithValue("$since", Instant(since));
        command.Parameters.AddWithValue("$until", Instant(until));
        using var reader = command.ExecuteReader();
        var rows = new List<RoutingReasonCount>();
        while (reader.Read())
        {
            rows.Add(new RoutingReasonCount(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Reason, b.Reason));
        return new RoutingWeek(rows, rows.Sum(r => r.Answers), rows.Sum(r => r.Redone));
    }

    // Fixed width, UTC: the text order of the column is the time order.
    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS chat_route_regret (
                turn_id TEXT PRIMARY KEY,
                reason TEXT NOT NULL,
                redone INTEGER NOT NULL,
                answered_at TEXT NOT NULL,
                approval_id TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_chat_route_regret_answered_at ON chat_route_regret (answered_at);
            CREATE INDEX IF NOT EXISTS ix_chat_route_regret_approval ON chat_route_regret (approval_id);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
