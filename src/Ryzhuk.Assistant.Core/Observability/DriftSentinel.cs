using System.Globalization;

namespace Ryzhuk.Assistant.Core.Observability;

/// <summary>One drift signal: a fixed card id and a fixed Italian text made of numbers only (never a span attribute).</summary>
public sealed record DriftSignal(string Id, string Text);

/// <summary>
/// FEATO3: read-only drift sentinel over the span store. It compares the last 24 hours with the median of the 14 24-hour windows before them,
/// for three metrics: the error rate of executor and model calls, the p95 duration of local model answers and their mean output tokens.
/// A metric is judged only when the last day and every one of the 14 base windows have a sample; thresholds are fixed constants.
/// </summary>
public sealed class DriftSentinel(SpanStore spans, TimeProvider clock)
{
    public const string ErrorsId = "drift:errors";
    public const string LatencyId = "drift:latency";
    public const string TokensId = "drift:tokens";

    public const int BaseDays = 14;
    public const double RatioThreshold = 2.0;
    public const double ErrorPointsThreshold = 5.0;
    public const string LocalSystem = "ollama";

    private const string Cancelled = "cancelled";
    private const double LatencyPercentile = 0.95;

    private static readonly string[] Kinds = [SpanKinds.ExecutorCall, SpanKinds.ModelCall];

    public IReadOnlyList<DriftSignal> Evaluate()
    {
        var now = clock.GetUtcNow();
        var since = now.AddDays(-(BaseDays + 1));
        var windows = new List<DriftSample>[BaseDays + 1];
        for (var i = 0; i < windows.Length; i++)
        {
            windows[i] = [];
        }

        foreach (var span in spans.ListDriftSamplesSince(since, Kinds))
        {
            // Window 0 = [now-24h, now), window k = the 24 hours that end k days before it; anything not older than now is ignored.
            var age = now - span.StartedAt;
            if (age <= TimeSpan.Zero || age > TimeSpan.FromDays(BaseDays + 1))
            {
                continue;
            }

            windows[(int)((age.Ticks - 1) / TimeSpan.TicksPerDay)].Add(span);
        }

        var signals = new List<DriftSignal>();
        var errors = Series(windows, ErrorRate);
        if (errors is { } e && e.Last >= RatioThreshold * e.Median && e.Last - e.Median >= ErrorPointsThreshold)
        {
            signals.Add(new DriftSignal(ErrorsId, "Da ieri gli errori di esecutori e modelli sono passati dal " + Percent(e.Median) + "% al " + Percent(e.Last) + "%"));
        }

        var latency = Series(windows, LocalP95);
        if (latency is { } l && l.Median > 0 && l.Last >= RatioThreshold * l.Median)
        {
            signals.Add(new DriftSignal(LatencyId, "Da ieri le risposte locali sono " + Times(l.Last / l.Median) + " volte più lente del solito"));
        }

        var tokens = Series(windows, LocalMeanTokens);
        if (tokens is { } t && t.Median > 0 && t.Last >= RatioThreshold * t.Median)
        {
            signals.Add(new DriftSignal(TokensId, "Da ieri le risposte locali usano " + Times(t.Last / t.Median) + " volte più token del solito"));
        }

        return signals;
    }

    private static (double Last, double Median)? Series(List<DriftSample>[] windows, Func<List<DriftSample>, double?> metric)
    {
        var values = new double[windows.Length];
        for (var i = 0; i < windows.Length; i++)
        {
            if (metric(windows[i]) is not { } value)
            {
                return null;
            }

            values[i] = value;
        }

        return (values[0], Median(values[1..]));
    }

    /// <summary>Failed share (0..100) of the executor and model calls that have an outcome other than cancelled.</summary>
    private static double? ErrorRate(List<DriftSample> window)
    {
        int total = 0, failed = 0;
        foreach (var span in window)
        {
            if (span.Outcome is not { } outcome || outcome == Cancelled)
            {
                continue;
            }

            total++;
            if (!IsGoodOutcome(outcome))
            {
                failed++;
            }
        }

        return total == 0 ? null : 100.0 * failed / total;
    }

    /// <summary>The same outcome set <see cref="SpanStore.ListFailedSince"/> treats as "went well".</summary>
    private static bool IsGoodOutcome(string outcome) =>
        outcome is "ok" or "completed" or "running" or "paused" or "draft" or "awaitingapproval" or "approval_required" or "submitted";

    /// <summary>Nearest-rank p95 of the durations of the ok local model calls.</summary>
    private static double? LocalP95(List<DriftSample> window)
    {
        var durations = window.Where(IsLocalAnswer).Select(s => s.DurationMs).Order().ToArray();
        if (durations.Length == 0)
        {
            return null;
        }

        var rank = (int)Math.Ceiling(LatencyPercentile * durations.Length);
        return durations[Math.Clamp(rank, 1, durations.Length) - 1];
    }

    /// <summary>Mean output tokens of the ok local model calls that recorded some.</summary>
    private static double? LocalMeanTokens(List<DriftSample> window)
    {
        var tokens = window.Where(IsLocalAnswer).Select(s => s.OutputTokens).Where(n => n > 0).ToArray();
        return tokens.Length == 0 ? null : tokens.Average();
    }

    private static bool IsLocalAnswer(DriftSample span) =>
        span.Kind == SpanKinds.ModelCall && span.System == LocalSystem && span.Outcome == "ok";

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    private static string Percent(double value) => Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>The whole number of times (the integer part of the ratio).</summary>
    private static string Times(double ratio) => ((long)Math.Floor(ratio)).ToString(CultureInfo.InvariantCulture);
}
