using System.Collections.Concurrent;
using System.Threading.Channels;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>
/// Pub/sub in memoria per lo stream SSE di GET /events: ogni sottoscrittore (una
/// connessione HTTP) ha il proprio canale, cosi' un client lento non ne blocca un altro.
/// </summary>
public sealed class AssistantEventBus
{
    private const int MaxHistory = 2000;
    private readonly ConcurrentDictionary<Guid, Channel<EventEnvelope>> _subscribers = new();
    private readonly Queue<EventEnvelope> _history = new();
    private readonly object _historyLock = new();
    private readonly EventLogStore? _store;
    private long _sequence;

    /// <param name="store">Persistent log every published event is appended to (TASK-005 step 4); null keeps the bus memory-only (tests).</param>
    public AssistantEventBus(EventLogStore? store = null)
    {
        _store = store;
    }

    /// <summary>Per-subscriber queue bound: a reader that stalls loses its oldest events instead of growing memory without limit.</summary>
    public const int SubscriberQueueCapacity = 1024;

    private long _droppedEvents;

    /// <summary>Total events dropped (oldest first) across all subscribers of this bus because a queue was full.</summary>
    public long DroppedEventCount => Interlocked.Read(ref _droppedEvents);

    /// <summary>Bounded subscription for SSE streams and other best-effort readers: a stalled reader loses its oldest events (counted in <see cref="DroppedEventCount"/>).</summary>
    public IDisposable Subscribe(out ChannelReader<EventEnvelope> reader)
    {
        var id = Guid.NewGuid();
        // DropOldest keeps Publish non-blocking: TryWrite always succeeds and the displaced item is counted.
        var channel = Channel.CreateBounded<EventEnvelope>(
            new BoundedChannelOptions(SubscriberQueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            },
            _ => Interlocked.Increment(ref _droppedEvents));
        _subscribers[id] = channel;
        reader = channel.Reader;
        return new Subscription(this, id);
    }

    /// <summary>
    /// Unbounded subscription for INTERNAL durable consumers (audit replication, permission sync) that must never miss an
    /// envelope: Publish stays non-blocking and nothing is dropped, however long the consumer stalls. Never use it for a
    /// reader tied to a remote client (SSE): that one must stay bounded.
    /// </summary>
    public IDisposable SubscribeLossless(out ChannelReader<EventEnvelope> reader)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateUnbounded<EventEnvelope>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        _subscribers[id] = channel;
        reader = channel.Reader;
        return new Subscription(this, id);
    }

    /// <summary>
    /// Returns a bounded, oldest-to-newest view of events published during this process
    /// lifetime. This is intentionally in-memory only; it is not a durable audit ledger.
    /// </summary>
    public IReadOnlyList<EventEnvelope> GetRecent(int limit = MaxHistory)
    {
        var boundedLimit = Math.Clamp(limit, 1, MaxHistory);
        lock (_historyLock)
        {
            return _history.TakeLast(boundedLimit).ToArray();
        }
    }

    /// <summary>
    /// Filtered history, oldest-to-newest, at most <see cref="EventQuery.Limit"/> events. Memory is read first; the
    /// persistent log is consulted only when memory holds fewer matches than requested (older ranges, events from
    /// before a restart). Events are deduplicated by id, so memory and disk overlap harmlessly.
    /// </summary>
    public IReadOnlyList<EventEnvelope> Query(EventQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        EventEnvelope[] snapshot;
        lock (_historyLock)
        {
            snapshot = _history.ToArray();
        }

        var fromMemory = snapshot.Where(query.Matches).TakeLast(query.Limit).ToArray();
        if (fromMemory.Length >= query.Limit || _store is null)
        {
            return EventQuery.OrderAndLimit(fromMemory, query.Limit);
        }

        return EventQuery.OrderAndLimit(fromMemory.Concat(_store.Query(query)), query.Limit);
    }

    public void Publish(EventEnvelope envelope)
    {
        // Restricted material must not leave the process: like the persistent log, the in-memory history (GetRecent,
        // Query) never keeps it. Live delivery to subscribers below is unchanged.
        if (envelope.RzVisibility != EventVisibility.Restricted)
        {
            lock (_historyLock)
            {
                _history.Enqueue(envelope);
                while (_history.Count > MaxHistory) _history.Dequeue();
            }
        }

        // Never throws (I/O failures only set the store's degraded flag): a full disk must not stop live delivery.
        _store?.Append(envelope);

        foreach (var channel in _subscribers.Values)
        {
            channel.Writer.TryWrite(envelope);
        }
    }

    /// <summary>
    /// Sequence number of the most recently built envelope. Read it BEFORE reading some state: every envelope with a
    /// <see cref="TryGetSequence"/> at or below it was built (after its state change) before that read, so the state read
    /// already includes whatever it announced.
    /// </summary>
    public long CurrentSequence => Interlocked.Read(ref _sequence);

    /// <summary>The per-process sequence <see cref="BuildEnvelope"/> embedded in the id; false for an id not minted by this bus.</summary>
    public static bool TryGetSequence(EventEnvelope envelope, out long sequence)
    {
        sequence = 0;
        const string prefix = "rz-assistant-";
        var id = envelope.Id;
        if (id is null || !id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var end = id.IndexOf('-', prefix.Length);
        return end > prefix.Length && long.TryParse(id.AsSpan(prefix.Length, end - prefix.Length), out sequence);
    }

    public EventEnvelope BuildEnvelope(string type, string subject, object data, ActorType actorType, string actorId, EventVisibility visibility, EventRisk risk, string correlationId)
    {
        var seq = Interlocked.Increment(ref _sequence);
        return new EventEnvelope
        {
            Id = $"rz-assistant-{seq:D10}-{Guid.NewGuid():N}",
            Type = type,
            // "Z" letterale (non "+00:00" di "O"): lo schema richiede il pattern "Z$".
            Time = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
            Subject = subject,
            DataSchema = $"rz.event.{type.Replace('.', '_')}/1.0",
            Data = data,
            CorrelationId = correlationId,
            RzActorType = actorType,
            RzActorId = actorId,
            RzVisibility = visibility,
            RzRisk = risk,
        };
    }

    private void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    private sealed class Subscription(AssistantEventBus bus, Guid id) : IDisposable
    {
        public void Dispose() => bus.Unsubscribe(id);
    }
}
