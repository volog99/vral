using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Snapshots;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>STAB11: the instant the zone check receives is the injected clock's, not the real one.</summary>
public sealed class ControlPlaneGateClockTests : IDisposable
{
    private readonly string _root = TrustTestPaths.NewRoot();
    private readonly ServiceProvider _provider;

    public ControlPlaneGateClockTests()
    {
        _provider = new ServiceCollection().AddRyzhukAssistantCore(_root).AddSingleton<IExecutionSandbox>(new DeniedSandbox("gate clock test")).BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    [Fact]
    public async Task Zone_authorization_uses_injected_clock()
    {
        var instant = new DateTimeOffset(2031, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var recorder = new RecordingAuthorizer();
        var gate = new ControlPlaneGate(
            _provider.GetRequiredService<AssistantService>(), _provider.GetRequiredService<AuditLedger>(), _provider.GetRequiredService<ApprovalsService>(),
            _provider.GetRequiredService<SnapshotService>(), _provider.GetRequiredService<AssistantEventBus>(), recorder, new MutableClock(instant));

        var result = await gate.ExecuteAsync(
            new GateRequest
            {
                Origin = new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.AssistantOwnerSession },
                Capability = "memory_propose",
                RiskClass = RiskClass.G1SafeOptimization,
                ActionName = "memory.propose",
                CorrelationId = "corr-clock",
                ResourceRef = "memory:propose",
                PendingActionKind = "memory.propose",
                PayloadJson = "{}",
            },
            () => Task.FromResult<object?>("ok"));

        Assert.Equal(GateStatus.Executed, result.Status);
        Assert.Equal(instant, Assert.Single(recorder.Instants));
    }

    private sealed class RecordingAuthorizer : IZoneAuthorizer
    {
        public List<DateTimeOffset> Instants { get; } = [];

        public ZoneAuthorization Authorize(string zone, ZoneOperation op, AuthorizationContext ctx)
        {
            Instants.Add(ctx.Now);
            return new ZoneAuthorization.Unavailable(TrustComponent.Engine, TrustEnforcement.Shadow);
        }
    }
}
