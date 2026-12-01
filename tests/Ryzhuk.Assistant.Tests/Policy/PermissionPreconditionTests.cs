using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// PERMREAL1B (spec permessi-reali §4.1): "is this permission on and does the mode allow it?" is a pure function, separate from "who decides".
/// The expected verdict below is written from the spec table, not derived from the engine.
/// </summary>
public sealed class PermissionPreconditionTests
{
    private const string Enforced = "write_files";

    public enum Perm { OnInScope, Off, OutOfScope }

    public static IEnumerable<object[]> Matrix()
    {
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        {
            foreach (var risk in new[] { RiskClass.G0Observation, RiskClass.G2ReversibleExperiment })
            {
                foreach (var perm in Enum.GetValues<Perm>())
                {
                    foreach (var origin in Enum.GetValues<ActionOriginType>())
                    {
                        yield return [mode, risk, perm, origin];
                    }
                }
            }
        }
    }

    private static PolicyEvaluationRequest Request(string? capability, ActionOriginType origin, AutonomyMode mode, RiskClass risk, PermissionState permission, OwnerRuleVerdict? rule = null) => new()
    {
        Origin = new ActionOrigin
        {
            Type = origin,
            Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
            SourceRef = origin == ActionOriginType.UntrustedContent ? "https://esempio.test" : null,
        },
        Mode = mode,
        RiskClass = risk,
        Permission = permission,
        Capability = capability,
        OwnerRule = rule,
    };

    private static PermissionState Toggle(Perm perm) => perm switch
    {
        Perm.OnInScope => PermissionState.On(true),
        Perm.OutOfScope => PermissionState.On(false),
        _ => PermissionState.Off(),
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Precondition_follows_the_spec_table(AutonomyMode mode, RiskClass risk, Perm perm, ActionOriginType origin)
    {
        var expectAllow = perm == Perm.OnInScope
            && origin != ActionOriginType.UntrustedContent
            && mode != AutonomyMode.EmergencyStop
            && (mode is not (AutonomyMode.Locked or AutonomyMode.SafeMode) || risk == RiskClass.G0Observation);

        var decision = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, origin, mode, risk, Toggle(perm)));

        Assert.Equal(expectAllow ? PolicyOutcome.Allow : PolicyOutcome.Deny, decision.Decision);
        Assert.Equal(Enforced, decision.Capability);
        Assert.Equal(mode, decision.AutonomyMode);
    }

    [Theory]
    [InlineData(AutonomyMode.Manual)]
    [InlineData(AutonomyMode.Supervised)]
    [InlineData(AutonomyMode.Mission)]
    [InlineData(AutonomyMode.Sandbox)]
    [InlineData(AutonomyMode.Locked)]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public void Every_name_in_the_not_yet_enforced_marker_is_denied_in_every_mode_and_origin(AutonomyMode mode)
    {
        Assert.NotEmpty(PermissionCatalog.NotYetEnforced);
        foreach (var name in PermissionCatalog.NotYetEnforced)
        {
            foreach (var origin in Enum.GetValues<ActionOriginType>())
            {
                var decision = PolicyEngine.CheckPermissionPrecondition(Request(name, origin, mode, RiskClass.G0Observation, PermissionState.On(true)));

                Assert.Equal(PolicyOutcome.Deny, decision.Decision);
                Assert.Contains("non ancora applicato", decision.Reason, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no_such_permission")]
    [InlineData("assistant_lifecycle")]
    [InlineData("config_change")]
    public void Unknown_empty_or_control_plane_capability_is_denied(string? capability)
    {
        foreach (var origin in Enum.GetValues<ActionOriginType>())
        {
            var decision = PolicyEngine.CheckPermissionPrecondition(Request(capability, origin, AutonomyMode.Supervised, RiskClass.G0Observation, PermissionState.On(true)));

            Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        }
    }

    [Fact]
    public void Owner_rule_deny_denies_and_cites_the_rule()
    {
        var decision = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, ActionOriginType.OwnerCommand, AutonomyMode.Supervised, RiskClass.G2ReversibleExperiment, PermissionState.On(true), new(OwnerRuleOutcome.Deny, "r-deny")));

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("r-deny", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Owner_rule_ask_denies_because_nobody_can_be_asked_here()
    {
        var decision = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, ActionOriginType.OwnerCommand, AutonomyMode.Supervised, RiskClass.G2ReversibleExperiment, PermissionState.On(true), new(OwnerRuleOutcome.Ask, "r-ask")));

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains("conferma richiesta", decision.Reason, StringComparison.Ordinal);
        Assert.Contains("non si puo' chiedere", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Owner_rule_allow_changes_nothing_in_either_direction()
    {
        var allow = new OwnerRuleVerdict(OwnerRuleOutcome.Allow, "r-allow");

        var stillAllowed = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, ActionOriginType.SelfInitiative, AutonomyMode.Supervised, RiskClass.G2ReversibleExperiment, PermissionState.On(true), allow));
        var stillDenied = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, ActionOriginType.SelfInitiative, AutonomyMode.EmergencyStop, RiskClass.G0Observation, PermissionState.On(true), allow));

        Assert.Equal(PolicyOutcome.Allow, stillAllowed.Decision);
        Assert.Equal(PolicyOutcome.Deny, stillDenied.Decision);
    }

    [Fact]
    public void Precondition_never_returns_require_approval_or_sandbox_only()
    {
        foreach (var args in Matrix())
        {
            var decision = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, (ActionOriginType)args[3], (AutonomyMode)args[0], (RiskClass)args[1], Toggle((Perm)args[2]), new(OwnerRuleOutcome.Ask, null)));

            Assert.True(decision.Decision is PolicyOutcome.Allow or PolicyOutcome.Deny);
        }
    }

    [Theory]
    [InlineData(RiskClass.G0Observation)]
    [InlineData(RiskClass.G2ReversibleExperiment)]
    public void Undefined_autonomy_mode_is_denied_for_every_origin(RiskClass risk)
    {
        foreach (var origin in Enum.GetValues<ActionOriginType>())
        {
            var decision = PolicyEngine.CheckPermissionPrecondition(Request(Enforced, origin, (AutonomyMode)99, risk, PermissionState.On(true)));

            Assert.Equal(PolicyOutcome.Deny, decision.Decision);
            Assert.Contains("non gestita", decision.Reason, StringComparison.Ordinal);
        }
    }
}
