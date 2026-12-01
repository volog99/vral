using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>
/// Experiment register (TASK-047a3) in the shared <c>assistant.db</c>: <c>opportunity_experiments</c> (current row), <c>experiment_actions</c> (per-action
/// approvals) and the append-only <c>experiment_events</c> (triggers abort UPDATE/DELETE). Every write is one <c>BEGIN IMMEDIATE</c> transaction
/// (row + event + the caller's <c>beforeCommit</c>, where the service writes its audit record so a failing audit rolls everything back).
/// Budget and one-active-per-opportunity checks run inside the transaction that writes, so concurrent callers cannot overspend or double-open.
/// </summary>
public sealed class OpportunityExperimentStore
{
    /// <summary>Actions ever asked for one experiment (any status, any requester): a plan has at most 20 steps, so this leaves room for the owner's retries and no more.</summary>
    public const int MaxActionsPerExperiment = 100;

    /// <summary>
    /// Actions ever asked for one experiment (any status) by a requester other than the runner (<c>system</c>): the assistant and the owner, commercial
    /// contact requests included. The difference to <see cref="MaxActionsPerExperiment"/> (30) is reserved to the runner: one ask per plan step (at most 20)
    /// plus room for its re-asks after an owner rejection or a revoked rule, so no sequence of assistant or owner requests can stall the plan.
    /// Invariants (tested): commercial cap (60) &lt;= this, and the total minus this &gt;= <see cref="OpportunityExperimentService.MaxSteps"/>.
    /// </summary>
    public const int MaxRequesterActionsPerExperiment = 70;

    private const string SelectExperiments = "SELECT id, goal_id, opportunity_id, hypothesis, metric, target, budget_eur, deadline, stop_json, plan_json, status, spent_eur, actual_value, decision, decision_note, proposed_by, created_at, updated_at, closed_at FROM opportunity_experiments";
    private const string SelectActions = "SELECT id, experiment_id, step_index, action_kind, amount_eur, reason, benefit, status, rule_id, requested_by, decided_by, created_at, updated_at FROM experiment_actions";

    private readonly string _connectionString;

