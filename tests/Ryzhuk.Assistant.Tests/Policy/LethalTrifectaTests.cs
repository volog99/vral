using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// SEC1 Rule of Two: private data + untrusted input + external effect in one step =>
/// require_approval with AskAlways, never allow, never loosening a deny.
/// </summary>
public sealed class LethalTrifectaTests
{
    private const StepTaint All = StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect;

    private static PolicyEvaluationRequest Request(
        AutonomyMode mode = AutonomyMode.Supervised,
        ActionOriginType origin = ActionOriginType.OwnerCommand,
        RiskClass risk = RiskClass.G1SafeOptimization,
        StepTaint taint = StepTaint.None,
        IReadOnlyList<LabeledArgument>? arguments = null,
        bool irreversibleExternal = false,
        string? inheritedFrom = null,
        string capability = "write_files") => new()
    {
        Origin = new ActionOrigin
        {
            Type = origin,
            Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
            SourceRef = origin == ActionOriginType.UntrustedContent ? "https://esempio.test" : null,
            InheritedFrom = inheritedFrom,
        },
        Mode = mode,
        RiskClass = risk,
        Permission = PermissionState.On(inScope: true),
        Capability = capability,
        Taint = taint,
        Arguments = arguments ?? [],
        IrreversibleExternal = irreversibleExternal,
    };

    public static IEnumerable<object[]> Combinations()
    {
        for (var bits = 0; bits < 8; bits++)
        {
            yield return [(StepTaint)bits];
        }
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Eight_combinations_only_all_three_asks_always(StepTaint taint)
    {
        var baseline = PolicyEngine.Decide(Request());
        Assert.Equal(PolicyOutcome.Allow, baseline.Decision);

        var decision = PolicyEngine.Decide(Request(taint: taint));

        if (taint == All)
        {
            Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
            Assert.True(decision.AskAlways);
            Assert.Equal("owner", decision.RequiredApproval);
        }
        else
        {
            Assert.Equal(baseline.Decision, decision.Decision);
            Assert.False(decision.AskAlways);
        }
    }

    [Fact]
    public void Untrusted_argument_label_counts_as_untrusted_input()
    {
        var taint = StepTaint.PrivateData | StepTaint.ExternalEffect;

        var untrusted = PolicyEngine.Decide(Request(taint: taint, arguments: [new("body", TrustLabel.Trusted), new("url", TrustLabel.Untrusted)]));
        var trusted = PolicyEngine.Decide(Request(taint: taint, arguments: [new("body", TrustLabel.Trusted)]));

        Assert.True(untrusted.AskAlways);
        Assert.Equal(PolicyOutcome.RequireApproval, untrusted.Decision);
        Assert.False(trusted.AskAlways);
        Assert.Equal(PolicyOutcome.Allow, trusted.Decision);
    }

    [Fact]
    public void Untrusted_origin_and_irreversible_external_count()
    {
        var decision = PolicyEngine.Decide(Request(
            origin: ActionOriginType.UntrustedContent,
            taint: StepTaint.PrivateData,
            irreversibleExternal: true));

        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
        Assert.True(decision.AskAlways);

        // Pair only (no private data): the existing clamp applies, not the trifecta.
        var pair = PolicyEngine.Decide(Request(origin: ActionOriginType.UntrustedContent, irreversibleExternal: true));
        Assert.False(pair.AskAlways);
    }

    public static IEnumerable<object[]> ModeMatrix()
    {
        // (mode, risk, expected outcome, expected AskAlways)
        yield return [AutonomyMode.Manual, RiskClass.G1SafeOptimization, PolicyOutcome.RequireApproval, true];
        yield return [AutonomyMode.Supervised, RiskClass.G1SafeOptimization, PolicyOutcome.RequireApproval, true];
        yield return [AutonomyMode.Mission, RiskClass.G1SafeOptimization, PolicyOutcome.RequireApproval, true];
        yield return [AutonomyMode.Sandbox, RiskClass.G1SafeOptimization, PolicyOutcome.SandboxOnly, false];
        yield return [AutonomyMode.SafeMode, RiskClass.G1SafeOptimization, PolicyOutcome.Deny, false];
        yield return [AutonomyMode.Locked, RiskClass.G1SafeOptimization, PolicyOutcome.Deny, false];
        yield return [AutonomyMode.EmergencyStop, RiskClass.G0Observation, PolicyOutcome.Deny, false];
        yield return [AutonomyMode.SafeMode, RiskClass.G0Observation, PolicyOutcome.RequireApproval, true];
        yield return [AutonomyMode.Locked, RiskClass.G0Observation, PolicyOutcome.RequireApproval, true];
    }

    [Theory]
    [MemberData(nameof(ModeMatrix))]
    public void Mode_matrix_never_loosens_a_deny_and_sandbox_stays_sandbox(AutonomyMode mode, RiskClass risk, PolicyOutcome expected, bool askAlways)
    {
        var decision = PolicyEngine.Decide(Request(mode: mode, risk: risk, taint: All));

        Assert.Equal(expected, decision.Decision);
        Assert.Equal(askAlways, decision.AskAlways);
    }

    [Fact]
    public void Mission_scope_does_not_cover_the_trifecta()
    {
        var withoutTaint = PolicyEngine.Decide(Request(mode: AutonomyMode.Mission, origin: ActionOriginType.SelfInitiative, inheritedFrom: "order-1"));
        Assert.Equal(PolicyOutcome.Allow, withoutTaint.Decision);

        var decision = PolicyEngine.Decide(Request(mode: AutonomyMode.Mission, origin: ActionOriginType.SelfInitiative, inheritedFrom: "order-1", taint: All));

        Assert.NotEqual(PolicyOutcome.Allow, decision.Decision);
        Assert.Equal(PolicyOutcome.RequireApproval, decision.Decision);
        Assert.True(decision.AskAlways);
    }

    [Fact]
    public void Defaults_leave_existing_decisions_unchanged()
    {
        var bare = new PolicyEvaluationRequest
        {
            Origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli),
            Mode = AutonomyMode.Supervised,
            RiskClass = RiskClass.G1SafeOptimization,
            Permission = PermissionState.On(),
        };
        Assert.Equal(StepTaint.None, bare.Taint);
        Assert.Empty(bare.Arguments);

        var decision = PolicyEngine.Decide(bare);

        Assert.Equal(PolicyOutcome.Allow, decision.Decision);
        Assert.False(decision.AskAlways);
    }

