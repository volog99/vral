using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>EXEC2c: one deferred (batch) run waiting at the provider. No package text, no answer: ids and the closed codes only.</summary>
public sealed record DeferredRun(string RunId, string ExecutorId, string BatchRef, string? MissionId, string CorrelationId, string Actor, DateTimeOffset SubmittedAt);

/// <summary>EXEC2 review: what a settled batch still has to book. Written in the claim's transaction and removed once the ledger holds the entry, so a crash or a throw in between leaves it for the next pass.</summary>
public sealed record DeferredSpend(string RunId, string ExecutorId, string CorrelationId, decimal CostEur, long InputTokens, long OutputTokens);

/// <summary>EXEC2c: the queue of deferred runs (<c>executor_deferred</c>), polled by <see cref="DeferredRunPoller"/> until the provider's batch has ended.</summary>
public sealed partial class ExecutionStore
{
    private const string DeferredSchema = """
        CREATE TABLE IF NOT EXISTS executor_deferred (
            run_id TEXT PRIMARY KEY,
            executor_id TEXT NOT NULL,
            batch_ref TEXT NOT NULL,
            mission_id TEXT,
            correlation_id TEXT NOT NULL,
            actor TEXT NOT NULL,
            state TEXT NOT NULL,
            submitted_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS executor_deferred_spend (
            run_id TEXT PRIMARY KEY,
            executor_id TEXT NOT NULL,
            correlation_id TEXT NOT NULL,
            cost_micro INTEGER NOT NULL,
            input_tokens INTEGER NOT NULL,
            output_tokens INTEGER NOT NULL
        );
        """;

    /// <summary>Queues a run for polling. The run row itself (status Submitted, external ref = batch id) is inserted by the caller.</summary>
    public void AddDeferred(DeferredRun run)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO executor_deferred (run_id, executor_id, batch_ref, mission_id, correlation_id, actor, state, submitted_at)
            VALUES ($run, $executor, $batch, $mission, $correlation, $actor, 'pending', $at)
            """;
        command.Parameters.AddWithValue("$run", run.RunId);
        command.Parameters.AddWithValue("$executor", run.ExecutorId);
        command.Parameters.AddWithValue("$batch", run.BatchRef);
        command.Parameters.AddWithValue("$mission", (object?)run.MissionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$correlation", run.CorrelationId);
        command.Parameters.AddWithValue("$actor", run.Actor);
        command.Parameters.AddWithValue("$at", run.SubmittedAt.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<DeferredRun> PendingDeferred()
    {
        var list = new List<DeferredRun>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT run_id, executor_id, batch_ref, mission_id, correlation_id, actor, submitted_at FROM executor_deferred WHERE state = 'pending' ORDER BY submitted_at, run_id";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new DeferredRun(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return list;
    }

    /// <summary>
    /// Settles a deferred run exactly once: the pending row turns <c>done</c> and the run row takes its final status, reason, cost and artifact in
    /// one transaction. A failed run is counted in the stats now (a completed one when its verdict arrives, like any run). False when it was
    /// already settled (a second poller changed nothing).
    /// </summary>
    public bool CompleteDeferred(string runId, ExecutionStatus status, string reasonCode, decimal costEur, string? artifactId, DeferredSpend? spend = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        string executorId;
        using (var claim = connection.CreateCommand())
        {
            claim.Transaction = transaction;
            claim.CommandText = "UPDATE executor_deferred SET state = 'done' WHERE run_id = $run AND state = 'pending' RETURNING executor_id";
            claim.Parameters.AddWithValue("$run", runId);
            if (claim.ExecuteScalar() is not string executor)
            {
                return false;
            }

            executorId = executor;
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE executor_runs SET status = $status, reason = $reason, cost_micro = $cost, artifact_id = $artifact WHERE id = $id";
            update.Parameters.AddWithValue("$status", status.ToString());
            update.Parameters.AddWithValue("$reason", reasonCode);
            update.Parameters.AddWithValue("$cost", ToMicro(costEur));
            update.Parameters.AddWithValue("$artifact", (object?)artifactId ?? DBNull.Value);
            update.Parameters.AddWithValue("$id", runId);
            update.ExecuteNonQuery();
        }

        if (status == ExecutionStatus.Failed)
        {
            using var meta = connection.CreateCommand();
            meta.Transaction = transaction;
            meta.CommandText = "SELECT capability, latency_ms FROM executor_run_meta WHERE run_id = $id";
            meta.Parameters.AddWithValue("$id", runId);
            using var reader = meta.ExecuteReader();
            if (reader.Read())
            {
                var capability = reader.GetString(0);
                var latency = reader.GetInt64(1);
                reader.Close();
                ApplyStats(connection, transaction, capability, executorId, attempts: 1, successes: 0, ToMicro(costEur), latency);
            }
        }

        if (spend is not null)
        {
            using var marker = connection.CreateCommand();
            marker.Transaction = transaction;
            marker.CommandText = """
                INSERT OR IGNORE INTO executor_deferred_spend (run_id, executor_id, correlation_id, cost_micro, input_tokens, output_tokens)
                VALUES ($run, $executor, $correlation, $cost, $input, $output)
                """;
            marker.Parameters.AddWithValue("$run", runId);
            marker.Parameters.AddWithValue("$executor", spend.ExecutorId);
            marker.Parameters.AddWithValue("$correlation", spend.CorrelationId);
            marker.Parameters.AddWithValue("$cost", ToMicro(spend.CostEur));
            marker.Parameters.AddWithValue("$input", Math.Max(0L, spend.InputTokens));
            marker.Parameters.AddWithValue("$output", Math.Max(0L, spend.OutputTokens));
            marker.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }

    /// <summary>Bookings of settled batches not yet confirmed in the ledger, oldest first.</summary>
    public IReadOnlyList<DeferredSpend> PendingDeferredSpends()
    {
        var list = new List<DeferredSpend>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT run_id, executor_id, correlation_id, cost_micro, input_tokens, output_tokens FROM executor_deferred_spend ORDER BY rowid";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new DeferredSpend(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3) / MicroPerEuro, reader.GetInt64(4), reader.GetInt64(5)));
        }

        return list;
    }

    /// <summary>The ledger holds the entry: the marker goes.</summary>
    public void ClearDeferredSpend(string runId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM executor_deferred_spend WHERE run_id = $run";
        command.Parameters.AddWithValue("$run", runId);
        command.ExecuteNonQuery();
    }
}
