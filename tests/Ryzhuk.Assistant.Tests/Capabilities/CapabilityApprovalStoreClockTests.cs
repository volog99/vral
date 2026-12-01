using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Capabilities;

/// <summary>STAB11: capability approval expiry reads the injected clock, never the real one.</summary>
public sealed class CapabilityApprovalStoreClockTests : IDisposable
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private static readonly CapabilityRequest Request = new("process.start", "tester", "clock test");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-cap-clock-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new();
    private readonly FileCapabilityApprovalStore _store;

    public CapabilityApprovalStoreClockTests()
    {
        Directory.CreateDirectory(_root);
        _store = new FileCapabilityApprovalStore(new AssistantDataPaths(_root, Path.Combine(_root, "missions")), _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void Approval_expiry_follows_injected_clock()
    {
        var created = _store.Create(Request, Lifetime);
        Assert.True(_store.Approve(created.ApprovalId, "owner"));

        Assert.Equal(_clock.GetUtcNow(), created.CreatedAt);
        Assert.Equal(_clock.GetUtcNow() + Lifetime, created.ExpiresAt);
        _clock.Advance(Lifetime - TimeSpan.FromSeconds(1));
        Assert.True(_store.IsApproved(Request), "approval must still be found before its expiry on the fake clock");
        Assert.NotNull(_store.FindApproved(Request));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_store.IsApproved(Request), "approval must not be found once the fake clock reaches its expiry");
        Assert.Null(_store.FindApproved(Request));
    }

    [Fact]
    public void RevokeAll_skips_approvals_expired_on_injected_clock()
    {
        var active = _store.Create(Request, TimeSpan.FromHours(2));
        var expiring = _store.Create(Request with { Reason = "other" }, Lifetime);
        _store.Approve(active.ApprovalId, "owner");
        _store.Approve(expiring.ApprovalId, "owner");

        Assert.Equal(2, _store.RevokeAll("process.start", "owner-before"));
        _store.Approve(active.ApprovalId, "owner");
        _store.Approve(expiring.ApprovalId, "owner");
        _clock.Advance(Lifetime);

        Assert.Equal(1, _store.RevokeAll("process.start", "owner-after"));
    }
}
