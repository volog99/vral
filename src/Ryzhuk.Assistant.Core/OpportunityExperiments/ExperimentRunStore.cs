using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

public static class RunStates
{
    public const string Running = "running";
    public const string Paused = "paused";
    public const string Finished = "finished";
}

public static class StepStates
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string WaitingApproval = "waiting_approval";
    public const string WaitingOwner = "waiting_owner";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string TimedOut = "timed_out";

    /// <summary>A side-effect step whose outcome is not known (crash, timeout or failure after the key was reserved): a human decides, nothing repeats.</summary>
    public const string Unknown = "unknown";
}

public static class IdempotencyStates
{
    public const string Reserved = "reserved";
    public const string Completed = "completed";
    public const string Unknown = "unknown";
}

public sealed record ExperimentRun(string ExperimentId, string State, string? PauseReason, DateTimeOffset HeartbeatAt, DateTimeOffset UpdatedAt);

public sealed record StepRun(string ExperimentId, int StepIndex, string State, int Attempts, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, string? OutcomeCode, string? IdempotencyKey, string? ApprovalId = null);

public sealed record IdempotencyRecord(string Key, string ExperimentId, int StepIndex, string State, string? OutcomeCode);

/// <summary>
/// Durable run state of an experiment (TASK-047a4), in the shared <c>assistant.db</c> like the mission store: one row per run (state, heartbeat), one per step
/// (checkpointed at every transition, so a restart resumes from the last checkpoint), one per side-effect idempotency key (reserved BEFORE the action runs,
/// so a retry or a restart can never repeat it) and a counter of identical calls (the loop detector). All writes are single statements or one transaction;
/// reserving a key is an <c>INSERT OR IGNORE</c> on the primary key, so exactly one caller wins.
/// </summary>
public sealed class ExperimentRunStore
{
    private readonly string _connectionString;

    public ExperimentRunStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    /// <summary>Hash of experiment + step + action + arguments: the same logical side effect always gets the same key.</summary>
    public static string IdempotencyKey(string experimentId, int stepIndex, string actionKind, double amountEur, string description) =>
        Hash(string.Join('\u001f', experimentId, stepIndex.ToString(CultureInfo.InvariantCulture), actionKind, amountEur.ToString("R", CultureInfo.InvariantCulture), Hash(description)));

    public static string CallHash(string executorKind, string actionKind, string description) => Hash(string.Join('\u001f', executorKind, actionKind, description));

