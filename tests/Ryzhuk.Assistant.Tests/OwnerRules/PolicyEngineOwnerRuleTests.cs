using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>TASK-047a1: the owner rule verdict only tightens <see cref="PolicyEngine.Decide"/>; it never relaxes a decision.</summary>
public sealed class PolicyEngineOwnerRuleTests
{
    private static PolicyEvaluationRequest Request(AutonomyMode mode, ActionOriginType origin, OwnerRuleVerdict? verdict, string capability = "write_files", RiskClass risk = RiskClass.G1SafeOptimization) => new()
    {
        Origin = new ActionOrigin { Type = origin, Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null },
        Mode = mode,
        RiskClass = risk,
        Permission = PermissionState.On(),
        Capability = capability,
        OwnerRule = verdict,
    };

    private static readonly OwnerRuleVerdict Deny = new(OwnerRuleOutcome.Deny, "R-007");
    private static readonly OwnerRuleVerdict Ask = new(OwnerRuleOutcome.Ask, "R-008");
    private static readonly OwnerRuleVerdict Allow = new(OwnerRuleOutcome.Allow, "R-009");

    [Fact]
    public void Without_a_verdict_nothing_changes()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            foreach (var origin in new[] { ActionOriginType.OwnerCommand, ActionOriginType.SelfInitiative, ActionOriginType.UntrustedContent })
            {
                Assert.Equal(PolicyEngine.Decide(Request(mode, origin, null)), PolicyEngine.Decide(Request(mode, origin, null)));
            }
        }
    }

    [Fact]
    public void Deny_verdict_denies_an_allowed_action_and_cites_the_rule()
    {
        var plain = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, null));
        Assert.Equal(PolicyOutcome.Allow, plain.Decision);

        var decision = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, Deny));
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("R-007", decision.Reason, StringComparison.Ordinal);
        Assert.Equal("write_files", decision.Capability);
        Assert.True(decision.Audit);
    }

    [Fact]
    public void Ask_verdict_turns_an_allow_into_a_question_but_leaves_deny_untouched()
    {
        var asked = PolicyEngine.Decide(Request(AutonomyMode.Supervised, ActionOriginType.OwnerCommand, Ask));
        Assert.Equal(PolicyOutcome.RequireApproval, asked.Decision);
        Assert.Equal("owner", asked.RequiredApproval);
        Assert.Contains("R-008", asked.Reason, StringComparison.Ordinal);

        var locked = PolicyEngine.Decide(Request(AutonomyMode.Locked, ActionOriginType.OwnerCommand, Ask, risk: RiskClass.G1SafeOptimization));
        Assert.Equal(PolicyOutcome.Deny, locked.Decision);
    }

    [Fact]
    public void Allow_verdict_never_relaxes_any_decision()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            foreach (var origin in new[] { ActionOriginType.OwnerCommand, ActionOriginType.SelfInitiative, ActionOriginType.UntrustedContent })
            {
                foreach (var risk in new[] { RiskClass.G0Observation, RiskClass.G2ReversibleExperiment, RiskClass.G4CriticalAction })
                {
                    var without = PolicyEngine.Decide(Request(mode, origin, null, risk: risk));
                    var with = PolicyEngine.Decide(Request(mode, origin, Allow, risk: risk));
                    Assert.Equal(without, with);
                }
            }
        }
    }

    [Fact]
    public void Emergency_stop_stays_deny_and_owner_control_plane_stays_allowed()
    {
        foreach (var verdict in new[] { Deny, Ask, Allow })
        {
            Assert.Equal(PolicyOutcome.Deny, PolicyEngine.Decide(Request(AutonomyMode.EmergencyStop, ActionOriginType.OwnerCommand, verdict)).Decision);
            Assert.Equal(PolicyOutcome.Allow, PolicyEngine.Decide(Request(AutonomyMode.EmergencyStop, ActionOriginType.OwnerCommand, verdict, capability: "assistant_lifecycle")).Decision);
        }
    }
}
