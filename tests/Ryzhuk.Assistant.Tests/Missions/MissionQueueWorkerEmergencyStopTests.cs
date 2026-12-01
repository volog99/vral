using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// SECFIX1 slice 1 (audit F2): while the emergency stop is engaged the queue worker never dequeues (so nothing is leased or run);
/// the items stay queued and polling resumes by itself once the stop is lifted. Production poll interval, no test-cheap options.
/// </summary>
public sealed class MissionQueueWorkerEmergencyStopTests
{
    private sealed class CountingQueue : IMissionQueue
    {
        private int _dequeues;

        public int Dequeues => Volatile.Read(ref _dequeues);

        public Task EnqueueAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<MissionQueueItem?> DequeueAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _dequeues);
            return Task.FromResult<MissionQueueItem?>(null);
        }

        public Task CompleteAsync(string missionId, CancellationToken ct) => Task.CompletedTask;

        public Task<int> ReclaimLeasedAsync(CancellationToken ct) => Task.FromResult(0);
    }

    [Fact]
    public async Task Worker_does_not_dequeue_while_stopped_and_resumes_polling_when_the_stop_is_lifted()
    {
        var queue = new CountingQueue();
        var stop = new CapabilityEmergencyStop();
        stop.Engage();
        using var worker = new MissionQueueWorker(queue, runner: null!, MissionQueueOptions.Resolve(), stop);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(900)); // several production poll intervals (200 ms)
            Assert.Equal(0, queue.Dequeues);

            stop.Reset();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (queue.Dequeues == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            Assert.True(queue.Dequeues > 0, "polling must resume once the stop is lifted");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Worker_stops_dequeuing_when_the_stop_is_engaged_mid_run()
    {
        var queue = new CountingQueue();
        var stop = new CapabilityEmergencyStop();
        using var worker = new MissionQueueWorker(queue, runner: null!, MissionQueueOptions.Resolve(), stop);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (queue.Dequeues == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            Assert.True(queue.Dequeues > 0);
            stop.Engage();
            await Task.Delay(TimeSpan.FromMilliseconds(400)); // lets an in-flight poll finish
            var atStop = queue.Dequeues;
            await Task.Delay(TimeSpan.FromMilliseconds(900));

            Assert.Equal(atStop, queue.Dequeues);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }
}
