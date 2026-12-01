namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>What the owner's active rules say about one situation (TASK-047a1). Lives in Policy so the pure engine depends on no store.</summary>
public enum OwnerRuleOutcome
{
    Allow,
    Ask,
    Deny,
}

/// <summary>Answer of <see cref="OwnerRuleEvaluator"/>: the verdict plus the id of the rule that decided it (null when no rule covers the situation).</summary>
public sealed record OwnerRuleVerdict(OwnerRuleOutcome Outcome, string? RuleId)
{
    public static OwnerRuleVerdict Uncovered { get; } = new(OwnerRuleOutcome.Ask, null);
}

/// <summary>Where the policy's callers read the owner's rule verdict for a capability (backed by the owner rules register); null means no active rule covers it.</summary>
public interface IOwnerRuleSource
{
    OwnerRuleVerdict? VerdictFor(string capability);
}
