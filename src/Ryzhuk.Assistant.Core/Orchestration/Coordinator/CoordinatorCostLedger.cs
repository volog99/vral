using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class CostSources
{
    public const string ProviderReported = "provider_reported";
    public const string Estimated = "estimated";
}

public static class CostGroups
{
    public const string Run = "run";
    public const string Executor = "executor";
    public const string Category = "category";
    public const string Node = "node";
    public const string Day = "day";
}

public sealed record CoordinatorCostRow(string RunId, string NodeId, string Executor, string Family, string ModelId, string Kind, long InputTokens, long OutputTokens, long Cents, long? EstimatedCents, string Source, DateOnly Day, string? IdemKey = null);

/// <summary>Days is 7 or 30 for the panel, 1..90 accepted.</summary>
public sealed record CostQuery(string? RunId, DateOnly? Day, string Group, int Days);

public sealed record CostAggregate(string Key, long Cents, int Steps, long P50Cents, long P90Cents, long EstimateErrorCents, long WasteCents);

/// <summary>
/// COORD9: one <c>coord_cost</c> row per paid step (the spend itself is booked into <c>budget_usage</c> by <c>BudgetService</c> under
/// <c>UsageScope</c>, never here). Closed schema: ids, codes and numbers; no free text, no provider text. Measure only: nothing here refuses a step.
/// </summary>
public sealed partial class CoordinatorCostLedger
{
    private const int MaxDays = 90;
    private static readonly string[] Groups = [CostGroups.Run, CostGroups.Executor, CostGroups.Category, CostGroups.Node, CostGroups.Day];

    private readonly string _connectionString;
    private readonly TimeProvider _time;

    /// <param name="store">Taken so that <c>coord_node</c> (joined by the aggregates) exists before the first query: constructing the store creates it.</param>
    public CoordinatorCostLedger(AssistantDataPaths paths, TimeProvider time, CoordinatorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        _time = time;
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        EnsureSchema(connection);
    }

