namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// Virtual monotonic clock: one timestamp tick is one <see cref="TimeSpan"/> tick. Every <see cref="GetTimestamp"/> read returns the
/// current virtual time and then advances it by <c>stepTicks</c> (0 = frozen), so a test proves a deadline fires exactly past the
/// budget. <see cref="GetUtcNow"/> is wall-clock time and can be made to jump without touching the monotonic timestamp.
/// </summary>
internal sealed class VirtualTimestampClock : TimeProvider
{
    private readonly object _gate = new();
    private readonly long _stepTicks;
    private long _timestamp;
    private DateTimeOffset _wall = new(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);

    public VirtualTimestampClock(long stepTicks = 0)
    {
        _stepTicks = stepTicks;
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Virtual monotonic time elapsed since creation, without advancing it.</summary>
    public TimeSpan Now
    {
        get
        {
            lock (_gate)
            {
                return TimeSpan.FromTicks(_timestamp);
            }
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            var current = _timestamp;
            _timestamp += _stepTicks;
            return current;
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _wall;
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _timestamp += by.Ticks;
        }
    }

    public void JumpWallClock(TimeSpan by)
    {
        lock (_gate)
        {
            _wall += by;
        }
    }
}
