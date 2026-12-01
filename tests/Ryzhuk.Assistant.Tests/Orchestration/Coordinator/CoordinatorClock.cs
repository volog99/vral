namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>
/// Manual <see cref="TimeProvider"/> for the coordinator loop (COORD6B): time moves only with <see cref="Advance"/>, which fires every timer
/// whose due time passed (the <c>PeriodicTimer</c> of the hosted service included). Same pattern as the private clock of RecoveryHostedServiceTests.
/// </summary>
internal sealed class CoordinatorClock(DateTimeOffset start) : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly List<TimeSpan> _periods = [];
    private DateTimeOffset _now = start;

    /// <summary>Timers created and not yet disposed: a test waits for the loop to create its timer before it advances.</summary>
    public int TimerCount
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count;
            }
        }
    }

    /// <summary>The period of every timer created so far, in creation order (the production period is asserted from it).</summary>
    public IReadOnlyList<TimeSpan> CreatedPeriods
    {
        get
        {
            lock (_gate)
            {
                return [.. _periods];
            }
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            _periods.Add(period);
            _timers.Add(timer);
            return timer;
        }
    }

    public void Advance(TimeSpan by)
    {
        var due = new List<ManualTimer>();
        lock (_gate)
        {
            _now += by;
            foreach (var timer in _timers)
            {
                while (timer.NextDue is { } next && next <= _now)
                {
                    due.Add(timer);
                    timer.NextDue = timer.Period > TimeSpan.Zero ? next + timer.Period : null;
                }
            }
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    private sealed class ManualTimer(CoordinatorClock owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? NextDue { get; set; }

        public TimeSpan Period { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                NextDue = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period;
                return true;
            }
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                NextDue = null;
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
