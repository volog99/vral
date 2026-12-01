using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Infrastructure;

namespace Ryzhuk.Assistant.Tests;

public sealed class InfrastructureReadCapabilityTests
{
    [Fact]
    public async Task ReadOperation_IsRoutedToMatchingProvider()
    {
        var provider = new RecordingProvider(InfrastructureProvider.HetznerSsh);
        var capability = new InfrastructureReadCapability([provider]);

        var result = await capability.ExecuteAsync(new CapabilityRequest(
            "infrastructure.read",
            "test",
            "health check",
            new Dictionary<string, string>
            {
                ["target_id"] = "hetzner-37-27-191-255",
                ["operation"] = "server.health.read"
            }));

        Assert.Equal("server.health.read", provider.LastOperation?.Operation);
        Assert.NotNull(result);
    }

    [Fact]
    public async Task WriteLikeOperation_IsRejectedBeforeProvider()
    {
        var provider = new RecordingProvider(InfrastructureProvider.HetznerSsh);
        var capability = new InfrastructureReadCapability([provider]);

        await Assert.ThrowsAsync<ArgumentException>(() => capability.ExecuteAsync(new CapabilityRequest(
            "infrastructure.read",
            "test",
            "attempted change",
            new Dictionary<string, string>
            {
                ["target_id"] = "hetzner-37-27-191-255",
                ["operation"] = "server.restart"
            })));

        Assert.Null(provider.LastOperation);
    }

    [Fact]
    public void Descriptor_IsSafeAndDoesNotRequireExplicitApproval()
    {
        var capability = new InfrastructureReadCapability(
            [new RecordingProvider(InfrastructureProvider.HetznerSsh)]);

        Assert.Equal(CapabilityRisk.Safe, capability.Descriptor.Risk);
        Assert.False(capability.Descriptor.RequiresExplicitApproval);
    }

    private sealed class RecordingProvider(InfrastructureProvider provider) : IInfrastructureProvider
    {
        public InfrastructureProvider Provider => provider;
        public InfrastructureOperation? LastOperation { get; private set; }

        public Task<InfrastructureOperationResult> ExecuteAsync(
            InfrastructureOperation operation,
            CancellationToken cancellationToken = default)
        {
            LastOperation = operation;
            return Task.FromResult(new InfrastructureOperationResult(
                operation.TargetId,
                operation.Operation,
                true,
                true,
                "test",
                Guid.NewGuid().ToString("N")));
        }
    }
}
