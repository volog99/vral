using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class RyzhukOsReachabilityTrackerTests
{
    private static RyzhukOsReachabilityTracker NewTracker() => new(new AssistantEventBus());

    [Fact]
    public void Slow_failure_that_started_earlier_and_finishes_later_does_not_overwrite_a_newer_success()
    {
        var tracker = NewTracker();
        const long slowCallStart = 100;
        const long fastCallStart = 200;

        // The fast call (started later) succeeds first; the slow one (started earlier) then times out.
        tracker.Update(true, fastCallStart);
        tracker.Update(false, slowCallStart);

        Assert.True(tracker.IsReachable);
    }

    [Fact]
    public void Slow_success_that_started_earlier_does_not_overwrite_a_newer_failure()
    {
        var tracker = NewTracker();

        tracker.Update(false, 200);
        tracker.Update(true, 100);

        Assert.False(tracker.IsReachable);
    }

    [Fact]
    public void A_call_that_started_later_always_wins_and_ties_are_applied()
    {
        var tracker = NewTracker();

        tracker.Update(true, 100);
        tracker.Update(false, 200);
        Assert.False(tracker.IsReachable);

        tracker.Update(true, 200);
        Assert.True(tracker.IsReachable);
    }

    [Fact]
    public void First_outcome_is_always_recorded_whatever_its_start()
    {
        var tracker = NewTracker();

        tracker.Update(true, 0);

        Assert.True(tracker.IsReachable);
    }

    [Fact]
    public void The_overload_without_a_start_records_an_outcome_observed_now()
    {
        var tracker = NewTracker();

        tracker.Update(false);
        tracker.Update(true);

        Assert.True(tracker.IsReachable);
    }
}
