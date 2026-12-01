using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>
/// TASK-003c, spec §8 #2-#4 (approval layer): strict hash approvals re-derive the fresh hash
/// and refuse a client echo of the stored hash, the Pending -> Approved claim happens BEFORE
/// the handler runs (one winner under concurrency), and deny/auto-deny use the same
/// conditional transition and fire the deny hook exactly once.
/// </summary>
public sealed class ApprovalsServiceStrictTests : IDisposable
{
    private const string StrictType = "strict";
    private const string LegacyType = "legacy";
    private const string ActionKind = "strict_action";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-approvals-strict-" + Guid.NewGuid().ToString("n"));
    private readonly ApprovalStore _store;
    private readonly AuditLedger _audit;
    private readonly ApprovalsService _service;
    private int _handlerCalls;
    private int _denyCalls;

    public ApprovalsServiceStrictTests()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        _store = new ApprovalStore(paths);
        _audit = new AuditLedger(paths);
        _service = new ApprovalsService(_store, _audit, new AssistantEventBus());
        _service.RegisterHandler(ActionKind, async (_, _) =>
        {
            Interlocked.Increment(ref _handlerCalls);
            await Task.Delay(20);
            return "ran";
        });
        _service.RegisterDenyHandler(ActionKind, (_, _) => Interlocked.Increment(ref _denyCalls));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private ApprovalItemDto Enqueue(string type, string storedHash) =>
        _service.Enqueue(ApprovalKind.Approval, $"{type}:t1", storedHash, "test", "reason", ActionKind, "{}", snapshotRequired: false);

