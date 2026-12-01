using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.OwnerRules;

/// <summary>
/// Production <see cref="IOwnerRuleSource"/>: a capability is the scope <c>action:&lt;capability&gt;</c>. A capability that cannot be a scope has no rule.
/// The verdict only ever tightens the policy decision (see <c>PolicyEngine.Decide</c>); it is never read for the owner's own Control Plane operations.
/// </summary>
public sealed class OwnerRulePolicySource(OwnerRuleEvaluator evaluator) : IOwnerRuleSource
{
    public OwnerRuleVerdict? VerdictFor(string capability)
    {
        var scope = OwnerRuleScopes.Action(capability);
        return OwnerRuleScopes.IsValid(scope) ? evaluator.EvaluateForPolicy(scope) : null;
    }
}
