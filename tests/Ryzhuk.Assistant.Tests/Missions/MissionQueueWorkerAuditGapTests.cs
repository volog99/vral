using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>STAB6-S1: a worker-side failure whose audit write also fails is swallowed (the loop must survive) but leaves a code-only trace.</summary>
public sealed class MissionQueueWorkerAuditGapTests : IDisposable
{
    private const string Secret = "SECRET-xyz";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-mqw-gap-" + Guid.NewGuid().ToString("n"));

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException(Secret);
    }

    private sealed class OneItemQueue : IMissionQueue
    {
        private int _handedOut;

        public Task EnqueueAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<MissionQueueItem?> DequeueAsync(CancellationToken ct) =>
            Task.FromResult<MissionQueueItem?>(Interlocked.Exchange(ref _handedOut, 1) == 0 ? new MissionQueueItem("m-1", 1) : null);

        public Task CompleteAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<int> ReclaimLeasedAsync(CancellationToken ct) => Task.FromResult(0);
    }

    [Fact]
    public async Task RecordError_AuditFailure_IsCounted()
    {
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        var gaps = new BackgroundErrorCounter();
        using var worker = new MissionQueueWorker(
            new OneItemQueue(),
            (_, _) => throw new InvalidOperationException(Secret),
            MissionQueueOptions.Resolve(),
            new CapabilityEmergencyStop(),
            missions: null,
            audit: new ThrowingAudit(paths),
            backoffDelay: static (delay, ct) => Task.Delay(delay, ct),
            auditGaps: gaps);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (gaps.Snapshot().Count < 1)
            {
                guard.Token.ThrowIfCancellationRequested();
                await Task.Delay(5);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var snapshot = gaps.Snapshot();
        Assert.Equal("mission_queue.audit", snapshot.LastSite);
        Assert.DoesNotContain(Secret, snapshot.LastSite + snapshot.LastAt);
    }
}
