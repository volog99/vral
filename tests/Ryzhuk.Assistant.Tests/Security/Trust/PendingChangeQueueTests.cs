using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class PendingChangeQueueTests : IDisposable
{
    private const string Kind = "test.kind";
    private const string PayloadMarker = "PAYLOAD-MARKER-7f3a";
    private const string SummaryMarker = "SUMMARY-MARKER-9c1d";
    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    private readonly TrustEngineRig _rig = new();
    private readonly FailingAudit _audit;
    private readonly SwitchableAlertSink _alerts = new();
    private readonly PendingChangeQueue _queue;
    private readonly List<PendingChange> _applied = [];
    private readonly object _appliedGate = new();

    public PendingChangeQueueTests()
    {
        _audit = new FailingAudit(_rig.Paths);
        _queue = NewQueue();
    }

    public void Dispose() => _rig.Dispose();

    private PendingChangeQueue NewQueue(Func<PendingChange, CancellationToken, Task>? handler = null)
    {
        var queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _alerts, _audit, _rig.Clock);
        queue.RegisterHandler(Kind, handler ?? Record);
        return queue;
    }

    private Task Record(PendingChange change, CancellationToken ct)
    {
        lock (_appliedGate)
        {
            _applied.Add(change);
        }

        return Task.CompletedTask;
    }

    private int Applied
    {
        get
        {
            lock (_appliedGate)
            {
                return _applied.Count;
            }
        }
    }

    private PendingChange Enqueue(TimeSpan wait, PendingChangeQueue? queue = null) =>
        (queue ?? _queue).Enqueue(new PendingRequest(Kind, "Raise a limit " + SummaryMarker, "{\"limit\":\"" + PayloadMarker + "\"}"), wait);

    private async Task<OperationProof> ProofForAsync(string id, params FactorId[] factors)
    {
        var challenge = _rig.Issue("Annulla modifica " + id);
        ProofResult? last = null;
        foreach (var factor in factors)
        {
            last = await _rig.ProveAsync(factor, challenge);
        }

        return last!.Operation!;
    }

    private IReadOnlyList<AuditRecord> PendingAudit() => [.. _audit.ReadRecent(500).Where(r => r.Action.StartsWith("trust.pending.", StringComparison.Ordinal))];

    private IReadOnlyList<PendingChange> Stored(PendingState state) => _rig.Store.ListPending(state);

    private void TamperPayload(string id, string json) => Tamper("UPDATE pending_changes SET payload_json = $v WHERE id = $i", json, id);

    private void TamperZeroWait(string id) => Tamper("UPDATE pending_changes SET activates_at = requested_at WHERE id = $i", null, id);

    private void Tamper(string constantSql, string? value, string id)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.TrustDatabasePath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
#pragma warning disable CA2100 // constant statements of this test class only; values are parameters
        cmd.CommandText = constantSql;
