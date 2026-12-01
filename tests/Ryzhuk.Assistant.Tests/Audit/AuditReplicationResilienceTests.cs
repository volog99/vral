using System.Net;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>QUALFIX1-S4 (audit R3): one failing <see cref="AuditReplicaStore.Enqueue"/> must not end the consume loop.</summary>
public sealed class AuditReplicationResilienceTests : IDisposable
{
    private const string Canary = "CANARY-envelope-payload-secret-9f3a";
    private const string FailureAction = "audit_replication.enqueue_failed";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-auditrepl-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AssistantEventBus _bus = new();
    private readonly RyzhukOsAdapterClient _adapter;

    public AuditReplicationResilienceTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-auditrepl");
        // Ryzhuk OS is "down": every send fails, so queued rows stay pending and can be counted.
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
            // Only the enqueue-failure audits are counted: the daily replica purge (QUALFIX1-S7) writes its own audit record at start.
            if (action == FailureAction)
            {
                Interlocked.Increment(ref WriteAttempts);
            }

            throw new IOException("audit disk full");
        }
    }

    private EventEnvelope Publish(string marker)
    {
        var envelope = _bus.BuildEnvelope("rz.assistant.test", "s", new { marker, secret = Canary }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c-" + marker);
        _bus.Publish(envelope);
        return envelope;
    }

    private void DropQueueTable()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE audit_replica_queue;";
        command.ExecuteNonQuery();
    }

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

    [Fact]
    public async Task OneFailingEnqueue_IsAuditedWithoutThePayload_AndLaterEnvelopesAreStillQueued()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new AuditLedger(_paths);
        using var service = new AuditReplicationService(_bus, store, _adapter, ledger);
        DropQueueTable();

        Publish("first");
        await WaitUntilAsync(() => AuditAssert.CountByAction(ledger.ReadAll(), FailureAction) >= 1, "failed enqueue was not audited");

        _ = new AuditReplicaStore(_paths); // recreates the table (CREATE IF NOT EXISTS), as a recovered database would be
        var later = Publish("second");
        await WaitUntilAsync(() => store.CountPending() >= 1, "later envelope was not enqueued: the consume loop ended");

        var rows = store.ListDue(DateTimeOffset.UtcNow.AddHours(1), 10);
        Assert.Equal(later.Id, Assert.Single(rows).Id);

        var record = Assert.Single(ledger.ReadAll(), r => r.Action == FailureAction);
        Assert.Equal("error", record.Outcome);
        var everything = string.Join('|', record.Reason, record.Detail, record.Actor, record.NodeId, TestDirectories.ReadSharedText(_paths.AuditLogPath));
        Assert.DoesNotContain(Canary, everything);
        Assert.DoesNotContain(Canary, service.LastEnqueueError ?? "");
        Assert.Equal(1, service.EnqueueFailures);
    }

    [Fact]
    public async Task FailingEnqueue_WithAFailingAuditWrite_StillKeepsConsuming_AndTheGapIsExplicit()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new ThrowingLedger(_paths);
        using var service = new AuditReplicationService(_bus, store, _adapter, ledger);
        DropQueueTable();

        Publish("first");
        await WaitUntilAsync(() => Volatile.Read(ref ledger.WriteAttempts) >= 1, "failure was not even attempted to audit");

        _ = new AuditReplicaStore(_paths);
        Publish("second");
        await WaitUntilAsync(() => store.CountPending() >= 1, "later envelope was not enqueued after a failing audit write");

        // The audit record is missing (the write threw), but the gap is visible on the service.
        Assert.Equal(1, service.EnqueueFailures);
        Assert.False(string.IsNullOrEmpty(service.LastEnqueueError));
        Assert.DoesNotContain(Canary, service.LastEnqueueError);
    }

    [Fact]
    public async Task GetStatus_ExposesEnqueueFailureCountAndTypeName_WhenStoreAndLedgerBothFail_WithoutTheCanary()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new ThrowingLedger(_paths);
        using var service = new AuditReplicationService(_bus, store, _adapter, ledger);
        DropQueueTable();

        Publish("first");
        await WaitUntilAsync(() => Volatile.Read(ref ledger.WriteAttempts) >= 1, "failure was not even attempted to audit");

        _ = new AuditReplicaStore(_paths); // recovered database: CountPending (used by GetStatus) needs the table again
        var status = service.GetStatus();
        Assert.True(status.EnqueueFailures > 0);
        Assert.False(string.IsNullOrEmpty(status.LastEnqueueError));
        Assert.Contains("Exception", status.LastEnqueueError!);

        var json = System.Text.Json.JsonSerializer.Serialize(status, RyzhukJson.Options);
        Assert.DoesNotContain(Canary, json);
        Assert.DoesNotContain("audit disk full", json);
    }

    [Fact]
    public void GetStatus_ReportsNoEnqueueFailures_ByDefault()
    {
        var store = new AuditReplicaStore(_paths);
        using var service = new AuditReplicationService(_bus, store, _adapter, new AuditLedger(_paths));

        var status = service.GetStatus();
        Assert.Equal(0, status.EnqueueFailures);
        Assert.Null(status.LastEnqueueError);
    }

    [Fact]
    public async Task HealthyEnqueue_WritesNoFailureAudit_AndQueuesTheEnvelope()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new AuditLedger(_paths);
        using var service = new AuditReplicationService(_bus, store, _adapter, ledger);

        Publish("only");
        await WaitUntilAsync(() => store.CountPending() >= 1, "envelope was not enqueued");

        Assert.Equal(0, AuditAssert.CountByAction(ledger.ReadAll(), FailureAction));
        Assert.Equal(0, service.EnqueueFailures);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("SECRET-xyz");
    }

    [Fact]
    public async Task SendLoopFailure_IsCountedWithoutMessage()
    {
        using var throwingAdapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(_paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(new ThrowingHandler()) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: "http://127.0.0.1:8801/api/assistant-adapter/v1");
        var store = new AuditReplicaStore(_paths);
        var sendLoopErrors = new BackgroundErrorCounter();
        using var service = new AuditReplicationService(_bus, store, throwingAdapter, new AuditLedger(_paths), timeProvider: null, sendLoopErrors: sendLoopErrors);

        Publish("send");
        await WaitUntilAsync(() => service.SendFailures >= 1, "the send loop failure was not counted");

        Assert.Equal("send_loop: InvalidOperationException", service.LastSendError);
        var snapshot = sendLoopErrors.Snapshot();
        Assert.True(snapshot.Count >= 1, "injected counter saw " + snapshot.Count);
        Assert.Equal("audit_replication.send_loop", snapshot.LastSite);

        var status = service.GetStatus();
        Assert.True(status.SendFailures >= 1);
        Assert.Equal("send_loop: InvalidOperationException", status.LastSendError);
        var everything = System.Text.Json.JsonSerializer.Serialize(status, RyzhukJson.Options) + service.LastSendError + snapshot.LastSite;
        Assert.DoesNotContain("SECRET-xyz", everything);
    }

    [Fact]
    public void GetStatus_ReportsNoSendFailures_ByDefault()
    {
        using var service = new AuditReplicationService(_bus, new AuditReplicaStore(_paths), _adapter, new AuditLedger(_paths));

        var status = service.GetStatus();
        Assert.Equal(0, status.SendFailures);
        Assert.Null(status.LastSendError);
    }

    [Fact]
    public async Task EnqueueFailure_WithFailingAuditWrite_RecordsAnAuditGap()
    {
        var store = new AuditReplicaStore(_paths);
        var ledger = new ThrowingLedger(_paths);
        var auditGaps = new BackgroundErrorCounter();
        using var service = new AuditReplicationService(_bus, store, _adapter, ledger, timeProvider: null, auditGaps: auditGaps);
        DropQueueTable();

        Publish("first");
        await WaitUntilAsync(() => auditGaps.Snapshot().Count >= 1, "the failed audit write left no trace");

        Assert.Equal("audit_replication.enqueue_audit", auditGaps.Snapshot().LastSite);
    }
}
