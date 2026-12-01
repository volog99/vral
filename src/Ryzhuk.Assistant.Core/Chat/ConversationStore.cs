using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// Conversations and plan proposals of the owner chat, in the shared <c>assistant.db</c> (same pattern as the mission and
/// coding-task stores: one connection per call, WAL, <see cref="SqliteConnectionFactory"/>). A reply and everything it
/// created are written in ONE transaction, so a crash never leaves half an exchange.
/// </summary>
public sealed class ConversationStore
{
    private const string ProposalSelect = "SELECT id, conversation_id, summary, steps_json, status, mission_id, created_at, confirmed_at, repository_id, delegation FROM chat_proposals";

    private readonly string _connectionString;

    public ConversationStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    /// <summary>Appends <paramref name="turns"/> (and, if given, a new proposal) atomically.</summary>
    public void AppendExchange(string conversationId, IReadOnlyList<ChatTurn> turns, ChatProposal? newProposal = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        if (newProposal is not null)
        {
            using var insertProposal = connection.CreateCommand();
            insertProposal.Transaction = transaction;
            insertProposal.CommandText = """
                INSERT INTO chat_proposals (id, conversation_id, summary, steps_json, status, mission_id, created_at, confirmed_at, repository_id, delegation)
                VALUES ($id, $conversation, $summary, $steps, $status, NULL, $created, NULL, $repository, $delegation)
                """;
            insertProposal.Parameters.AddWithValue("$id", newProposal.Id);
            insertProposal.Parameters.AddWithValue("$conversation", newProposal.ConversationId);
            insertProposal.Parameters.AddWithValue("$summary", newProposal.Summary);
            insertProposal.Parameters.AddWithValue("$steps", JsonSerializer.Serialize(newProposal.Steps));
            insertProposal.Parameters.AddWithValue("$status", newProposal.Status);
            insertProposal.Parameters.AddWithValue("$created", newProposal.CreatedAt);
            insertProposal.Parameters.AddWithValue("$repository", (object?)newProposal.RepositoryId ?? DBNull.Value);
            insertProposal.Parameters.AddWithValue("$delegation", (object?)newProposal.Delegation ?? DBNull.Value);
            insertProposal.ExecuteNonQuery();
        }

        if (turns.Any(t => t.Origin == ChatTurnOrigin.UntrustedContent))
        {
            using var flag = connection.CreateCommand();
            flag.Transaction = transaction;
            flag.CommandText = "INSERT OR IGNORE INTO chat_untrusted (conversation_id) VALUES ($conversation)";
            flag.Parameters.AddWithValue("$conversation", conversationId);
            flag.ExecuteNonQuery();
        }

        foreach (var turn in turns)
        {
            using var insertTurn = connection.CreateCommand();
            insertTurn.Transaction = transaction;
            insertTurn.CommandText = """
                INSERT INTO chat_turns (conversation_id, role, text, intent, mission_id, job_id, proposal_id, at, origin_type, origin_channel, identity_in_prompt)
                VALUES ($conversation, $role, $text, $intent, $mission, $job, $proposal, $at, $originType, $originChannel, $identity)
                """;
            insertTurn.Parameters.AddWithValue("$conversation", conversationId);
            insertTurn.Parameters.AddWithValue("$role", turn.Role);
            insertTurn.Parameters.AddWithValue("$text", turn.Text);
            insertTurn.Parameters.AddWithValue("$intent", (object?)turn.Intent ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$mission", (object?)turn.MissionId ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$job", (object?)turn.JobId ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$proposal", (object?)turn.ProposalId ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$at", turn.At);
            insertTurn.Parameters.AddWithValue("$originType", (object?)turn.Origin ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$originChannel", (object?)turn.Channel ?? DBNull.Value);
            insertTurn.Parameters.AddWithValue("$identity", turn.IdentityInPrompt ? "1" : "0");
            insertTurn.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>The latest <paramref name="limit"/> turns, oldest first. A null limit returns the whole conversation.</summary>
    public IReadOnlyList<ChatTurn> GetTurns(string conversationId, int? limit = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT role, text, intent, mission_id, job_id, proposal_id, at, origin_type, origin_channel, identity_in_prompt FROM (
                SELECT id, role, text, intent, mission_id, job_id, proposal_id, at, origin_type, origin_channel, identity_in_prompt
                FROM chat_turns WHERE conversation_id = $conversation ORDER BY id DESC LIMIT $limit
            ) ORDER BY id ASC
            """;
        command.Parameters.AddWithValue("$conversation", conversationId);
        command.Parameters.AddWithValue("$limit", limit ?? -1);
        using var reader = command.ExecuteReader();
        var turns = new List<ChatTurn>();
        while (reader.Read())
        {
            turns.Add(new ChatTurn(
                reader.GetString(0), reader.GetString(1), NullableString(reader, 2), NullableString(reader, 3),
                NullableString(reader, 4), NullableString(reader, 5), reader.GetString(6), NullableString(reader, 7), NullableString(reader, 8), NullableString(reader, 9) == "1"));
        }

        return turns;
    }

    /// <summary>
    /// SEC1-S5 (C4): flags the conversation as one that touched untrusted content (a turn from an untrusted origin, or a quarantined
    /// record extracted for it). The flag is permanent and idempotent; memory derived from the conversation is tagged untrusted.
    /// </summary>
    public void MarkUntrustedContentSeen(string conversationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO chat_untrusted (conversation_id) VALUES ($conversation)";
        command.Parameters.AddWithValue("$conversation", conversationId);
        command.ExecuteNonQuery();
    }

    public bool HasUntrustedContent(string conversationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM chat_untrusted WHERE conversation_id = $conversation";
        command.Parameters.AddWithValue("$conversation", conversationId);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// TRIFECTA3: ORs <paramref name="add"/> into the conversation's persisted session taint and returns the result. One statement, so the
    /// OR is atomic against concurrent writers; bits are never cleared.
    /// </summary>
    public StepTaint OrSessionTaint(string conversationId, StepTaint add)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO chat_session_taint (conversation_id, bits) VALUES ($conversation, $bits)
            ON CONFLICT (conversation_id) DO UPDATE SET bits = bits | excluded.bits
            RETURNING bits
            """;
        command.Parameters.AddWithValue("$conversation", conversationId);
        command.Parameters.AddWithValue("$bits", (long)add);
        return (StepTaint)Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The conversation's persisted session taint; <see cref="StepTaint.None"/> for a conversation never seen.</summary>
    public StepTaint SessionTaint(string conversationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT bits FROM chat_session_taint WHERE conversation_id = $conversation";
        command.Parameters.AddWithValue("$conversation", conversationId);
        return command.ExecuteScalar() is { } bits ? (StepTaint)Convert.ToInt64(bits, System.Globalization.CultureInfo.InvariantCulture) : StepTaint.None;
    }

    public ChatProposal? GetProposal(string proposalId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = ProposalSelect + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", proposalId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadProposal(reader) : null;
    }

    public IReadOnlyList<ChatProposal> ListProposals(string conversationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = ProposalSelect + " WHERE conversation_id = $conversation ORDER BY created_at ASC, id ASC";
        command.Parameters.AddWithValue("$conversation", conversationId);
        using var reader = command.ExecuteReader();
        var proposals = new List<ChatProposal>();
        while (reader.Read())
        {
            proposals.Add(ReadProposal(reader));
        }

        return proposals;
    }

    /// <summary>How many proposals, across every conversation, are in <paramref name="status"/> (see <see cref="ProposalStatus"/>). Counts only.</summary>
    public int CountProposals(string status)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM chat_proposals WHERE status = $status";
        command.Parameters.AddWithValue("$status", status);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Claims a proposal for confirmation: true only for the single caller that moves it from awaiting_owner_confirmation to
    /// confirming, so a double click or two clients can never create two missions.
    /// </summary>
    public bool TryBeginConfirmation(string proposalId) =>
        Transition(proposalId, ProposalStatus.AwaitingOwnerConfirmation, ProposalStatus.Confirming, missionId: null, confirmedAt: null);

    /// <summary>Gives the claim back after a failed attempt, so the owner can confirm again.</summary>
    public void ReleaseConfirmation(string proposalId) =>
        _ = Transition(proposalId, ProposalStatus.Confirming, ProposalStatus.AwaitingOwnerConfirmation, missionId: null, confirmedAt: null);

    public void CompleteConfirmation(string proposalId, string missionId, string confirmedAt) =>
        _ = Transition(proposalId, ProposalStatus.Confirming, ProposalStatus.Confirmed, missionId, confirmedAt);

    private bool Transition(string proposalId, string from, string to, string? missionId, string? confirmedAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE chat_proposals SET status = $to, mission_id = COALESCE($mission, mission_id), confirmed_at = COALESCE($confirmed, confirmed_at)
            WHERE id = $id AND status = $from
            """;
        command.Parameters.AddWithValue("$id", proposalId);
        command.Parameters.AddWithValue("$from", from);
        command.Parameters.AddWithValue("$to", to);
        command.Parameters.AddWithValue("$mission", (object?)missionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$confirmed", (object?)confirmedAt ?? DBNull.Value);
        return command.ExecuteNonQuery() == 1;
    }

    private static ChatProposal ReadProposal(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        JsonSerializer.Deserialize<string[]>(reader.GetString(3)) ?? [],
        reader.GetString(4),
        NullableString(reader, 5),
        reader.GetString(6),
        NullableString(reader, 7),
        NullableString(reader, 8),
        NullableString(reader, 9));

    private static string? NullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS chat_turns (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                conversation_id TEXT NOT NULL,
                role TEXT NOT NULL,
                text TEXT NOT NULL,
                intent TEXT,
                mission_id TEXT,
                job_id TEXT,
                proposal_id TEXT,
                at TEXT NOT NULL,
                origin_type TEXT,
                origin_channel TEXT,
                identity_in_prompt TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_chat_turns_conversation ON chat_turns (conversation_id, id);
            CREATE TABLE IF NOT EXISTS chat_proposals (
                id TEXT PRIMARY KEY,
                conversation_id TEXT NOT NULL,
                summary TEXT NOT NULL,
                steps_json TEXT NOT NULL,
                status TEXT NOT NULL,
                mission_id TEXT,
                created_at TEXT NOT NULL,
                confirmed_at TEXT,
                repository_id TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_chat_proposals_conversation ON chat_proposals (conversation_id);
            CREATE TABLE IF NOT EXISTS chat_untrusted (conversation_id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS chat_session_taint (conversation_id TEXT PRIMARY KEY, bits INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();

        // Databases created before a column existed: add it (older rows keep NULL). Additive and idempotent.
        EnsureColumn(connection, "chat_proposals", "repository_id");
        EnsureColumn(connection, "chat_proposals", "delegation"); // TASK046C: NULL = a plan proposal (mission), not a delegation
        EnsureColumn(connection, "chat_turns", "origin_type"); // TASK-043b: NULL = written before the origin was recorded = not the owner's
        EnsureColumn(connection, "chat_turns", "origin_channel");
        EnsureColumn(connection, "chat_turns", "identity_in_prompt"); // IDENT1C: '1' = answered with the identity block in the prompt; NULL = written before the column = no prompt held an identity block
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Table and column names go through SqlSchemaNames.Identifier (plain ASCII identifier or ArgumentException); callers pass code constants; no value is built into the SQL.")]
    private static void EnsureColumn(SqliteConnection connection, string table, string column)
    {
        SqlSchemaNames.Identifier(table);
        SqlSchemaNames.Identifier(column);
        using var exists = connection.CreateCommand();
        exists.CommandText = $"SELECT 1 FROM pragma_table_info('{table}') WHERE name = '{column}'";
        if (exists.ExecuteScalar() is null)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} TEXT";
            alter.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
