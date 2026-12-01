using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// AUDITFIX1C (GAP-S2, docs/audits/SPEC-CODE-AUDIT-2026-10-30.md): eight D8 permissions have no enforcement site, so turning
/// them on or off changed nothing. Until a real site exists the engine denies them for EVERY origin and mode (owner_command
/// included), always with audit. The list below is transcribed from the audit, not derived from the catalog.
/// </summary>
public sealed class NotYetEnforcedPermissionTests
{
    private static readonly string[] AuditedLabels =
    [
        "delete_files", "browser_control",
        "self_improve_experimental", // PERMREAL1E2: memory_delete left the list when MemoryDeleteGate gave it a site
        "governor_manage", // PERMREAL1A: owner-only entry, no gate caller, so it is marked like the others (no exemption by name)
    ];

    public static IEnumerable<object[]> Cases()
    {
        foreach (var name in AuditedLabels)
        {
            foreach (var origin in Enum.GetValues<ActionOriginType>())
            {
                foreach (var mode in Enum.GetValues<AutonomyMode>())
                {
                    yield return [name, origin, mode];
                }
            }
        }
    }

    private static PolicyEvaluationRequest Request(string capability, ActionOriginType origin, AutonomyMode mode, RiskClass risk, OwnerRuleVerdict? rule) => new()
    {
        Origin = new ActionOrigin
        {
            Type = origin,
            Channel = origin == ActionOriginType.OwnerCommand ? OriginChannel.LocalCli : null,
            SourceRef = origin == ActionOriginType.UntrustedContent ? "https://esempio.test" : null,
        },
        Mode = mode,
        RiskClass = risk,
        Permission = PermissionState.On(true),
        Capability = capability,
        OwnerRule = rule,
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Not_yet_enforced_permission_is_denied_with_audit_for_every_origin_and_mode(string capability, ActionOriginType origin, AutonomyMode mode)
    {
        OwnerRuleVerdict?[] rules = [null, new(OwnerRuleOutcome.Allow, "r-allow"), new(OwnerRuleOutcome.Ask, "r-ask"), new(OwnerRuleOutcome.Deny, "r-deny")];
        foreach (var (risk, rule) in new[] { RiskClass.G0Observation, RiskClass.G1SafeOptimization }.SelectMany(r => rules.Select(o => (r, o))))
        {
            var decision = PolicyEngine.Decide(Request(capability, origin, mode, risk, rule));

            Assert.Equal(PolicyOutcome.Deny, decision.Decision);
            Assert.Contains("permesso non ancora applicato", decision.Reason, StringComparison.Ordinal);
            Assert.True(decision.Audit);
            Assert.Equal(capability, decision.Capability);
        }
    }
}
