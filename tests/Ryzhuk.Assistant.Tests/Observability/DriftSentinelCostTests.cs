using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>FEATO3B: the cost of one drift evaluation at the row cap of the span store (real SpanStore, production constants).</summary>
[Trait("Category", "Slow")]
public sealed class DriftSentinelCostTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private const long BudgetBytes = 50L * 1024 * 1024;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-driftcost-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    [Fact]
    public void Evaluate_at_row_cap_stays_within_budget()
    {
        var paths = new AssistantDataPaths(_root);
        var store = new SpanStore(paths);
        var sentinel = new DriftSentinel(store, new FixedClock(Now));
        Seed(paths, SpanStore.MaxDriftRows);

        sentinel.Evaluate();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        const int runs = 5;
        for (var i = 0; i < runs; i++)
        {
            sentinel.Evaluate();
        }

        watch.Stop();
        var allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / runs;
        var meanMs = watch.Elapsed.TotalMilliseconds / runs;
        Assert.True(allocated <= BudgetBytes, string.Create(CultureInfo.InvariantCulture, $"allocated bytes per Evaluate: {allocated} (budget {BudgetBytes}), mean {meanMs:F1} ms at {SpanStore.MaxDriftRows} rows"));
    }

    /// <summary>Test-only bulk insert in one transaction: 15 days, mixed model_call/executor_call with the attributes production writes.</summary>
    private static void Seed(AssistantDataPaths paths, int count)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString());
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR REPLACE INTO trace_spans (trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json) VALUES ($trace, $span, NULL, $kind, $started, $duration, $attrs)";
        for (var i = 0; i < count; i++)
        {
            var model = i % 2 == 0;
            var attrs = new Dictionary<string, string> { [SpanAttributes.Outcome] = i % 17 == 0 ? "failed" : "ok" };
            if (model)
            {
                attrs[SpanAttributes.GenAiSystem] = "ollama";
                attrs[SpanAttributes.RequestModel] = "qwen3:14b";
                attrs[SpanAttributes.InputTokens] = "420";
                attrs[SpanAttributes.OutputTokens] = (100 + i % 50).ToString(CultureInfo.InvariantCulture);
                attrs[SpanAttributes.CostEur] = "0";
                attrs[SpanAttributes.RouteReason] = "local";
            }
            else
            {
                attrs[SpanAttributes.ExecutorId] = "exec-" + (i % 7).ToString(CultureInfo.InvariantCulture);
                attrs[SpanAttributes.SubjectId] = "mission-" + (i % 300).ToString(CultureInfo.InvariantCulture);
            }

            var startedAt = Now.AddSeconds(-1 - (long)i * (15L * 86400 - 2) / count);
            var id = i.ToString("x8", CultureInfo.InvariantCulture);
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$trace", "t" + id);
            command.Parameters.AddWithValue("$span", "s" + id);
            command.Parameters.AddWithValue("$kind", model ? SpanKinds.ModelCall : SpanKinds.ExecutorCall);
            command.Parameters.AddWithValue("$started", startedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$duration", 50L + i % 400);
            command.Parameters.AddWithValue("$attrs", JsonSerializer.Serialize(attrs));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
