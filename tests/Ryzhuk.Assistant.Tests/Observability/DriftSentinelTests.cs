using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Observability;

/// <summary>FEATO3: the drift sentinel over a real SpanStore in a temp directory and an injected clock; production thresholds, no options.</summary>
public sealed class DriftSentinelTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-drift-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    [Fact]
    public void Fewer_than_14_days_gives_no_signal()
    {
        var s = NewScenario();
        for (var day = 1; day <= 13; day++)
        {
            s.Populate(day);
        }

        s.Populate(0, errors: 9, durations: [400, 400, 400, 400, 400], outTokens: 900);
        Assert.True(s.Evaluate().Count == 0, "13 base days must give no signal, observed: " + s.Observed());

        // Control: the same data with the 14th base day does signal (the test above is not vacuous).
        s.Populate(14);
        var ids = s.Evaluate().Select(x => x.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.True(ids.SequenceEqual(["drift:errors", "drift:latency", "drift:tokens"]), "14 base days must signal all three, observed: " + s.Observed());
    }

    [Fact]
    public void Normal_day_gives_no_signal()
    {
        var s = NewScenario();
        for (var day = 0; day <= 14; day++)
        {
            s.Populate(day);
        }

        Assert.True(s.Evaluate().Count == 0, "observed: " + s.Observed());
        Assert.Empty(NewScenario().Evaluate());
    }

    [Fact]
    public void Error_rate_threshold()
    {
        var s = NewScenario();
        s.PopulateBase(errors: 2);
        s.Populate(0, errors: 9);
        var signal = Assert.Single(s.Evaluate());
        Assert.Equal("drift:errors", signal.Id);
        Assert.Equal("Da ieri gli errori di esecutori e modelli sono passati dal 2% al 9%", signal.Text);

        var small = NewScenario();
        small.PopulateBase(errors: 1);
        small.Populate(0, errors: 3);
        Assert.True(small.Evaluate().Count == 0, "3x but under +5 points must not signal, observed: " + small.Observed());

        // 7 failed of 100 counted calls plus 40 cancelled: cancelled is neither an error nor a sample (counted as a sample it would be 7/140 = 5%).
        var cancelled = NewScenario();
        cancelled.PopulateBase(errors: 2);
        cancelled.Populate(0, errors: 7);
        for (var i = 0; i < 40; i++)
        {
            cancelled.Add(0, SpanKinds.ExecutorCall, "cancelled", 10);
        }

        var cancelledSignal = Assert.Single(cancelled.Evaluate());
        Assert.Equal("drift:errors", cancelledSignal.Id);
        Assert.Equal("Da ieri gli errori di esecutori e modelli sono passati dal 2% al 7%", cancelledSignal.Text);
    }

    [Fact]
    public void Latency_threshold()
    {
        var s = NewScenario();
        s.PopulateBase();
        s.Populate(0, durations: [200, 200, 200, 200, 200]);
        var signal = Assert.Single(s.Evaluate());
        Assert.Equal("drift:latency", signal.Id);
        Assert.Equal("Da ieri le risposte locali sono 2 volte più lente del solito", signal.Text);

        var under = NewScenario();
        under.PopulateBase();
        under.Populate(0, durations: [190, 190, 190, 190, 190]);
        Assert.True(under.Evaluate().Count == 0, "1.9x must not signal, observed: " + under.Observed());

        // Nearest-rank p95 of 20 samples is the 19th: one slow outlier is not the p95, two are.
        var outlier = NewScenario();
        outlier.PopulateBase();
        outlier.Populate(0, durations: [.. Enumerable.Repeat(100, 19), 1000]);
        Assert.True(outlier.Evaluate().Count == 0, "one outlier in 20 must not move the p95, observed: " + outlier.Observed());
        var two = NewScenario();
        two.PopulateBase();
        two.Populate(0, durations: [.. Enumerable.Repeat(100, 18), 1000, 1000]);
        Assert.Equal("Da ieri le risposte locali sono 10 volte più lente del solito", Assert.Single(two.Evaluate()).Text);

        // Cache spans (no gen_ai.system) and non-ok spans are not local responses.
        var excluded = NewScenario();
        excluded.PopulateBase();
        excluded.Populate(0);
        for (var i = 0; i < 10; i++)
        {
            excluded.Add(0, SpanKinds.ModelCall, "ok", 9000, system: null, outTokens: 9000);
            excluded.Add(0, SpanKinds.ModelCall, "ok", 9000, system: "anthropic", outTokens: 9000);
            excluded.Add(0, SpanKinds.ModelCall, "failed", 9000, outTokens: 9000);
        }

        Assert.DoesNotContain(excluded.Evaluate(), x => x.Id is "drift:latency" or "drift:tokens");
    }

    [Fact]
    public void Tokens_threshold()
    {
        var s = NewScenario();
        s.PopulateBase();
        s.Populate(0, outTokens: 300);
        var signal = Assert.Single(s.Evaluate());
        Assert.Equal("drift:tokens", signal.Id);
        Assert.Equal("Da ieri le risposte locali usano 3 volte più token del solito", signal.Text);

        // Answers without recorded tokens (missing or 0) are left out of the mean, not counted as 0: in every base day they would pull the
        // base mean from 100 to under 8 and make a normal last day look like drift.
        var noTokens = NewScenario();
        noTokens.PopulateBase();
        for (var day = 1; day <= 14; day++)
        {
            for (var i = 0; i < 30; i++)
            {
                noTokens.Add(day, SpanKinds.ModelCall, "ok", 100, outTokens: null);
                noTokens.Add(day, SpanKinds.ModelCall, "ok", 100, outTokens: 0);
            }
        }

        noTokens.Populate(0);
        Assert.DoesNotContain(noTokens.Evaluate(), x => x.Id == "drift:tokens");
        Assert.True(noTokens.Evaluate().Count == 0, "observed: " + noTokens.Observed());

        var under = NewScenario();
        under.PopulateBase();
        under.Populate(0, outTokens: 199);
        Assert.True(under.Evaluate().Count == 0, "1.99x must not signal, observed: " + under.Observed());
    }

    [Fact]
    public void Uses_injected_clock()
    {
        var s = NewScenario();
        s.PopulateBase(errors: 2);
        s.Populate(0, errors: 9);
        Assert.Equal("drift:errors", Assert.Single(s.Evaluate()).Id);

        s.Clock.Set(Now.AddDays(1));
        Assert.True(s.Evaluate().Count == 0, "one day later the window moves (no sample in the last day), observed: " + s.Observed());

        s.Clock.Set(Now);
        Assert.Equal("drift:errors", Assert.Single(s.Evaluate()).Id);
    }

    [Fact]
    public void Card_carries_no_span_text()
    {
        const string SubjectMarker = "SUBJ-MARKER-1";
        const string ModelMarker = "MODEL-MARKER-2";
        const string ExecutorMarker = "EXEC-MARKER-3";
        var s = NewScenario();
        s.PopulateBase(errors: 2);
        s.Populate(0, errors: 9, outTokens: 300, durations: [200, 200, 200, 200, 200]);
        s.Add(0, SpanKinds.ModelCall, "failed", 50, model: ModelMarker, subject: SubjectMarker, executor: ExecutorMarker);

        var signals = s.Evaluate();
        Assert.True(signals.Count == 3, "observed: " + s.Observed());
        foreach (var signal in signals)
        {
            foreach (var marker in new[] { SubjectMarker, ModelMarker, ExecutorMarker })
            {
                Assert.DoesNotContain(marker, signal.Id, StringComparison.Ordinal);
                Assert.DoesNotContain(marker, signal.Text, StringComparison.Ordinal);
            }

            Assert.Matches(new Regex(@"^drift:(errors|latency|tokens)$", RegexOptions.CultureInvariant), signal.Id);
            Assert.Matches(new Regex(@"^Da ieri [a-zà-ù ]+ (\d+% al \d+%|\d+ volte [a-zà-ù ]+ del solito)$", RegexOptions.CultureInvariant), signal.Text);
        }
    }

    [Fact]
    public void Unreadable_rows_are_skipped_never_thrown()
    {
        var s = NewScenario();
        s.PopulateBase(errors: 2);
        s.Populate(0, errors: 9);
        s.Flush();
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = s.Paths.DatabasePath }.ToString()))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO trace_spans (trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json) VALUES ('t', 'bad1', NULL, 'executor_call', $at, 5, 'not json'), ('t', 'bad2', NULL, 'executor_call', 'not a date', 5, '{}')";
            command.Parameters.AddWithValue("$at", Now.AddHours(-1).UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }

        Assert.Equal("drift:errors", Assert.Single(s.Evaluate()).Id);
    }

    [Fact]
    public void Non_string_attribute_values_are_absent_never_counted()
    {
        // A normal 15 days; on the last day add rows whose attributes are valid JSON but not text. Counted, they would raise the error
        // rate (outcome true/1 read as "1" = not a good outcome) and the mean output tokens (numeric 900): so they must read as absent.
        var s = NewScenario();
        for (var day = 0; day <= 14; day++)
        {
            s.Populate(day);
        }

        s.Flush();
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = s.Paths.DatabasePath }.ToString()))
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO trace_spans (trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json) VALUES ('t', $id, NULL, $kind, $at, 10, $attrs)";
            var at = Now.AddHours(-12).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            var attrsByKind = new (string Kind, string Attrs)[]
            {
                (SpanKinds.ExecutorCall, "{\"ryzhuk.outcome\":true}"),
                (SpanKinds.ExecutorCall, "{\"ryzhuk.outcome\":1}"),
                (SpanKinds.ExecutorCall, "{\"ryzhuk.outcome\":null}"),
                (SpanKinds.ModelCall, "{\"ryzhuk.outcome\":\"ok\",\"gen_ai.system\":\"ollama\",\"gen_ai.usage.output_tokens\":900}"),
                (SpanKinds.ModelCall, "{\"ryzhuk.outcome\":\"ok\",\"gen_ai.system\":true,\"gen_ai.usage.output_tokens\":\"900\"}"),
            };
            for (var i = 0; i < 60; i++)
            {
                var (kind, attrs) = attrsByKind[i % attrsByKind.Length];
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$id", "odd" + i.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$kind", kind);
                command.Parameters.AddWithValue("$at", at);
                command.Parameters.AddWithValue("$attrs", attrs);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        Assert.True(s.Evaluate().Count == 0, "non-string attributes must not count, observed: " + s.Observed());
    }

    private Scenario NewScenario() => new(Path.Combine(_root, Guid.NewGuid().ToString("n")));

    private sealed class Scenario
    {
        private readonly List<SpanRecord> _pending = [];
        private int _next;

        public Scenario(string root)
        {
            Directory.CreateDirectory(root);
            Paths = new AssistantDataPaths(root);
            Store = new SpanStore(Paths);
            Clock = new MutableClock(Now);
            Sentinel = new DriftSentinel(Store, Clock);
        }

        public AssistantDataPaths Paths { get; }

        public SpanStore Store { get; }

        public MutableClock Clock { get; }

        public DriftSentinel Sentinel { get; }

        public IReadOnlyList<DriftSignal> Evaluate()
        {
            Flush();
            return Sentinel.Evaluate();
        }

        public string Observed() => string.Join(" | ", Evaluate().Select(x => x.Id + ":" + x.Text));

        /// <summary>Days 1..14 before the last day, all alike.</summary>
        public void PopulateBase(int errors = 2)
        {
            for (var day = 1; day <= 14; day++)
            {
                Populate(day, errors);
            }
        }

        /// <summary>
        /// One day (0 = the last 24 hours, 1 = the 24 hours before, ...): 100 spans in all, <paramref name="errors"/> of them failed executor
        /// calls and the rest completed ones, plus one ok local model call per entry of <paramref name="durations"/>.
        /// </summary>
        public void Populate(int day, int errors = 2, int[]? durations = null, int outTokens = 100)
        {
            durations ??= [100, 100, 100, 100, 100];
            var executors = 100 - durations.Length;
            for (var i = 0; i < executors; i++)
            {
                Add(day, SpanKinds.ExecutorCall, i < errors ? "failed" : "completed", 10);
            }

            foreach (var duration in durations)
            {
                Add(day, SpanKinds.ModelCall, "ok", duration, outTokens: outTokens);
            }
        }

        public void Add(int day, string kind, string outcome, long durationMs, string? system = "ollama", int? outTokens = null, string? model = null, string? subject = null, string? executor = null)
        {
            var attrs = new Dictionary<string, string> { [SpanAttributes.Outcome] = outcome };
            if (system is not null)
            {
                attrs[SpanAttributes.GenAiSystem] = system;
            }

            if (outTokens is { } tokens)
            {
                attrs[SpanAttributes.OutputTokens] = tokens.ToString(CultureInfo.InvariantCulture);
            }

            if (model is not null)
            {
                attrs[SpanAttributes.RequestModel] = model;
            }

            if (subject is not null)
            {
                attrs[SpanAttributes.SubjectId] = subject;
            }

            if (executor is not null)
            {
                attrs[SpanAttributes.ExecutorId] = executor;
            }

            // The middle of the day's window, spread by the second so the spans stay inside it.
            var startedAt = Now.AddDays(-day).AddHours(-12).AddSeconds(_next % 3000);
            var id = (++_next).ToString("x8", CultureInfo.InvariantCulture);
            _pending.Add(new SpanRecord("t" + id, "s" + id, null, kind, startedAt, durationMs, attrs));
        }

        /// <summary>Test-only bulk write of the buffered spans in one transaction (SpanStore.Insert opens one connection per span, which is slow in volume).</summary>
        public void Flush()
        {
            if (_pending.Count == 0)
            {
                return;
            }

            using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Paths.DatabasePath }.ToString());
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR REPLACE INTO trace_spans (trace_id, span_id, parent_id, kind, started_at, duration_ms, attrs_json) VALUES ($trace, $span, NULL, $kind, $started, $duration, $attrs)";
            foreach (var span in _pending)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$trace", span.TraceId);
                command.Parameters.AddWithValue("$span", span.SpanId);
                command.Parameters.AddWithValue("$kind", span.Kind);
                command.Parameters.AddWithValue("$started", span.StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$duration", span.DurationMs);
                command.Parameters.AddWithValue("$attrs", JsonSerializer.Serialize(span.Attributes));
                command.ExecuteNonQuery();
            }

            transaction.Commit();
            _pending.Clear();
        }
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Set(DateTimeOffset value) => _now = value;
    }
}