    [Fact]
    public void Snapshot_requirement_is_kept_when_the_trifecta_applies()
    {
        var decision = PolicyEngine.Decide(Request(risk: RiskClass.G3ControlledChange, taint: All));

        Assert.True(decision.AskAlways);
        Assert.True(decision.SnapshotRequired);
    }

    [Fact]
    public void Owner_control_plane_stays_allowed_but_self_initiative_asks_always()
    {
        var owner = PolicyEngine.Decide(Request(mode: AutonomyMode.EmergencyStop, taint: All, capability: "assistant_lifecycle"));
        Assert.Equal(PolicyOutcome.Allow, owner.Decision);

        var self = PolicyEngine.Decide(Request(origin: ActionOriginType.SelfInitiative, taint: All, capability: "config_change"));
        Assert.Equal(PolicyOutcome.RequireApproval, self.Decision);
        Assert.True(self.AskAlways);
    }

    [Fact]
    public void AskAlways_round_trips_and_defaults_false()
    {
        var baseline = PolicyDecision.Allow(ActionOriginType.OwnerCommand, "ok");
        Assert.False(baseline.AskAlways);
        Assert.DoesNotContain("ask_always", JsonSerializer.Serialize(baseline, RyzhukJson.Options));

        var asked = PolicyEngine.Decide(Request(taint: All));
        var json = JsonSerializer.Serialize(asked, RyzhukJson.Options);
        Assert.Contains("\"ask_always\":true", json);

        var back = JsonSerializer.Deserialize<PolicyDecision>(json, RyzhukJson.Options)!;
        Assert.True(back.AskAlways);
        Assert.Equal(PolicyOutcome.RequireApproval, back.Decision);
    }

    [Fact]
    public void Decide_is_deterministic()
    {
        var request = Request(taint: All, arguments: [new("secret_arg", TrustLabel.Untrusted)]);

        var first = PolicyEngine.Decide(request);
        var second = PolicyEngine.Decide(request);

        Assert.Equal(first, second);
        Assert.DoesNotContain("secret_arg", first.Reason);
    }
}
