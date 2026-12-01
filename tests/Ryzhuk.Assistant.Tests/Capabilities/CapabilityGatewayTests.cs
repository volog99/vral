using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Capabilities;

public sealed class CapabilityGatewayTests
{
    [Fact]
    public async Task UnknownCapabilityIsRejected()
    {
        var root = NewRoot();
        try
        {
            var gateway = CreateGateway(new CapabilityRegistry(), root);
            await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ExecuteAsync(new("missing", "test", "unit test")));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task CriticalCapabilityRequiresApproval()
    {
        var registry = new CapabilityRegistry();
        registry.Register(new FakeCapability(new(CapabilityIds.TerminalExecute, "Terminal", CapabilityRisk.Critical, true, "test")));
        var root = NewRoot();
        try
        {
            var gateway = CreateGateway(registry, root);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(new(CapabilityIds.TerminalExecute, "test", "unit test")));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task EmergencyStopEngagedRefusesExecutionAndIsAudited()
    {
        var registry = new CapabilityRegistry();
        var cap = new FakeCapability(new(CapabilityIds.TerminalExecute, "Terminal", CapabilityRisk.Safe, false, "test"));
        registry.Register(cap);
        var root = NewRoot();
        try
        {
            var stop = new CapabilityEmergencyStop();
            var audit = new AuditLedger(new AssistantDataPaths(root, Path.Combine(root, "missions")));
            var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), audit, stop);
            var request = new CapabilityRequest(CapabilityIds.TerminalExecute, "test", "unit test");

            Assert.Equal("executed", await gateway.ExecuteAsync(request));
            Assert.Equal(1, cap.Executions);

            stop.Engage();
            await Assert.ThrowsAsync<CapabilityEmergencyStopException>(() => gateway.ExecuteAsync(request));
            Assert.Equal(1, cap.Executions);
            Assert.Contains(audit.ReadAll(), r => r.Action == "capability.execute" && r.Outcome == "emergency_stop");

            stop.Reset();
            Assert.Equal("executed", await gateway.ExecuteAsync(request));
            Assert.Equal(2, cap.Executions);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task ExecutionAndDeniedExecutionAreWrittenToAuditLedger()
    {
        var registry = new CapabilityRegistry();
        registry.Register(new FakeCapability(new("safe.cap", "Safe", CapabilityRisk.Safe, false, "test")));
        registry.Register(new FakeCapability(new(CapabilityIds.TerminalExecute, "Terminal", CapabilityRisk.Critical, true, "test")));
        var root = NewRoot();
        try
        {
            var audit = new AuditLedger(new AssistantDataPaths(root, Path.Combine(root, "missions")));
            var gateway = new CapabilityGateway(registry, new DefaultCapabilityPolicy(), audit, new CapabilityEmergencyStop());

            await gateway.ExecuteAsync(new("safe.cap", "tester", "do it"));
            Assert.Contains(audit.ReadAll(), r => r.Action == "capability.execute" && r.Outcome == "success" && r.Actor == "tester" && r.Capability == "safe.cap");

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => gateway.ExecuteAsync(new(CapabilityIds.TerminalExecute, "tester", "deny me")));
            Assert.Contains(audit.ReadAll(), r => r.Action == "capability.execute" && r.Outcome == "approval_required" && r.Capability == CapabilityIds.TerminalExecute);
            Assert.True(audit.Verify().Ok);
        }
        finally { DeleteRoot(root); }
    }

    private static CapabilityGateway CreateGateway(CapabilityRegistry registry, string root)
    {
        var paths = new AssistantDataPaths(root, Path.Combine(root, "missions"));
        return new(registry, new DefaultCapabilityPolicy(), new AuditLedger(paths), new CapabilityEmergencyStop());
    }

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "rz-gateway-" + Guid.NewGuid().ToString("N"));
    private static void DeleteRoot(string root) { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }

    private sealed class FakeCapability(CapabilityDescriptor descriptor) : ICapability
    {
        public CapabilityDescriptor Descriptor { get; } = descriptor;
        public int Executions { get; private set; }
        public Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default)
        {
            Executions++;
            return Task.FromResult<object?>("executed");
        }
    }
}