    public OpportunityExperimentStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewId() => "exp-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public static string NewActionId() => "act-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    /// <exception cref="ExperimentException">Another proposed or approved experiment already exists for the opportunity.</exception>
    public OpportunityExperiment Insert(ExperimentInput input, string actor, DateTimeOffset now, Action<OpportunityExperiment>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var active = connection.CreateCommand())
        {
            active.Transaction = transaction;
            active.CommandText = "SELECT COUNT(*) FROM opportunity_experiments WHERE opportunity_id = $opp AND status IN ('proposed', 'approved')";
            active.Parameters.AddWithValue("$opp", input.OpportunityId);
            if (Convert.ToInt32(active.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                throw new ExperimentException(ExperimentCodes.AlreadyActive, "The opportunity already has a proposed or running experiment.");
            }
        }

        var row = new OpportunityExperiment(
            NewId(), input.GoalId, input.OpportunityId, input.Hypothesis, input.Metric, input.Target, input.BudgetEur, input.Deadline, [.. input.StopConditions], [.. input.Plan],
            ExperimentStatuses.Proposed, 0, null, null, null, actor, now, now, null);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO opportunity_experiments (id, goal_id, opportunity_id, hypothesis, metric, target, budget_eur, deadline, stop_json, plan_json, status, spent_eur, actual_value, decision, decision_note, proposed_by, created_at, updated_at, closed_at)
                VALUES ($id, $goal, $opp, $hyp, $metric, $target, $budget, $deadline, $stop, $plan, $status, 0, NULL, NULL, NULL, $by, $at, $at, NULL)
                """;
            command.Parameters.AddWithValue("$id", row.Id);
            command.Parameters.AddWithValue("$goal", row.GoalId);
            command.Parameters.AddWithValue("$opp", row.OpportunityId);
            command.Parameters.AddWithValue("$hyp", row.Hypothesis);
            command.Parameters.AddWithValue("$metric", row.Metric);
            command.Parameters.AddWithValue("$target", row.Target);
            command.Parameters.AddWithValue("$budget", row.BudgetEur);
            command.Parameters.AddWithValue("$deadline", Format(row.Deadline));
            command.Parameters.AddWithValue("$stop", JsonSerializer.Serialize(row.StopConditions));
            command.Parameters.AddWithValue("$plan", JsonSerializer.Serialize(row.Plan));
            command.Parameters.AddWithValue("$status", row.Status);
            command.Parameters.AddWithValue("$by", actor);
            command.Parameters.AddWithValue("$at", Format(now));
            command.ExecuteNonQuery();
        }

        AppendEvent(connection, transaction, row.Id, now, "proposed", string.Empty, actor);
        beforeCommit?.Invoke(row);
        transaction.Commit();
        return row;
    }

    /// <summary>
    /// Reads the experiment in a write transaction, lets <paramref name="change"/> produce the next state (it may throw to refuse), stores it and appends
    /// one event. Null when the id is unknown. A throw from <paramref name="change"/> or <paramref name="beforeCommit"/> rolls everything back.
    /// With <paramref name="expectedUpdatedAt"/> the UPDATE only applies to the row with that <c>updated_at</c> (compare-and-swap, TRUST10B3), else <see cref="ExperimentContentChangedException"/>.
    /// </summary>
    public OpportunityExperiment? Mutate(string id, string eventName, string detail, string actor, DateTimeOffset now, Func<OpportunityExperiment, OpportunityExperiment> change, Action<OpportunityExperiment>? beforeCommit = null, DateTimeOffset? expectedUpdatedAt = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = ReadExperiment(connection, transaction, id);
        if (current is null)
        {
            return null;
        }

        var next = change(current) with { Id = current.Id, UpdatedAt = now };
        if (WriteExperiment(connection, transaction, next, expectedUpdatedAt) != 1 && expectedUpdatedAt is not null)
        {
            throw new ExperimentContentChangedException();
        }

        AppendEvent(connection, transaction, id, now, eventName, detail, actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        return next;
    }

    /// <summary>
    /// Records a requested action and, in the same transaction, re-checks the experiment (approved, deadline, budget): <paramref name="decide"/> gets the experiment and the
    /// reserved spend and returns the action to insert (pending, auto-approved or denied) or throws. An approved or auto-approved spend is added to
    /// <c>spent_eur</c> in the same transaction.
    /// </summary>
    public (OpportunityExperiment Experiment, ExperimentAction Action)? AddAction(string experimentId, DateTimeOffset now, string actor, Func<OpportunityExperiment, ExperimentAction> decide, Action<OpportunityExperiment, ExperimentAction>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var experiment = ReadExperiment(connection, transaction, experimentId);
        if (experiment is null)
        {
            return null;
        }

        using (var count = connection.CreateCommand())
        {
            count.Transaction = transaction;
            count.CommandText = "SELECT COUNT(*) FROM experiment_actions WHERE experiment_id = $id";
            count.Parameters.AddWithValue("$id", experimentId);
            if (Convert.ToInt32(count.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) >= MaxActionsPerExperiment)
            {
                throw new ExperimentException(ExperimentCodes.TooManyActions, "Too many actions asked for this experiment.");
            }
        }

        var action = decide(experiment);

        // Counted in the writing transaction (BEGIN IMMEDIATE), keyed on the row about to be inserted: two concurrent requesters cannot both pass.
        if (action.RequestedBy != ExperimentActors.System)
        {
            using var requested = connection.CreateCommand();
            requested.Transaction = transaction;
            requested.CommandText = "SELECT COUNT(*) FROM experiment_actions WHERE experiment_id = $id AND requested_by <> $system";
            requested.Parameters.AddWithValue("$id", experimentId);
            requested.Parameters.AddWithValue("$system", ExperimentActors.System);
            if (Convert.ToInt32(requested.ExecuteScalar(), CultureInfo.InvariantCulture) >= MaxRequesterActionsPerExperiment)
            {
                throw new ExperimentException(ExperimentCodes.RequesterActionLimit, "The assistant and the owner have used all their action requests for this experiment; the rest is kept for the plan steps.");
            }
        }

        InsertAction(connection, transaction, action);
        if (ReserveSpend(action))
        {
            experiment = experiment with { SpentEur = experiment.SpentEur + action.AmountEur, UpdatedAt = now };
            WriteExperiment(connection, transaction, experiment);
        }

        AppendEvent(connection, transaction, experimentId, now, "action_" + action.Status, $"{action.Id} step={action.StepIndex} kind={action.ActionKind} rule={action.RuleId ?? "-"}", actor);
        beforeCommit?.Invoke(experiment, action);
        transaction.Commit();
        return (experiment, action);
    }

    /// <summary>
    /// The owner's decision on a pending action: first decision wins (null when unknown or no longer pending). An approval re-checks the experiment
    /// (still approved, budget) and reserves the spend in the same transaction; <paramref name="check"/> may throw to refuse. With <paramref name="expectedUpdatedAt"/> the UPDATE
    /// only applies to the action row with that <c>updated_at</c> (compare-and-swap, TRUST10B3), else <see cref="ExperimentContentChangedException"/>.
    /// </summary>
    public (OpportunityExperiment Experiment, ExperimentAction Action)? DecideAction(string actionId, bool approve, string actor, DateTimeOffset now, Action<OpportunityExperiment, ExperimentAction> check, Action<OpportunityExperiment, ExperimentAction>? beforeCommit = null, DateTimeOffset? expectedUpdatedAt = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var action = ReadAction(connection, transaction, actionId);
        if (action is null || action.Status != ExperimentActionStatuses.Pending)
        {
            return null;
        }

        var experiment = ReadExperiment(connection, transaction, action.ExperimentId)!;
        if (approve)
        {
            check(experiment, action);
        }

        var decided = action with { Status = approve ? ExperimentActionStatuses.Approved : ExperimentActionStatuses.Denied, DecidedBy = actor, UpdatedAt = now };
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE experiment_actions SET status = $status, decided_by = $by, updated_at = $at WHERE id = $id AND status = 'pending' AND ($expected IS NULL OR updated_at = $expected)";
            command.Parameters.AddWithValue("$status", decided.Status);
            command.Parameters.AddWithValue("$by", actor);
            command.Parameters.AddWithValue("$at", Format(now));
            command.Parameters.AddWithValue("$id", actionId);
            command.Parameters.AddWithValue("$expected", expectedUpdatedAt is { } expected ? Format(expected) : DBNull.Value);
            if (command.ExecuteNonQuery() != 1)
            {
                // The row was read as pending in this very transaction: with an expected stamp a miss can only be a changed row.
                return expectedUpdatedAt is null ? null : throw new ExperimentContentChangedException();
            }
        }

        if (approve && ReserveSpend(decided))
        {
            experiment = experiment with { SpentEur = experiment.SpentEur + decided.AmountEur, UpdatedAt = now };
            WriteExperiment(connection, transaction, experiment);
        }

        AppendEvent(connection, transaction, experiment.Id, now, "action_" + decided.Status, $"{decided.Id} step={decided.StepIndex} kind={decided.ActionKind}", actor);
        beforeCommit?.Invoke(experiment, decided);
        transaction.Commit();
        return (experiment, decided);
    }

    public OpportunityExperiment? Get(string id)
    {
        using var connection = Open();
        return ReadExperiment(connection, null, id);
    }

    public ExperimentAction? GetAction(string id)
    {
        using var connection = Open();
        return ReadAction(connection, null, id);
    }

    public IReadOnlyList<OpportunityExperiment> List(string? status, int limit)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectExperiments + " WHERE ($status IS NULL OR status = $status) ORDER BY created_at DESC, id ASC LIMIT $limit";
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<OpportunityExperiment>();
        while (reader.Read())
        {
            rows.Add(ReadExperimentRow(reader));
        }

        return rows;
    }

    /// <summary>Approved experiments whose deadline is at or before <paramref name="now"/>.</summary>
    public IReadOnlyList<OpportunityExperiment> ListDue(DateTimeOffset now) => List(ExperimentStatuses.Approved, 1000).Where(e => e.Deadline <= now).ToList();

    public IReadOnlyList<ExperimentAction> ListActions(string experimentId, string? status = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectActions + " WHERE experiment_id = $id AND ($status IS NULL OR status = $status) ORDER BY created_at ASC, id ASC";
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var rows = new List<ExperimentAction>();
        while (reader.Read())
        {
            rows.Add(ReadActionRow(reader));
        }

        return rows;
    }

    /// <summary>Every pending action across experiments, oldest first (the owner's inbox).</summary>
    public IReadOnlyList<ExperimentAction> ListPendingActions(int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectActions + " WHERE status = 'pending' ORDER BY created_at ASC, id ASC LIMIT $limit";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<ExperimentAction>();
        while (reader.Read())
        {
            rows.Add(ReadActionRow(reader));
        }

        return rows;
    }

    public IReadOnlyList<ExperimentEvent> History(string experimentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, experiment_id, at, event, detail, actor FROM experiment_events WHERE experiment_id = $id ORDER BY id";
        command.Parameters.AddWithValue("$id", experimentId);
        using var reader = command.ExecuteReader();
        var rows = new List<ExperimentEvent>();
        while (reader.Read())
        {
            rows.Add(new ExperimentEvent(reader.GetInt64(0), reader.GetString(1), Parse(reader.GetString(2)), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }

        return rows;
    }

    private static bool ReserveSpend(ExperimentAction action) =>
        action.ActionKind == ExperimentActionKinds.Spend && ExperimentActionStatuses.IsAuthorised(action.Status);

    private static int WriteExperiment(SqliteConnection connection, SqliteTransaction transaction, OpportunityExperiment e, DateTimeOffset? expectedUpdatedAt = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE opportunity_experiments SET status = $status, spent_eur = $spent, actual_value = $actual, decision = $decision, decision_note = $note,
                updated_at = $updated, closed_at = $closed
            WHERE id = $id AND ($expected IS NULL OR updated_at = $expected)
            """;
        command.Parameters.AddWithValue("$status", e.Status);
        command.Parameters.AddWithValue("$spent", e.SpentEur);
        command.Parameters.AddWithValue("$actual", e.ActualValue is { } a ? a : DBNull.Value);
        command.Parameters.AddWithValue("$decision", (object?)e.Decision ?? DBNull.Value);
        command.Parameters.AddWithValue("$note", (object?)e.DecisionNote ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", Format(e.UpdatedAt));
        command.Parameters.AddWithValue("$closed", e.ClosedAt is { } c ? Format(c) : DBNull.Value);
        command.Parameters.AddWithValue("$id", e.Id);
        command.Parameters.AddWithValue("$expected", expectedUpdatedAt is { } expected ? Format(expected) : DBNull.Value);
        return command.ExecuteNonQuery();
    }

    private static void InsertAction(SqliteConnection connection, SqliteTransaction transaction, ExperimentAction a)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO experiment_actions (id, experiment_id, step_index, action_kind, amount_eur, reason, benefit, status, rule_id, requested_by, decided_by, created_at, updated_at)
            VALUES ($id, $exp, $step, $kind, $amount, $reason, $benefit, $status, $rule, $by, $decider, $at, $at)
            """;
        command.Parameters.AddWithValue("$id", a.Id);
        command.Parameters.AddWithValue("$exp", a.ExperimentId);
        command.Parameters.AddWithValue("$step", a.StepIndex);
        command.Parameters.AddWithValue("$kind", a.ActionKind);
        command.Parameters.AddWithValue("$amount", a.AmountEur);
        command.Parameters.AddWithValue("$reason", a.Reason);
        command.Parameters.AddWithValue("$benefit", a.ExpectedBenefit);
        command.Parameters.AddWithValue("$status", a.Status);
        command.Parameters.AddWithValue("$rule", (object?)a.RuleId ?? DBNull.Value);
        command.Parameters.AddWithValue("$by", a.RequestedBy);
        command.Parameters.AddWithValue("$decider", (object?)a.DecidedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", Format(a.CreatedAt));
        command.ExecuteNonQuery();
    }

    private static OpportunityExperiment? ReadExperiment(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SelectExperiments + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadExperimentRow(reader) : null;
    }

    private static ExperimentAction? ReadAction(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SelectActions + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadActionRow(reader) : null;
    }

    private static void AppendEvent(SqliteConnection connection, SqliteTransaction transaction, string experimentId, DateTimeOffset at, string eventName, string detail, string actor)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO experiment_events (experiment_id, at, event, detail, actor) VALUES ($id, $at, $event, $detail, $actor)";
        command.Parameters.AddWithValue("$id", experimentId);
        command.Parameters.AddWithValue("$at", Format(at));
        command.Parameters.AddWithValue("$event", eventName);
        command.Parameters.AddWithValue("$detail", detail);
        command.Parameters.AddWithValue("$actor", actor);
        command.ExecuteNonQuery();
    }

    private static OpportunityExperiment ReadExperimentRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetDouble(5), r.GetDouble(6), Parse(r.GetString(7)),
        JsonSerializer.Deserialize<List<string>>(r.GetString(8)) ?? [], JsonSerializer.Deserialize<List<ExperimentStep>>(r.GetString(9)) ?? [], r.GetString(10), r.GetDouble(11),
        r.IsDBNull(12) ? null : r.GetDouble(12), r.IsDBNull(13) ? null : r.GetString(13), r.IsDBNull(14) ? null : r.GetString(14), r.GetString(15),
        Parse(r.GetString(16)), Parse(r.GetString(17)), r.IsDBNull(18) ? null : Parse(r.GetString(18)));

    private static ExperimentAction ReadActionRow(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetDouble(4), r.GetString(5), r.GetString(6), r.GetString(7),
        r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), Parse(r.GetString(11)), Parse(r.GetString(12)));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS opportunity_experiments (
                id TEXT PRIMARY KEY,
                goal_id TEXT NOT NULL,
                opportunity_id TEXT NOT NULL,
                hypothesis TEXT NOT NULL,
                metric TEXT NOT NULL,
                target REAL NOT NULL,
                budget_eur REAL NOT NULL,
                deadline TEXT NOT NULL,
                stop_json TEXT NOT NULL,
                plan_json TEXT NOT NULL,
                status TEXT NOT NULL,
                spent_eur REAL NOT NULL,
                actual_value REAL,
                decision TEXT,
                decision_note TEXT,
                proposed_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                closed_at TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_opportunity_experiments_opp ON opportunity_experiments (opportunity_id, status);
            CREATE INDEX IF NOT EXISTS ix_opportunity_experiments_status ON opportunity_experiments (status, created_at DESC);
            CREATE TABLE IF NOT EXISTS experiment_actions (
                id TEXT PRIMARY KEY,
                experiment_id TEXT NOT NULL,
                step_index INTEGER NOT NULL,
                action_kind TEXT NOT NULL,
                amount_eur REAL NOT NULL,
                reason TEXT NOT NULL,
                benefit TEXT NOT NULL,
                status TEXT NOT NULL,
                rule_id TEXT,
                requested_by TEXT NOT NULL,
                decided_by TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_experiment_actions_exp ON experiment_actions (experiment_id, status);
            CREATE TABLE IF NOT EXISTS experiment_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                experiment_id TEXT NOT NULL,
                at TEXT NOT NULL,
                event TEXT NOT NULL,
                detail TEXT NOT NULL,
                actor TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_experiment_events_exp ON experiment_events (experiment_id, id);
            CREATE TRIGGER IF NOT EXISTS experiment_events_no_update BEFORE UPDATE ON experiment_events
            BEGIN SELECT RAISE(ABORT, 'experiment_events is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS experiment_events_no_delete BEFORE DELETE ON experiment_events
            BEGIN SELECT RAISE(ABORT, 'experiment_events is append-only'); END;
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
