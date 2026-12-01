using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.SelfImprovement;

/// <summary>Persistence of experiments (TASK-017). Every state change is a compare-and-set.</summary>
public interface IExperimentStore
{
    /// <summary>Inserts a new <c>Sandbox</c> experiment; false when one already exists for the same coding task.</summary>
    bool TryInsert(ExperimentRecord experiment);

    ExperimentRecord? Get(string id);

    /// <summary>The newest experiments first (by creation time).</summary>
    IReadOnlyList<ExperimentRecord> List(int limit);

    /// <summary>
    /// Moves <paramref name="id"/> from <paramref name="from"/> to <paramref name="to"/> in one transaction, only if it is still in
    /// <paramref name="from"/> and the move is allowed by <see cref="ExperimentTransitions"/>. The measurement and the verdict are
    /// written once, by <c>Sandbox -&gt; Measured</c> (both required there), and are refused on every other move. The
    /// measurement time is taken from the store clock; the identity, commits and creation time are never touched.
    /// <para>
    /// <paramref name="promotion"/> (TASK-018) is written by the same statement, only by <c>Measured -&gt; Promoted</c> and
    /// <c>Promoted -&gt; RolledBack</c>, and only while a pending approval with the SAME <see cref="ExperimentPromotion.ApprovalId"/>
    /// is recorded: the move happens at most once per approval.
    /// </para>
    /// </summary>
    bool TryTransition(
        string id, ExperimentStatus from, ExperimentStatus to, ExperimentMeasurementPair? measurement = null, ExperimentVerdict? verdict = null,
        ExperimentPromotion? promotion = null);

    /// <summary>
    /// Compare-and-set of the promotion bookkeeping: replaces it by <paramref name="next"/> only if the experiment is still in
    /// <paramref name="status"/> and its stored state and approval id are those of <paramref name="expected"/>.
    /// </summary>
    bool TryUpdatePromotion(string id, ExperimentStatus status, ExperimentPromotion expected, ExperimentPromotion next);

    /// <summary>The experiments with an approval waiting (or claimed and not yet settled), oldest first.</summary>
    IReadOnlyList<ExperimentRecord> ListPendingPromotions();

    /// <summary>Marks a <c>Sandbox</c> experiment as being measured (the durable single-flight marker); false when it already is or is not in <c>Sandbox</c>.</summary>
    bool TryBeginMeasure(string id);

    /// <summary>Ends a measurement that did not produce a result: replaces the marker with <paramref name="errorCode"/>.</summary>
    bool TryEndMeasure(string id, string errorCode);

    /// <summary>Startup: every measurement that was running when the host stopped is marked <see cref="ExperimentErrors.Interrupted"/>. Returns how many.</summary>
    int InterruptMeasuring();
}

/// <summary>
/// SQLite implementation: table <c>experiments</c> in <c>assistant.db</c>, same connection and migration pattern as the failure
/// memory. <c>coding_task_id</c> is unique; <c>measurement_json</c> and <c>verdict_json</c> are written only by the
/// <c>Sandbox -&gt; Measured</c> move (the statement requires them to be still empty) and never contain an output text.
/// </summary>
public sealed class SqliteExperimentStore : IExperimentStore
{
    public const int MaxLimit = 200;

    private readonly string _connectionString;
    private readonly TimeProvider _time;