    [Fact]
    public async Task Approve_StrictKind_ClientEchoOfStoredHash_WhenFreshDiffers_Returns409()
    {
        _service.RegisterHashProvider(StrictType, _ => "h2", strict: true);
        var item = Enqueue(StrictType, "h1");

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_StrictKind_FreshHashNull_ReturnsHashMismatch()
    {
        _service.RegisterHashProvider(StrictType, _ => null, strict: true);
        var item = Enqueue(StrictType, "h1");

        var withEcho = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
        var withoutClientHash = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, withEcho.Outcome);
        Assert.Equal(ApprovalActionOutcome.HashMismatch, withoutClientHash.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_GenuinelyNonStrictUnregisteredType_FollowsLegacyPath()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = _service.Enqueue(ApprovalKind.Approval, "unknown:t1", "h1", "test", "reason", ActionKind, "{}", false);

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        // "unknown" is neither a fixed strict type nor registered as strict: legacy echo rule applies.
        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
    }

    // Fixed strict types (coding_task*) are strict by construction: strictness never depends on a
    // provider being registered, on the registration flags, nor on the casing of the type.
    [Theory]
    [InlineData("coding_task:t1")]
    [InlineData("coding_task_patch:t1")]
    [InlineData("Coding_Task:t1")]
    [InlineData("CODING_TASK_PATCH:t1")]
    [InlineData("coding_task_future_kind:t1")]
    [InlineData("coding_task")]
    [InlineData("coding_task_patch")]
    [InlineData(" coding_task:t1")]
    public async Task Approve_CodingTaskRef_NoProviderRegistered_FailsClosed(string resourceRef)
    {
        var item = _service.Enqueue(ApprovalKind.Approval, resourceRef, "h1", "test", "reason", ActionKind, "{}", false);

        var echoed = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
        var omitted = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, echoed.Outcome);
        Assert.Equal(ApprovalActionOutcome.HashMismatch, omitted.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Theory]
    [InlineData("coding_task")]
    [InlineData("coding_task_patch")]
    public async Task Approve_CodingTaskType_ProviderRegisteredNonStrict_StillStrict(string type)
    {
        _service.RegisterHashProvider(type, _ => "h2", strict: true);
        _service.RegisterHashProvider(type, _ => "h2", strict: false);
        var item = Enqueue(type, "h1");

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_CodingTaskType_NonStrictRegistrationOnly_StillIgnoresClientEcho()
    {
        _service.RegisterHashProvider("coding_task", _ => "h2");
        var item = Enqueue("coding_task", "h1");

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_CodingTaskCaseVariant_WithProviderForExactType_DoesNotGoLegacy()
    {
        _service.RegisterHashProvider("coding_task", _ => "h1", strict: true);
        var item = Enqueue("Coding_Task", "h1");

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_CodingTaskType_EmptyStoredHash_FailsClosed()
    {
        _service.RegisterHashProvider("coding_task", _ => "", strict: true);
        var item = Enqueue("coding_task", "");

        var result = await _service.ApproveAsync(item.Id, "", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_CodingTaskType_Matching_Approves_WithoutExplicitStrictFlag()
    {
        _service.RegisterHashProvider("coding_task_patch", _ => "h1");
        var item = Enqueue("coding_task_patch", "h1");

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(1, _handlerCalls);
    }

    // A-M1: strictness also follows the action kind, so a coding task action can never fall onto the
    // legacy echo path through an empty or foreign resource ref.
    [Theory]
    [InlineData("coding_task_run", "")]
    [InlineData("coding_task_run", "mission:x")]
    [InlineData("Coding_Task_Promote", "mission:x")]
    [InlineData(" coding_task_run", "unknown:x")]
    public async Task Approve_CodingTaskActionKind_NonCodingTaskRef_FailsClosed(string actionKind, string resourceRef)
    {
        var kindHandlerCalls = 0;
        _service.RegisterHandler(actionKind, (_, _) =>
        {
            Interlocked.Increment(ref kindHandlerCalls);
            return Task.FromResult<object?>("ran");
        });
        var item = _service.Enqueue(ApprovalKind.Approval, resourceRef, "h1", "test", "reason", actionKind, "{}", false);

        var echoed = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
        var omitted = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, echoed.Outcome);
        Assert.Equal(ApprovalActionOutcome.HashMismatch, omitted.Outcome);
        Assert.Equal(0, kindHandlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public void Deny_CodingTaskActionKind_NonCodingTaskRef_UsesStrictPath_AndFiresDenyHook()
    {
        var item = _service.Enqueue(ApprovalKind.Approval, "mission:x", "h1", "test", "reason", "coding_task_run", "{}", false);
        var hookCalls = 0;
        _service.RegisterDenyHandler("coding_task_run", (_, _) => Interlocked.Increment(ref hookCalls));

        var result = _service.Deny(item.Id);

        Assert.Equal(ApprovalActionOutcome.Denied, result.Outcome);
        Assert.Equal(1, hookCalls);
    }

    [Fact]
    public void ResolveAsDenied_CodingTaskActionKind_NonCodingTaskRef_IsResolved()
    {
        var item = _service.Enqueue(ApprovalKind.Approval, "", "h1", "test", "reason", "coding_task_run", "{}", false);

        Assert.True(_service.ResolveAsDenied(item.Id, "system", "expired"));
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_CodingTaskActionKind_WithMatchingProviderForRef_StillApproves()
    {
        _service.RegisterHandler("coding_task_run", (_, _) => Task.FromResult<object?>("ran"));
        _service.RegisterHashProvider("mission", _ => "h1");
        var item = _service.Enqueue(ApprovalKind.Approval, "mission:x", "h1", "test", "reason", "coding_task_run", "{}", false);

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
    }

    // A-M4: after the claim the approved action is not owned by the request any more: aborting the
    // request (token cancelled) must not abort beforeExecute nor the handler half-way.
    [Fact]
    public async Task Approve_StrictKind_RequestCancelledAfterClaim_HandlerStillRunsWithLiveToken()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        using var cts = new CancellationTokenSource();
        var handlerSawCancellation = true;
        _service.RegisterHandler("cancel_probe", (_, token) =>
        {
            handlerSawCancellation = token.IsCancellationRequested;
            Interlocked.Increment(ref _handlerCalls);
            return Task.FromResult<object?>("ran");
        });
        var item = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", "cancel_probe", "{}", false);

        var result = await _service.ApproveAsync(item.Id, "h1", _ =>
        {
            // The request is aborted exactly after the claim succeeded.
            cts.Cancel();
            return Task.CompletedTask;
        }, cts.Token);

        Assert.True(cts.IsCancellationRequested);
        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal(1, _handlerCalls);
        Assert.False(handlerSawCancellation);
        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_RegisteredStrictType_ReRegisteredNonStrict_StaysStrict()
    {
        _service.RegisterHashProvider(StrictType, _ => "h2", strict: true);
        _service.RegisterHashProvider(StrictType, _ => "h2", strict: false);
        var item = Enqueue(StrictType, "h1");

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_StrictKind_ExpiresWhileProviderRuns_ReturnsExpired_HandlerNeverRuns()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        _service.RegisterHashProvider(StrictType, _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            return "h1";
        }, strict: true);
        var item = Enqueue(StrictType, "h1");

        var approve = Task.Run(() => _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "provider did not start");
            // The first expiry check already passed (TTL 24 h); now the approval lapses while the provider runs.
            _store.Update(_store.Get(item.Id)! with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") });
        }
        finally
        {
            release.Set();
        }

        var result = await approve;

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_StrictKind_BeforeExecuteThrows_StaysApproved_HandlerNotRun_AuditPresent()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(
            item.Id, "h1", _ => throw new InvalidOperationException("snapshot failed"), CancellationToken.None));
        var again = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Single(_audit.ReadAll(), r => r.Action == "approval_approve");
        var failure = Assert.Single(_audit.ReadAll(), r => r.Action == "approval_execute_failed");
        Assert.Equal(nameof(InvalidOperationException), failure.Reason);
        Assert.DoesNotContain("snapshot failed", failure.Reason + failure.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void TryTransitionState_WithExpiryGuard_FailsOnExpiredAndUnparsableRows_SucceedsOnLive()
    {
        var live = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:a", "h1", "t", "r", ActionKind, "{}", false, TimeSpan.FromHours(1));
        var expired = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:b", "h1", "t", "r", ActionKind, "{}", false, TimeSpan.FromMinutes(-1));
        var garbage = _store.Get(_service.Enqueue(ApprovalKind.Approval, $"{StrictType}:c", "h1", "t", "r", ActionKind, "{}", false).Id)! with { ExpiresAt = "not-a-date" };
        _store.Update(garbage);
        var now = DateTimeOffset.UtcNow;

        Assert.False(_store.TryTransitionState(expired.Id, ApprovalState.Pending, ApprovalState.Approved, now));
        Assert.False(_store.TryTransitionState(garbage.Id, ApprovalState.Pending, ApprovalState.Approved, now));
        Assert.True(_store.TryTransitionState(live.Id, ApprovalState.Pending, ApprovalState.Approved, now));
        Assert.Equal(ApprovalState.Pending, _store.Get(expired.Id)!.State);
        Assert.Equal(ApprovalState.Pending, _store.Get(garbage.Id)!.State);
        // Without the guard the transition is unconditional on expiry (system denial of lapsed rows).
        Assert.True(_store.TryTransitionState(expired.Id, ApprovalState.Pending, ApprovalState.Denied));
    }

    [Fact]
    public async Task Approve_StrictKind_UnparsableExpiresAt_FailsClosedAsExpired()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");
        _store.Update(_store.Get(item.Id)! with { ExpiresAt = "not-a-date" });

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_NonStrictKind_UnparsableExpiresAt_FailsClosedAsExpired()
    {
        _service.RegisterHashProvider(LegacyType, _ => "h1");
        var item = Enqueue(LegacyType, "h1");
        _store.Update(_store.Get(item.Id)! with { ExpiresAt = "not-a-date" });

        var result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        // STAB3-B: an unreadable expires_at is refused as expired on the legacy path too (it used to be approved).
        Assert.Equal(ApprovalActionOutcome.Expired, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public void Deny_StrictKind_AuditWriteFails_HookStillRuns_AndDoesNotThrow()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        ApprovalActionResult result;
        using (LockAuditLog())
        {
            result = _service.Deny(item.Id);
        }

        Assert.Equal(ApprovalActionOutcome.Denied, result.Outcome);
        Assert.Equal(1, _denyCalls);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
    }

    [Fact]
    public void ResolveAsDenied_StrictKind_AuditWriteFails_HookStillRuns_AndDoesNotThrow()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        bool resolved;
        using (LockAuditLog())
        {
            resolved = _service.ResolveAsDenied(item.Id, "system", "expired");
        }

        Assert.True(resolved);
        Assert.Equal(1, _denyCalls);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
    }

    [Fact]
    public void Deny_StrictKind_AuditWriteFailsAndHookThrows_DoesNotThrow()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        _service.RegisterDenyHandler("throwing_deny", (_, _) => throw new InvalidOperationException("hook boom"));
        var item = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", "throwing_deny", "{}", false);

        ApprovalActionResult result;
        using (LockAuditLog())
        {
            result = _service.Deny(item.Id);
        }

        Assert.Equal(ApprovalActionOutcome.Denied, result.Outcome);
    }

    [Fact]
    public async Task Approve_StrictKind_AuditWriteFailsAfterClaim_HandlerStillRuns()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        ApprovalActionResult result;
        using (LockAuditLog())
        {
            result = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
        }

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        Assert.Equal("ran", result.ExecutedResult);
        Assert.Equal(1, _handlerCalls);
        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
    }

    /// <summary>Holds the audit log open with FileShare.None so every ledger append throws IOException.</summary>
    private FileStream LockAuditLog()
    {
        var path = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions")).AuditLogPath;
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void Deny_StrictKind_ThrowingHook_StillSucceeds_AndAuditsFailure()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        _service.RegisterDenyHandler("throwing_deny", (_, _) => throw new InvalidOperationException("hook boom"));
        var item = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", "throwing_deny", "{}", false);

        var result = _service.Deny(item.Id);

        Assert.Equal(ApprovalActionOutcome.Denied, result.Outcome);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
        Assert.Single(_audit.ReadAll(), r => r.Action == "approval_deny_hook_failed");
    }

    [Fact]
    public void ResolveAsDenied_StrictKind_ThrowingHook_ReturnsTrue_AndAuditsFailure()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        _service.RegisterDenyHandler("throwing_deny", (_, _) => throw new InvalidOperationException("hook boom"));
        var item = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", "throwing_deny", "{}", false);

        var resolved = _service.ResolveAsDenied(item.Id, "system", "expired");

        Assert.True(resolved);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
        Assert.Single(_audit.ReadAll(), r => r.Action == "approval_auto_deny");
        Assert.Single(_audit.ReadAll(), r => r.Action == "approval_deny_hook_failed");
    }

    [Fact]
    public void ResolveAsDenied_NonStrictKind_ReturnsFalse_StaysPending_NoHook()
    {
        _service.RegisterHashProvider(LegacyType, _ => "h1");
        var item = Enqueue(LegacyType, "h1");

        var resolved = _service.ResolveAsDenied(item.Id, "system", "expired");

        Assert.False(resolved);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
        Assert.Equal(0, _denyCalls);
        Assert.DoesNotContain(_audit.ReadAll(), r => r.Action == "approval_auto_deny");
    }

    [Fact]
    public async Task ResolveAsDenied_OnApprovedRow_ReturnsFalse_HookNotInvoked()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");
        await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        var resolved = _service.ResolveAsDenied(item.Id, "system", "cancelled");

        Assert.False(resolved);
        Assert.Equal(0, _denyCalls);
        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task ApproveAndResolveAsDeniedRace_AtMostOneWins()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);

        for (var i = 0; i < 50; i++)
        {
            Interlocked.Exchange(ref _handlerCalls, 0);
            Interlocked.Exchange(ref _denyCalls, 0);
            var item = Enqueue(StrictType, "h1");
            using var gate = new ManualResetEventSlim(false);

            var approve = Task.Run(() =>
            {
                gate.Wait();
                return _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
            });
            var resolve = Task.Run(() =>
            {
                gate.Wait();
                return _service.ResolveAsDenied(item.Id, "system", "expired");
            });
            gate.Set();
            var approveResult = await approve;
            var resolved = await resolve;

            Assert.Equal(1, _handlerCalls + _denyCalls);
            Assert.Equal(1, (approveResult.Outcome == ApprovalActionOutcome.Approved ? 1 : 0) + (resolved ? 1 : 0));
        }
    }

    [Fact]
    public async Task Approve_StrictKind_ClientHashDiffers_ReturnsHashMismatch()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        var result = await _service.ApproveAsync(item.Id, "x", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalState.Pending, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Approve_StrictKind_EmptyStoredHash_ReturnsHashMismatch()
    {
        _service.RegisterHashProvider(StrictType, _ => "", strict: true);
        var item = Enqueue(StrictType, "");

        var result = await _service.ApproveAsync(item.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, result.Outcome);
        Assert.Equal(0, _handlerCalls);
    }

    [Fact]
    public async Task Approve_StrictKind_FreshMatchesAndClientOmitsOrEchoes_Approves()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var first = Enqueue(StrictType, "h1");
        var second = Enqueue(StrictType, "h1");

        var omitted = await _service.ApproveAsync(first.Id, null, null, CancellationToken.None);
        var echoed = await _service.ApproveAsync(second.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, omitted.Outcome);
        Assert.Equal("ran", omitted.ExecutedResult);
        Assert.Equal(ApprovalActionOutcome.Approved, echoed.Outcome);
        Assert.Equal(2, _handlerCalls);
        Assert.Equal(ApprovalState.Approved, _store.Get(first.Id)!.State);
    }

    [Fact]
    public async Task Approve_NonStrictKind_WithProvider_EchoOfStoredHashDoesNotOverrideFreshHash()
    {
        _service.RegisterHashProvider(LegacyType, _ => "h2");
        var echoed = Enqueue(LegacyType, "h1");
        var omitted = Enqueue(LegacyType, "h1");

        // SECFIX1 F6: the fresh hash always decides when a provider is bound; echoing the stored hash no longer passes...
        var withEcho = await _service.ApproveAsync(echoed.Id, "h1", null, CancellationToken.None);
        // ...and without a client hash the fresh hash is compared (h2 != h1).
        var withoutClientHash = await _service.ApproveAsync(omitted.Id, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, withEcho.Outcome);
        Assert.Equal(ApprovalActionOutcome.HashMismatch, withoutClientHash.Outcome);
    }

    [Fact]
    public async Task Approve_StrictKind_ConcurrentTwice_HandlerRunsOnce()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");
        using var gate = new ManualResetEventSlim(false);

        var tasks = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() =>
            {
                gate.Wait();
                return _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
            }))
            .ToArray();
        gate.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Outcome == ApprovalActionOutcome.Approved));
        Assert.Equal(1, results.Count(r => r.Outcome == ApprovalActionOutcome.AlreadyResolved));
        Assert.Equal(1, _handlerCalls);
    }

    [Fact]
    public async Task Approve_StrictKind_HandlerThrows_StaysApproved_NoRerun_ExceptionPropagates()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var calls = 0;
        _service.RegisterHandler("throwing_action", (_, _) =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("boom");
        });
        var item = _service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", "throwing_action", "{}", false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None));
        var again = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, again.Outcome);
        Assert.Equal(1, calls);
        var failure = Assert.Single(_audit.ReadAll(), r => r.Action == "approval_execute_failed");
        Assert.Equal(nameof(InvalidOperationException), failure.Reason);
        Assert.DoesNotContain("boom", failure.Reason + failure.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deny_ThenApprove_HandlerNeverRuns()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        var denied = _service.Deny(item.Id);
        var approved = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Denied, denied.Outcome);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, approved.Outcome);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(1, _denyCalls);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
    }

    [Fact]
    public void Deny_StrictKind_Twice_DenyHandlerRunsOnce()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        var first = _service.Deny(item.Id);
        var second = _service.Deny(item.Id);

        Assert.Equal(ApprovalActionOutcome.Denied, first.Outcome);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, second.Outcome);
        Assert.Equal(1, _denyCalls);
    }

    [Fact]
    public async Task ApproveAndDenyRace_AtMostOneWins()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);

        for (var i = 0; i < 50; i++)
        {
            Interlocked.Exchange(ref _handlerCalls, 0);
            Interlocked.Exchange(ref _denyCalls, 0);
            var item = Enqueue(StrictType, "h1");
            using var gate = new ManualResetEventSlim(false);

            var approve = Task.Run(() =>
            {
                gate.Wait();
                return _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);
            });
            var deny = Task.Run(() =>
            {
                gate.Wait();
                return _service.Deny(item.Id);
            });
            gate.Set();
            var results = await Task.WhenAll(approve, deny);

            Assert.Equal(1, _handlerCalls + _denyCalls);
            Assert.Equal(1, results.Count(r => r.Outcome is ApprovalActionOutcome.Approved or ApprovalActionOutcome.Denied));
            Assert.Equal(1, results.Count(r => r.Outcome == ApprovalActionOutcome.AlreadyResolved));
        }
    }

    [Fact]
    public async Task ResolveAsDenied_PendingStrict_InvokesDenyHandlerOnce_AndApproveThenAlreadyResolved()
    {
        _service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = Enqueue(StrictType, "h1");

        var first = _service.ResolveAsDenied(item.Id, "system", "expired");
        var second = _service.ResolveAsDenied(item.Id, "system", "expired");
        var approve = await _service.ApproveAsync(item.Id, "h1", null, CancellationToken.None);

        Assert.True(first);
        Assert.False(second);
        Assert.Equal(1, _denyCalls);
        Assert.Equal(0, _handlerCalls);
        Assert.Equal(ApprovalActionOutcome.AlreadyResolved, approve.Outcome);
        Assert.Equal(ApprovalState.Denied, _store.Get(item.Id)!.State);
        var line = Assert.Single(_audit.ReadAll(), r => r.Action == "approval_auto_deny");
        Assert.Equal("system", line.Actor);
    }

    [Fact]
    public void ResolveAsDenied_UnknownId_ReturnsFalse_WithoutDenyHandler()
    {
        Assert.False(_service.ResolveAsDenied("appr-missing", "system", "expired"));
        Assert.Equal(0, _denyCalls);
    }

    [Fact]
    public void TryTransitionState_OnlySucceedsFromExpectedState_Once()
    {
        var item = Enqueue(StrictType, "h1");

        Assert.False(_store.TryTransitionState(item.Id, ApprovalState.Approved, ApprovalState.Denied));
        Assert.True(_store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved));
        Assert.False(_store.TryTransitionState(item.Id, ApprovalState.Pending, ApprovalState.Approved));
        Assert.Equal(ApprovalState.Approved, _store.Get(item.Id)!.State);
    }

    [Fact]
    public async Task HashProvider_InvokedOutsideLock()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        _service.RegisterHashProvider("slow", _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            return "h1";
        });
        _service.RegisterHashProvider("fast", _ => "h1");
        var slow = Enqueue("slow", "h1");
        var fast = Enqueue("fast", "h1");

        var blocked = Task.Run(() => _service.ApproveAsync(slow.Id, "h1", null, CancellationToken.None));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "provider A did not start");

            var other = Task.Run(async () =>
            {
                _service.RegisterHandler("another_action", (_, _) => Task.FromResult<object?>(null));
                return await _service.ApproveAsync(fast.Id, null, null, CancellationToken.None);
            });

            var finished = await Task.WhenAny(other, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.True(ReferenceEquals(finished, other), "registration/approve of another type was blocked by a hash provider");
            Assert.Equal(ApprovalActionOutcome.Approved, (await other).Outcome);
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(ApprovalActionOutcome.Approved, (await blocked).Outcome);
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("SECRET-xyz");
    }

    [Fact]
    public void RecordBestEffort_AuditFailure_IsCounted()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var gaps = new BackgroundErrorCounter();
        var service = new ApprovalsService(_store, new ThrowingAudit(paths), new AssistantEventBus(), auditGaps: gaps);
        service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        service.RegisterDenyHandler(ActionKind, (_, _) => Interlocked.Increment(ref _denyCalls));
        var denied = service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t1", "h1", "test", "reason", ActionKind, "{}", snapshotRequired: false);
        var autoDenied = service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t2", "h1", "test", "reason", ActionKind, "{}", snapshotRequired: false);

        var result = service.Deny(denied.Id);

        Assert.Equal(ApprovalActionOutcome.Denied, result.Outcome);
        Assert.Equal(ApprovalState.Denied, _store.Get(denied.Id)!.State);
        Assert.Equal(1, Volatile.Read(ref _denyCalls));
        var afterDeny = gaps.Snapshot();
        Assert.Equal(1, afterDeny.Count);
        Assert.Equal("approvals.deny_audit", afterDeny.LastSite);

        Assert.True(service.ResolveAsDenied(autoDenied.Id, "system", "expired"));
        Assert.Equal(ApprovalState.Denied, _store.Get(autoDenied.Id)!.State);
        var afterAuto = gaps.Snapshot();
        Assert.Equal(2, afterAuto.Count);
        Assert.Equal("approvals.auto_deny_audit", afterAuto.LastSite);
        Assert.DoesNotContain("SECRET-xyz", afterAuto.LastSite);
    }

    [Fact]
    public void RecordBestEffort_WithoutInjectedCounter_UsesTheProcessAuditGaps()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var service = new ApprovalsService(_store, new ThrowingAudit(paths), new AssistantEventBus());
        service.RegisterHashProvider(StrictType, _ => "h1", strict: true);
        var item = service.Enqueue(ApprovalKind.Approval, $"{StrictType}:t3", "h1", "test", "reason", ActionKind, "{}", snapshotRequired: false);
        var before = BackgroundErrors.AuditGaps.Snapshot().Count;

        service.Deny(item.Id);

        Assert.True(BackgroundErrors.AuditGaps.Snapshot().Count > before);
    }
}