    /// <summary>Creates <c>coord_cost</c> (and its indexes) when missing; the escrow calls it too, so its settle can always write the row.</summary>
    internal static void EnsureSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS coord_cost (
                id INTEGER PRIMARY KEY,
                run_id TEXT NOT NULL,
                node_id TEXT NOT NULL,
                executor TEXT NOT NULL,
                family TEXT NOT NULL,
                model_id TEXT NOT NULL,
                kind TEXT NOT NULL,
                input_tokens INTEGER NOT NULL,
                output_tokens INTEGER NOT NULL,
                cents INTEGER NOT NULL,
                estimated_cents INTEGER NULL,
                source TEXT NOT NULL,
                day TEXT NOT NULL,
                idem_key TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_coord_cost_run ON coord_cost (run_id);
            CREATE INDEX IF NOT EXISTS ix_coord_cost_day ON coord_cost (day);
            """;
        command.ExecuteNonQuery();
        EnsureIdemKey(connection);
    }

    [GeneratedRegex(@"^[A-Za-z0-9:_.-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>An older table has no idem_key: add it, then make it unique so a step is never booked twice (recovery, a second settle).</summary>
    private static void EnsureIdemKey(SqliteConnection connection)
    {
        using var info = connection.CreateCommand();
        info.CommandText = "SELECT COUNT(*) FROM pragma_table_info('coord_cost') WHERE name = 'idem_key'";
        if (Convert.ToInt64(info.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE coord_cost ADD COLUMN idem_key TEXT NULL";
            alter.ExecuteNonQuery();
        }

        using var index = connection.CreateCommand();
        index.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS ux_coord_cost_idem ON coord_cost (idem_key) WHERE idem_key IS NOT NULL";
        index.ExecuteNonQuery();
    }

    /// <summary>Appends one row and returns true; a row whose idem key is already booked is ignored (false). A value outside the closed schema throws <see cref="ArgumentException"/> before any write.</summary>
    public bool Record(CoordinatorCostRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Validate(row);
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        return Insert(connection, row);
    }

    /// <summary>The idempotent insert on the caller's connection (a transaction opened on it applies); the row must already be validated.</summary>
    internal static bool Insert(SqliteConnection connection, CoordinatorCostRow row)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO coord_cost (run_id, node_id, executor, family, model_id, kind, input_tokens, output_tokens, cents, estimated_cents, source, day, idem_key)
            VALUES ($run, $node, $executor, $family, $model, $kind, $in, $out, $cents, $est, $source, $day, $idem)
            """;
        command.Parameters.AddWithValue("$run", row.RunId);
        command.Parameters.AddWithValue("$node", row.NodeId);
        command.Parameters.AddWithValue("$executor", row.Executor);
        command.Parameters.AddWithValue("$family", row.Family);
        command.Parameters.AddWithValue("$model", row.ModelId);
        command.Parameters.AddWithValue("$kind", row.Kind);
        command.Parameters.AddWithValue("$in", row.InputTokens);
        command.Parameters.AddWithValue("$out", row.OutputTokens);
        command.Parameters.AddWithValue("$cents", row.Cents);
        command.Parameters.AddWithValue("$est", (object?)row.EstimatedCents ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", row.Source);
        command.Parameters.AddWithValue("$day", DayText(row.Day));
        command.Parameters.AddWithValue("$idem", (object?)row.IdemKey ?? DBNull.Value);
        return command.ExecuteNonQuery() == 1;
    }

    /// <summary>Per-group totals, nearest-rank p50/p90 of the step cents, estimate error (actual minus estimate over rows that had one) and waste (cents of nodes now parked, rejected, failed or cancelled). Empty list = no data.</summary>
    public IReadOnlyList<CostAggregate> Aggregate(CostQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Groups.Contains(query.Group, StringComparer.Ordinal))
        {
            throw new ArgumentException("Unknown group.", nameof(query));
        }

        if (query.Days is < 1 or > MaxDays)
        {
            throw new ArgumentException("Days must be 1..90.", nameof(query));
        }

        if (query.RunId is not null && !CoordinatorIds.IsRunId(query.RunId))
        {
            throw new ArgumentException("Invalid run id.", nameof(query));
        }

        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        var from = query.Day ?? today.AddDays(1 - query.Days);
        var to = query.Day ?? today;
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.run_id, c.executor, c.kind, c.node_id, c.day, c.cents, c.estimated_cents, n.state
            FROM coord_cost c LEFT JOIN coord_node n ON n.id = c.node_id
            WHERE c.day >= $from AND c.day <= $to AND ($run IS NULL OR c.run_id = $run)
            ORDER BY c.id
            """;
        command.Parameters.AddWithValue("$from", DayText(from));
        command.Parameters.AddWithValue("$to", DayText(to));
        command.Parameters.AddWithValue("$run", (object?)query.RunId ?? DBNull.Value);
        var rows = new List<(string Key, long Cents, long? Estimate, bool Wasted)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var key = reader.GetString(query.Group switch
                {
                    CostGroups.Run => 0,
                    CostGroups.Executor => 1,
                    CostGroups.Category => 2,
                    CostGroups.Node => 3,
                    _ => 4,
                });
                var state = reader.IsDBNull(7) ? null : reader.GetString(7);
                rows.Add((key, reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetInt64(6), state is NodeStates.Parked or NodeStates.Rejected or NodeStates.Failed or NodeStates.Cancelled));
            }
        }

        return rows.GroupBy(r => r.Key, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var sorted = g.Select(r => r.Cents).Order().ToArray();
            return new CostAggregate(
                g.Key,
                sorted.Sum(),
                sorted.Length,
                NearestRank(sorted, 50),
                NearestRank(sorted, 90),
                g.Where(r => r.Estimate is not null).Sum(r => r.Cents - r.Estimate!.Value),
                g.Where(r => r.Wasted).Sum(r => r.Cents));
        }).ToList();
    }

    public long RunCents(string runId)
    {
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(cents), 0) FROM coord_cost WHERE run_id = $run";
        command.Parameters.AddWithValue("$run", runId);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Sum of the estimates of the run's rows; null when no row carries one.</summary>
    public long? RunEstimateCents(string runId)
    {
        using var connection = SqliteConnectionFactory.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SUM(estimated_cents) FROM coord_cost WHERE run_id = $run";
        command.Parameters.AddWithValue("$run", runId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static long NearestRank(long[] sorted, int percent) =>
        sorted.Length == 0 ? 0 : sorted[(int)Math.Ceiling(percent * sorted.Length / 100.0) - 1];

    private static string DayText(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static void Validate(CoordinatorCostRow row)
    {
        if (!CoordinatorIds.IsRunId(row.RunId) || !CoordinatorIds.IsNodeId(row.NodeId))
        {
            throw new ArgumentException("Invalid run or node id.", nameof(row));
        }

        foreach (var code in new[] { row.Executor, row.Family, row.ModelId, row.Kind })
        {
            if (code is null || !CodePattern().IsMatch(code))
            {
                throw new ArgumentException("A cost row carries codes only.", nameof(row));
            }
        }

        if (row.IdemKey is not null && !CodePattern().IsMatch(row.IdemKey))
        {
            throw new ArgumentException("Invalid idem key.", nameof(row));
        }

        if (row.Source is not (CostSources.ProviderReported or CostSources.Estimated))
        {
            throw new ArgumentException("Unknown cost source.", nameof(row));
        }

        if (row.Cents is < 0 or > BudgetMoney.MaxCents
            || row.EstimatedCents is < 0 or > BudgetMoney.MaxCents
            || row.InputTokens < 0
            || row.OutputTokens < 0)
        {
            throw new ArgumentException("Cost numbers out of range.", nameof(row));
        }
    }
}
