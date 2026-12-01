using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>
/// Durable state of coordinator runs, nodes and slot leases (COORD1) in the shared <c>assistant.db</c>: one connection per call
/// (<see cref="SqliteConnectionFactory"/>, WAL), parameterised statements only. A goal has at most one non-terminal run (partial
/// unique index); state changes are compare-and-set updates.
/// </summary>
public sealed class CoordinatorStore
{
    private const string SelectRun = "SELECT id, goal_id, state, classification, plan_version, spent_cents, reserved_cents, created_at FROM coord_run";
    private const string SelectNode = "SELECT id, run_id, activity_id, kind, depends_on_json, area, risk, state, attempt, fix_round, idem_key FROM coord_node";
    private const int SqliteConstraint = 19;
    private static readonly string[] Classifications = ["public", "internal", "confidential"];

    private readonly string _connectionString;

    public CoordinatorStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    /// <summary>
    /// Creates a <c>proposed</c> run with its nodes in plan order, in one immediate transaction. Null when the goal already has a
    /// non-terminal run (the unique index rejects the insert; nothing is written). Throws <see cref="ArgumentException"/> for an
    /// invalid plan (duplicate activity, unknown dependency, unknown kind/risk/classification) before anything is written.
    /// </summary>
    public CoordinatorRun? CreateRun(string goalId, string classification, IReadOnlyList<CoordinatorNodeInput> nodes, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(goalId);
        ArgumentNullException.ThrowIfNull(nodes);
        if (!Classifications.Contains(classification))
        {
            throw new ArgumentException("Unknown classification.", nameof(classification));
        }

        var runId = CoordinatorIds.NewRunId();
        var rows = BuildNodeRows(runId, nodes);

        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var insertRun = connection.CreateCommand())
        {
            insertRun.Transaction = transaction;
            insertRun.CommandText = """
                INSERT INTO coord_run (id, goal_id, state, classification, plan_version, spent_cents, reserved_cents, created_at)
                VALUES ($id, $goal, $state, $classification, 1, 0, 0, $created)
                """;
            insertRun.Parameters.AddWithValue("$id", runId);
            insertRun.Parameters.AddWithValue("$goal", goalId);
            insertRun.Parameters.AddWithValue("$state", RunStates.Proposed);
            insertRun.Parameters.AddWithValue("$classification", classification);
            insertRun.Parameters.AddWithValue("$created", Format(now));
            try
            {
                insertRun.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteConstraint)
            {
                // The live-goal unique index rejected the run: nothing was written.
                transaction.Rollback();
                return null;
            }
        }

        foreach (var row in rows)
        {
            using var insertNode = connection.CreateCommand();
            insertNode.Transaction = transaction;
            insertNode.CommandText = """
                INSERT INTO coord_node (id, run_id, activity_id, kind, depends_on_json, area, risk, state, attempt, fix_round)
                VALUES ($id, $run, $activity, $kind, $depends, $area, $risk, $state, 0, 0)
                """;
            insertNode.Parameters.AddWithValue("$id", row.Id);
            insertNode.Parameters.AddWithValue("$run", runId);
            insertNode.Parameters.AddWithValue("$activity", row.Input.ActivityId);
            insertNode.Parameters.AddWithValue("$kind", row.Input.Kind);
            insertNode.Parameters.AddWithValue("$depends", JsonSerializer.Serialize(row.DependsOn));
            insertNode.Parameters.AddWithValue("$area", row.Input.Area);
            insertNode.Parameters.AddWithValue("$risk", row.Input.Risk);
            insertNode.Parameters.AddWithValue("$state", NodeStates.Proposed);
            insertNode.ExecuteNonQuery();
        }

