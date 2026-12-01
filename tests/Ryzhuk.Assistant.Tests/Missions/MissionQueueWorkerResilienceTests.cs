using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// QUALFIX1 slice 1 (audit R1, R2, T2): a failing queue (SQLite BUSY, disk full) or a throwing runner never ends the worker loop
/// (a dead BackgroundService stops the host), the item is always completed, and Dequeue/Complete take the write lock up front
/// (BEGIN IMMEDIATE) so two concurrent workers cannot hit the unretried read-to-write upgrade failure. Audit assertions filter by action prefix.
/// </summary>
public sealed class MissionQueueWorkerResilienceTests
{
    private const string AuditPrefix = "mission_queue.";

    /// <summary>Scripted queue: each DequeueAsync call runs the next scripted step (throw, item or empty); then it stays empty.</summary>
    private sealed class ScriptedQueue : IMissionQueue
    {
        private readonly Queue<Func<MissionQueueItem?>> _script;
        private readonly Func<string, Task>? _onComplete;
        private readonly List<string> _completed = [];
        private readonly List<bool> _completeTokenCancelled = [];

        public ScriptedQueue(IEnumerable<Func<MissionQueueItem?>> script, Func<string, Task>? onComplete = null)
        {
            _script = new Queue<Func<MissionQueueItem?>>(script);
            _onComplete = onComplete;
        }

        public IReadOnlyList<string> Completed
        {
            get
            {
                lock (_completed)
                {
                    return [.. _completed];
                }
            }
        }

        public IReadOnlyList<bool> CompleteTokenCancelled
        {
            get
            {
                lock (_completed)
                {
                    return [.. _completeTokenCancelled];
                }
            }
        }

        public Task EnqueueAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<MissionQueueItem?> DequeueAsync(CancellationToken ct)
        {
            Func<MissionQueueItem?>? step;
            lock (_script)
            {
                step = _script.Count > 0 ? _script.Dequeue() : null;
            }

            return Task.FromResult(step?.Invoke());
        }

        public async Task CompleteAsync(string missionId, CancellationToken ct)
        {
            lock (_completed)
            {
                _completed.Add(missionId);
                _completeTokenCancelled.Add(ct.IsCancellationRequested);
            }

            if (_onComplete is not null)
            {
                await _onComplete(missionId).ConfigureAwait(false);
            }
        }

        public Task<int> ReclaimLeasedAsync(CancellationToken ct) => Task.FromResult(0);
    }

    private sealed class RecordingDelay
    {
        private readonly List<TimeSpan> _delays = [];

        public IReadOnlyList<TimeSpan> Delays
        {
            get
            {
                lock (_delays)
                {
                    return [.. _delays];
                }
            }
        }

        public Task DelayAsync(TimeSpan delay, CancellationToken ct)
        {
            lock (_delays)
            {
                _delays.Add(delay);
            }

            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingAuditLedger : AuditLedger
    {
        public ThrowingAuditLedger(AssistantDataPaths paths) : base(paths)
        {
        }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
            => throw new IOException("audit disk full");
    }

    private static MissionQueueWorker NewWorker(IMissionQueue queue, Func<string, CancellationToken, Task> run, RecordingDelay delay, AuditLedger? audit) =>
        new(queue, run, MissionQueueOptions.Resolve(), new CapabilityEmergencyStop(), missions: null, audit, delay.DelayAsync);

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), what);
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rz-qf1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task Dequeue_throws_once_worker_survives()
    {
        var dir = NewTempDir();
        try
        {
            var audit = new AuditLedger(new AssistantDataPaths(dir));
            var ran = new List<string>();
            var queue = new ScriptedQueue([() => throw new InvalidOperationException("SQLite Error 5: 'database is locked'"), () => new MissionQueueItem("m-1", 1)]);
            var delay = new RecordingDelay();
            using var worker = NewWorker(queue, (id, _) => { lock (ran) { ran.Add(id); } return Task.CompletedTask; }, delay, audit);

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(() => queue.Completed.Count == 1, "the item after the failed dequeue must run and be completed");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(["m-1"], ran);
            Assert.Equal(TimeSpan.FromSeconds(1), delay.Delays[0]); // first backoff step, injected so the test never sleeps
            Assert.Contains(audit.ReadAll(), r => r.Action.StartsWith(AuditPrefix + "dequeue_error", StringComparison.Ordinal) && r.Outcome == "error");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }

    [Fact]
    public async Task Dequeue_keeps_failing_worker_survives_and_backoff_grows_to_the_30s_cap_then_resets_on_success()
    {
        var failures = 8; // 1,2,4,8,16,30,30,30
        var script = Enumerable.Range(0, failures).Select<int, Func<MissionQueueItem?>>(_ => () => throw new IOException("disk full")).ToList();
        script.Add(() => new MissionQueueItem("m-ok", 1));
        script.Add(() => throw new IOException("disk full again"));
        script.Add(() => new MissionQueueItem("m-ok2", 1));
        var queue = new ScriptedQueue(script);
        var delay = new RecordingDelay();
        using var worker = NewWorker(queue, (_, _) => Task.CompletedTask, delay, audit: null);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => queue.Completed.Count == 2, "both items must run");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        var backoffs = delay.Delays.Take(failures + 1).ToArray();
        Assert.Equal([1, 2, 4, 8, 16, 30, 30, 30, 1], backoffs.Select(d => (int)d.TotalSeconds));
    }

