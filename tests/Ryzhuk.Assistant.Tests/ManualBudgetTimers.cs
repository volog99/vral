namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// FLAKE-LOAD: timers that fire only when the test fires them, so a budget expires on cue instead of racing the other checks on a
/// loaded machine. A disposed timer (its owner finished) is no longer armed. With <paramref name="now"/> the wall clock is fixed too.
/// </summary>
internal sealed class ManualBudgetTimers(DateTimeOffset? now = null) : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];

    public override DateTimeOffset GetUtcNow() => now ?? base.GetUtcNow();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state, dueTime);
        lock (_timers)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    /// <summary>Timers still armed with this due time.</summary>
    public int Armed(TimeSpan dueTime)
    {
        lock (_timers)
        {
            return _timers.Count(t => t.Due == dueTime);
        }
    }

    /// <summary>Fires (once) every timer armed with this due time; returns how many fired.</summary>
    public int Fire(TimeSpan dueTime)
    {
        ManualTimer[] due;
        lock (_timers)
        {
            due = _timers.Where(t => t.Due == dueTime).ToArray();
            foreach (var timer in due)
            {
                _timers.Remove(timer);
            }
        }

        foreach (var timer in due)
        {
            timer.Invoke();
        }

        return due.Length;
    }

    private void Disarm(ManualTimer timer)
    {
        lock (_timers)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class ManualTimer(ManualBudgetTimers owner, TimerCallback callback, object? state, TimeSpan due) : ITimer
    {
        public TimeSpan Due { get; private set; } = due;

        public void Invoke() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime;
            return true;
        }

        public void Dispose() => owner.Disarm(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
