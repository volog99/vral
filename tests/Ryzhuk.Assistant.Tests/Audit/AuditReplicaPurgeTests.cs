using System.Net;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>
/// QUALFIX1-S7 (audit R11): the replica queue purges old SENT rows only (unsent rows are never purged), has the indexes ListDue/CountPending
/// need, the purge runs at most once a day from the send loop and is audited by count only, and GET /status survives a broken replica table.
/// </summary>
public sealed class AuditReplicaPurgeTests : IDisposable
{
    private const string PurgeAction = "audit_replication.purge";
    private static readonly DateTimeOffset T0 = new(2026, 10, 17, 3, 0, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-auditpurge-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AssistantEventBus _bus = new();
    private readonly RyzhukOsAdapterClient _adapter;
    private readonly ManualClock _clock = new(T0);

    public AuditReplicaPurgeTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-auditpurge");
        _adapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(_paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(new StaticHandler(HttpStatusCode.ServiceUnavailable)) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: "http://127.0.0.1:8801/api/assistant-adapter/v1");
    }

    public void Dispose()
    {
        _adapter.Dispose();
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private long _ticks = start.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class StaticHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class ThrowingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public int WriteAttempts;

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            Interlocked.Increment(ref WriteAttempts);
            throw new IOException("audit disk full");
        }
    }

    private SqliteConnection OpenDb() => SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());

    private void Exec(string sql)
    {
        using var connection = OpenDb();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // test-only DDL, literal strings from this file
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }

    private HashSet<string> AllIds()
    {
        using var connection = OpenDb();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM audit_replica_queue;";
        using var reader = command.ExecuteReader();
        var ids = new HashSet<string>();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    private string EnvelopeJson(string marker) =>
        System.Text.Json.JsonSerializer.Serialize(
            _bus.BuildEnvelope("rz.assistant.test", "s", new { marker }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c-" + marker),
            RyzhukJson.Options);

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            guard.Token.ThrowIfCancellationRequested();
            await Task.Delay(5);
        }

        Assert.True(condition(), what);
    }

    private AuditReplicationService NewService(AuditReplicaStore store, AuditLedger ledger) =>
        new(_bus, store, _adapter, ledger, _clock);

    // ---- store ----

    [Fact]
    public void DefaultSentRetention_IsThirtyDays()
    {
        Assert.Equal(TimeSpan.FromDays(30), AuditReplicaStore.DefaultSentRetention);
    }

    [Fact]
    public void PurgeSentBefore_DeletesOnlyOldSentRows_AndKeepsNewSentAndEveryUnsentRow()
    {
        var store = new AuditReplicaStore(_paths);
        var cutoff = T0.AddDays(-30);

        store.Enqueue("sent-old", "{}", T0.AddDays(-90));
        store.MarkSent("sent-old", T0.AddDays(-89));
        store.Enqueue("sent-edge-before", "{}", T0.AddDays(-60));
        store.MarkSent("sent-edge-before", cutoff.AddTicks(-1));
        store.Enqueue("sent-edge-at", "{}", T0.AddDays(-60));
        store.MarkSent("sent-edge-at", cutoff);
        store.Enqueue("sent-new", "{}", T0.AddDays(-2));
        store.MarkSent("sent-new", T0.AddDays(-1));
        store.Enqueue("unsent-ancient", "{}", T0.AddDays(-400));
        store.Enqueue("unsent-failed-ancient", "{}", T0.AddDays(-400));
        store.MarkFailed("unsent-failed-ancient", 9, T0.AddDays(-399), "ryzhuk os down");
        store.Enqueue("unsent-new", "{}", T0.AddMinutes(-5));

        var dueBefore = store.ListDue(T0, 100).Select(r => r.Id).ToArray();
        var pendingBefore = store.CountPending();

        var removed = store.PurgeSentBefore(cutoff);

        Assert.Equal(2, removed);
        Assert.Equal(
            new[] { "sent-edge-at", "sent-new", "unsent-ancient", "unsent-failed-ancient", "unsent-new" }.Order(),
            AllIds().Order());
        Assert.Equal(dueBefore, store.ListDue(T0, 100).Select(r => r.Id).ToArray());
        Assert.Equal(pendingBefore, store.CountPending());
        Assert.Equal(3, pendingBefore);
        Assert.Equal(0, store.PurgeSentBefore(cutoff)); // idempotent
    }

    [Fact]
    public void PurgeSentBefore_WithANonUtcCutoff_ComparesAtTheSameInstant()
    {
        var store = new AuditReplicaStore(_paths);
        store.Enqueue("a", "{}", T0.AddDays(-50));
        store.MarkSent("a", T0.AddDays(-40));
        store.Enqueue("b", "{}", T0.AddDays(-50));
        store.MarkSent("b", T0.AddDays(-20));

        var cutoffPlus14 = T0.AddDays(-30).ToOffset(TimeSpan.FromHours(14));
        Assert.Equal(1, store.PurgeSentBefore(cutoffPlus14));
        Assert.Equal(["b"], AllIds());
    }

    [Fact]
    public void Schema_HasTheDueAndSentAtIndexes_AndAnOldDatabaseWithoutThemIsUpgradedKeepingItsRows()
    {
        // A database created by the previous schema: the table, rows, no indexes.
        Exec("""
            CREATE TABLE audit_replica_queue (
                id TEXT PRIMARY KEY, envelope_json TEXT NOT NULL, enqueued_at TEXT NOT NULL,
                sent INTEGER NOT NULL DEFAULT 0, sent_at TEXT, attempts INTEGER NOT NULL DEFAULT 0,
                next_attempt_at TEXT NOT NULL, last_error TEXT);
            INSERT INTO audit_replica_queue (id, envelope_json, enqueued_at, sent, next_attempt_at)
            VALUES ('legacy', '{}', '2026-01-01T00:00:00.0000000+00:00', 0, '2026-01-01T00:00:00.0000000+00:00');
            """);

        var store = new AuditReplicaStore(_paths);
        _ = new AuditReplicaStore(_paths); // a second open is idempotent

        using var connection = OpenDb();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'index' AND tbl_name = 'audit_replica_queue' AND sql IS NOT NULL;";
        using var reader = command.ExecuteReader();
        var indexes = new List<string>();
        while (reader.Read())
        {
            indexes.Add(reader.GetString(1).Replace("\n", " "));
        }

        Assert.Contains(indexes, sql => sql.Contains("(sent, next_attempt_at)", StringComparison.Ordinal));
        Assert.Contains(indexes, sql => sql.Contains("(sent_at)", StringComparison.Ordinal));
        Assert.Equal(1, store.CountPending());
        Assert.Equal("legacy", Assert.Single(store.ListDue(DateTimeOffset.UtcNow, 10)).Id);
    }

    [Fact]
    public void ListDue_UsesTheDueIndex()
    {
        _ = new AuditReplicaStore(_paths);
        using var connection = OpenDb();
        using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN SELECT id FROM audit_replica_queue WHERE sent = 0 AND next_attempt_at <= 'x' ORDER BY enqueued_at ASC LIMIT 5;";
        using var reader = command.ExecuteReader();
        var plan = new List<string>();
        while (reader.Read())
        {
            plan.Add(reader.GetString(3));
        }

        Assert.Contains(plan, p => p.Contains("USING INDEX", StringComparison.OrdinalIgnoreCase) && p.Contains("audit_replica", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PurgeSentBefore_WithAnEnvelopeCarryingTextOfAnyShape_NeverNeedsToReadIt()
    {
        var store = new AuditReplicaStore(_paths);
        var odd = "caff\u00e8\r\n\0\u2028 \u2713" + new string('x', 200_000);
        store.Enqueue("odd", odd, T0.AddDays(-90));
        store.MarkSent("odd", T0.AddDays(-80));

        Assert.Equal(1, store.PurgeSentBefore(T0.AddDays(-30)));
        Assert.Empty(AllIds());
    }

    // ---- service ----

    [Fact]
    public async Task SendLoop_RunsThePurgeAtStart_DeletesOldSentRows_AndAuditsTheCountOnly()
    {
        var store = new AuditReplicaStore(_paths);
        store.Enqueue("sent-old", "{\"secret\":\"CANARY-purge-payload\"}", T0.AddDays(-90));
        store.MarkSent("sent-old", T0.AddDays(-89));
        store.Enqueue("unsent-old", EnvelopeJson("u"), T0.AddDays(-90));
        var ledger = new AuditLedger(_paths);

        using var service = NewService(store, ledger);
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "the send loop never ran the purge");

        var record = Assert.Single(ledger.ReadAll(), r => r.Action == PurgeAction);
        Assert.Equal("allow", record.Outcome);
        Assert.Contains("removed=1", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("sent-old", record.Detail + record.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("CANARY-purge-payload", TestDirectories.ReadSharedText(_paths.AuditLogPath), StringComparison.Ordinal);
        Assert.Contains("unsent-old", AllIds());
        Assert.DoesNotContain("sent-old", AllIds());
    }

    [Fact]
    public async Task Purge_RunsAtMostOncePerDay_OnTheInjectedClock()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new AuditLedger(_paths);
        using var service = NewService(store, ledger);
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "first purge missing");

        for (var i = 0; i < 20; i++)
        {
            Assert.False(service.PurgeIfDue());
        }

        _clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
        Assert.False(service.PurgeIfDue());
        Assert.Equal(1, AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction));

        _clock.Advance(TimeSpan.FromMinutes(2));
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 2 || service.PurgeIfDue(), "second purge missing a day later");
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 2, "second purge was not audited");
        Assert.False(service.PurgeIfDue());
        Assert.Equal(2, AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction));
    }

    [Fact]
    public async Task Purge_FromTwoConcurrentCallers_RunsExactlyOnce()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new AuditLedger(_paths);
        using var service = NewService(store, ledger);
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "first purge missing");
        _clock.Advance(TimeSpan.FromDays(2));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(service.PurgeIfDue)));

        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 2, "second purge missing");
        // The background loop may have won the claim, in which case none of the callers did; never more than one run in total.
        Assert.True(results.Count(r => r) <= 1);
        Assert.Equal(2, AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction));
    }

    [Fact]
    public async Task FailingPurge_IsAuditedWithTheTypeOnly_AndTheLoopKeepsRunning()
    {
        var store = new AuditReplicaStore(_paths);
        Exec("ALTER TABLE audit_replica_queue RENAME TO audit_replica_queue_broken;");
        var ledger = new AuditLedger(_paths);
        using var service = NewService(store, ledger);

        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "failed purge was not audited");
        var failure = Assert.Single(ledger.ReadAll(), r => r.Action == PurgeAction);
        Assert.Equal("error", failure.Outcome);
        Assert.Equal(nameof(SqliteException), failure.Reason);
        Assert.DoesNotContain("audit_replica_queue", failure.Detail + failure.Reason, StringComparison.Ordinal);

        // Recovered database + a day later: the loop is still alive and the purge works again.
        Exec("ALTER TABLE audit_replica_queue_broken RENAME TO audit_replica_queue;");
        store.Enqueue("sent-old", "{}", _clock.GetUtcNow().AddDays(-90));
        store.MarkSent("sent-old", _clock.GetUtcNow().AddDays(-80));
        _clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() => AllIds().Count == 0, "the loop did not purge again after a failure");
        await WaitUntilAsync(() => ledger.ReadAll().Any(r => r.Action == PurgeAction && r.Outcome == "allow"), "recovery purge was not audited");
    }

    [Fact]
    public async Task FailingPurge_WithAFailingAuditWrite_NeverThrowsOutOfTheLoop()
    {
        var store = new AuditReplicaStore(_paths);
        Exec("ALTER TABLE audit_replica_queue RENAME TO audit_replica_queue_broken;");
        var ledger = new ThrowingLedger(_paths);
        using var service = NewService(store, ledger);

        await WaitUntilAsync(() => Volatile.Read(ref ledger.WriteAttempts) >= 1, "the failing purge never tried to audit");
        Assert.False(service.PurgeIfDue()); // claimed already, and a failing audit write never escapes
        _clock.Advance(TimeSpan.FromDays(2));
        var before = Volatile.Read(ref ledger.WriteAttempts);
        await WaitUntilAsync(() => Volatile.Read(ref ledger.WriteAttempts) > before, "the send loop stopped after a failing audit write");
    }

    [Fact]
    public async Task Purge_WithTheProductionRetention_KeepsASentRowYoungerThan30Days_AndDropsOneOlder()
    {
        var store = new AuditReplicaStore(_paths);
        store.Enqueue("young", "{}", T0.AddDays(-40));
        store.MarkSent("young", T0.AddDays(-29));
        store.Enqueue("old", "{}", T0.AddDays(-40));
        store.MarkSent("old", T0.AddDays(-31));
        var ledger = new AuditLedger(_paths);

        using var service = NewService(store, ledger);
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "purge missing");

        Assert.Equal(["young"], AllIds());
    }

    // ---- GetStatus fail-soft ----

    [Fact]
    public async Task GetStatus_WithABrokenReplicaTable_StillReturnsTheEnqueueFailureCounters_AndQueuedMinusOne()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new AuditLedger(_paths);
        using var service = NewService(store, ledger);
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), PurgeAction) >= 1, "startup purge missing");
        Exec("DROP TABLE audit_replica_queue;");

        var envelope = _bus.BuildEnvelope("rz.assistant.test", "s", new { marker = "x" }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c-x");
        _bus.Publish(envelope);
        await WaitUntilAsync(() => service.EnqueueFailures >= 1, "the failed enqueue was not counted");

        var status = service.GetStatus(); // CountPending throws SqliteException on the missing table: must not escape

        Assert.Equal(-1, status.Queued);
        Assert.True(status.EnqueueFailures >= 1);
        Assert.False(string.IsNullOrEmpty(status.LastEnqueueError));
        Assert.DoesNotContain("audit_replica_queue", System.Text.Json.JsonSerializer.Serialize(status, RyzhukJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void GetStatus_WithAHealthyTable_ReportsTheRealPendingCount()
    {
        var store = new AuditReplicaStore(_paths);
        store.Enqueue("p1", EnvelopeJson("p1"), T0);
        store.Enqueue("p2", EnvelopeJson("p2"), T0);
        using var service = NewService(store, new AuditLedger(_paths));

        Assert.Equal(2, service.GetStatus().Queued);
    }
}
