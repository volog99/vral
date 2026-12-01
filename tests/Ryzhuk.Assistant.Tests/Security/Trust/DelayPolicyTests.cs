using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class DelayPolicyTests
{
    private static readonly TimeSpan Zero = TimeSpan.Zero;
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    // Independent expectation table: (Casa L3, Casa L2, Fuori L2, Sconosciuto L0) per kind, written from spec section 10.
    public static TheoryData<ChangeKind, Place, TrustLevel, double> Matrix()
    {
        var data = new TheoryData<ChangeKind, Place, TrustLevel, double>();
        (Place Place, TrustLevel Level)[] contexts = [(Place.Casa, TrustLevel.L3), (Place.Casa, TrustLevel.L2), (Place.Fuori, TrustLevel.L2), (Place.Sconosciuto, TrustLevel.L0)];
        double[] tighten = [0, 0, 0, 0];
        double[] loosen = [1, 24, 24, 24];
        double[] outside = [1, 1, 1, 24];
        double[] recovery = [24, 24, 24, 24];
        (ChangeKind Kind, double[] Hours)[] rows =
        [
            (ChangeKind.Tighten, tighten), (ChangeKind.DisableZone, tighten), (ChangeKind.RevokeDevice, tighten),
            (ChangeKind.Loosen, loosen), (ChangeKind.ExtendDuration, loosen), (ChangeKind.ToggleFactor, loosen), (ChangeKind.AddDevice, loosen),
            (ChangeKind.CreateOrWidenFromOutside, outside), (ChangeKind.RecoveryOnNewPc, recovery),
        ];
        foreach (var (kind, hours) in rows)
        {
            for (var i = 0; i < contexts.Length; i++)
            {
                data.Add(kind, contexts[i].Place, contexts[i].Level, hours[i]);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void For_Kind_MatchesSection10(ChangeKind kind, Place place, TrustLevel level, double hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), DelayPolicy.For(kind, place, level));

    [Fact]
    public void Loosen_FromHomeWithL2_Is24h() => Assert.Equal(Day, DelayPolicy.For(ChangeKind.Loosen, Place.Casa, TrustLevel.L2));

    [Fact]
    public void Loosen_FromHomeWithL3_Is1h() => Assert.Equal(Hour, DelayPolicy.For(ChangeKind.Loosen, Place.Casa, TrustLevel.L3));

    [Theory]
    [InlineData(Place.Fuori, TrustLevel.L3)]
    [InlineData(Place.Sconosciuto, TrustLevel.L3)]
    [InlineData(Place.Casa, TrustLevel.L1)]
    [InlineData(Place.Casa, TrustLevel.L0)]
    public void Loosen_OnlyHomeWithL3_Is1h(Place place, TrustLevel level) => Assert.Equal(Day, DelayPolicy.For(ChangeKind.Loosen, place, level));

    [Fact]
    public void RuleOverload_MatchesFixedValues()
    {
        Assert.Equal(Zero, DelayPolicy.For(DelayRule.None, Place.Sconosciuto, TrustLevel.L0));
        Assert.Equal(Hour, DelayPolicy.For(DelayRule.OneHour, Place.Sconosciuto, TrustLevel.L0));
        Assert.Equal(Day, DelayPolicy.For(DelayRule.TwentyFourHours, Place.Casa, TrustLevel.L3));
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void StandardRule_IsTheLoosenRow(ChangeKind kind, Place place, TrustLevel level, double hours)
    {
        _ = (kind, hours);
        Assert.Equal(DelayPolicy.For(ChangeKind.Loosen, place, level), DelayPolicy.For(DelayRule.Standard, place, level));
    }

    [Fact]
    public void UnknownValues_FailClosedTo24h()
    {
        Assert.Equal(Day, DelayPolicy.For((ChangeKind)99, Place.Casa, TrustLevel.L3));
        Assert.Equal(Day, DelayPolicy.For(default(ChangeKind), Place.Casa, TrustLevel.L3));
        Assert.Equal(Day, DelayPolicy.For((DelayRule)99, Place.Casa, TrustLevel.L3));
        Assert.Equal(Day, DelayPolicy.For(DelayRule.Standard, (Place)99, TrustLevel.L3));
        Assert.Equal(Day, DelayPolicy.For(ChangeKind.Loosen, Place.Casa, (TrustLevel)99));
        Assert.Equal(Day, DelayPolicy.For(ChangeKind.CreateOrWidenFromOutside, (Place)99, TrustLevel.L2));
    }

    private static ZoneRequirement Open(DelayRule rule) => new(RequirementKind.None, TrustLevel.L0, [], false, false, rule);

    [Fact]
    public void DelayOrder_UsesEffectiveDuration_NotEnumPosition()
    {
        foreach (var place in Enum.GetValues<Place>())
        {
            // At Fuori and at Casa below L3 Standard is 24 h, so one hour is weaker in every place.
            Assert.False(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.OneHour), Open(DelayRule.Standard), place));
            Assert.True(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.TwentyFourHours), Open(DelayRule.Standard), place));
            Assert.True(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.Standard), Open(DelayRule.OneHour), place));
            Assert.True(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.Standard), Open(DelayRule.Standard), place));
            Assert.False(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.None), Open(DelayRule.OneHour), place));
        }

        // At home Standard is 1 h with L3, so it is weaker than a flat 24 h; elsewhere they are equal.
        Assert.False(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.Standard), Open(DelayRule.TwentyFourHours), Place.Casa));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(Open(DelayRule.Standard), Open(DelayRule.TwentyFourHours), Place.Fuori));
    }
}
