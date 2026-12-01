using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Infrastructure;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class InfrastructurePreflightTests
{
    [Fact]
    public async Task Runs_all_checks_through_capability_gateway()
    {
        var gateway = new CapabilityGateway(
            new CapabilityRegistry(),
            new AllowAllCapabilityPolicy(),
            new Ryzhuk.Assistant.Core.Audit.AuditLedger(
                new Ryzhuk.Assistant.Core.Storage.AssistantDataPaths(Path.Combine(Path.GetTempPath(), "rz-preflight-" + Guid.NewGuid().ToString("N")))),
            new CapabilityEmergencyStop());

        // The production integration is covered by DI; this test intentionally
        // verifies the preflight's result contract without making network/SSH calls.
        var preflight = new InfrastructurePreflight(gateway);
        var result = await preflight.RunAsync();

        Assert.Equal(4, result.Items.Count);
        Assert.False(result.Success);
        Assert.All(result.Items, item => Assert.False(item.Success));
    }

    private sealed class AllowAllCapabilityPolicy : ICapabilityPolicy
    {
        public CapabilityDecision Evaluate(CapabilityRequest request, CapabilityDescriptor descriptor) =>
            new(CapabilityDecisionKind.Allowed, descriptor.Id, "test");
    }
}