#pragma warning restore CA2100
        cmd.Parameters.AddWithValue("$i", id);
        if (value is not null)
        {
            cmd.Parameters.AddWithValue("$v", value);
        }

        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    /// <summary>The ticker is alive: it sees the halfway instant on time (the late-notice case has its own tests).</summary>
    private async Task TickAtHalfwayAsync(TimeSpan wait)
    {
        _rig.Clock.Advance(wait / 2);
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TwoQueues_TickIndependently()
    {
        using var other = new TrustEngineRig();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = NewQueue(async (_, _) =>
        {
            entered.TrySetResult();
            await release.Task;
        });
        var otherApplied = 0;
        var second = new PendingChangeQueue(other.Store, other.Engine, other.Alerts, other.Audit, other.Clock);
        second.RegisterHandler(Kind, (_, _) =>
        {
            Interlocked.Increment(ref otherApplied);
            return Task.CompletedTask;
        });
        Enqueue(OneHour, blocked);
        Enqueue(OneHour, second);
        _rig.Clock.Advance(OneHour / 2);
        other.Clock.Advance(OneHour / 2);
        Assert.Equal(0, await blocked.TickAsync(CancellationToken.None));
        Assert.Equal(0, await second.TickAsync(CancellationToken.None));
        _rig.Clock.Advance(OneHour / 2);
        other.Clock.Advance(OneHour / 2);

        var firstTick = blocked.TickAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var secondTick = second.TickAsync(CancellationToken.None);
            Assert.Equal(1, await secondTick.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal(1, Volatile.Read(ref otherApplied));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(1, await firstTick);
    }

    [Fact]
    public async Task SameQueue_ConcurrentTicks_AreSerialized()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var queue = NewQueue(async (_, _) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task;
        });
        Enqueue(OneHour, queue);
        _rig.Clock.Advance(OneHour / 2);
        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));
        _rig.Clock.Advance(OneHour / 2);

        var firstTick = queue.TickAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var secondTick = queue.TickAsync(CancellationToken.None);
        try
        {
            // Without the gate the second tick would finish at once (the change is already claimed); with it, it waits for the first.
            var finished = await Task.WhenAny(secondTick, Task.Delay(TimeSpan.FromMilliseconds(300)));
            Assert.NotSame(secondTick, finished);
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(1, await firstTick);
        Assert.Equal(0, await secondTick);
        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Equal(PendingState.Applied, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task OneHourWait_NotAppliedAt59Min_AppliedAt61Min()
    {
        var change = Enqueue(OneHour);
        await TickAtHalfwayAsync(OneHour);

        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);

        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(change.Id, Assert.Single(_applied).Id);
        Assert.Equal(PendingState.Applied, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task TwentyFourHourWait_NotAppliedAt23h59_AppliedAt24h01()
    {
        Enqueue(Day);
        await TickAtHalfwayAsync(Day);

        _rig.Clock.Advance(TimeSpan.FromHours(11) + TimeSpan.FromMinutes(59));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);

        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(1, Applied);
    }

    [Fact]
    public async Task ActivationInstant_IsInclusive_OneTickBeforeIsNot()
    {
        Enqueue(OneHour);
        await TickAtHalfwayAsync(OneHour);

        _rig.Clock.Advance((OneHour / 2) - TimeSpan.FromTicks(1));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        _rig.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ClockMovedBack_AfterHalfway_DoesNotApplyEarly()
    {
        Enqueue(OneHour);
        _rig.Clock.Advance(TimeSpan.FromMinutes(40));
        await _queue.TickAsync(CancellationToken.None);

        _rig.Clock.Advance(-TimeSpan.FromMinutes(30));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Enqueue_NonPositiveWait_Throws_AndStoresNothing(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Enqueue(TimeSpan.FromSeconds(seconds)));

        Assert.Empty(_rig.Store.ListPending());
        Assert.Empty(_alerts.Inner.Alerts);
    }

    [Fact]
    public void Enqueue_InvalidRequest_Throws_AndStoresNothing()
    {
        Assert.Throws<ArgumentNullException>(() => _queue.Enqueue(null!, OneHour));
        Assert.ThrowsAny<ArgumentException>(() => _queue.Enqueue(new PendingRequest("bad kind!", "s", "{}"), OneHour));
        Assert.ThrowsAny<ArgumentException>(() => _queue.Enqueue(new PendingRequest(Kind, "s", "not json"), OneHour));
        Assert.ThrowsAny<ArgumentException>(() => _queue.Enqueue(new PendingRequest(Kind, "s‮x", "{}"), OneHour));

        Assert.Empty(_rig.Store.ListPending());
    }

    [Fact]
    public void Enqueue_StoresWaitingChange_WithPayloadHash_AndStartedAlert()
    {
        var change = Enqueue(OneHour);

        var stored = Assert.Single(Stored(PendingState.Waiting));
        Assert.Equal(change.Id, stored.Id);
        Assert.Equal(_rig.Clock.GetUtcNow(), stored.RequestedAt);
        Assert.Equal(_rig.Clock.GetUtcNow() + OneHour, stored.ActivatesAt);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stored.PayloadJson))).ToLowerInvariant(), stored.PayloadSha256);
        var alert = Assert.Single(_alerts.Inner.Alerts);
        Assert.Equal(TrustAlertKind.PendingStarted, alert.Kind);
        Assert.Contains(change.Id, alert.Code + alert.Text, StringComparison.Ordinal);
        Assert.Equal(change.Id, Assert.Single(_queue.ListWaiting()).Id);
    }

    [Fact]
    public async Task AuditAndAlerts_NeverContainPayloadOrSummary()
    {
        var change = Enqueue(OneHour);
        _rig.Clock.Advance(TimeSpan.FromMinutes(40));
        await _queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromMinutes(40));
        await _queue.TickAsync(CancellationToken.None);

        var audit = PendingAudit();
        Assert.NotEmpty(audit);
        foreach (var record in audit)
        {
            var text = string.Join('|', record.Detail, record.Reason, record.Action, record.Outcome);
            Assert.DoesNotContain(PayloadMarker, text, StringComparison.Ordinal);
            Assert.DoesNotContain(SummaryMarker, text, StringComparison.Ordinal);
        }

        foreach (var alert in _alerts.Inner.Alerts)
        {
            var text = alert.Code + "|" + alert.Text;
            Assert.DoesNotContain(PayloadMarker, text, StringComparison.Ordinal);
            Assert.DoesNotContain(SummaryMarker, text, StringComparison.Ordinal);
        }

        Assert.Contains(audit, r => r.Detail.Contains(change.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThreeAlerts_StartHalfEnd()
    {
        Enqueue(OneHour);
        Assert.Equal([TrustAlertKind.PendingStarted], _alerts.Inner.Alerts.Select(a => a.Kind));

        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        await _queue.TickAsync(CancellationToken.None);
        Assert.Single(_alerts.Inner.Alerts);

        _rig.Clock.Advance(TimeSpan.FromMinutes(1));
        await _queue.TickAsync(CancellationToken.None);
        await _queue.TickAsync(CancellationToken.None);
        Assert.Equal([TrustAlertKind.PendingStarted, TrustAlertKind.PendingHalfway], _alerts.Inner.Alerts.Select(a => a.Kind));
        Assert.True(Assert.Single(Stored(PendingState.Waiting)).HalfwayNotified);

        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        await _queue.TickAsync(CancellationToken.None);
        Assert.Equal([TrustAlertKind.PendingStarted, TrustAlertKind.PendingHalfway, TrustAlertKind.PendingEnded], _alerts.Inner.Alerts.Select(a => a.Kind));
    }

    [Fact]
    public async Task EndedAlertAndAudit_AreWrittenBeforeTheHandler_AndTheClaimBeforeTheSideEffect()
    {
        var seenAlerts = new List<TrustAlertKind>();
        var seenStates = new List<PendingState>();
        var seenAudit = new List<string>();
        var queue = NewQueue((change, _) =>
        {
            seenAlerts.AddRange(_alerts.Inner.Alerts.Select(a => a.Kind));
            seenStates.Add(_rig.Store.ListPending().Single().State);
            seenAudit.AddRange(PendingAudit().Select(r => r.Action));
            return Task.CompletedTask;
        });
        Enqueue(OneHour, queue);

        await AdvancePastOneHourAsync();
        await queue.TickAsync(CancellationToken.None);

        Assert.Contains(TrustAlertKind.PendingEnded, seenAlerts);
        Assert.Equal([PendingState.Applied], seenStates);
        Assert.Contains("trust.pending.applied", seenAudit);
    }

    [Fact]
    public async Task Cancelled_IsNeverApplied()
    {
        var change = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.A);

        Assert.True(_queue.Cancel(change.Id, proof));
        _rig.Clock.Advance(TimeSpan.FromHours(2));

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Cancelled, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Empty(_queue.ListWaiting());
        Assert.Equal(TrustAlertKind.PendingCancelled, _alerts.Inner.Alerts.Last().Kind);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.cancelled" && r.Detail.Contains(change.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancel_WithOnlyC_IsRefused()
    {
        var change = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.C);
        Assert.Equal(TrustLevel.L1, TrustLevelCalculator.LevelFor(proof.Factors, proof.Place));

        Assert.False(_queue.Cancel(change.Id, proof));

        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.cancel_refused" && r.Outcome == "deny");
        // The refusal did not burn the proof (no side effect): the engine still accepts it once.
        Assert.True(_rig.Engine.TryConsumeOperationProof(proof));
    }

    [Fact]
    public async Task Cancel_ProofReplay_IsRefused()
    {
        var change = Enqueue(OneHour);
        var other = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.A);

        Assert.True(_rig.Engine.TryConsumeOperationProof(proof));
        Assert.False(_queue.Cancel(change.Id, proof));
        Assert.Equal(2, Stored(PendingState.Waiting).Count);

        var fresh = await ProofForAsync(change.Id, FactorId.A);
        Assert.True(_queue.Cancel(change.Id, fresh));
        // The proof of one change never cancels another one.
        Assert.False(_queue.Cancel(other.Id, fresh));
        Assert.Equal(other.Id, Assert.Single(Stored(PendingState.Waiting)).Id);
    }

    [Fact]
    public async Task Cancel_ProofForAnotherText_OrNull_OrUnknownId_IsRefused()
    {
        var change = Enqueue(OneHour);
        var other = Enqueue(OneHour);
        var forOther = await ProofForAsync(other.Id, FactorId.A);

        Assert.False(_queue.Cancel(change.Id, forOther));
        Assert.False(_queue.Cancel(change.Id, null!));
        Assert.False(_queue.Cancel("no-such-change", forOther));
        Assert.False(_queue.Cancel("bad id\u0000", forOther));
        Assert.False(_queue.Cancel(string.Empty, forOther));

        Assert.Equal(2, Stored(PendingState.Waiting).Count);
        // The proof stayed valid for its own text.
        Assert.True(_queue.Cancel(other.Id, forOther));
    }

    [Fact]
    public async Task Cancel_AppliedOrAlreadyCancelled_IsRefused()
    {
        var change = Enqueue(OneHour);
        await AdvancePastOneHourAsync();
        await _queue.TickAsync(CancellationToken.None);

        // Another change keeps waiting, so the refusal cannot come from an empty waiting list.
        var stillWaiting = Enqueue(OneHour);
        var alertsBefore = _alerts.Inner.Alerts.Count;
        Assert.False(_queue.Cancel(change.Id, await ProofForAsync(change.Id, FactorId.A)));
        Assert.Equal(PendingState.Applied, _rig.Store.ListPending().Single(p => p.Id == change.Id).State);
        Assert.Equal(stillWaiting.Id, Assert.Single(Stored(PendingState.Waiting)).Id);
        Assert.Equal(alertsBefore, _alerts.Inner.Alerts.Count);
        Assert.DoesNotContain(PendingAudit(), r => r.Action == "trust.pending.cancelled");
    }

    [Fact]
    public async Task Cancel_FailingAudit_ThrowsAndLeavesTheChangeWaiting()
    {
        var change = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.A);

        _audit.Fail = true;
        Assert.Throws<IOException>(() => _queue.Cancel(change.Id, proof));
        _audit.Fail = false;

        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
        Assert.DoesNotContain(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingCancelled);
        // The owner proves again and the change is cancelled.
        Assert.True(_queue.Cancel(change.Id, await ProofForAsync(change.Id, FactorId.A)));
    }

    [Fact]
    public async Task Cancel_RefusalWithFailingAudit_StillReturnsFalse()
    {
        var change = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.C);

        _audit.Fail = true;
        Assert.False(_queue.Cancel(change.Id, proof));
        _audit.Fail = false;

        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task MissingHandler_FailsClosed()
    {
        var queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _alerts, _audit, _rig.Clock);
        queue.RegisterHandler("other.kind", Record);
        Enqueue(OneHour);
        await AdvancePastOneHourAsync();

        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));

        Assert.Equal(PendingState.Failed, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingFailed);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.failed" && r.Detail.Contains("no_handler", StringComparison.Ordinal));
        // A handler registered later never applies a failed change.
        queue.RegisterHandler(Kind, Record);
        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
    }

    [Fact]
    public async Task TwoTickers_ApplyOnce()
    {
        var other = NewQueue();
        Enqueue(OneHour);
        await AdvancePastOneHourAsync();

        var counts = await Task.WhenAll(Task.Run(() => _queue.TickAsync(CancellationToken.None)), Task.Run(() => other.TickAsync(CancellationToken.None)));

        Assert.Equal(1, Applied);
        Assert.Equal(1, counts.Sum());
    }

    [Fact]
    public async Task SixteenTickers_OnTwoInstances_ApplyEachChangeOnce()
    {
        var other = NewQueue();
        Enqueue(OneHour);
        Enqueue(OneHour);
        await AdvancePastOneHourAsync();
        using var start = new ManualResetEventSlim();

        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(async () =>
        {
            start.Wait();
            return await (i % 2 == 0 ? _queue : other).TickAsync(CancellationToken.None);
        })).ToList();
        start.Set();
        var counts = await Task.WhenAll(tasks);

        Assert.Equal(2, Applied);
        Assert.Equal(2, counts.Sum());
        Assert.Equal(2, _applied.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public async Task Restart_PendingSurvives()
    {
        var change = Enqueue(OneHour);
        _rig.Clock.Advance(TimeSpan.FromMinutes(30));
        await _queue.TickAsync(CancellationToken.None);

        var restarted = NewQueue();
        Assert.Equal(change.Id, Assert.Single(restarted.ListWaiting()).Id);
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(1, await restarted.TickAsync(CancellationToken.None));
        Assert.Equal(change.Id, Assert.Single(_applied).Id);
        // The halfway notice already given is not repeated after the restart.
        Assert.Equal(1, _alerts.Inner.Alerts.Count(a => a.Kind == TrustAlertKind.PendingHalfway));
    }

    [Fact]
    public async Task TamperedPayload_FailsClosed_NeverApplied()
    {
        var change = Enqueue(OneHour);
        TamperPayload(change.Id, "{\"limit\":\"other\"}");
        await AdvancePastOneHourAsync();

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Failed, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingFailed);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.failed" && r.Detail.Contains("payload_hash", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ActivationBroughtForward_ByTamper_IsNotAppliedBeforeItsWait()
    {
        var change = Enqueue(Day);
        // A stored activation instant moved to the request instant is a zero wait, which only tampering can produce.
        TamperZeroWait(change.Id);

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Failed, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.failed" && r.Detail.Contains("invalid_wait", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tick_FailingAudit_AppliesNothing_AndLeavesTheChangeWaiting()
    {
        Enqueue(OneHour);
        await AdvancePastOneHourAsync();

        _audit.Fail = true;
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        _audit.Fail = false;

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
        Assert.DoesNotContain(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingEnded);
        // The next tick, with the ledger back, applies it.
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Tick_ChangeClaimedByAnotherProcessMidTick_IsNotApplied()
    {
        var change = Enqueue(OneHour);
        _alerts.OnRaise = alert =>
        {
            if (alert.Kind == TrustAlertKind.PendingEnded)
            {
                // Another process claims the change between our notice and our compare-and-set.
                Assert.True(_rig.Store.TryTransitionPending(change.Id, PendingState.Waiting, PendingState.Cancelled));
            }
        };
        await AdvancePastOneHourAsync();

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Cancelled, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task Tick_FailingAlert_AppliesNothing_AndLeavesTheChangeWaiting()
    {
        Enqueue(OneHour);
        await AdvancePastOneHourAsync();

        _alerts.Fail = true;
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        _alerts.Fail = false;

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Halfway_FailingAudit_IsNotMarkedAndIsRetried()
    {
        Enqueue(OneHour);
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));

        _audit.Fail = true;
        await _queue.TickAsync(CancellationToken.None);
        _audit.Fail = false;

        Assert.False(Assert.Single(_rig.Store.ListPending()).HalfwayNotified);
        Assert.DoesNotContain(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingHalfway);
        await _queue.TickAsync(CancellationToken.None);
        Assert.True(Assert.Single(_rig.Store.ListPending()).HalfwayNotified);
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingHalfway);
    }

    [Fact]
    public async Task Enqueue_FailingAudit_ThrowsAndLeavesNothingWaiting()
    {
        _audit.Fail = true;
        Assert.Throws<IOException>(() => Enqueue(OneHour));
        _audit.Fail = false;

        Assert.Empty(_queue.ListWaiting());
        _rig.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
    }

    [Fact]
    public async Task HandlerThrows_IsAuditedAndAlerted_AndOtherChangesStillApply()
    {
        var calls = 0;
        var queue = NewQueue((change, _) =>
        {
            if (calls++ == 0)
            {
                throw new InvalidOperationException("boom");
            }

            return Record(change, CancellationToken.None);
        });
        Enqueue(OneHour, queue);
        Enqueue(OneHour, queue);
        await AdvancePastOneHourAsync();

        Assert.Equal(1, await queue.TickAsync(CancellationToken.None));

        Assert.Equal(1, Applied);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.handler_failed" && r.Outcome == "deny");
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingFailed);
        // A claimed change is never run a second time.
        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Tick_PastActivation_WithoutHalfwayNotice_SendsHalfwayAndReschedules_ThenApplies()
    {
        var change = Enqueue(OneHour);
        // The host was down from before halfway until after the activation instant: no tick saw halfway.
        _rig.Clock.Advance(TimeSpan.FromMinutes(90));
        var now = _rig.Clock.GetUtcNow();

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(0, Applied);
        var waiting = Assert.Single(_rig.Store.ListPending());
        Assert.Equal(PendingState.Waiting, waiting.State);
        Assert.True(waiting.HalfwayNotified);
        Assert.Equal(now + (OneHour / 2), waiting.ActivatesAt);
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingHalfway);
        Assert.DoesNotContain(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingEnded);
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.halfway");

        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(change.Id, Assert.Single(_applied).Id);
        Assert.Equal(1, _alerts.Inner.Alerts.Count(a => a.Kind == TrustAlertKind.PendingHalfway));
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingEnded);
    }

    [Fact]
    public async Task Tick_HostBackTenSecondsBeforeActivation_SendsHalfwayAndRestartsTheSecondHalf_ThenApplies()
    {
        var change = Enqueue(OneHour);
        // The host was down from before halfway; it is back 10 s before the activation instant and no halfway notice went out.
        _rig.Clock.Advance(OneHour - TimeSpan.FromSeconds(10));
        var now = _rig.Clock.GetUtcNow();

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(0, Applied);
        var waiting = Assert.Single(_rig.Store.ListPending());
        Assert.True(waiting.HalfwayNotified);
        Assert.Equal(now + (OneHour / 2), waiting.ActivatesAt);
        Assert.Equal(1, _alerts.Inner.Alerts.Count(a => a.Kind == TrustAlertKind.PendingHalfway));
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.halfway");

        // The original activation instant passes: still waiting.
        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(0, Applied);
        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
        Assert.Equal(change.Id, Assert.Single(_applied).Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(30)]
    public async Task Tick_HalfwayNoticeOnTime_KeepsTheActivationInstant(int secondsAfterHalfway)
    {
        var change = Enqueue(OneHour);
        _rig.Clock.Advance((OneHour / 2) + TimeSpan.FromSeconds(secondsAfterHalfway));

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        var waiting = Assert.Single(_rig.Store.ListPending());
        Assert.True(waiting.HalfwayNotified);
        Assert.Equal(change.ActivatesAt, waiting.ActivatesAt);
        Assert.Equal(1, _alerts.Inner.Alerts.Count(a => a.Kind == TrustAlertKind.PendingHalfway));
    }

    [Fact]
    public async Task Tick_HalfwayNoticeOneSecondOverOneInterval_RestartsTheSecondHalf()
    {
        var change = Enqueue(OneHour);
        _rig.Clock.Advance((OneHour / 2) + PendingChangeTicker.DefaultInterval + TimeSpan.FromSeconds(1));
        var now = _rig.Clock.GetUtcNow();

        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        var waiting = Assert.Single(_rig.Store.ListPending());
        Assert.Equal(now + (OneHour / 2), waiting.ActivatesAt);
        Assert.True(waiting.ActivatesAt > change.ActivatesAt);
    }

    [Fact]
    public async Task Tick_SecondLateTick_DoesNotMoveTheActivationInstantAgain()
    {
        _ = Enqueue(OneHour);
        _rig.Clock.Advance(OneHour - TimeSpan.FromSeconds(10));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        var rescheduled = Assert.Single(_rig.Store.ListPending()).ActivatesAt;

        _rig.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));
        _rig.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await _queue.TickAsync(CancellationToken.None));

        Assert.Equal(rescheduled, Assert.Single(_rig.Store.ListPending()).ActivatesAt);
        Assert.Equal(1, _alerts.Inner.Alerts.Count(a => a.Kind == TrustAlertKind.PendingHalfway));
    }

    [Fact]
    public void Store_RescheduleToAnEarlierInstant_NeverShortensTheWait()
    {
        var change = Enqueue(OneHour);

        Assert.True(_rig.Store.TryMarkHalfwayAndReschedule(change.Id, change.ActivatesAt - TimeSpan.FromMinutes(10)));

        var stored = Assert.Single(_rig.Store.ListPending());
        Assert.True(stored.HalfwayNotified);
        Assert.Equal(change.ActivatesAt, stored.ActivatesAt);
        Assert.False(_rig.Store.TryMarkHalfwayAndReschedule(change.Id, change.ActivatesAt + OneHour));
        Assert.Equal(change.ActivatesAt, Assert.Single(_rig.Store.ListPending()).ActivatesAt);
    }

    [Fact]
    public async Task Cancel_ChangeClaimedByTickerBeforeTheCas_ReturnsFalse_AndSendsNoCancelledAlert()
    {
        var change = Enqueue(OneHour);
        var proof = await ProofForAsync(change.Id, FactorId.A);
        _audit.OnWrite = action =>
        {
            if (action.StartsWith("trust.pending.cancel", StringComparison.Ordinal) && !action.Contains("refused", StringComparison.Ordinal))
            {
                // The ticker claims the change between our audit and our compare-and-set.
                _audit.OnWrite = null;
                Assert.True(_rig.Store.TryTransitionPending(change.Id, PendingState.Waiting, PendingState.Applied));
            }
        };

        Assert.False(_queue.Cancel(change.Id, proof));

        Assert.DoesNotContain(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingCancelled);
        Assert.DoesNotContain(PendingAudit(), r => r.Action == "trust.pending.cancelled" && r.Outcome == "ok");
        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.cancel_refused" && r.Detail.Contains("lost_race", StringComparison.Ordinal));
        Assert.Equal(PendingState.Applied, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task Handler_ThrowingCancellationWithTokenNotCancelled_IsAHandlerFailure_NotAnEscape()
    {
        var queue = NewQueue((_, _) => throw new TaskCanceledException("handler timeout"));
        Enqueue(OneHour, queue);
        await AdvancePastOneHourAsync();

        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));

        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.handler_failed" && r.Outcome == "deny");
        Assert.Contains(_alerts.Inner.Alerts, a => a.Kind == TrustAlertKind.PendingFailed);
    }

    [Fact]
    public async Task Ticker_SurvivesAQueueThatThrowsCancellationWhileNotStopping()
    {
        var queue = new CancellingQueue();
        using var ticker = new PendingChangeTicker(queue, TimeProvider.System, TimeSpan.FromMilliseconds(20));

        await ticker.StartAsync(CancellationToken.None);
        var finished = await Task.WhenAny(queue.ThirdTick.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        var executing = ticker.ExecuteTask;
        await ticker.StopAsync(CancellationToken.None);

        Assert.Same(queue.ThirdTick.Task, finished);
        Assert.NotNull(executing);
        Assert.True(executing!.IsCompletedSuccessfully);
    }


    [Fact]
    public async Task Cancellation_BeforeTick_ThrowsAndChangesNothing()
    {
        Enqueue(OneHour);
        _rig.Clock.Advance(TimeSpan.FromMinutes(61));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _queue.TickAsync(cts.Token));

        Assert.Equal(0, Applied);
        Assert.Equal(PendingState.Waiting, Assert.Single(_rig.Store.ListPending()).State);
    }

    [Fact]
    public async Task Cancellation_InsideHandler_Propagates_AndIsAudited()
    {
        using var cts = new CancellationTokenSource();
        var queue = NewQueue(async (_, ct) =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
        });
        Enqueue(OneHour, queue);
        await AdvancePastOneHourAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queue.TickAsync(cts.Token));

        Assert.Contains(PendingAudit(), r => r.Action == "trust.pending.handler_failed");
    }

    [Fact]
    public void RegisterHandler_Duplicate_Or_InvalidKind_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => _queue.RegisterHandler(Kind, Record));
        Assert.ThrowsAny<ArgumentException>(() => _queue.RegisterHandler("bad kind", Record));
        Assert.Throws<ArgumentNullException>(() => _queue.RegisterHandler("other.kind", null!));
    }

    [Fact]
    public async Task RealTimeProvider_NewChange_StaysWaiting()
    {
        var queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _alerts, _audit, TimeProvider.System);
        queue.RegisterHandler(Kind, Record);
        var change = queue.Enqueue(new PendingRequest(Kind, "s", "{}"), Day);

        Assert.Equal(0, await queue.TickAsync(CancellationToken.None));
        Assert.Equal(change.RequestedAt + Day, change.ActivatesAt);
        Assert.Equal(PendingState.Waiting, change.State);
    }

    [Fact]
    public async Task Ticker_SurvivesAFailingTick_AndTicksAgain()
    {
        var queue = new CountingQueue();
        using var ticker = new PendingChangeTicker(queue, TimeProvider.System, TimeSpan.FromMilliseconds(20));

        await ticker.StartAsync(CancellationToken.None);
        var finished = await Task.WhenAny(queue.ThirdTick.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        await ticker.StopAsync(CancellationToken.None);

        Assert.Same(queue.ThirdTick.Task, finished);
        Assert.True(queue.Ticks >= 3, "ticks=" + queue.Ticks);
    }

    [Fact]
    public void Ticker_DefaultInterval_IsThirtySeconds()
    {
        var field = typeof(PendingChangeTicker).GetField("DefaultInterval", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        Assert.NotNull(field);
        Assert.Equal(TimeSpan.FromSeconds(30), (TimeSpan)field!.GetValue(null)!);
    }

    /// <summary>Moves past a one hour wait the way a running host does: a tick at halfway gives the owner the halfway notice, then the wait ends.</summary>
    private async Task AdvancePastOneHourAsync()
    {
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        await _queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromMinutes(30));
    }

    private sealed class FailingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public volatile bool Fail;

        public Action<string>? OnWrite { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Hook(action) || Fail ? throw new IOException("audit unavailable") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);

        private bool Hook(string action)
        {
            OnWrite?.Invoke(action);
            return false;
        }
    }

    private sealed class SwitchableAlertSink : ITrustAlertSink
    {
        public RecordingAlertSink Inner { get; } = new();

        public volatile bool Fail;

        public Action<TrustAlert>? OnRaise { get; set; }

        public void Raise(TrustAlert alert)
        {
            OnRaise?.Invoke(alert);
            if (Fail)
            {
                throw new IOException("alert sink unavailable");
            }

            Inner.Raise(alert);
        }
    }

    private sealed class CancellingQueue : IPendingChangeQueue
    {
        private int _ticks;

        public TaskCompletionSource ThirdTick { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<int> TickAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref _ticks) >= 3)
            {
                ThirdTick.TrySetResult();
            }

            // Not the host stopping: a stray cancellation from inside a handler.
            return Task.FromException<int>(new TaskCanceledException("stray"));
        }

        public PendingChange Enqueue(PendingRequest request, TimeSpan wait) => throw new NotSupportedException();

        public void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply) => throw new NotSupportedException();

        public bool Cancel(string id, OperationProof proof) => throw new NotSupportedException();

        public IReadOnlyList<PendingChange> ListWaiting() => [];
    }

    private sealed class CountingQueue : IPendingChangeQueue
    {
        private int _ticks;

        public TaskCompletionSource ThirdTick { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Ticks => Volatile.Read(ref _ticks);

        public Task<int> TickAsync(CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _ticks);
            if (n >= 3)
            {
                ThirdTick.TrySetResult();
            }

            return n == 1 ? throw new InvalidOperationException("first tick fails") : Task.FromResult(0);
        }

        public PendingChange Enqueue(PendingRequest request, TimeSpan wait) => throw new NotSupportedException();

        public void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply) => throw new NotSupportedException();

        public bool Cancel(string id, OperationProof proof) => throw new NotSupportedException();

        public IReadOnlyList<PendingChange> ListWaiting() => [];
    }
}
