using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Tests.CodingTasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Runtime;

/// <summary>STAB3-A: the Job Object wait loop measures its deadline on a monotonic <see cref="TimeProvider"/>, never on the wall clock.</summary>
public sealed class WindowsProcessJobWaitTests
{
    [Fact]
    public void WaitUntil_ReturnsTrueWhenDoneBeforeDeadline()
    {
        var clock = new VirtualTimestampClock();
        var polls = 0;

        var result = WindowsProcessJob.WaitUntil(() => ++polls >= 3, TimeSpan.FromSeconds(1), clock, clock.Advance);

        Assert.True(result);
        Assert.Equal(3, polls);
        Assert.True(clock.Now < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void WaitUntil_DoneAlreadyTrue_ReturnsWithoutSleeping()
    {
        var clock = new VirtualTimestampClock();
        var slept = false;

        var result = WindowsProcessJob.WaitUntil(() => true, TimeSpan.Zero, clock, _ => slept = true);

        Assert.True(result);
        Assert.False(slept);
    }

    [Fact]
    public void WaitUntil_ReturnsFalseOnlyAfterBudget()
    {
        var budget = TimeSpan.FromMilliseconds(100);
        var clock = new VirtualTimestampClock();
        var lastPoll = TimeSpan.Zero;

        var result = WindowsProcessJob.WaitUntil(
            () =>
            {
                lastPoll = clock.Now;
                return false;
            },
            budget,
            clock,
            clock.Advance);

        Assert.False(result);
        Assert.True(lastPoll >= budget, $"gave up at {lastPoll}, before the budget");
        Assert.True(clock.Now < budget + TimeSpan.FromMilliseconds(100), $"waited far past the budget: {clock.Now}");
    }

    [Fact]
    public void WaitUntil_ChecksOnceMoreAtDeadline()
    {
        var budget = TimeSpan.FromMilliseconds(100);
        var clock = new VirtualTimestampClock();

        // Done turns true only on the check after the deadline test: only the final check at expiry can see it.
        var checksAfterBudget = 0;
        var result = WindowsProcessJob.WaitUntil(() => clock.Now >= budget && ++checksAfterBudget >= 2, budget, clock, clock.Advance);

        Assert.True(result);
    }

    [Fact]
    public void WaitUntil_WallClockJumpDoesNotEndWait()
    {
        var clock = new VirtualTimestampClock();
        var polls = 0;

        var result = WindowsProcessJob.WaitUntil(
            () =>
            {
                clock.JumpWallClock(TimeSpan.FromDays(1));
                return ++polls >= 5;
            },
            TimeSpan.FromSeconds(1),
            clock,
            clock.Advance);

        Assert.True(result);
        Assert.Equal(5, polls);
    }

    [Fact]
    public void WaitUntil_FrozenMonotonicClock_NeverExpires()
    {
        var clock = new VirtualTimestampClock();
        var polls = 0;

        var result = WindowsProcessJob.WaitUntil(() => ++polls >= 50, TimeSpan.FromMilliseconds(1), clock, _ => { });

        Assert.True(result);
        Assert.Equal(50, polls);
    }
}