        transaction.Commit();
        return new CoordinatorRun(runId, goalId, RunStates.Proposed, classification, 1, 0, 0, now);
    }

    public CoordinatorRun? GetRun(string runId)
    {
        if (!CoordinatorIds.IsRunId(runId))
        {
            return null;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRun + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", runId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRun(reader) : null;
    }

    /// <summary>Runs newest first; <paramref name="state"/> null lists every state; a non-positive limit lists none.</summary>
    public IReadOnlyList<CoordinatorRun> ListRuns(string? state, int limit)
    {
        var runs = new List<CoordinatorRun>();
        if (limit <= 0)
        {
            return runs;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRun + " WHERE ($state IS NULL OR state = $state) ORDER BY created_at DESC, rowid DESC LIMIT $limit";
        command.Parameters.AddWithValue("$state", (object?)state ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    /// <summary>
    /// Runs of <paramref name="state"/> newest first that come after the run <paramref name="afterRunId"/> in that order (strictly older by created_at, then rowid):
    /// the loop's cursor. A null, unknown or malformed cursor id lists nothing (the caller wraps around to <see cref="ListRuns"/>); a non-positive limit lists none.
    /// </summary>
    public IReadOnlyList<CoordinatorRun> ListRunsAfter(string state, string afterRunId, int limit)
    {
        var runs = new List<CoordinatorRun>();
        if (limit <= 0 || !CoordinatorIds.IsRunId(afterRunId))
        {
            return runs;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRun + " WHERE state = $state AND (created_at, rowid) < (SELECT created_at, rowid FROM coord_run WHERE id = $after) ORDER BY created_at DESC, rowid DESC LIMIT $limit";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$after", afterRunId);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    /// <summary>Nodes of a run in plan (insertion) order.</summary>
    public IReadOnlyList<CoordinatorNode> Nodes(string runId)
    {
        var nodes = new List<CoordinatorNode>();
        if (!CoordinatorIds.IsRunId(runId))
        {
            return nodes;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectNode + " WHERE run_id = $run ORDER BY rowid";
        command.Parameters.AddWithValue("$run", runId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            nodes.Add(ReadNode(reader));
        }

        return nodes;
    }

    public CoordinatorNode? GetNode(string nodeId)
    {
        if (!CoordinatorIds.IsNodeId(nodeId))
        {
            return null;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectNode + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", nodeId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadNode(reader) : null;
    }

    /// <summary>Compare-and-set: true only when the run was in <paramref name="expected"/>; unknown ids or states never match.</summary>
    public bool TrySetRunState(string runId, string expected, string next)
    {
        if (!CoordinatorIds.IsRunId(runId) || !RunStates.All.Contains(expected) || !RunStates.All.Contains(next))
        {
            return false;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coord_run SET state = $next WHERE id = $id AND state = $expected";
        command.Parameters.AddWithValue("$id", runId);
        command.Parameters.AddWithValue("$expected", expected);
        command.Parameters.AddWithValue("$next", next);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Compare-and-set on the node state; a non-null <paramref name="idemKey"/> is stored, the attempt grows only when asked.</summary>
    public bool TrySetNodeState(string nodeId, string expected, string next, string? idemKey = null, bool incrementAttempt = false)
    {
        if (!CoordinatorIds.IsNodeId(nodeId) || !NodeStates.All.Contains(expected) || !NodeStates.All.Contains(next))
        {
            return false;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE coord_node SET state = $next, idem_key = COALESCE($idem, idem_key), attempt = attempt + $increment
            WHERE id = $id AND state = $expected
            """;
        command.Parameters.AddWithValue("$id", nodeId);
        command.Parameters.AddWithValue("$expected", expected);
        command.Parameters.AddWithValue("$next", next);
        command.Parameters.AddWithValue("$idem", (object?)idemKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$increment", incrementAttempt ? 1 : 0);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>
    /// COORD8: compare-and-set on the node state inside the caller's transaction (see <see cref="CoordinatorJournal.AppendIf"/>); a verdict that
    /// sends the node to another fix round also grows <c>fix_round</c> in the same statement.
    /// </summary>
    internal static bool SetNodeState(SqliteConnection connection, SqliteTransaction transaction, string nodeId, string expected, string next, bool incrementFixRound)
    {
        if (!CoordinatorIds.IsNodeId(nodeId) || !NodeStates.All.Contains(expected) || !NodeStates.All.Contains(next))
        {
            return false;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE coord_node SET state = $next, fix_round = fix_round + $increment WHERE id = $id AND state = $expected";
        command.Parameters.AddWithValue("$id", nodeId);
        command.Parameters.AddWithValue("$expected", expected);
        command.Parameters.AddWithValue("$next", next);
        command.Parameters.AddWithValue("$increment", incrementFixRound ? 1 : 0);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Claims the lease of a node; an existing row is replaced only when its lease has expired at <paramref name="now"/>.</summary>
    public bool TryClaimSlot(string nodeId, string executor, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        if (!CoordinatorIds.IsNodeId(nodeId) || string.IsNullOrEmpty(executor))
        {
            return false;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO coord_slot (node_id, executor, ram_mb, reserved_cents, expires_at)
            VALUES ($node, $executor, 0, 0, $expires)
            ON CONFLICT (node_id) DO UPDATE SET executor = excluded.executor, expires_at = excluded.expires_at
            WHERE coord_slot.expires_at <= $now
            """;
        command.Parameters.AddWithValue("$node", nodeId);
        command.Parameters.AddWithValue("$executor", executor);
        command.Parameters.AddWithValue("$expires", Format(expiresAt));
        command.Parameters.AddWithValue("$now", Format(now));
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>
    /// COORD11B: every slot that still holds an open reservation (reserved cents above zero) with the state of its run; the settled marker and a zero claim are not listed.
    /// The cents and the lease text are the snapshot a compare-and-close must find unchanged.
    /// </summary>
    public IReadOnlyList<OpenReservation> OpenReservations()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT n.run_id, s.node_id, r.state, s.reserved_cents, s.expires_at FROM coord_slot s
            JOIN coord_node n ON n.id = s.node_id JOIN coord_run r ON r.id = n.run_id
            WHERE s.reserved_cents > 0 ORDER BY s.node_id
            """;
        using var reader = command.ExecuteReader();
        var rows = new List<OpenReservation>();
        while (reader.Read())
        {
            rows.Add(new OpenReservation(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetString(4)));
        }

        return rows;
    }

    public void ReleaseSlot(string nodeId)
    {
        if (!CoordinatorIds.IsNodeId(nodeId))
        {
            return;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM coord_slot WHERE node_id = $node";
        command.Parameters.AddWithValue("$node", nodeId);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Gives the slot back only while it is still the row of the claim that took it (same lease text): a step that outlived its lease must not delete the row of a newer claim.
    /// </summary>
    public void ReleaseSlot(string nodeId, DateTimeOffset claimedUntil)
    {
        if (!CoordinatorIds.IsNodeId(nodeId))
        {
            return;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM coord_slot WHERE node_id = $node AND expires_at = $expires";
        command.Parameters.AddWithValue("$node", nodeId);
        command.Parameters.AddWithValue("$expires", Format(claimedUntil));
        command.ExecuteNonQuery();
    }

    private static List<NodeRow> BuildNodeRows(string runId, IReadOnlyList<CoordinatorNodeInput> nodes)
    {
        var activityIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in nodes)
        {
            if (input is null || string.IsNullOrEmpty(input.ActivityId) || !activityIds.Add(input.ActivityId))
            {
                throw new ArgumentException("Plan nodes need a unique, non-empty activity id.", nameof(nodes));
            }

            if (!NodeKinds.All.Contains(input.Kind) || !NodeRisks.All.Contains(input.Risk))
            {
                throw new ArgumentException("Unknown node kind or risk.", nameof(nodes));
            }
        }

        var rows = new List<NodeRow>(nodes.Count);
        foreach (var input in nodes)
        {
            var depends = new List<string>();
            foreach (var dependency in input.DependsOnActivityIds ?? [])
            {
                if (!activityIds.Contains(dependency) || dependency == input.ActivityId)
                {
                    throw new ArgumentException("A dependency must name another node of the plan.", nameof(nodes));
                }

                depends.Add(CoordinatorIds.NodeId(runId, dependency));
            }

            rows.Add(new NodeRow(CoordinatorIds.NodeId(runId, input.ActivityId), input, depends));
        }

        return rows;
    }

    private static CoordinatorRun ReadRun(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetInt32(4),
        reader.GetInt64(5),
        reader.GetInt64(6),
        DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));

    private static CoordinatorNode ReadNode(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        JsonSerializer.Deserialize<List<string>>(reader.GetString(4)) ?? [],
        reader.GetString(5),
        reader.GetString(6),
        reader.GetString(7),
        reader.GetInt32(8),
        reader.GetInt32(9),
        reader.IsDBNull(10) ? null : reader.GetString(10));

    // Fixed-width UTC text so lease expiry compares correctly as a string.
    private static string Format(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        // The literal state list of the partial index must equal the terminal RunStates (pinned by a test).
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS coord_run (
                id TEXT PRIMARY KEY,
                goal_id TEXT NOT NULL,
                state TEXT NOT NULL,
                classification TEXT NOT NULL,
                plan_version INTEGER NOT NULL,
                spent_cents INTEGER NOT NULL,
                reserved_cents INTEGER NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS coord_run_live_goal ON coord_run (goal_id)
                WHERE state NOT IN ('completed','cancelled','failed');
            CREATE TABLE IF NOT EXISTS coord_node (
                id TEXT PRIMARY KEY,
                run_id TEXT NOT NULL REFERENCES coord_run (id) ON DELETE CASCADE,
                activity_id TEXT NOT NULL,
                kind TEXT NOT NULL,
                depends_on_json TEXT NOT NULL,
                area TEXT NOT NULL,
                risk TEXT NOT NULL,
                state TEXT NOT NULL,
                attempt INTEGER NOT NULL,
                fix_round INTEGER NOT NULL,
                brief_sha256 TEXT,
                author_executor TEXT,
                author_family TEXT,
                limits_json TEXT,
                idem_key TEXT,
                lease_until TEXT,
                heartbeat_at TEXT,
                UNIQUE (run_id, activity_id)
            );
            CREATE TABLE IF NOT EXISTS coord_slot (
                node_id TEXT PRIMARY KEY,
                executor TEXT NOT NULL,
                ram_mb INTEGER NOT NULL,
                reserved_cents INTEGER NOT NULL,
                expires_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);

    private sealed record NodeRow(string Id, CoordinatorNodeInput Input, List<string> DependsOn);
}
