using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>
/// Opportunity register (TASK-045e) in the shared <c>assistant.db</c>: <c>opportunities</c> holds the current row, <c>opportunity_history</c>
/// is append-only (no UPDATE/DELETE path in code, and SQLite triggers abort both). Same pattern as <c>GoalStore</c>: one connection per
/// call, <see cref="SqliteConnectionFactory"/>, parameterised SQL. Every write is one <c>BEGIN IMMEDIATE</c> transaction (row + history,
/// plus the caller's <c>beforeCommit</c> hook, which is where the service writes its audit record so a failing audit rolls everything back).
/// </summary>
public class OpportunityStore
{
    private const string SelectRows = "SELECT id, category, title, evidence_json, cost_eur, revenue_90d_eur, probability, owner_hours, days_to_first_euro, risk, fit, status, score, created_at, updated_at, rejected_reason FROM opportunities";

    private readonly string _connectionString;

    public OpportunityStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewId() => "opp-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    /// <summary>
    /// Inserts the row and its 'created' history entry in one transaction; <paramref name="beforeCommit"/> runs after both writes and may throw to roll back.
    /// With <paramref name="scoutRunId"/> the id is also recorded on that run's pending claim in the same transaction, so a crash before the claim is
    /// settled can never lead to a second opportunity for the run. The link only succeeds while the claim is still the one stamped
    /// <paramref name="scoutClaimAt"/> (a caller whose claim was taken over meanwhile loses it): then nothing is written and the result is false.
    /// </summary>
    public bool Insert(Opportunity row, string actor, Action<Opportunity>? beforeCommit = null, string? scoutRunId = null, string? scoutClaimAt = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO opportunities (id, category, title, evidence_json, cost_eur, revenue_90d_eur, probability, owner_hours, days_to_first_euro, risk, fit, status, score, created_at, updated_at, rejected_reason)
                VALUES ($id, $category, $title, $evidence, $cost, $revenue, $prob, $hours, $days, $risk, $fit, $status, $score, $created, $updated, $reason)
                """;
            Bind(command, row);
            command.Parameters.AddWithValue("$created", Format(row.CreatedAt));
            command.ExecuteNonQuery();
        }

        AppendHistory(connection, transaction, row, "created", actor);
        if (scoutRunId is not null)
        {
            using var link = connection.CreateCommand();
            link.Transaction = transaction;
            link.CommandText = "UPDATE opportunity_scout_runs SET opportunity_id = $opp WHERE run_id = $run AND outcome = $pending AND at = $claim AND opportunity_id IS NULL";
            link.Parameters.AddWithValue("$opp", row.Id);
            link.Parameters.AddWithValue("$run", scoutRunId);
            link.Parameters.AddWithValue("$pending", ScoutPending);
            link.Parameters.AddWithValue("$claim", scoutClaimAt ?? string.Empty);
            if (link.ExecuteNonQuery() != 1)
            {
                transaction.Rollback();
                return false;
            }
        }

        beforeCommit?.Invoke(row);
        transaction.Commit();
        return true;
    }

    /// <summary>
    /// Reads the current row inside a write transaction, applies <paramref name="change"/>, stores the result and appends one history entry
    /// of kind <paramref name="eventName"/>. Null when the id does not exist. A throw from <paramref name="change"/> or
    /// <paramref name="beforeCommit"/> rolls everything back. The id and creation time cannot be changed.
    /// </summary>
    public Opportunity? Mutate(string id, string eventName, string actor, Func<Opportunity, Opportunity> change, Action<Opportunity>? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var current = Read(connection, transaction, id);
        if (current is null)
        {
            return null;
        }

        var next = change(current) with { Id = id, CreatedAt = current.CreatedAt };
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE opportunities SET category = $category, title = $title, evidence_json = $evidence, cost_eur = $cost, revenue_90d_eur = $revenue,
                    probability = $prob, owner_hours = $hours, days_to_first_euro = $days, risk = $risk, fit = $fit, status = $status, score = $score,
                    updated_at = $updated, rejected_reason = $reason
                WHERE id = $id
                """;
            Bind(command, next);
            command.ExecuteNonQuery();
        }