    [Fact]
    public void Backoff_boundaries_are_one_second_to_thirty_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), MissionQueueWorker.BackoffFor(1));
        Assert.Equal(TimeSpan.FromSeconds(16), MissionQueueWorker.BackoffFor(5));
        Assert.Equal(TimeSpan.FromSeconds(30), MissionQueueWorker.BackoffFor(6));
        Assert.Equal(TimeSpan.FromSeconds(30), MissionQueueWorker.BackoffFor(10_000));
        Assert.Equal(TimeSpan.FromSeconds(1), MissionQueueWorker.BackoffFor(0));
    }

    [Fact]
    public async Task Dequeue_throws_and_audit_write_also_fails_worker_still_survives()
    {
        var dir = NewTempDir();
        try
        {
            var audit = new ThrowingAuditLedger(new AssistantDataPaths(dir));
            var queue = new ScriptedQueue([() => throw new IOException("disk full"), () => new MissionQueueItem("m-1", 1)]);
            using var worker = NewWorker(queue, (_, _) => Task.CompletedTask, new RecordingDelay(), audit);

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(() => queue.Completed.Count == 1, "a failing audit write must not stop the loop");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }

    [Fact]
    public async Task Complete_throws_loop_continues()
    {
        var dir = NewTempDir();
        try
        {
            var audit = new AuditLedger(new AssistantDataPaths(dir));
            var ran = new List<string>();
            var queue = new ScriptedQueue(
                [() => new MissionQueueItem("m-1", 1), () => new MissionQueueItem("m-2", 1)],
                onComplete: id => id == "m-1" ? throw new IOException("database or disk is full") : Task.CompletedTask);
            using var worker = NewWorker(queue, (id, _) => { lock (ran) { ran.Add(id); } return Task.CompletedTask; }, new RecordingDelay(), audit);

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(() => queue.Completed.Count == 2, "the next item must be taken after a failed CompleteAsync");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(["m-1", "m-2"], ran);
            Assert.Contains(audit.ReadAll(), r => r.Action.StartsWith(AuditPrefix + "complete_error", StringComparison.Ordinal) && r.Outcome == "error");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }

    [Fact]
    public async Task Runner_throws_item_completed()
    {
        var dir = NewTempDir();
        try
        {
            var audit = new AuditLedger(new AssistantDataPaths(dir));
            var queue = new ScriptedQueue([() => new MissionQueueItem("m-1", 1), () => new MissionQueueItem("m-2", 1)]);
            var seen = new List<string>();
            using var worker = NewWorker(
                queue,
                (id, _) =>
                {
                    lock (seen) { seen.Add(id); }
                    return id == "m-1" ? throw new InvalidOperationException("missione non trovata: m-1") : Task.CompletedTask;
                },
                new RecordingDelay(),
                audit);

            await worker.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(() => queue.Completed.Count == 2, "the throwing run must still be completed and the loop must continue");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(["m-1", "m-2"], queue.Completed);
            Assert.Contains(audit.ReadAll(), r => r.Action.StartsWith(AuditPrefix + "run_error", StringComparison.Ordinal) && r.Outcome == "error");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }

    [Fact]
    public async Task Shutdown_cancel_during_the_run_still_completes_the_item_with_a_non_cancelled_token()
    {
        var queue = new ScriptedQueue([() => new MissionQueueItem("m-1", 1)]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = NewWorker(queue, async (_, ct) => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); }, new RecordingDelay(), audit: null);

        await worker.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(["m-1"], queue.Completed);
        Assert.Equal([false], queue.CompleteTokenCancelled);
    }

    [Fact]
    public async Task Sqlite_concurrent_dequeue_single_winner()
    {
        var dir = NewTempDir();
        try
        {
            var queue = new SqliteMissionQueue(new AssistantDataPaths(dir));

            // Many rounds, each with one queued item and several callers released together: a deferred BEGIN fails here with SQLITE_BUSY_SNAPSHOT.
            for (var round = 0; round < 30; round++)
            {
                var id = "m-" + round;
                await queue.EnqueueAsync(id, CancellationToken.None);
                using var gate = new ManualResetEventSlim(false);
                var callers = Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
                {
                    gate.Wait();
                    return queue.DequeueAsync(CancellationToken.None).GetAwaiter().GetResult();
                }, TaskCreationOptions.LongRunning)).ToArray();
                gate.Set();
                var results = await Task.WhenAll(callers);

                Assert.Equal(1, results.Count(r => r is not null));
                Assert.Equal(id, results.Single(r => r is not null)!.MissionId);
                await queue.CompleteAsync(id, CancellationToken.None);
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }

    [Fact]
    public async Task Sqlite_concurrent_complete_and_dequeue_never_throw_and_lose_no_item()
    {
        var dir = NewTempDir();
        try
        {
            var queue = new SqliteMissionQueue(new AssistantDataPaths(dir));
            for (var round = 0; round < 30; round++)
            {
                await queue.EnqueueAsync("m-a" + round, CancellationToken.None);
                var first = await queue.DequeueAsync(CancellationToken.None); // leased
                await queue.EnqueueAsync("m-b" + round, CancellationToken.None);
                using var gate = new ManualResetEventSlim(false);
                var complete = Task.Run(async () => { gate.Wait(); await queue.CompleteAsync(first!.MissionId, CancellationToken.None); });
                var dequeue = Task.Run(async () => { gate.Wait(); return await queue.DequeueAsync(CancellationToken.None); });
                gate.Set();
                await complete;
                var second = await dequeue;

                Assert.Equal("m-b" + round, second!.MissionId);
                await queue.CompleteAsync(second.MissionId, CancellationToken.None);
            }
        }
        finally
        {
            TestDirectories.DeleteRecursive(dir);
        }
    }
}
