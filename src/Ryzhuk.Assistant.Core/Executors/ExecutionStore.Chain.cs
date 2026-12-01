using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.Executors;

/// <summary>What the ledger knows about one executor on one task type. Counted only from results that are verified: a failed run, or a completed one the brain judged.</summary>
public sealed record ExecutorStat(ExecutorCapabilities Capability, string ExecutorId, int Attempts, int VerifiedSuccesses, decimal CostEur, long LatencyMs);

/// <summary>EXEC2a: per task type stats (<c>executor_stats</c>) and the owner's chain rules (<c>executor_rules</c>: a pinned order per task type, executors excluded for good).</summary>
public sealed partial class ExecutionStore
{
    private const string PinKind = "pin";
    private const string ExcludeKind = "exclude";
    private const string AnyCapability = "*";

    /// <summary>
    /// Remembers the task type and the latency of a run that started, and counts it when it is already a verified outcome (a failure).
    /// A completed run is counted when its verdict arrives (<see cref="SetVerdict"/>).
    /// </summary>
    public void RecordRunMeta(ExecutionResult result, ExecutorCapabilities capability, long latencyMs)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO executor_run_meta (run_id, capability, latency_ms) VALUES ($id, $cap, $latency)";
            command.Parameters.AddWithValue("$id", result.RunId);
            command.Parameters.AddWithValue("$cap", CapabilityKey(capability));
            command.Parameters.AddWithValue("$latency", Math.Max(0L, latencyMs));
            if (command.ExecuteNonQuery() == 1 && Contribution(result.Status, result.Verdict).Counted)
            {
                ApplyStats(connection, transaction, CapabilityKey(capability), result.ExecutorId, attempts: 1, successes: 0, ToMicro(result.CostEur), Math.Max(0L, latencyMs));
            }
        }

        transaction.Commit();
    }

    public IReadOnlyList<ExecutorStat> Stats()
    {
        var list = new List<ExecutorStat>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT capability, executor_id, attempts, successes, cost_micro, latency_ms FROM executor_stats ORDER BY capability, executor_id";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (TryCapability(reader.GetString(0), out var capability))
            {
                list.Add(new ExecutorStat(capability, reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3), reader.GetInt64(4) / MicroPerEuro, reader.GetInt64(5)));
            }
        }

        return list;
    }

    /// <summary>The owner's pinned order for a task type, first to last; empty when none is set.</summary>
    public IReadOnlyList<string> PinnedOrder(ExecutorCapabilities capability)
    {
        var ids = new List<string>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT executor_id FROM executor_rules WHERE kind = $kind AND capability = $cap ORDER BY position";
        command.Parameters.AddWithValue("$kind", PinKind);
        command.Parameters.AddWithValue("$cap", CapabilityKey(capability));
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>Replaces the pinned order of a task type; an empty list clears it. Duplicates keep their first place.</summary>
    public void SetPinnedOrder(ExecutorCapabilities capability, IReadOnlyList<string> executorIds)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM executor_rules WHERE kind = $kind AND capability = $cap";
            delete.Parameters.AddWithValue("$kind", PinKind);
            delete.Parameters.AddWithValue("$cap", CapabilityKey(capability));
            delete.ExecuteNonQuery();
        }

        var position = 0;
        foreach (var id in executorIds.Distinct(StringComparer.Ordinal))
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO executor_rules (kind, capability, executor_id, position) VALUES ($kind, $cap, $id, $pos)";
            insert.Parameters.AddWithValue("$kind", PinKind);
            insert.Parameters.AddWithValue("$cap", CapabilityKey(capability));
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$pos", position++);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlySet<string> ExcludedExecutors()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT executor_id FROM executor_rules WHERE kind = $kind";
        command.Parameters.AddWithValue("$kind", ExcludeKind);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>The owner takes an executor out of every chain (or puts it back). Applies to the approved-run path too.</summary>
    public void SetExcluded(string executorId, bool excluded)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        if (excluded)
        {
            command.CommandText = "INSERT OR IGNORE INTO executor_rules (kind, capability, executor_id, position) VALUES ($kind, $cap, $id, 0)";
        }
        else
        {
            command.CommandText = "DELETE FROM executor_rules WHERE kind = $kind AND capability = $cap AND executor_id = $id";
        }

        command.Parameters.AddWithValue("$kind", ExcludeKind);
        command.Parameters.AddWithValue("$cap", AnyCapability);
        command.Parameters.AddWithValue("$id", executorId);
        command.ExecuteNonQuery();
    }

    private static string CapabilityKey(ExecutorCapabilities capability) => capability.ToString().ToLowerInvariant();

    private static bool TryCapability(string key, out ExecutorCapabilities capability) =>
        Enum.TryParse(key, ignoreCase: true, out capability) && capability is not ExecutorCapabilities.None;

    /// <summary>A run counts once it is a verified outcome: it failed, or the brain judged it. A success is an Accepted verdict.</summary>
    private static (bool Counted, bool Success) Contribution(ExecutionStatus status, ExecutionVerdict verdict) =>
        (status == ExecutionStatus.Failed || verdict is ExecutionVerdict.Accepted or ExecutionVerdict.Rejected, verdict == ExecutionVerdict.Accepted);

    private static void ApplyStats(SqliteConnection connection, SqliteTransaction transaction, string capability, string executorId, int attempts, int successes, long costMicro, long latencyMs)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO executor_stats (capability, executor_id, attempts, successes, cost_micro, latency_ms)
            VALUES ($cap, $id, $attempts, $successes, $cost, $latency)
            ON CONFLICT (capability, executor_id) DO UPDATE SET
                attempts = MAX(0, attempts + $attempts),
                successes = MAX(0, successes + $successes),
                cost_micro = MAX(0, cost_micro + $cost),
                latency_ms = MAX(0, latency_ms + $latency)
            """;
        command.Parameters.AddWithValue("$cap", capability);
        command.Parameters.AddWithValue("$id", executorId);
        command.Parameters.AddWithValue("$attempts", attempts);
        command.Parameters.AddWithValue("$successes", successes);
        command.Parameters.AddWithValue("$cost", costMicro);
        command.Parameters.AddWithValue("$latency", latencyMs);
        command.ExecuteNonQuery();
    }

    private const string ChainSchema = """
        CREATE TABLE IF NOT EXISTS executor_run_meta (
            run_id TEXT PRIMARY KEY,
            capability TEXT NOT NULL,
            latency_ms INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS executor_stats (
            capability TEXT NOT NULL,
            executor_id TEXT NOT NULL,
            attempts INTEGER NOT NULL,
            successes INTEGER NOT NULL,
            cost_micro INTEGER NOT NULL,
            latency_ms INTEGER NOT NULL,
            PRIMARY KEY (capability, executor_id)
        );
        CREATE TABLE IF NOT EXISTS executor_rules (
            kind TEXT NOT NULL,
            capability TEXT NOT NULL,
            executor_id TEXT NOT NULL,
            position INTEGER NOT NULL,
            PRIMARY KEY (kind, capability, executor_id)
        );
        """;
}
