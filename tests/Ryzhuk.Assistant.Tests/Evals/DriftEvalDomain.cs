using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Evals;

/// <summary>
/// EVALS1128C (FEATO3): the drift cards the real <see cref="DriftSentinel"/> raises over a real <see cref="SpanStore"/> in a temp directory, with a
/// fixed clock. <c>input</c> is the Italian description; <c>expect</c>: <c>baseDays</c> (0 to 14: how many of the 14 base days are seeded),
/// <c>baseFailed</c> / <c>lastFailed</c> (0 to 15: failed executor calls of the 15 a day; with the 5 ok model calls that are counted too, each failed call is 5 points of error rate),
/// <c>baseDurationMs</c> / <c>lastDurationMs</c> (duration of the 5 ok local model calls a day, default 100) and <c>expectCards</c> (the exact set of
/// card ids, may be empty); optional <c>expectText</c> (a fragment of one card text). The ids, the texts, the thresholds and the base length all
/// come from the production sentinel, nothing is recomputed here.
/// </summary>
internal sealed class DriftEvalDomain : IEvalDomain
{
    private const int ExecutorCallsPerDay = 15;
    private const int ModelCallsPerDay = 5;
    // The size of the base the cases may seed; deliberately not read from the sentinel, so a changed BaseDays shows as a red case.
    private const int MaxSeededBaseDays = 14;
    private const int DefaultDurationMs = 100;
    private const int MaxDurationMs = 100000;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    public string Category => "drift";

    public Task<EvalGrade> RunAsync(EvalCase c, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var expect = c.Expect;
        if (!EvalTestDomains.TryInt(expect, "baseDays", out var baseDays) || baseDays is < 0 or > MaxSeededBaseDays)
        {
            return Task.FromResult(EvalDomains.Fail("expect.baseDays missing or outside 0.." + MaxSeededBaseDays));
        }

        if (!EvalTestDomains.TryInt(expect, "baseFailed", out var baseFailed) || !EvalTestDomains.TryInt(expect, "lastFailed", out var lastFailed)
            || baseFailed is < 0 or > ExecutorCallsPerDay || lastFailed is < 0 or > ExecutorCallsPerDay)
        {
            return Task.FromResult(EvalDomains.Fail("expect.baseFailed and lastFailed must be 0.." + ExecutorCallsPerDay));
        }

        var baseDuration = DefaultDurationMs;
        var lastDuration = DefaultDurationMs;
        if ((EvalTestDomains.Has(expect, "baseDurationMs") && !EvalTestDomains.TryInt(expect, "baseDurationMs", out baseDuration))
            || (EvalTestDomains.Has(expect, "lastDurationMs") && !EvalTestDomains.TryInt(expect, "lastDurationMs", out lastDuration))
            || baseDuration is < 1 or > MaxDurationMs || lastDuration is < 1 or > MaxDurationMs)
        {
            return Task.FromResult(EvalDomains.Fail("durations must be 1.." + MaxDurationMs));
        }

        if (!expect.TryGetProperty("expectCards", out var cards) || cards.ValueKind != JsonValueKind.Array)
        {
            return Task.FromResult(EvalDomains.Fail("expect.expectCards missing"));
        }

        var wanted = new List<string>();
        foreach (var card in cards.EnumerateArray())
        {
            if (card.ValueKind != JsonValueKind.String)
            {
                return Task.FromResult(EvalDomains.Fail("expect.expectCards must hold strings"));
            }

            wanted.Add(card.GetString() ?? "");
        }

        var root = Path.Combine(Path.GetTempPath(), "rz-eval-drift-" + Guid.NewGuid().ToString("n"));
        try
        {
            Directory.CreateDirectory(root);
            var store = new SpanStore(new AssistantDataPaths(root));
            Seed(store, 0, lastFailed, lastDuration);
            for (var day = 1; day <= baseDays; day++)
            {
                Seed(store, day, baseFailed, baseDuration);
            }

            var signals = new DriftSentinel(store, new FixedClock(Now)).Evaluate();
            var observed = signals.Select(s => s.Id).Order(StringComparer.Ordinal).ToArray();
            var expected = wanted.Order(StringComparer.Ordinal).ToArray();
            if (!observed.SequenceEqual(expected, StringComparer.Ordinal))
            {
                return Task.FromResult(EvalDomains.Fail($"cards [{string.Join(",", observed)}], expected [{string.Join(",", expected)}]"));
            }

            if (EvalDomains.TryString(expect, "expectText", out var text) && !signals.Any(s => s.Text.Contains(text, StringComparison.Ordinal)))
            {
                return Task.FromResult(EvalDomains.Fail("no card text contains '" + EvalGraders.Truncate(text) + "': " + string.Join(" | ", signals.Select(s => s.Text))));
            }

            return Task.FromResult(new EvalGrade(true, $"{signals.Count} card(s)"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TestDirectories.DeleteRecursive(root);
        }
    }

    /// <summary>One day (0 = the last 24 hours): 15 executor calls with <paramref name="failed"/> failed, plus 5 ok local model calls with 100 output tokens.</summary>
    private static void Seed(SpanStore store, int day, int failed, int durationMs)
    {
        var index = 0;
        void Add(string kind, string outcome, long duration, Dictionary<string, string> extra)
        {
            extra[SpanAttributes.Outcome] = outcome;
            var id = $"{day:x2}{index++:x4}";
            // The middle of the day's window, spread by the second so every span stays inside it.
            store.Insert(new SpanRecord("t" + id, "s" + id, null, kind, Now.AddDays(-day).AddHours(-12).AddSeconds(index), duration, extra));
        }

        for (var i = 0; i < ExecutorCallsPerDay; i++)
        {
            Add(SpanKinds.ExecutorCall, i < failed ? "failed" : "completed", 10, []);
        }

        for (var i = 0; i < ModelCallsPerDay; i++)
        {
            Add(SpanKinds.ModelCall, "ok", durationMs, new Dictionary<string, string>
            {
                [SpanAttributes.GenAiSystem] = DriftSentinel.LocalSystem,
                [SpanAttributes.OutputTokens] = 100.ToString(CultureInfo.InvariantCulture),
            });
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
