using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>A-004: the non-strict, non-claim approve path claims Pending -> Approved atomically before the handler runs.</summary>
public sealed class ApprovalsServiceLegacyClaimTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-legacy-claim-" + Guid.NewGuid().ToString("n"));

    public ApprovalsServiceLegacyClaimTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private ApprovalsService NewService()
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
        return new ApprovalsService(new ApprovalStore(paths), new AuditLedger(paths), new AssistantEventBus());
    }

    [Fact]
    public async Task Non_strict_handler_runs_once_under_concurrent_approve()
    {
        var service = NewService();
        var calls = 0;
        using var firstEntered = new SemaphoreSlim(0);
        var release = new TaskCompletionSource();
        service.RegisterHandler("legacy_once", async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstEntered.Release();
                await release.Task;
            }

            return "ran";
        });
        var item = service.Enqueue(ApprovalKind.Approval, "plain:1", "", "test", "reason", "legacy_once", "{}", false);

        var first = Task.Run(() => service.ApproveAsync(item.Id, null, null, CancellationToken.None));
        Assert.True(await firstEntered.WaitAsync(TimeSpan.FromSeconds(10)));
        var second = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);
        release.SetResult();
        await first;

        Assert.Equal(1, calls);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, second.Outcome);
    }

    [Fact]
    public async Task Deny_during_a_running_handler_is_not_overwritten_and_failed_handler_stays_retryable()
    {
        var service = NewService();
        var fail = true;
        service.RegisterHandler("legacy_retry", (_, _) => fail ? throw new InvalidOperationException("boom") : Task.FromResult<object?>("ok"));
        var item = service.Enqueue(ApprovalKind.Approval, "plain:2", "", "test", "reason", "legacy_retry", "{}", false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(item.Id, null, null, CancellationToken.None));
        Assert.Equal(ApprovalState.Pending, service.Get(item.Id)!.State);

        fail = false;
        var retried = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.Approved, retried.Outcome);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, service.Deny(item.Id).Outcome);
    }

    [Fact]
    public async Task Deny_while_the_approve_handler_is_still_running_is_AlreadyResolved_and_state_stays_Approved()
    {
        var service = NewService();
        using var entered = new SemaphoreSlim(0);
        var release = new TaskCompletionSource();
        service.RegisterHandler("legacy_running", async (_, _) =>
        {
            entered.Release();
            await release.Task;
            return "ran";
        });
        var item = service.Enqueue(ApprovalKind.Approval, "plain:3", "", "test", "reason", "legacy_running", "{}", false);

        var approve = Task.Run(() => service.ApproveAsync(item.Id, null, null, CancellationToken.None));
        Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(10)));
        var deny = service.Deny(item.Id);
        release.SetResult();
        var approved = await approve;

        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, deny.Outcome);
        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(ApprovalState.Approved, service.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Deny_that_read_Pending_but_lost_the_claim_race_does_not_overwrite_Approved_nor_publish_denied()
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, "data-race"), Path.Combine(_root, "missions-race"));
        var store = new ApprovalStore(paths);
        var bus = new AssistantEventBus();
        var service = new ApprovalsService(store, new AuditLedger(paths), bus);
        var item = service.Enqueue(ApprovalKind.Approval, "plain:4", "", "test", "reason", "legacy_race", "{}", false);
        using var subscription = bus.Subscribe(out var events);

        // Hold the service lock so Deny, after its initial state read (Pending), blocks inside FindHashProvider; then play the
        // approve claim (Pending -> Approved) through the store, exactly what ApproveAsync does before running its handler.
        var gate = (Lock)typeof(ApprovalsService).GetField("_lock", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service)!;
        Task<ApprovalActionResult> deny;
        gate.Enter();
        try
        {
            deny = Task.Run(() => service.Deny(item.Id));
            Thread.Sleep(300);
            Assert.True(store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved));
        }
        finally
        {
            gate.Exit();
        }

        var denyResult = await deny;

        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, denyResult.Outcome);
        Assert.Equal(ApprovalState.Approved, store.Get(item.Id)!.State);
        Assert.False(events.TryRead(out _));
    }

    private static readonly DateTimeOffset ClockStart = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Legacy (non-strict) service on a manual clock; the hash provider runs <paramref name="duringHashRead"/> (slow I/O stand-in) and returns the stored hash.</summary>
    private (ApprovalsService Service, ApprovalStore Store, MutableClock Clock, Func<int> Calls) NewClockedService(string dir, Action<MutableClock> duringHashRead)
    {
        var paths = new AssistantDataPaths(Path.Combine(_root, dir), Path.Combine(_root, dir + "-missions"));
        var store = new ApprovalStore(paths);
        var clock = new MutableClock(ClockStart);
        var service = new ApprovalsService(store, new AuditLedger(paths), new AssistantEventBus(), clock);
        var calls = 0;
        service.RegisterHandler("legacy_expiry", (_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult<object?>("ran");
        });
        service.RegisterHashProvider("plain", _ =>
        {
            duringHashRead(clock);
            return "h1";
        });
        return (service, store, clock, () => Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Legacy_approve_expiring_during_slow_hash_provider_is_Expired_and_handler_never_runs()
    {
        var (service, store, _, calls) = NewClockedService("data-slow", clock => clock.Advance(TimeSpan.FromHours(2)));
        var item = service.Enqueue(ApprovalKind.Approval, "plain:slow", "h1", "test", "reason", "legacy_expiry", "{}", false, TimeSpan.FromHours(1));

        var result = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal("voce scaduta", result.Reason);
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);
        Assert.Equal(0, calls());
    }

    [Fact]
    public async Task Legacy_approve_exactly_at_expires_at_is_Expired()
    {
        var (service, store, _, calls) = NewClockedService("data-edge", clock => clock.Advance(TimeSpan.FromHours(1)));
        var item = service.Enqueue(ApprovalKind.Approval, "plain:edge", "h1", "test", "reason", "legacy_expiry", "{}", false, TimeSpan.FromHours(1));

        var result = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);
        Assert.Equal(0, calls());
    }

    [Fact]
    public async Task Legacy_approve_before_expires_at_still_approves_and_runs_the_handler_once()
    {
        var (service, store, _, calls) = NewClockedService("data-ok", clock => clock.Advance(TimeSpan.FromMinutes(30)));
        var item = service.Enqueue(ApprovalKind.Approval, "plain:ok", "h1", "test", "reason", "legacy_expiry", "{}", false, TimeSpan.FromHours(1));

        var result = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(ApprovalState.Approved, store.Get(item.Id)!.State);
        Assert.Equal(1, calls());
    }

    [Fact]
    public async Task Legacy_approve_with_unparsable_expiry_fails_closed()
    {
        var (service, store, _, calls) = NewClockedService("data-bad", _ => { });
        store.Insert(new ApprovalRecord
        {
            Id = "appr-badexpiry",
            Kind = ApprovalKind.Approval,
            ResourceRef = "plain:bad",
            ResourceHash = "h1",
            State = ApprovalState.Pending,
            RequestedBy = "test",
            Reason = "reason",
            CreatedAt = ClockStart.ToString("O"),
            ExpiresAt = "not-a-date",
            ActionKind = "legacy_expiry",
            PayloadJson = "{}",
            SnapshotRequired = false,
        });

        var result = await service.ApproveAsync("appr-badexpiry", null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(ApprovalState.Pending, store.Get("appr-badexpiry")!.State);
        Assert.Equal(0, calls());
    }

    [Fact]
    public async Task Legacy_claim_UPDATE_alone_refuses_a_row_that_expired_after_the_in_memory_recheck()
    {
        // Only the UPDATE's expiry clause can refuse: the hash provider rewrites the stored expires_at into the past while the in-memory record still looks live.
        ApprovalStore? stored = null;
        var id = "";
        var (service, store, _, calls) = NewClockedService("data-upd", _ =>
            stored!.Update(stored.Get(id)! with { ExpiresAt = ClockStart.AddMinutes(-1).ToString("O") }));
        stored = store;
        var item = service.Enqueue(ApprovalKind.Approval, "plain:upd", "h1", "test", "reason", "legacy_expiry", "{}", false, TimeSpan.FromHours(1));
        id = item.Id;

        var result = await service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal("voce scaduta", result.Reason);
        Assert.Equal(ApprovalState.Pending, store.Get(item.Id)!.State);
        Assert.Equal(0, calls());
    }

    // A format the service parses (RFC 1123) but SQLite julianday() does not: the UPDATE refuses (fail closed) although the row is neither expired nor resolved.
    private const string LiveButSqlUnreadableExpiry = "Sat, 28 Nov 2026 12:00:00 GMT";

    private static ApprovalRecord LiveRow(string id, string actionKind) => new()
    {
        Id = id,
        Kind = ApprovalKind.Approval,
        ResourceRef = "plain:lost",
        ResourceHash = "",
        State = ApprovalState.Pending,
        RequestedBy = "test",
        Reason = "reason",
        CreatedAt = ClockStart.ToString("O"),
        ExpiresAt = LiveButSqlUnreadableExpiry,
        ActionKind = actionKind,
        PayloadJson = "{}",
        SnapshotRequired = false,
    };

    [Fact]
    public async Task Legacy_lost_claim_on_a_not_expired_Pending_row_is_not_reported_Expired()
    {
        var (service, store, _, calls) = NewClockedService("data-lost", _ => { });
        store.Insert(LiveRow("appr-lost", "legacy_expiry"));

        var result = await service.ApproveAsync("appr-lost", null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, result.Outcome);
        Assert.Equal(ApprovalState.Pending, store.Get("appr-lost")!.State);
        Assert.Equal(0, calls());
    }

    [Fact]
    public async Task ClaimBeforeExecute_lost_claim_on_a_not_expired_Pending_row_is_not_reported_Expired()
    {
        var (service, store, _, _) = NewClockedService("data-lost-claim", _ => { });
        var runs = 0;
        service.RegisterIdentifiedHandler("claim_expiry", (_, _, _) =>
        {
            runs++;
            return Task.FromResult<object?>("ran");
        }, claimBeforeExecute: true);
        store.Insert(LiveRow("appr-lost-claim", "claim_expiry"));

        var result = await service.ApproveAsync("appr-lost-claim", null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, result.Outcome);
        Assert.Equal(ApprovalState.Pending, store.Get("appr-lost-claim")!.State);
        Assert.Equal(0, runs);
    }
}
