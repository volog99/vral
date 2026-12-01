using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Capabilities;

/// <summary>A-005: the emergency stop engaging while a capability runs cancels it, not only the next call.</summary>
public sealed class CapabilityGatewayInFlightStopTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-gw-inflight-" + Guid.NewGuid().ToString("n"));

    public CapabilityGatewayInFlightStopTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public async Task Emergency_stop_cancels_an_in_flight_capability()
    {
        var capability = new BlockingCapability();
        var registry = new CapabilityRegistry();
        registry.Register(capability);
        var paths = new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions"));
        var stop = new CapabilityEmergencyStop();
        var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), new AuditLedger(paths), stop);

        var running = gateway.ExecuteAsync(new CapabilityRequest(BlockingCapability.Id, "test", "unit test"));
        Assert.True(await capability.Started.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        stop.Engage();
        var finished = await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(3)));

        Assert.Same(running, finished);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    private sealed class BlockingCapability : ICapability
    {
        public const string Id = "test.blocking";

        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CapabilityDescriptor Descriptor => new(Id, "Blocking", CapabilityRisk.Safe, false, "test");

        public async Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult(true);
            await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
            return null;
        }
    }
}
