using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-030: the per-model view over the agent-activity store (read-only aggregation, no invented data). One temp database per test.</summary>
public sealed class ModelActivityStoreTests : IDisposable
{
    private const string Sonnet = "claude-sonnet-5-5";
    private const string Mystery = "mystery-model";

    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-model-activity-" + Guid.NewGuid().ToString("n"));
    private readonly string _dbPath;

    public ModelActivityStoreTests()
    {
        Directory.CreateDirectory(_base);
        _dbPath = Path.Combine(_base, "agent-activity.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static AgentPriceList Prices => AgentPriceList.Default;

    private SqliteAgentActivityStore NewStore() => new(_dbPath);

    private static TokenUsage Usage(long? input = null, long? output = null, long? cr = null, long? thinking = null) =>
        new(input, output, null, null, cr, thinking);

    private static ApiCallRecord Call(string messageId, string runId, string? model, TokenUsage usage, DateTimeOffset? at = null) =>
        new(messageId, runId, model, at ?? T0, usage);

    /// <summary>Stores one run (its own session) with the given calls; the run lasts from <paramref name="start"/> for <paramref name="duration"/>.</summary>
    private void AddRun(SqliteAgentActivityStore store, string runId, TimeSpan duration, params ApiCallRecord[] calls)
    {
        var start = T0;
        var batch = new TranscriptBatch(
            calls,
            [],
            [],
            new SessionObservation("sess-" + runId, "Ryzhuk-Assistant", "task/030-model-costs", "2.1.0", start, start + duration),
            new RunObservation(runId, "sess-" + runId, "main", null, null, Sonnet, start, start + duration, RunOutcome.Completed),
            []);
        store.ApplyBatch(batch, new ScannedFileState(runId + ".jsonl", 10, T0, 10), Prices);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void EmptyStore_HasNoModelsAndNullTotals()
    {
        var report = NewStore().GetModelActivity(null, null);

        Assert.Empty(report.Models);
        Assert.Equal(0, report.Totals.ApiCalls);
        Assert.Equal(0, report.Totals.Runs);
        Assert.Null(report.Totals.Model);
        Assert.Null(report.Totals.Tokens.Input.Total);
        Assert.Equal(0, report.Totals.Tokens.Input.KnownCalls);
        Assert.Null(report.Totals.Cost.EstimatedUsd);
        Assert.Equal(new RunDurationStats(0, null, null, null, null), report.Totals.RunDurationMs);
    }

    [Fact]
    public void GroupsByModel_NullAndBlankAreUnknown_NewestActivityFirst()
    {
        var store = NewStore();
        AddRun(store, "r1", TimeSpan.FromSeconds(10), Call("m1", "r1", Sonnet, Usage(input: 10), T0), Call("m2", "r1", Sonnet, Usage(input: 20), T0.AddHours(1)));
        AddRun(store, "r2", TimeSpan.FromSeconds(10), Call("m3", "r2", Mystery, Usage(input: 5), T0.AddHours(2)));
        AddRun(store, "r3", TimeSpan.FromSeconds(10), Call("m4", "r3", null, Usage(input: 1), T0.AddHours(3)), Call("m5", "r3", "   ", Usage(input: 2), T0.AddHours(-1)));

        var report = store.GetModelActivity(null, null);

        Assert.Equal(["unknown", Mystery, Sonnet], report.Models.Select(m => m.Model!).ToArray());
        Assert.Equal([2, 1, 2], report.Models.Select(m => m.ApiCalls).ToArray());
        Assert.Equal(T0.AddHours(3), report.Models[0].LastCallAt);
        Assert.Equal(3, report.Models[0].Tokens.Input.Total);
        Assert.Equal(5, report.Totals.ApiCalls);
        Assert.Equal(3, report.Totals.Runs);
    }

    [Fact]
    public void TokenSums_UnknownIsNullNeverZero_WithKnownCallCounts()
    {
        var store = NewStore();
        AddRun(
            store,
            "r1",
            TimeSpan.FromSeconds(10),
            Call("m1", "r1", Sonnet, Usage(input: 10, output: null)),
            Call("m2", "r1", Sonnet, Usage(input: 5, output: 7)),
            Call("m3", "r1", Sonnet, Usage(input: null, output: null, cr: 0)));

        var tokens = Assert.Single(store.GetModelActivity(null, null).Models).Tokens;

        Assert.Equal(new TokenSum(15, 2), tokens.Input);
        Assert.Equal(new TokenSum(7, 1), tokens.Output);
        Assert.Equal(new TokenSum(0, 1), tokens.CacheRead);
        Assert.Equal(new TokenSum(null, 0), tokens.CacheWrite5m);
        Assert.Equal(new TokenSum(null, 0), tokens.CacheWrite1h);
        Assert.Equal(new TokenSum(null, 0), tokens.Thinking);
    }

    [Fact]
    public void Cost_NullWithoutPrice_DistinctSourcesAndVersionsOfPricedCallsOnly()
    {
        var store = NewStore();
        AddRun(store, "r1", TimeSpan.FromSeconds(10), Call("m1", "r1", Sonnet, Usage(input: 1000, output: 500)), Call("m2", "r1", Sonnet, Usage(input: 1000, output: 500)));
        AddRun(store, "r2", TimeSpan.FromSeconds(10), Call("m3", "r2", Mystery, Usage(input: 1000, output: 500)));

        var report = store.GetModelActivity(null, null);

        var sonnet = report.Models.Single(m => m.Model == Sonnet);
        Assert.NotNull(sonnet.Cost.EstimatedUsd);
        Assert.Equal(2, sonnet.Cost.CostKnownCalls);
        Assert.Equal(["estimated-price-list"], sonnet.Cost.CostSources);
        Assert.Equal([Prices.Version], sonnet.Cost.PriceListVersions);

        var mystery = report.Models.Single(m => m.Model == Mystery);
        Assert.Null(mystery.Cost.EstimatedUsd);
        Assert.Equal(0, mystery.Cost.CostKnownCalls);
        Assert.Equal(["unknown"], mystery.Cost.CostSources);
        Assert.Empty(mystery.Cost.PriceListVersions);

        Assert.Equal(sonnet.Cost.EstimatedUsd, report.Totals.Cost.EstimatedUsd);
        Assert.Equal(2, report.Totals.Cost.CostKnownCalls);
        Assert.Equal(["estimated-price-list", "unknown"], report.Totals.Cost.CostSources);
        Assert.Equal([Prices.Version], report.Totals.Cost.PriceListVersions);
    }

    [Fact]
    public void RunDuration_NearestRankStats_RunsWithoutEndAreExcluded()
    {
        var store = NewStore();
        var seconds = new[] { 10, 20, 30, 40, 100 };
        for (var i = 0; i < seconds.Length; i++)
        {
            AddRun(store, $"r{i}", TimeSpan.FromSeconds(seconds[i]), Call($"m{i}", $"r{i}", Sonnet, Usage(input: 1)));
        }

        AddRun(store, "open", TimeSpan.FromSeconds(500), Call("mo", "open", Sonnet, Usage(input: 1)));
        Exec("UPDATE agent_runs SET ended_at = NULL WHERE id = 'open'");

        var model = Assert.Single(store.GetModelActivity(null, null).Models);

        Assert.Equal(6, model.Runs);
        Assert.Equal(new RunDurationStats(5, 40_000, 30_000, 100_000, 100_000), model.RunDurationMs);
    }

    [Fact]
    public void RunDuration_RunWithoutAnyKnownDuration_HasCountZeroAndNullStats()
    {
        var store = NewStore();
        AddRun(store, "open", TimeSpan.FromSeconds(5), Call("m1", "open", Sonnet, Usage(input: 1)));
        Exec("UPDATE agent_runs SET ended_at = NULL WHERE id = 'open'");

        var model = Assert.Single(store.GetModelActivity(null, null).Models);

        Assert.Equal(1, model.Runs);
        Assert.Equal(new RunDurationStats(0, null, null, null, null), model.RunDurationMs);
    }

    [Fact]
    public void RunUsingSeveralModels_IsAttributedToEachButCountedOnceInTotals()
    {
        var store = NewStore();
        AddRun(
            store,
            "r1",
            TimeSpan.FromSeconds(60),
            Call("m1", "r1", Sonnet, Usage(input: 1)),
            Call("m2", "r1", Sonnet, Usage(input: 1)),
            Call("m3", "r1", Mystery, Usage(input: 1)));

        var report = store.GetModelActivity(null, null);

        Assert.All(report.Models, m =>
        {
            Assert.Equal(1, m.Runs);
            Assert.Equal(1, m.RunDurationMs.Count);
            Assert.Equal(60_000, m.RunDurationMs.Avg);
        });
        Assert.Equal(1, report.Totals.Runs);
        Assert.Equal(new RunDurationStats(1, 60_000, 60_000, 60_000, 60_000), report.Totals.RunDurationMs);
    }

    [Fact]
    public void Range_FiltersCallsInclusively_RunsFollowTheCallsInRange()
    {
        var store = NewStore();
        AddRun(
            store,
            "r1",
            TimeSpan.FromSeconds(10),
            Call("m1", "r1", Sonnet, Usage(input: 1), T0),
            Call("m2", "r1", Sonnet, Usage(input: 10), T0.AddDays(2)));
        AddRun(store, "r2", TimeSpan.FromSeconds(10), Call("m3", "r2", Sonnet, Usage(input: 100), T0.AddDays(1)));

        var middle = store.GetModelActivity(T0.AddHours(12), T0.AddHours(36)).Models.Single();
        var fromOnly = store.GetModelActivity(T0.AddDays(1), null).Models.Single();
        var toOnly = store.GetModelActivity(null, T0).Models.Single();

        Assert.Equal((1, 1, 100L), (middle.ApiCalls, middle.Runs, middle.Tokens.Input.Total ?? -1));
        Assert.Equal((2, 2, 110L), (fromOnly.ApiCalls, fromOnly.Runs, fromOnly.Tokens.Input.Total ?? -1));
        Assert.Equal((1, 1, 1L), (toOnly.ApiCalls, toOnly.Runs, toOnly.Tokens.Input.Total ?? -1));
        Assert.Empty(store.GetModelActivity(T0.AddDays(10), null).Models);
    }

    [Fact]
    public void Totals_SumAcrossModels()
    {
        var store = NewStore();
        AddRun(store, "r1", TimeSpan.FromSeconds(10), Call("m1", "r1", Sonnet, Usage(input: 10, output: 1)));
        AddRun(store, "r2", TimeSpan.FromSeconds(30), Call("m2", "r2", Mystery, Usage(input: 5)));

        var report = store.GetModelActivity(null, null);

        Assert.Null(report.Totals.Model);
        Assert.Equal(2, report.Totals.ApiCalls);
        Assert.Equal(2, report.Totals.Runs);
        Assert.Equal(new TokenSum(15, 2), report.Totals.Tokens.Input);
        Assert.Equal(new TokenSum(1, 1), report.Totals.Tokens.Output);
        Assert.Equal(new RunDurationStats(2, 20_000, 10_000, 30_000, 30_000), report.Totals.RunDurationMs);
    }

    [Fact]
    public void Latency_IsNeverInventedPerCall()
    {
        var store = NewStore();
        AddRun(store, "r1", TimeSpan.FromSeconds(10), Call("m1", "r1", Sonnet, Usage(input: 1)));

        var report = store.GetModelActivity(null, null);

        Assert.All(report.Models.Append(report.Totals), m =>
        {
            Assert.Null(m.LatencyPerCall);
            Assert.Equal("not_recorded", m.LatencySource);
        });
    }
}
