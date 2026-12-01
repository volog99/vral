namespace Ryzhuk.Assistant.Api;

/// <summary>Limits of GET /v1/assistant/events (R5). Tests inject smaller values; production uses the defaults.</summary>
public sealed class EventStreamOptions
{
    /// <summary>Idle time after which the stream writes an SSE comment (": keepalive") so proxies keep the connection open.</summary>
    public TimeSpan KeepaliveInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Concurrent /events HTTP streams; the next one gets 503. Internal bus subscribers do not count.</summary>
    public int MaxConcurrentStreams { get; init; } = 16;
}

/// <summary>Atomic slot counter for /events streams: claim before subscribing, release in a finally.</summary>
public sealed class EventStreamLimiter
{
    private readonly int _max;
    private int _active;

    public EventStreamLimiter(EventStreamOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxConcurrentStreams, 1);
        _max = options.MaxConcurrentStreams;
    }

    public int Active => Volatile.Read(ref _active);

    public bool TryAcquire()
    {
        while (true)
        {
            var current = Volatile.Read(ref _active);
            if (current >= _max) return false;
            if (Interlocked.CompareExchange(ref _active, current + 1, current) == current) return true;
        }
    }

    public void Release()
    {
        while (true)
        {
            var current = Volatile.Read(ref _active);
            if (current <= 0) return;
            if (Interlocked.CompareExchange(ref _active, current - 1, current) == current) return;
        }
    }
}
