namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The strength order of zone requirements, used by the lockdown here and by the rule diff in TRUST8.</summary>
public static class RequirementOrder
{
    private const int MaxDepth = 4;

    /// <summary>True when <paramref name="a"/> is at least as strong as <paramref name="b"/> for every place (the wait is compared per place and level).</summary>
    public static bool IsAtLeastAsStrong(ZoneRequirement a, ZoneRequirement b) =>
        Enum.GetValues<Place>().All(place => IsAtLeastAsStrong(a, b, place));

    /// <summary>
    /// Compares the flattened versions inside and outside the exemption (a cell without exemption counts the same in both); <c>a</c> is
    /// at least as strong when it is in both. Kinds that differ are not comparable (false). The wait is compared by effective duration.
    /// </summary>
    public static bool IsAtLeastAsStrong(ZoneRequirement a, ZoneRequirement b, Place place)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return AtLeastFlat(Inside(a), Inside(b), place) && AtLeastFlat(Outside(a, 0), Outside(b, 0), place);
    }

    /// <summary>
    /// The requirement under a lockdown: <paramref name="strongest"/> unless the cell is already at least as strong, and in every
    /// case the cell's wait and signature with the notice on (a lockdown raises proofs, it never removes a wait or a notice).
    /// </summary>
    public static ZoneRequirement Max(ZoneRequirement cell, ZoneRequirement strongest) => Max(cell, strongest, 0);

    private static ZoneRequirement Max(ZoneRequirement cell, ZoneRequirement strongest, int depth)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ArgumentNullException.ThrowIfNull(strongest);
        var inside = MaxFlat(Inside(cell), strongest);
        if (cell.Exemption == ScopeExemption.None)
        {
            return inside;
        }

        var outside = cell.OutsideScope is { } scope && depth < MaxDepth ? Max(scope, strongest, depth + 1) : MaxFlat(Inside(strongest), strongest);
        return inside with { Exemption = cell.Exemption, OutsideScope = outside };
    }

    private static ZoneRequirement MaxFlat(ZoneRequirement cell, ZoneRequirement strongest)
    {
        var noticed = cell with { Notify = true };
        if (Enum.GetValues<Place>().All(place => AtLeastFlat(noticed, Inside(strongest), place)))
        {
            return noticed;
        }

        return new ZoneRequirement(strongest.Kind, strongest.MinLevel, strongest.AnyOf, cell.OperationSignature || strongest.OperationSignature, true, cell.Delay);
    }

    /// <summary>The cell without its exemption: what applies inside the binding or mandate.</summary>
    private static ZoneRequirement Inside(ZoneRequirement r) => r.Exemption == ScopeExemption.None ? r : r with { Exemption = ScopeExemption.None, OutsideScope = null };

    private static ZoneRequirement Outside(ZoneRequirement r, int depth) =>
        r.Exemption == ScopeExemption.None ? r : r.OutsideScope is { } scope && depth < MaxDepth ? Outside(scope, depth + 1) : Unsatisfiable;

    // A cell with an exemption but no usable outside rule: the strictest value, so no comparison can call it weaker.
    private static readonly ZoneRequirement Unsatisfiable = new(RequirementKind.PhoneApproval, TrustLevel.L3, [], true, true, DelayRule.TwentyFourHours);

    private static bool AtLeastFlat(ZoneRequirement a, ZoneRequirement b, Place place)
    {
        // Every field Authorize reads is compared, with no early return that skips one: notice, signature/fresh proof and the effective wait.
        var delay = Enum.GetValues<TrustLevel>().All(level => DelayPolicy.For(a.Delay, place, level) >= DelayPolicy.For(b.Delay, place, level));
        var common = (a.OperationSignature || !b.OperationSignature) && (a.Notify || !b.Notify) && delay;
        if (b.Kind == RequirementKind.None)
        {
            // Any kind is at least as strong as an open cell; what it must still keep is the cell's notice, signature and wait.
            return common;
        }

        if (a.Kind != b.Kind)
        {
            return false;
        }

        if (a.Kind == RequirementKind.Proof && (a.AnyOf.Count == 0 || a.AnyOf.Any(s => s.Mask == 0) || b.AnyOf.Count == 0))
        {
            return false;
        }

        var sets = a.AnyOf.All(setA => b.AnyOf.Any(setB => setA.Contains(setB)));
        return sets && a.MinLevel >= b.MinLevel && common;
    }
}
