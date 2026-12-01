using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.OwnerRules;

/// <summary>
/// Answers "what do the owner's rules say about this situation" (TASK-047a1). Pure function of the ACTIVE rules of the store: proposed
/// (unconfirmed) and revoked rules are never read. Precedence: any covering deny wins (lowest id cited); then an allow whose cap
/// admits the amount (an unknown amount does not satisfy a cap: fail closed); otherwise ask. A situation no active rule covers, and any
/// store failure, is <see cref="OwnerRuleVerdict.Uncovered"/> (ask, no rule id): the evaluator can say yes only from an active allow rule.
/// </summary>
public sealed class OwnerRuleEvaluator
{
    private readonly OwnerRuleStore _store;

    public OwnerRuleEvaluator(OwnerRuleStore store) => _store = store;

    public OwnerRuleVerdict Evaluate(string scope, double? amountEur = null)
    {
        IReadOnlyList<OwnerRule> active;
        try
        {
            active = _store.ListActiveForScope(scope);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            return OwnerRuleVerdict.Uncovered;
        }

        return Decide(active, scope, amountEur);
    }

    /// <summary>
    /// The question the policy asks for one scope: null when no ACTIVE rule covers it (the policy then stays exactly as it was), the rule verdict
    /// otherwise, and an 'ask' when the register cannot be read (fail closed: a deny rule that cannot be read must not be skipped).
    /// </summary>
    public OwnerRuleVerdict? EvaluateForPolicy(string scope)
    {
        IReadOnlyList<OwnerRule> active;
        try
        {
            active = _store.ListActiveForScope(scope);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            return OwnerRuleVerdict.Uncovered;
        }

        var verdict = Decide(active, scope, amountEur: null);
        return verdict.RuleId is null ? null : verdict;
    }

    internal static OwnerRuleVerdict Decide(IReadOnlyList<OwnerRule> rules, string scope, double? amountEur)
    {
        var covering = rules.Where(r => r.Status == OwnerRuleStatuses.Active && r.Scope == scope).OrderBy(r => r.Seq).ToList();
        if (covering.FirstOrDefault(r => r.Effect == OwnerRuleEffects.Deny) is { } deny)
        {
            return new OwnerRuleVerdict(OwnerRuleOutcome.Deny, deny.Id);
        }

        var allow = covering.FirstOrDefault(r => r.Effect == OwnerRuleEffects.Allow
            && (r.MaxAmountEur is null || (amountEur is { } a && double.IsFinite(a) && a >= 0 && a <= r.MaxAmountEur)));
        if (allow is not null)
        {
            return new OwnerRuleVerdict(OwnerRuleOutcome.Allow, allow.Id);
        }

        var ask = covering.FirstOrDefault();
        return ask is null ? OwnerRuleVerdict.Uncovered : new OwnerRuleVerdict(OwnerRuleOutcome.Ask, ask.Id);
    }
}