    /// <summary>Creates the run as running, or moves a paused one back to running. False when it is already running or finished.</summary>
    public bool StartOrResume(string experimentId, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO experiment_runs (experiment_id, state, pause_reason, heartbeat_at, updated_at) VALUES ($id, 'running', NULL, $at, $at)
            ON CONFLICT(experiment_id) DO UPDATE SET state = 'running', pause_reason = NULL, heartbeat_at = $at, updated_at = $at WHERE state = 'paused'
            """;
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$at", Format(now));
        return command.ExecuteNonQuery() == 1;
    }

    public ExperimentRun? GetRun(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT experiment_id, state, pause_reason, heartbeat_at, updated_at FROM experiment_runs WHERE experiment_id = $id";
        command.Parameters.AddWithValue("$id", experimentId);
        return ReadRuns(command).FirstOrDefault();
    }

    public IReadOnlyList<ExperimentRun> ListRuns(string state)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT experiment_id, state, pause_reason, heartbeat_at, updated_at FROM experiment_runs WHERE state = $state ORDER BY experiment_id";
        command.Parameters.AddWithValue("$state", state);
        return ReadRuns(command);
    }

    /// <summary>Moves a RUNNING run to <paramref name="state"/> (paused with a closed-set reason, or finished). False when it was not running.</summary>
    public bool Transition(string experimentId, string state, string? reason, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE experiment_runs SET state = $state, pause_reason = $reason, updated_at = $at WHERE experiment_id = $id AND state = 'running'";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", Format(now));
        command.Parameters.AddWithValue("$id", experimentId);
        return command.ExecuteNonQuery() == 1;
    }

    public void Heartbeat(string experimentId, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE experiment_runs SET heartbeat_at = $at WHERE experiment_id = $id AND state = 'running'";
        command.Parameters.AddWithValue("$at", Format(now));
        command.Parameters.AddWithValue("$id", experimentId);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<StepRun> ListSteps(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT experiment_id, step_index, state, attempts, started_at, finished_at, outcome_code, idempotency_key, approval_id FROM experiment_step_runs WHERE experiment_id = $id ORDER BY step_index";
        command.Parameters.AddWithValue("$id", experimentId);
        using var reader = command.ExecuteReader();
        var rows = new List<StepRun>();
        while (reader.Read())
        {
            rows.Add(new StepRun(
                reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3), reader.IsDBNull(4) ? null : Parse(reader.GetString(4)),
                reader.IsDBNull(5) ? null : Parse(reader.GetString(5)), reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        return rows;
    }

    /// <summary>The checkpoint: writes the state of one step. <paramref name="startAttempt"/> counts a new attempt and stamps the start.</summary>
    public void SaveStep(string experimentId, int stepIndex, string state, DateTimeOffset now, bool startAttempt = false, string? outcomeCode = null, string? idempotencyKey = null, string? approvalId = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        var finished = state is StepStates.Succeeded or StepStates.Failed or StepStates.TimedOut or StepStates.Unknown;
        command.CommandText = """
            INSERT INTO experiment_step_runs (experiment_id, step_index, state, attempts, started_at, finished_at, outcome_code, idempotency_key, approval_id)
            VALUES ($id, $step, $state, $attempt, $started, $finished, $outcome, $key, $approval)
            ON CONFLICT(experiment_id, step_index) DO UPDATE SET state = $state,
                attempts = attempts + $attempt,
                started_at = CASE WHEN $attempt = 1 THEN $started ELSE started_at END,
                finished_at = $finished,
                outcome_code = $outcome,
                idempotency_key = COALESCE($key, idempotency_key),
                approval_id = $approval
            """;
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$step", stepIndex);
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$attempt", startAttempt ? 1 : 0);
        command.Parameters.AddWithValue("$started", startAttempt ? Format(now) : DBNull.Value);
        command.Parameters.AddWithValue("$finished", finished ? Format(now) : DBNull.Value);
        command.Parameters.AddWithValue("$outcome", (object?)outcomeCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$key", (object?)idempotencyKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$approval", (object?)approvalId ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    /// <summary>Reserves the key before the side effect runs: true for exactly one caller ever (until the owner explicitly releases it).</summary>
    public bool TryReserveKey(string key, string experimentId, int stepIndex, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO experiment_idempotency (key, experiment_id, step_index, state, outcome_code, created_at, updated_at) VALUES ($key, $id, $step, 'reserved', NULL, $at, $at)";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$step", stepIndex);
        command.Parameters.AddWithValue("$at", Format(now));
        return command.ExecuteNonQuery() == 1;
    }

    public IdempotencyRecord? GetKey(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, experiment_id, step_index, state, outcome_code FROM experiment_idempotency WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new IdempotencyRecord(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4)) : null;
    }

    /// <summary>Moves a key out of <c>reserved</c> (completed, or unknown when the outcome cannot be told). False when it was not reserved.</summary>
    public bool SettleKey(string key, string state, string? outcomeCode, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE experiment_idempotency SET state = $state, outcome_code = $outcome, updated_at = $at WHERE key = $key AND state = 'reserved'";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$outcome", (object?)outcomeCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", Format(now));
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>The owner's explicit decision about a key whose outcome was unknown: it did happen (completed). Unconditional on purpose; only called from an owner-only path.</summary>
    public void ForceKeyCompleted(string key, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE experiment_idempotency SET state = 'completed', outcome_code = 'owner_confirmed', updated_at = $at WHERE key = $key";
        command.Parameters.AddWithValue("$at", Format(now));
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
    }

    /// <summary>Drops a key that never reached the side effect (the executor refused before doing anything), so the step may be asked again.</summary>
    public bool ReleaseKey(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM experiment_idempotency WHERE key = $key AND state IN ('reserved', 'unknown')";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Counts one more call with this hash and returns the new count (the loop detector).</summary>
    public int CountCall(string experimentId, string callHash)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO experiment_call_log (experiment_id, call_hash, calls) VALUES ($id, $hash, 1)
            ON CONFLICT(experiment_id, call_hash) DO UPDATE SET calls = calls + 1
            RETURNING calls
            """;
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$hash", callHash);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void ResetCalls(string experimentId, string callHash)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM experiment_call_log WHERE experiment_id = $id AND call_hash = $hash";
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$hash", callHash);
        command.ExecuteNonQuery();
    }

    private static List<ExperimentRun> ReadRuns(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var rows = new List<ExperimentRun>();
        while (reader.Read())
        {
            rows.Add(new ExperimentRun(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), Parse(reader.GetString(3)), Parse(reader.GetString(4))));
        }

        return rows;
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS experiment_runs (
                experiment_id TEXT PRIMARY KEY,
                state TEXT NOT NULL,
                pause_reason TEXT,
                heartbeat_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS experiment_step_runs (
                experiment_id TEXT NOT NULL,
                step_index INTEGER NOT NULL,
                state TEXT NOT NULL,
                attempts INTEGER NOT NULL,
                started_at TEXT,
                finished_at TEXT,
                outcome_code TEXT,
                idempotency_key TEXT,
                PRIMARY KEY (experiment_id, step_index)
            );
            CREATE TABLE IF NOT EXISTS experiment_idempotency (
                key TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                step_index INTEGER NOT NULL,
                state TEXT NOT NULL,
                outcome_code TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS experiment_call_log (
                experiment_id TEXT NOT NULL,
                call_hash TEXT NOT NULL,
                calls INTEGER NOT NULL,
                PRIMARY KEY (experiment_id, call_hash)
            );
            """;
        command.ExecuteNonQuery();

        // Added by FIX-047a2: the executor approval a waiting step is bound to (databases created before it lack the column).
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('experiment_step_runs') WHERE name = 'approval_id'";
        if (Convert.ToInt32(columns.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE experiment_step_runs ADD COLUMN approval_id TEXT";
            alter.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
