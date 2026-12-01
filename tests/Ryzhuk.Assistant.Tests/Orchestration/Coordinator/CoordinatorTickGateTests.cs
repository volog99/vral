using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD11B: the hosted loop and the owner verdict route share one reconciler; their ticks never overlap (the sweep at the top of a tick must not see a half-claimed node).</summary>
public sealed class CoordinatorTickGateTests : IDisposable
{
    private static readonly TimeSpan NegativeWait = TimeSpan.FromMilliseconds(400);

    private readonly ReconcilerRig _rig = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _rig.Dispose();
    }

    [Fact]
    public async Task A_second_tick_waits_until_the_first_one_has_finished()
    {
        var first = _rig.ApprovedRun("a");
        var second = _rig.ApprovedRun("b");
        Task<TickResult>? concurrent = null;
        var finishedWhileFirstInside = true;
        _rig.Reconciler.AfterStepStarted = () =>
        {
            _rig.Reconciler.AfterStepStarted = null;
            concurrent = Task.Run(() => _rig.Reconciler.TickAsync(second.Id, default)); // the endpoint tick arriving while the loop tick is inside
            finishedWhileFirstInside = concurrent.Wait(NegativeWait);
        };

        var firstTick = await _rig.Reconciler.TickAsync(first.Id, default);
        var secondTick = await concurrent!;

        Assert.False(finishedWhileFirstInside);
        Assert.Equal(TickCodes.Ran, firstTick.Code);
        Assert.Equal(TickCodes.Ran, secondTick.Code);
        Assert.Equal(2, _rig.Runner.Calls);
        Assert.Equal([1, 1], new[] { first, second }.Select(r => _rig.Store.Nodes(r.Id).Single().Attempt)); // each node started once, in turn
    }

    [Fact]
    public async Task A_cancelled_waiter_gives_up_and_never_blocks_the_next_tick()
    {
        var first = _rig.ApprovedRun("a");
        var second = _rig.ApprovedRun("b");
        using var cts = new CancellationTokenSource();
        Task<TickResult>? waiter = null;
        _rig.Reconciler.AfterStepStarted = () =>
        {
            _rig.Reconciler.AfterStepStarted = null;
            waiter = Task.Run(() => _rig.Reconciler.TickAsync(second.Id, cts.Token));
            Assert.False(waiter.Wait(NegativeWait));
            cts.Cancel();
        };

        await _rig.Reconciler.TickAsync(first.Id, default);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter!);
        Assert.Equal(1, _rig.Runner.Calls); // the cancelled waiter never ran its step
        Assert.Equal(TickCodes.Ran, (await _rig.Reconciler.TickAsync(second.Id, default)).Code); // the gate was not leaked
        Assert.Equal(2, _rig.Runner.Calls);
        Assert.Equal([1, 1], new[] { first, second }.Select(r => _rig.Store.Nodes(r.Id).Single().Attempt));
    }

    [Fact]
    public async Task Recovery_and_a_tick_run_one_after_the_other_without_a_deadlock()
    {
        var run = _rig.ApprovedRun("a");

        await _rig.Reconciler.RecoverAsync(default);
        var tick = await _rig.Reconciler.TickAsync(run.Id, default);
        await _rig.Reconciler.RecoverAsync(default);

        Assert.Equal(TickCodes.Ran, tick.Code);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(1, _rig.Store.Nodes(run.Id).Single().Attempt);
    }
}