        AppendHistory(connection, transaction, next, eventName, actor);
        beforeCommit?.Invoke(next);
        transaction.Commit();
        return next;
    }

    public Opportunity? Get(string id)
    {
        using var connection = Open();
        return Read(connection, null, id);
    }

    /// <summary>Highest score first, id ascending on ties. A null <paramref name="status"/> lists everything except rejected rows.</summary>
    public IReadOnlyList<Opportunity> List(string? status, int limit)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectRows + " WHERE ($status IS NULL AND status <> 'rejected') OR status = $status ORDER BY score DESC, id ASC LIMIT $limit";
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var rows = new List<Opportunity>();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader));
        }

        return rows;
    }

    public IReadOnlyList<OpportunityHistoryEntry> History(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, opportunity_id, at, event, score, status, inputs_json, actor FROM opportunity_history WHERE opportunity_id = $id ORDER BY id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var entries = new List<OpportunityHistoryEntry>();
        while (reader.Read())
        {
            entries.Add(new OpportunityHistoryEntry(reader.GetInt64(0), reader.GetString(1), Parse(reader.GetString(2)), reader.GetString(3), reader.GetDouble(4), reader.GetString(5), reader.GetString(6), reader.GetString(7)));
        }

        return entries;
    }

    /// <summary>The claim marker of a scout analysis that has not finished yet.</summary>
    public const string ScoutPending = "pending";

    /// <summary>045e-b1: first step of an analysis of one research run: true for exactly one caller (INSERT OR IGNORE on the primary key).</summary>
    public bool TryClaimScoutRun(string runId, string at)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO opportunity_scout_runs (run_id, opportunity_id, outcome, at) VALUES ($run, NULL, $pending, $at)";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$pending", ScoutPending);
        command.Parameters.AddWithValue("$at", at);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Takes over a claim that has stayed pending since before <paramref name="olderThan"/> (its owner died); one winner.</summary>
    public bool TakeOverStaleScoutRun(string runId, string olderThan, string at)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE opportunity_scout_runs SET at = $at WHERE run_id = $run AND outcome = $pending AND at < $older";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$pending", ScoutPending);
        command.Parameters.AddWithValue("$at", at);
        command.Parameters.AddWithValue("$older", olderThan);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>The stored outcome of a run (<see cref="ScoutPending"/> while in flight), or null when no analysis claimed it.</summary>
    public (string Outcome, string? OpportunityId)? GetScoutRun(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT outcome, opportunity_id FROM opportunity_scout_runs WHERE run_id = $run";
        command.Parameters.AddWithValue("$run", runId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)) : null;
    }

    public void FinishScoutRun(string runId, string outcome, string? opportunityId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE opportunity_scout_runs SET outcome = $outcome, opportunity_id = $opp WHERE run_id = $run";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$outcome", outcome);
        command.Parameters.AddWithValue("$opp", (object?)opportunityId ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    /// <summary>Gives up a pending claim so a later call can analyse the run again; a finished outcome, or a claim that already holds its opportunity, is never touched.</summary>
    public void ReleaseScoutRun(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM opportunity_scout_runs WHERE run_id = $run AND outcome = $pending AND opportunity_id IS NULL";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$pending", ScoutPending);
        command.ExecuteNonQuery();
    }

    /// <summary>045e-b2: one job per research run a batch started (ids and category only, never a question).</summary>
    public void InsertScoutJob(string runId, string batchId, string category, string createdAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO opportunity_scout_jobs (run_id, batch_id, category, state, outcome, created_at) VALUES ($run, $batch, $category, $pending, NULL, $at)";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$batch", batchId);
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$pending", ScoutJobStates.Pending);
        command.Parameters.AddWithValue("$at", createdAt);
        command.ExecuteNonQuery();
    }

    public ScoutJob? GetScoutJob(string runId) => ReadScoutJobs(runId).FirstOrDefault();

    public IReadOnlyList<ScoutJob> ListPendingScoutJobs() => ReadScoutJobs(null);

    /// <summary>Settles a pending job (analysed or abandoned); false when it is unknown or already settled, so the first settlement wins.</summary>
    public bool SetScoutJobState(string runId, string state, string? outcome)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE opportunity_scout_jobs SET state = $state, outcome = $outcome WHERE run_id = $run AND state = $pending";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$outcome", (object?)outcome ?? DBNull.Value);
        command.Parameters.AddWithValue("$pending", ScoutJobStates.Pending);
        return command.ExecuteNonQuery() == 1;
    }

    public string? GetScoutMeta(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM opportunity_scout_meta WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    public void SetScoutMeta(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO opportunity_scout_meta (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Compare-and-set: true for exactly one caller that saw <paramref name="expected"/> (null = never set).</summary>
    public bool TryAdvanceScoutMeta(string key, string? expected, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        if (expected is null)
        {
            command.CommandText = "INSERT OR IGNORE INTO opportunity_scout_meta (key, value) VALUES ($key, $value)";
        }
        else
        {
            command.CommandText = "UPDATE opportunity_scout_meta SET value = $value WHERE key = $key AND value = $expected";
            command.Parameters.AddWithValue("$expected", expected);
        }

        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);

        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>The job of <paramref name="runId"/>, or every pending job (oldest first) when it is null.</summary>
    private List<ScoutJob> ReadScoutJobs(string? runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        if (runId is null)
        {
            command.CommandText = "SELECT run_id, batch_id, category, state, outcome, created_at FROM opportunity_scout_jobs WHERE state = $pending ORDER BY created_at, run_id";
            command.Parameters.AddWithValue("$pending", ScoutJobStates.Pending);
        }
        else
        {
            command.CommandText = "SELECT run_id, batch_id, category, state, outcome, created_at FROM opportunity_scout_jobs WHERE run_id = $run";
            command.Parameters.AddWithValue("$run", runId);
        }

        using var reader = command.ExecuteReader();
        var jobs = new List<ScoutJob>();
        while (reader.Read())
        {
            jobs.Add(new ScoutJob(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5)));
        }

        return jobs;
    }

    private static Opportunity? Read(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SelectRows + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    private static void AppendHistory(SqliteConnection connection, SqliteTransaction transaction, Opportunity row, string eventName, string actor)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO opportunity_history (opportunity_id, at, event, score, status, inputs_json, actor) VALUES ($id, $at, $event, $score, $status, $inputs, $actor)";
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$at", Format(row.UpdatedAt));
        command.Parameters.AddWithValue("$event", eventName);
        command.Parameters.AddWithValue("$score", row.Score);
        command.Parameters.AddWithValue("$status", row.Status);
        command.Parameters.AddWithValue("$inputs", JsonSerializer.Serialize(row.ToInput()));
        command.Parameters.AddWithValue("$actor", actor);
        command.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand command, Opportunity row)
    {
        command.Parameters.AddWithValue("$id", row.Id);
        command.Parameters.AddWithValue("$category", row.Category);
        command.Parameters.AddWithValue("$title", row.Title);
        command.Parameters.AddWithValue("$evidence", JsonSerializer.Serialize(row.Evidence));
        command.Parameters.AddWithValue("$cost", row.CostEur);
        command.Parameters.AddWithValue("$revenue", row.ExpectedRevenue90dEur);
        command.Parameters.AddWithValue("$prob", row.Probability);
        command.Parameters.AddWithValue("$hours", row.OwnerHours);
        command.Parameters.AddWithValue("$days", row.TimeToFirstEuroDays);
        command.Parameters.AddWithValue("$risk", row.Risk);
        command.Parameters.AddWithValue("$fit", row.Fit);
        command.Parameters.AddWithValue("$status", row.Status);
        command.Parameters.AddWithValue("$score", row.Score);
        command.Parameters.AddWithValue("$updated", Format(row.UpdatedAt));
        command.Parameters.AddWithValue("$reason", (object?)row.RejectedReason ?? DBNull.Value);
    }

    private static Opportunity ReadRow(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        JsonSerializer.Deserialize<List<string>>(reader.GetString(3)) ?? [],
        reader.GetDouble(4),
        reader.GetDouble(5),
        reader.GetDouble(6),
        reader.GetDouble(7),
        reader.GetInt32(8),
        reader.GetDouble(9),
        reader.GetDouble(10),
        reader.GetString(11),
        reader.GetDouble(12),
        Parse(reader.GetString(13)),
        Parse(reader.GetString(14)),
        reader.IsDBNull(15) ? null : reader.GetString(15));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS opportunities (
                id TEXT PRIMARY KEY,
                category TEXT NOT NULL,
                title TEXT NOT NULL,
                evidence_json TEXT NOT NULL,
                cost_eur REAL NOT NULL,
                revenue_90d_eur REAL NOT NULL,
                probability REAL NOT NULL,
                owner_hours REAL NOT NULL,
                days_to_first_euro INTEGER NOT NULL,
                risk REAL NOT NULL,
                fit REAL NOT NULL,
                status TEXT NOT NULL,
                score REAL NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                rejected_reason TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_opportunities_status_score ON opportunities (status, score DESC);
            CREATE TABLE IF NOT EXISTS opportunity_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                opportunity_id TEXT NOT NULL,
                at TEXT NOT NULL,
                event TEXT NOT NULL,
                score REAL NOT NULL,
                status TEXT NOT NULL,
                inputs_json TEXT NOT NULL,
                actor TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_opportunity_history_opp ON opportunity_history (opportunity_id, id);
            CREATE TRIGGER IF NOT EXISTS opportunity_history_no_update BEFORE UPDATE ON opportunity_history
            BEGIN SELECT RAISE(ABORT, 'opportunity_history is append-only'); END;
            CREATE TRIGGER IF NOT EXISTS opportunity_history_no_delete BEFORE DELETE ON opportunity_history
            BEGIN SELECT RAISE(ABORT, 'opportunity_history is append-only'); END;
            CREATE TABLE IF NOT EXISTS opportunity_scout_runs (
                run_id TEXT PRIMARY KEY,
                opportunity_id TEXT,
                outcome TEXT NOT NULL,
                at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS opportunity_scout_jobs (
                run_id TEXT PRIMARY KEY,
                batch_id TEXT NOT NULL,
                category TEXT NOT NULL,
                state TEXT NOT NULL,
                outcome TEXT,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_opportunity_scout_jobs_state ON opportunity_scout_jobs (state, created_at);
            CREATE TABLE IF NOT EXISTS opportunity_scout_meta (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS opportunity_outcomes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                opportunity_id TEXT NOT NULL,
                category TEXT NOT NULL,
                success INTEGER NOT NULL,
                at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_opportunity_outcomes_category ON opportunity_outcomes (category, id DESC);
            CREATE TABLE IF NOT EXISTS opportunity_analyses (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                opportunity_id TEXT NOT NULL,
                at TEXT NOT NULL,
                run_id TEXT NOT NULL,
                text TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_opportunity_analyses_opp ON opportunity_analyses (opportunity_id, id DESC);
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// SCORE1: records how an executed opportunity ended. <paramref name="beforeCommit"/> (the audit write) runs inside the transaction, so a failing
    /// audit rolls the outcome back and the reliability never counts an outcome the ledger does not show.
    /// </summary>
    public void AddOutcome(Opportunity row, bool success, DateTimeOffset at, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO opportunity_outcomes (opportunity_id, category, success, at) VALUES ($opp, $category, $success, $at)";
            command.Parameters.AddWithValue("$opp", row.Id);
            command.Parameters.AddWithValue("$category", row.Category);
            command.Parameters.AddWithValue("$success", success ? 1 : 0);
            command.Parameters.AddWithValue("$at", Format(at));
            command.ExecuteNonQuery();
        }

        beforeCommit?.Invoke();
        transaction.Commit();
    }

    /// <summary>OPPLLM1: stores one LLM analysis next to the opportunity (an addition: the opportunity row and its score are never touched). The audit write runs in the same transaction.</summary>
    public void AddAnalysis(string opportunityId, DateTimeOffset at, string runId, string text, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO opportunity_analyses (opportunity_id, at, run_id, text) VALUES ($opp, $at, $run, $text)";
            command.Parameters.AddWithValue("$opp", opportunityId);
            command.Parameters.AddWithValue("$at", Format(at));
            command.Parameters.AddWithValue("$run", runId);
            command.Parameters.AddWithValue("$text", text);
            command.ExecuteNonQuery();
        }

        beforeCommit?.Invoke();
        transaction.Commit();
    }

    public IReadOnlyList<OpportunityAnalysis> ListAnalyses(string opportunityId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT at, run_id, text FROM opportunity_analyses WHERE opportunity_id = $opp ORDER BY id DESC";
        command.Parameters.AddWithValue("$opp", opportunityId);
        using var reader = command.ExecuteReader();
        var rows = new List<OpportunityAnalysis>();
        while (reader.Read())
        {
            rows.Add(new OpportunityAnalysis(opportunityId, Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2)));
        }

        return rows;
    }

    /// <summary>The outcomes of the <paramref name="window"/> most recent executions in a category: the reliability looks at these only, whatever else the audit holds.</summary>
    public virtual OutcomeHistory OutcomeHistory(string category, int window)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(success), 0), COUNT(*) FROM (SELECT success FROM opportunity_outcomes WHERE category = $category ORDER BY id DESC LIMIT $window)";
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$window", window);
        using var reader = command.ExecuteReader();
        reader.Read();
        var successes = (int)reader.GetInt64(0);
        var total = (int)reader.GetInt64(1);
        return new OutcomeHistory(successes, total - successes);
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
