using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>PERMREAL1B: <c>AssistantService.CheckPermission</c> reads the current configuration like <c>EvaluateForGate</c> (same lock, same ResolvePermission) and denies when paused.</summary>
public sealed class AssistantServicePermissionCheckTests : IDisposable
{
    private const string Capability = "write_files";

    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly ActionOrigin Self = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-perm-check-" + Guid.NewGuid().ToString("n"));
    private readonly ServiceProvider _provider;

    public AssistantServicePermissionCheckTests()
    {
        Directory.CreateDirectory(_root);
        _provider = new ServiceCollection()
            .AddRyzhukAssistantCore(_root)
            .AddSingleton<IExecutionSandbox>(new DeniedSandbox("permission check test: no sandbox probe"))
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private AssistantService Assistant => _provider.GetRequiredService<AssistantService>();

    [Fact]
    public void Paused_runtime_denies()
    {
        Assert.Equal(PolicyOutcome.Allow, Assistant.CheckPermission(Self, Capability, RiskClass.G0Observation, inScope: true).Decision);
        Assert.False(Assistant.Start(Owner, "c1").Conflict);
        Assert.False(Assistant.Pause(Owner, "c2").Conflict);

        var decision = Assistant.CheckPermission(Self, Capability, RiskClass.G0Observation, inScope: true);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("pausa", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Permission_switched_off_in_the_configuration_denies()
    {
        Assert.Equal(PolicyOutcome.Allow, Assistant.CheckPermission(Owner, Capability, RiskClass.G2ReversibleExperiment, inScope: true).Decision);

        var patch = Assistant.PatchConfig(new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = PermissionToggle.Off } } }, Owner, "c3");
        Assert.NotNull(patch.UpdatedConfig);

        var decision = Assistant.CheckPermission(Owner, Capability, RiskClass.G2ReversibleExperiment, inScope: true);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("disattivato", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Self_initiative_is_allowed_in_supervised_where_the_gate_asks_for_approval()
    {
        Assert.Equal(AutonomyMode.Supervised, Assistant.GetConfig().AutonomyMode);

        var gate = Assistant.EvaluateForGate(Self, Capability, RiskClass.G2ReversibleExperiment, inScope: true);
        var precondition = Assistant.CheckPermission(Self, Capability, RiskClass.G2ReversibleExperiment, inScope: true);

        Assert.Equal(PolicyOutcome.RequireApproval, gate.Decision);
        Assert.Equal(PolicyOutcome.Allow, precondition.Decision);
    }

    [Fact]
    public void Out_of_scope_denies_through_the_service()
    {
        var decision = Assistant.CheckPermission(Owner, Capability, RiskClass.G2ReversibleExperiment, inScope: false);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    [Fact]
    public void Active_owner_deny_rule_for_the_capability_denies_and_cites_the_rule()
    {
        Assert.Equal(PolicyOutcome.Allow, Assistant.CheckPermission(Owner, Capability, RiskClass.G2ReversibleExperiment, inScope: true).Decision);
        var rules = _provider.GetRequiredService<OwnerRuleService>();
        var proposed = rules.Propose(new OwnerRuleInput("Regola di prova", "action:" + Capability, "deny", null), OwnerRuleActors.Owner);
        var rule = rules.Activate(proposed.Id, OwnerRuleActors.Owner);

        var decision = Assistant.CheckPermission(Owner, Capability, RiskClass.G2ReversibleExperiment, inScope: true);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains(rule.Id, decision.Reason, StringComparison.Ordinal);
    }
}
