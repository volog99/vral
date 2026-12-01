using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>TRUST10B2: the payload compare-and-swap of the state transition is a clause of the UPDATE itself, tested without the service recheck in front of it.</summary>
public sealed class ApprovalStoreCasTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-approval-cas-" + Guid.NewGuid().ToString("n"));

    public ApprovalStoreCasTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void ApprovalStore_TryTransition_PayloadMismatch_Refuses()
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
        var store = new ApprovalStore(paths);
        var service = new ApprovalsService(store, new AuditLedger(paths), new AssistantEventBus());
        var item = service.Enqueue(ApprovalKind.Approval, "plain:cas", "", "test", "reason", "cas_kind", "{\"v\":1}", false);

        var refused = store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expectedPayloadJson: "{\"v\":2}");

        Assert.False(refused);
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);
        Assert.True(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expectedPayloadJson: "{\"v\":1}"));
        Assert.Equal(ApprovalState.Approved, store.Get(item.Id)!.State);
    }

    [Fact]
    public void ApprovalStore_TryTransition_ExpiredAtCommit_Refuses()
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data-exp"), Path.Combine(_root, "missions-exp"));
        var store = new ApprovalStore(paths);
        var start = new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);
        var service = new ApprovalsService(store, new AuditLedger(paths), new AssistantEventBus(), new FixedTime(start));
        var item = service.Enqueue(ApprovalKind.Approval, "plain:exp", "", "test", "reason", "cas_kind", "{\"v\":1}", false, TimeSpan.FromHours(1));
        var expiresAt = start.AddHours(1);

        Assert.False(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expiresAt.AddMinutes(1)));
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);
        Assert.False(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expiresAt));
        Assert.False(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expiresAt.AddMinutes(1), "{\"v\":1}"));
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);

        Assert.True(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved, expiresAt.AddMinutes(-1), "{\"v\":1}"));
        Assert.Equal(ApprovalState.Approved, store.Get(item.Id)!.State);
    }

    [Fact]
    public void ApprovalStore_TryTransition_SubMillisecondExpiry_RefusesAfterExpiry()
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data-sub"), Path.Combine(_root, "missions-sub"));
        var store = new ApprovalStore(paths);
        var expiresAt = new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero).AddTicks(6000);
        store.Insert(new ApprovalRecord
        {
            Id = "appr-sub",
            Kind = ApprovalKind.Approval,
            ResourceRef = "plain:sub",
            ResourceHash = "",
            State = ApprovalState.Pending,
            RequestedBy = "test",
            Reason = "reason",
            CreatedAt = expiresAt.AddHours(-1).ToString("O"),
            ExpiresAt = expiresAt.ToString("O"),
            ActionKind = "cas_kind",
            PayloadJson = "{}",
            SnapshotRequired = false,
        });

        // 0.2 ms after expiry: truncating "now" to the millisecond used to let this claim through.
        Assert.False(store.TryTransitionState("appr-sub", ApprovalState.Pending, ApprovalState.Approved, expiresAt.AddTicks(2000)));
        Assert.Equal(ApprovalState.Pending, store.Get("appr-sub")!.State);
        Assert.True(store.TryTransitionState("appr-sub", ApprovalState.Pending, ApprovalState.Approved, expiresAt.AddTicks(-5000)));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
