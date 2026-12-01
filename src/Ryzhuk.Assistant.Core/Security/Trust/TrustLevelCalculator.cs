namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Maps the verified factors and the place to a trust level (spec section 4).</summary>
public static class TrustLevelCalculator
{
    public static TrustLevel LevelFor(FactorSet verified, Place place)
    {
        var a = verified.Has(FactorId.A);
        var b = verified.Has(FactorId.B);
        var c = verified.Has(FactorId.C);

        // Only Casa grants the home bonus; any other (or undefined) place is treated as away (fail closed).
        var home = place == Place.Casa;

        if (a && b)
        {
            return home ? TrustLevel.L3 : TrustLevel.L2;
        }

        if (a)
        {
            return TrustLevel.L2;
        }

        // B alone away from home does not raise the level (VO-05).
        if (b)
        {
            return home ? TrustLevel.L2 : (c ? TrustLevel.L1 : TrustLevel.L0);
        }

        return c ? TrustLevel.L1 : TrustLevel.L0;
    }
}
