namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Sorts a proposed rule set against the active one (spec 10): anything that is not strictly a tightening waits like a loosening.</summary>
public static class RuleDiff
{
    public static ChangeKind Classify(ZoneRuleSet from, ZoneRuleSet to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        // The union of the keys, each compared with RequirementFor (a missing cell is the strongest rule) and per place: no shortcut that skips a field.
        var keys = from.Cells.Concat(to.Cells).Select(c => (c.Zone, c.Place, c.Op)).Distinct();
        var looser = from.Enforcement == TrustEnforcement.Enforce && to.Enforcement == TrustEnforcement.Shadow
            || keys.Any(k => !RequirementOrder.IsAtLeastAsStrong(to.RequirementFor(k.Zone, k.Place, k.Op), from.RequirementFor(k.Zone, k.Place, k.Op), k.Place));
        if (looser)
        {
            return ChangeKind.Loosen;
        }

        if (to.Durations.L3 > from.Durations.L3 || to.Durations.L2 > from.Durations.L2 || to.Durations.L1 > from.Durations.L1)
        {
            return ChangeKind.ExtendDuration;
        }

        return to.EnabledFactors != from.EnabledFactors ? ChangeKind.ToggleFactor : ChangeKind.Tighten;
    }
}
