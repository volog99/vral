using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORDFU2: a tick before the startup recovery succeeded starts no step and writes nothing (a step started now would later be settled as crashed).</summary>
public sealed class CoordinatorRecoveredGateTests : IDisposable
{
    private readonly ReconcilerRig _rig = new(recover: false);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _rig.Dispose();
    }

    [Fact]
    public async Task A_tick_before_recovery_started_returns_not_recovered_and_starts_and_writes_nothing()
    {
        var run = _rig.ApprovedRun("a");
        var journalBefore = _rig.Journal.All(run.Id).Count;

        var tick = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.NotRecovered, tick.Code);
        Assert.Null(tick.NodeId);
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, _rig.Node(run.Id, "a").State);
        Assert.Equal(0, _rig.Node(run.Id, "a").Attempt);
        Assert.Equal(journalBefore, _rig.Journal.All(run.Id).Count);
        Assert.DoesNotContain(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.StepStarted);
    }

    [Fact]
    public async Task A_recovery_that_failed_does_not_open_the_gate_and_the_next_one_that_succeeds_does()
    {
        var run = _rig.ApprovedRun("a");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.Reconciler.RecoverAsync(cancelled.Token));
        var stillClosed = await _rig.Reconciler.TickAsync(run.Id, default);
        await _rig.Reconciler.RecoverAsync(default);
        var open = await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(TickCodes.NotRecovered, stillClosed.Code);
        Assert.Equal(TickCodes.Ran, open.Code);
        Assert.Equal(1, _rig.Runner.Calls);
    }
}
