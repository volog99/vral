using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.PrivilegedBroker;

namespace Ryzhuk.Assistant.Tests.PrivilegedBroker;

internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class BrokerLeaseStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Consume_WithinScopeAndTtl_SucceedsUntilExhausted()
    {
        using var store = new BrokerLeaseStore(new CapabilityEmergencyStop(), new ManualClock(T0));
        var lease = store.Issue("service.stop", TimeSpan.FromMinutes(5), maxUses: 2, "owner approved");

        Assert.True(store.TryConsume(lease.Id, "service.stop", T0, out _));
        Assert.True(store.TryConsume(lease.Id, "service.stop", T0, out _));
        Assert.False(store.TryConsume(lease.Id, "service.stop", T0, out var reason));
        Assert.Equal("lease_exhausted", reason);
    }

    [Fact]
    public void Consume_RejectsUnknownExpiredAndOutOfScope()
    {
        using var store = new BrokerLeaseStore(new CapabilityEmergencyStop(), new ManualClock(T0));
        var lease = store.Issue("service.stop", TimeSpan.FromMinutes(5), 3, "r");

        Assert.False(store.TryConsume("nope", "service.stop", T0, out var unknown));
        Assert.Equal("lease_unknown", unknown);
        Assert.False(store.TryConsume(lease.Id, "shell.run", T0, out var scope));
        Assert.Equal("lease_scope", scope);
        Assert.False(store.TryConsume(lease.Id, "service.stop", T0.AddMinutes(5).AddTicks(1), out var expired));
        Assert.Equal("lease_expired", expired);
    }

    [Fact]
    public void EmergencyStop_RevokesEveryLeaseIssuedBefore()
    {
        var stop = new CapabilityEmergencyStop();
        using var store = new BrokerLeaseStore(stop, new ManualClock(T0));
        var a = store.Issue("service.stop", TimeSpan.FromHours(1), 5, "r");
        var b = store.Issue("winget.install", TimeSpan.FromHours(1), 5, "r");

        stop.Engage();
        stop.Reset();

        Assert.False(store.TryConsume(a.Id, "service.stop", T0, out var ra));
        Assert.False(store.TryConsume(b.Id, "winget.install", T0, out var rb));
        Assert.Equal("lease_revoked", ra);
        Assert.Equal("lease_revoked", rb);
    }

    [Fact]
    public void LeaseIssuedWhileStopActive_StaysRevokedAfterReset()
    {
        var stop = new CapabilityEmergencyStop();
        using var store = new BrokerLeaseStore(stop, new ManualClock(T0));
        stop.Engage();
        var lease = store.Issue("service.stop", TimeSpan.FromHours(1), 5, "r");
        stop.Reset();

        Assert.False(store.TryConsume(lease.Id, "service.stop", T0, out var reason));
        Assert.Equal("lease_revoked", reason);
    }

    [Fact]
    public void Consume_IsAtomic_UnderConcurrentCallers()
    {
        using var store = new BrokerLeaseStore(new CapabilityEmergencyStop(), new ManualClock(T0));
        var lease = store.Issue("service.stop", TimeSpan.FromMinutes(5), maxUses: 1, "r");
        var wins = 0;

        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            if (store.TryConsume(lease.Id, "service.stop", T0, out _))
                Interlocked.Increment(ref wins);
        });

        Assert.Equal(1, wins);
    }
}
