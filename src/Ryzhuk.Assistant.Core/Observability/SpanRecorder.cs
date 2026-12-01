using System.Diagnostics;
using System.Globalization;

namespace Ryzhuk.Assistant.Core.Observability;

/// <summary>Tracing configuration. On by default (a local SQLite file, nothing leaves the machine); <c>RYZHUK_ASSISTANT_TRACING=0</c> turns it off.</summary>
public sealed record TracingOptions(bool Enabled)
{
    public const string EnabledVariable = "RYZHUK_ASSISTANT_TRACING";

    public static TracingOptions FromEnvironment() => From(Environment.GetEnvironmentVariable);

    public static TracingOptions From(Func<string, string?> read) =>
        new(!string.Equals(read(EnabledVariable)?.Trim(), "0", StringComparison.Ordinal));
}

/// <summary>
/// OBS1a: the exporter. An <see cref="ActivityListener"/> on <see cref="AssistantTelemetry.Source"/> only: when a span stops it writes the
/// kind, ids, timing and the ALLOWLISTED attributes to the <see cref="SpanStore"/>. Display name, events, baggage and non-allowlisted tags
/// are never read. A store failure is swallowed: tracing must never break the work it observes.
/// </summary>
public sealed class SpanRecorder : IDisposable
{
    private readonly SpanStore _store;
    private readonly ActivityListener _listener;
    private readonly object _gate = new();
    private bool _disposed;
    private long _droppedSpans;

    public SpanRecorder(SpanStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, AssistantTelemetry.SourceName, StringComparison.Ordinal),
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = Record,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>Spans whose insert failed and were swallowed (best effort stays, but the loss is observable instead of silent).</summary>
    internal long DroppedSpans => Interlocked.Read(ref _droppedSpans);

    /// <summary>The recorder when tracing is on, else null: no listener is attached and spans stay free.</summary>
    public static SpanRecorder? StartIfEnabled(TracingOptions options, SpanStore store) => options.Enabled ? new SpanRecorder(store) : null;

    /// <summary>
    /// Detaches the listener and WAITS for the insert already in flight: <see cref="ActivityListener.Dispose"/> does not wait for a running
    /// <c>ActivityStopped</c> callback, and the listener is process-wide (it also sees spans of other hosts in the same process), so without
    /// the wait an insert could still hold <c>assistant.db</c> open after the host stopped and its data root could not be deleted.
    /// </summary>
    public void Dispose()
    {
        _listener.Dispose();
        lock (_gate)
        {
            _disposed = true;
        }
    }

    private void Record(Activity activity)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                Insert(activity);
            }
        }
    }

    private void Insert(Activity activity)
    {
        try
        {
            var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var tag in activity.TagObjects)
            {
                if (SpanAttributes.IsAllowed(tag.Key) && SpanAttributes.Sanitize(tag.Key, tag.Value) is { } clean)
                {
                    attributes[tag.Key] = clean;
                }
            }

            var kind = SpanKinds.All.Contains(activity.OperationName, StringComparer.Ordinal) ? activity.OperationName : SpanKinds.Unknown;
            _store.Insert(new SpanRecord(
                activity.TraceId.ToString(),
                activity.SpanId.ToString(),
                activity.ParentSpanId == default ? null : activity.ParentSpanId.ToString(),
                kind,
                new DateTimeOffset(activity.StartTimeUtc, TimeSpan.Zero),
                (long)Math.Round(activity.Duration.TotalMilliseconds, MidpointRounding.AwayFromZero),
                attributes));
        }
        catch (Exception)
        {
            // Tracing is best effort: the span is lost, but counted.
            Interlocked.Increment(ref _droppedSpans);
        }
    }
}