    public SqliteExperimentStore(AssistantDataPaths paths, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _time = timeProvider ?? TimeProvider.System;
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS experiments (
                id TEXT PRIMARY KEY,
                coding_task_id TEXT NOT NULL UNIQUE,
                repository_id TEXT NOT NULL,
                base_commit TEXT NOT NULL,
                candidate_commit TEXT NOT NULL,
                status TEXT NOT NULL,
                created_at TEXT NOT NULL,
                measured_at TEXT NULL,
                measurement_json TEXT NULL,
                verdict_json TEXT NULL,
                error_code TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_experiments_created_at ON experiments(created_at);
            """;
        command.ExecuteNonQuery();

        // TASK-018: the promotion and rollback bookkeeping (a table created by TASK-017 does not have these columns yet).
        EnsureColumn(connection, "promotion_state", "TEXT NOT NULL DEFAULT 'none'");
        EnsureColumn(connection, "promotion_approval_id", "TEXT NULL");
        EnsureColumn(connection, "target_branch", "TEXT NULL");
        EnsureColumn(connection, "promotion_target_sha", "TEXT NULL");
        EnsureColumn(connection, "promotion_tree_id", "TEXT NULL");
        EnsureColumn(connection, "promoted_commit", "TEXT NULL");
        EnsureColumn(connection, "rollback_commit", "TEXT NULL");
        EnsureColumn(connection, "promotion_error_code", "TEXT NULL");
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Column name and definition go through SqlSchemaNames (fixed shapes or ArgumentException); the table is a code constant; no value is built into the SQL.")]
    private static void EnsureColumn(SqliteConnection connection, string column, string definition)
    {
        SqlSchemaNames.Identifier(column);
        SqlSchemaNames.ColumnDefinition(definition);
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('experiments') WHERE name = $column;";
            check.Parameters.AddWithValue("$column", column);
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE experiments ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    public bool TryInsert(ExperimentRecord experiment)
    {
        ArgumentNullException.ThrowIfNull(experiment);
        if (experiment.Status != ExperimentStatus.Sandbox || experiment.Measurement is not null || experiment.Verdict is not null)
        {
            throw new ArgumentException("A new experiment starts in Sandbox with no measurement.", nameof(experiment));
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO experiments (id, coding_task_id, repository_id, base_commit, candidate_commit, status, created_at)
            VALUES ($id, $task, $repository, $base, $candidate, $status, $createdAt)
            ON CONFLICT DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", experiment.Id);
        command.Parameters.AddWithValue("$task", experiment.CodingTaskId);
        command.Parameters.AddWithValue("$repository", experiment.RepositoryId);
        command.Parameters.AddWithValue("$base", experiment.BaseCommit);
        command.Parameters.AddWithValue("$candidate", experiment.CandidateCommit);
        command.Parameters.AddWithValue("$status", ExperimentStatuses.ToWire(experiment.Status));
        command.Parameters.AddWithValue("$createdAt", FormatTime(experiment.CreatedAt));
        var inserted = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return inserted;
    }

    public ExperimentRecord? Get(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM experiments WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return ReadAll(command).FirstOrDefault();
    }

    public IReadOnlyList<ExperimentRecord> List(int limit)
    {
        if (limit is < 1 or > MaxLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), $"The limit must be between 1 and {MaxLimit}.");
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM experiments ORDER BY created_at DESC, rowid DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        return ReadAll(command);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The SQL text is one of two fixed statements chosen by code (writesMeasurement); every value is a bound parameter.")]
    public bool TryTransition(
        string id, ExperimentStatus from, ExperimentStatus to, ExperimentMeasurementPair? measurement = null, ExperimentVerdict? verdict = null,
        ExperimentPromotion? promotion = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!ExperimentTransitions.IsAllowed(from, to))
        {
            return false;
        }

        var writesMeasurement = from == ExperimentStatus.Sandbox && to == ExperimentStatus.Measured;
        if (writesMeasurement != (measurement is not null) || writesMeasurement != (verdict is not null))
        {
            throw new ArgumentException("The measurement and the verdict are written by Sandbox -> Measured, and only by it.");
        }

        var writesPromotion = promotion is not null;
        if (writesPromotion && (to is not (ExperimentStatus.Promoted or ExperimentStatus.RolledBack) || promotion!.ApprovalId is null))
        {
            throw new ArgumentException("The promotion state is written by Measured -> Promoted and Promoted -> RolledBack, for an approval.");
        }

        // The two moves that change the target branch are only ever made for an approval: the generic status update is not a way round it.
        if (!writesPromotion && to is ExperimentStatus.Promoted or ExperimentStatus.RolledBack)
        {
            throw new ArgumentException("Measured -> Promoted and Promoted -> RolledBack need the promotion record of their approval.");
        }

        using var connection = Open();
        // BEGIN IMMEDIATE: the compare-and-set is one atomic unit even across processes.
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = writesMeasurement
            ? """
              UPDATE experiments
              SET status = $to, measured_at = $now, measurement_json = $measurement, verdict_json = $verdict, error_code = NULL
              WHERE id = $id AND status = $from AND measurement_json IS NULL AND verdict_json IS NULL;
              """
            : writesPromotion
                ? $"""
                  UPDATE experiments
                  SET status = $to, {PromotionAssignments}
                  WHERE id = $id AND status = $from AND promotion_approval_id = $approval AND promotion_state IN ($pending, $rollbackPending);
                  """
                : "UPDATE experiments SET status = $to WHERE id = $id AND status = $from;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$from", ExperimentStatuses.ToWire(from));
        command.Parameters.AddWithValue("$to", ExperimentStatuses.ToWire(to));
        if (writesMeasurement)
        {
            command.Parameters.AddWithValue("$now", FormatTime(_time.GetUtcNow()));
            command.Parameters.AddWithValue("$measurement", JsonSerializer.Serialize(measurement, RyzhukJson.Options));
            command.Parameters.AddWithValue("$verdict", JsonSerializer.Serialize(verdict, RyzhukJson.Options));
        }

        if (writesPromotion)
        {
            AddPromotionParameters(command, promotion!);
            command.Parameters.AddWithValue("$approval", promotion!.ApprovalId);
            command.Parameters.AddWithValue("$pending", ExperimentPromotionStates.PendingApproval);
            command.Parameters.AddWithValue("$rollbackPending", ExperimentPromotionStates.RollbackPendingApproval);
        }

        var changed = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return changed;
    }

    public bool TryUpdatePromotion(string id, ExperimentStatus status, ExperimentPromotion expected, ExperimentPromotion next)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(next);
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE experiments
            SET {PromotionAssignments}
            WHERE id = $id AND status = $status AND promotion_state = $expectedState AND promotion_approval_id IS $expectedApproval;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$status", ExperimentStatuses.ToWire(status));
        command.Parameters.AddWithValue("$expectedState", expected.State);
        command.Parameters.AddWithValue("$expectedApproval", (object?)expected.ApprovalId ?? DBNull.Value);
        AddPromotionParameters(command, next);
        var changed = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return changed;
    }

    public IReadOnlyList<ExperimentRecord> ListPendingPromotions()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM experiments WHERE promotion_state IN ($pending, $rollbackPending) ORDER BY created_at, rowid;";
        command.Parameters.AddWithValue("$pending", ExperimentPromotionStates.PendingApproval);
        command.Parameters.AddWithValue("$rollbackPending", ExperimentPromotionStates.RollbackPendingApproval);
        return ReadAll(command);
    }

    private const string PromotionAssignments = """
        promotion_state = $promotionState, promotion_approval_id = $promotionApproval, target_branch = $promotionTarget,
        promotion_target_sha = $promotionTargetSha, promotion_tree_id = $promotionTree, promoted_commit = $promotedCommit,
        rollback_commit = $rollbackCommit, promotion_error_code = $promotionError
        """;

    private static void AddPromotionParameters(SqliteCommand command, ExperimentPromotion promotion)
    {
        command.Parameters.AddWithValue("$promotionState", promotion.State);
        command.Parameters.AddWithValue("$promotionApproval", (object?)promotion.ApprovalId ?? DBNull.Value);
        command.Parameters.AddWithValue("$promotionTarget", (object?)promotion.Target ?? DBNull.Value);
        command.Parameters.AddWithValue("$promotionTargetSha", (object?)promotion.TargetSha ?? DBNull.Value);
        command.Parameters.AddWithValue("$promotionTree", (object?)promotion.TreeId ?? DBNull.Value);
        command.Parameters.AddWithValue("$promotedCommit", (object?)promotion.PromotedCommit ?? DBNull.Value);
        command.Parameters.AddWithValue("$rollbackCommit", (object?)promotion.RollbackCommit ?? DBNull.Value);
        command.Parameters.AddWithValue("$promotionError", (object?)promotion.ErrorCode ?? DBNull.Value);
    }

    public bool TryBeginMeasure(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE experiments SET error_code = $measuring
            WHERE id = $id AND status = $sandbox AND (error_code IS NULL OR error_code <> $measuring);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$sandbox", ExperimentStatuses.ToWire(ExperimentStatus.Sandbox));
        command.Parameters.AddWithValue("$measuring", ExperimentErrors.Measuring);
        var changed = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return changed;
    }

    public bool TryEndMeasure(string id, string errorCode)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrEmpty(errorCode);
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE experiments SET error_code = $code WHERE id = $id AND status = $sandbox AND error_code = $measuring;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$code", errorCode);
        command.Parameters.AddWithValue("$sandbox", ExperimentStatuses.ToWire(ExperimentStatus.Sandbox));
        command.Parameters.AddWithValue("$measuring", ExperimentErrors.Measuring);
        var changed = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return changed;
    }

    public int InterruptMeasuring()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE experiments SET error_code = $interrupted WHERE error_code = $measuring;";
        command.Parameters.AddWithValue("$interrupted", ExperimentErrors.Interrupted);
        command.Parameters.AddWithValue("$measuring", ExperimentErrors.Measuring);
        var changed = command.ExecuteNonQuery();
        transaction.Commit();
        return changed;
    }

    private static string FormatTime(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static List<ExperimentRecord> ReadAll(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var results = new List<ExperimentRecord>();
        while (reader.Read())
        {
            string? Nullable(string column)
            {
                var ordinal = reader.GetOrdinal(column);
                return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
            }

            string Text(string column) => Nullable(column) ?? throw new InvalidDataException($"The experiment column {column} is empty.");

            if (!ExperimentStatuses.TryParse(Text("status"), out var status))
            {
                throw new InvalidDataException("The experiment has an unknown status.");
            }

            var measurement = Nullable("measurement_json");
            var verdict = Nullable("verdict_json");
            var measuredAt = Nullable("measured_at");
            results.Add(new ExperimentRecord(
                Text("id"),
                Text("coding_task_id"),
                Text("repository_id"),
                Text("base_commit"),
                Text("candidate_commit"),
                status,
                ParseTime(Text("created_at")),
                measuredAt is null ? null : ParseTime(measuredAt),
                measurement is null ? null : JsonSerializer.Deserialize<ExperimentMeasurementPair>(measurement, RyzhukJson.Options),
                verdict is null ? null : JsonSerializer.Deserialize<ExperimentVerdict>(verdict, RyzhukJson.Options),
                Nullable("error_code"))
            {
                Promotion = new ExperimentPromotion(
                    Nullable("promotion_state") ?? ExperimentPromotionStates.None,
                    Nullable("promotion_approval_id"),
                    Nullable("target_branch"),
                    Nullable("promotion_target_sha"),
                    Nullable("promotion_tree_id"),
                    Nullable("promoted_commit"),
                    Nullable("rollback_commit"),
                    Nullable("promotion_error_code")),
            });
        }

        return results;
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
