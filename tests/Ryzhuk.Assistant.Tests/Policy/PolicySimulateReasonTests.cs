using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>POLICYSIM1: every reason the engine can produce has a plain-Italian sentence; an unknown code falls back to itself.</summary>
public sealed partial class PolicySimulateReasonTests
{
    [GeneratedRegex(@"PolicyDecision\.(?:Allow|Deny|RequireApproval|SandboxOnly)\(\s*[\w.]+,\s*(\$?)""((?:[^""\\]|\\.)*)""")]
    private static partial Regex ReasonLiteral();

    private static string RepoRoot()
    {
        var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        while (root is not null && !File.Exists(Path.Combine(root, "Ryzhuk.Assistant.sln")))
        {
            root = Path.GetDirectoryName(root);
        }

        return root ?? throw new InvalidOperationException("Ryzhuk.Assistant.sln not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> ReasonsFromGrid()
    {
        var origins = new[]
        {
            ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli),
            ActionOrigin.OwnerCommandFrom(OriginChannel.Voice) with { BelowConfidenceThreshold = true },
            new ActionOrigin { Type = ActionOriginType.SelfInitiative },
            new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "grid" },
        };
        OwnerRuleVerdict?[] rules = [null, new(OwnerRuleOutcome.Deny, "r1"), new(OwnerRuleOutcome.Ask, "r2")];
        foreach (var origin in origins)
        foreach (var mode in Enum.GetValues<AutonomyMode>())
        foreach (var risk in Enum.GetValues<RiskClass>())
        foreach (var capability in new[] { "write_files", "delete_files", "config_change", "no_such_permission", null })
        foreach (var permission in new[] { PermissionState.On(true), PermissionState.On(false), PermissionState.Off() })
        foreach (var rule in rules)
        foreach (var irreversible in new[] { false, true })
        foreach (var taint in new[] { StepTaint.None, StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect })
        {
            yield return PolicyEngine.Decide(new PolicyEvaluationRequest
            {
                Origin = origin,
                Mode = mode,
                RiskClass = risk,
                Permission = permission,
                Capability = capability,
                IrreversibleExternal = irreversible,
                Taint = taint,
                OwnerRule = rule,
            }).Reason;
        }
    }

    [Fact]
    public void PolicySimulate_EveryReasonHasItalianText()
    {
        var reasons = ReasonsFromGrid().Distinct(StringComparer.Ordinal).ToList();
        Assert.True(reasons.Count >= 20, "the grid must reach the engine's reasons, found " + reasons.Count);

        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ryzhuk.Assistant.Core", "Policy", "PolicyEngine.cs"));
        var literals = ReasonLiteral().Matches(source).Select(m => (m.Groups[1].Value.Length > 0, m.Groups[2].Value)).ToList();
        Assert.True(literals.Count >= 20, "the source scan must see the engine's reason literals, found " + literals.Count);
        reasons.AddRange(literals.Where(l => !l.Item1).Select(l => l.Item2));
        reasons.Add(PolicyReasonText.PausedDenialReason);

        foreach (var reason in reasons.Distinct(StringComparer.Ordinal))
        {
            var italian = PolicyReasonText.Italian(reason);
            Assert.False(string.IsNullOrWhiteSpace(italian), "empty text for: " + reason);
            Assert.NotEqual(reason, italian);
        }

        // Interpolated engine reasons (owner rule verdict with a rule id) map by their stable prefix.
        Assert.NotEqual("regola del proprietario: vietato (regola r9)", PolicyReasonText.Italian("regola del proprietario: vietato (regola r9)"));
        Assert.NotEqual("regola del proprietario: conferma richiesta (regola r9)", PolicyReasonText.Italian("regola del proprietario: conferma richiesta (regola r9)"));
    }

    [Fact]
    public void PolicySimulate_UnknownReasonFallsBackToTheCode()
    {
        Assert.Equal("codice_mai_visto", PolicyReasonText.Italian("codice_mai_visto"));
    }

    [Fact]
    public void PolicySimulate_NotYetEnforcedReasonIsTheFixedSentence()
    {
        Assert.Equal(
            "Questo permesso non ha ancora un controllo reale: per sicurezza è sempre negato",
            PolicyReasonText.Italian("permesso non ancora applicato: nessun punto di controllo reale"));
    }
}
