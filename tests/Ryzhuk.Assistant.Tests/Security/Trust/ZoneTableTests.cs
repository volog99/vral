using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class ZoneTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 8, 0, 0, TimeSpan.Zero);
    private const string Text = "Reveal the ACME password";

    public static IEnumerable<object[]> Rows()
    {
        // zone, place, op, kind, minLevel, anyOf ("|" between sets), signature, notify, delay, exemption
        var none = RequirementKind.None;
        var proof = RequirementKind.Proof;
        var tel = RequirementKind.PhoneApproval;
        foreach (var place in new[] { Place.Casa, Place.Fuori, Place.Sconosciuto })
        {
            yield return Row(ZoneIds.Chat, place, ZoneOperation.Read, none, TrustLevel.L0, "", false, false, DelayRule.None);
            yield return Row(ZoneIds.Chat, place, ZoneOperation.Write, place == Place.Sconosciuto ? tel : none, TrustLevel.L0, "", false, false, DelayRule.None);
        }

        foreach (var zone in new[] { ZoneIds.Memory, ZoneIds.Jobs })
        {
            foreach (var op in new[] { ZoneOperation.Read, ZoneOperation.Write })
            {
                yield return Row(zone, Place.Casa, op, proof, TrustLevel.L2, "A|B", false, false, DelayRule.None);
                yield return Row(zone, Place.Fuori, op, proof, TrustLevel.L2, "A", false, false, DelayRule.None);
                yield return Row(zone, Place.Sconosciuto, op, tel, TrustLevel.L0, "", false, false, DelayRule.None);
            }
        }

        yield return Row(ZoneIds.Accounts, Place.Casa, ZoneOperation.Use, none, TrustLevel.L0, "", false, false, DelayRule.None, ScopeExemption.InsideBinding);
        yield return Row(ZoneIds.Accounts, Place.Fuori, ZoneOperation.Use, none, TrustLevel.L0, "", false, false, DelayRule.None, ScopeExemption.InsideBinding);
        yield return Row(ZoneIds.Accounts, Place.Sconosciuto, ZoneOperation.Use, tel, TrustLevel.L0, "", false, false, DelayRule.None);
        yield return Row(ZoneIds.Accounts, Place.Casa, ZoneOperation.CreateBinding, proof, TrustLevel.L3, "A+B", false, false, DelayRule.None);
        yield return Row(ZoneIds.Accounts, Place.Fuori, ZoneOperation.CreateBinding, proof, TrustLevel.L2, "A+C", false, true, DelayRule.OneHour);
        yield return Row(ZoneIds.Accounts, Place.Sconosciuto, ZoneOperation.CreateBinding, tel, TrustLevel.L0, "", false, true, DelayRule.TwentyFourHours);
        yield return Row(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, proof, TrustLevel.L3, "A+B", true, false, DelayRule.None);
        yield return Row(ZoneIds.Accounts, Place.Fuori, ZoneOperation.Reveal, proof, TrustLevel.L2, "A+C", true, true, DelayRule.None);
        yield return Row(ZoneIds.Accounts, Place.Sconosciuto, ZoneOperation.Reveal, tel, TrustLevel.L0, "", true, true, DelayRule.None);

        yield return Row(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, none, TrustLevel.L0, "", false, false, DelayRule.None, ScopeExemption.InsideMandate);
        yield return Row(ZoneIds.Cards, Place.Fuori, ZoneOperation.Pay, none, TrustLevel.L0, "", false, false, DelayRule.None, ScopeExemption.InsideMandate);
        yield return Row(ZoneIds.Cards, Place.Sconosciuto, ZoneOperation.Pay, tel, TrustLevel.L0, "", true, true, DelayRule.None);
        yield return Row(ZoneIds.Cards, Place.Casa, ZoneOperation.CreateOrWidenMandate, proof, TrustLevel.L3, "A+B", false, false, DelayRule.None);
        yield return Row(ZoneIds.Cards, Place.Fuori, ZoneOperation.CreateOrWidenMandate, proof, TrustLevel.L2, "A+C", false, true, DelayRule.OneHour);
        yield return Row(ZoneIds.Cards, Place.Sconosciuto, ZoneOperation.CreateOrWidenMandate, tel, TrustLevel.L0, "", false, true, DelayRule.TwentyFourHours);
        yield return Row(ZoneIds.Cards, Place.Casa, ZoneOperation.Reveal, proof, TrustLevel.L3, "A+B", true, false, DelayRule.None);
        yield return Row(ZoneIds.Cards, Place.Fuori, ZoneOperation.Reveal, proof, TrustLevel.L2, "A+C", true, true, DelayRule.None);
        yield return Row(ZoneIds.Cards, Place.Sconosciuto, ZoneOperation.Reveal, tel, TrustLevel.L0, "", true, true, DelayRule.None);

        yield return Row(ZoneIds.Rules, Place.Casa, ZoneOperation.Tighten, proof, TrustLevel.L2, "A|B", false, false, DelayRule.None);
        yield return Row(ZoneIds.Rules, Place.Fuori, ZoneOperation.Tighten, proof, TrustLevel.L2, "A", false, false, DelayRule.None);
        yield return Row(ZoneIds.Rules, Place.Sconosciuto, ZoneOperation.Tighten, tel, TrustLevel.L0, "", false, false, DelayRule.None);
        yield return Row(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen, proof, TrustLevel.L3, "A+B", true, false, DelayRule.Standard);
        yield return Row(ZoneIds.Rules, Place.Fuori, ZoneOperation.Loosen, proof, TrustLevel.L2, "A+C", true, true, DelayRule.TwentyFourHours);
        yield return Row(ZoneIds.Rules, Place.Sconosciuto, ZoneOperation.Loosen, tel, TrustLevel.L0, "", true, true, DelayRule.TwentyFourHours);
    }

    private static object[] Row(string zone, Place place, ZoneOperation op, RequirementKind kind, TrustLevel min, string anyOf, bool sig, bool notify, DelayRule delay, ScopeExemption ex = ScopeExemption.None) =>
        [zone, place, op, kind, min, anyOf, sig, notify, delay, ex];

    [Theory]
    [MemberData(nameof(Rows))]
    public void Cell_MatchesSection72(string zone, Place place, ZoneOperation op, RequirementKind kind, TrustLevel min, string anyOf, bool sig, bool notify, DelayRule delay, ScopeExemption ex)
    {
        var req = ZoneRuleSet.Default.RequirementFor(zone, place, op);

        Assert.Equal(kind, req.Kind);
        Assert.Equal(min, req.MinLevel);
        Assert.Equal(anyOf, string.Join('|', req.AnyOf.Select(s => s.ToString())));
        Assert.Equal(sig, req.OperationSignature);
        Assert.Equal(notify, req.Notify);
        Assert.Equal(delay, req.Delay);
        Assert.Equal(ex, req.Exemption);
        Assert.Equal(ex != ScopeExemption.None, req.OutsideScope is not null);
    }

    [Fact]
    public void Default_IsShadowWithNoFactorsAndProductionDurations()
    {
        Assert.Equal(TrustEnforcement.Shadow, ZoneRuleSet.Default.Enforcement);
        Assert.Equal(FactorSet.None, ZoneRuleSet.Default.EnabledFactors);
        Assert.Equal(TrustDurations.Default, ZoneRuleSet.Default.Durations);
        Assert.Equal(42, ZoneRuleSet.Default.Cells.Count);
    }

    [Fact]
    public void ExemptCells_OutsideScopeIsTheCreateCellOrSignedA()
    {
        var rules = ZoneRuleSet.Default;
        foreach (var place in new[] { Place.Casa, Place.Fuori })
        {
            var create = rules.RequirementFor(ZoneIds.Accounts, place, ZoneOperation.CreateBinding);
            var outside = rules.RequirementFor(ZoneIds.Accounts, place, ZoneOperation.Use).OutsideScope!;
            Assert.Equal((create.Kind, create.MinLevel, create.Notify, create.Delay), (outside.Kind, outside.MinLevel, outside.Notify, outside.Delay));
            Assert.Equal(create.AnyOf.Select(s => s.Mask), outside.AnyOf.Select(s => s.Mask));

            var pay = rules.RequirementFor(ZoneIds.Cards, place, ZoneOperation.Pay).OutsideScope!;
            Assert.Equal((RequirementKind.Proof, TrustLevel.L2, true), (pay.Kind, pay.MinLevel, pay.OperationSignature));
            Assert.Equal([FactorSet.Of(FactorId.A).Mask], pay.AnyOf.Select(s => s.Mask));
        }
    }

    [Theory]
    [InlineData(Place.Casa, RequirementKind.Proof, TrustLevel.L3, "A+B", false)]
    [InlineData(Place.Fuori, RequirementKind.Proof, TrustLevel.L2, "A+C", true)]
    [InlineData(Place.Sconosciuto, RequirementKind.PhoneApproval, TrustLevel.L0, "", true)]
    public void UnknownZone_GetsStrongestPerPlace(Place place, RequirementKind kind, TrustLevel min, string anyOf, bool notify)
    {
        foreach (var req in new[] { ZoneRuleSet.Default.RequirementFor("no-such-zone", place, ZoneOperation.Read), ZoneRuleSet.Strongest(place),
                     ZoneRuleSet.Default.RequirementFor(ZoneIds.Memory, place, ZoneOperation.Pay), ZoneRuleSet.Default.RequirementFor(ZoneIds.Control, place, ZoneOperation.Write) })
        {
            Assert.Equal((kind, min, notify), (req.Kind, req.MinLevel, req.Notify));
            Assert.Equal(anyOf, string.Join('|', req.AnyOf.Select(s => s.ToString())));
        }
    }

    [Fact]
    public void UndefinedPlaceOrOperation_GetsStrongestOfUnknownPlace()
    {
        var req = ZoneRuleSet.Default.RequirementFor(ZoneIds.Memory, (Place)77, ZoneOperation.Read);
        Assert.Equal(RequirementKind.PhoneApproval, req.Kind);
        Assert.Equal(RequirementKind.PhoneApproval, ZoneRuleSet.Strongest((Place)77).Kind);
        Assert.Equal(RequirementKind.Proof, ZoneRuleSet.Default.RequirementFor(ZoneIds.Memory, Place.Casa, (ZoneOperation)99).Kind);
        Assert.Equal(TrustLevel.L3, ZoneRuleSet.Default.RequirementFor(ZoneIds.Memory, Place.Casa, (ZoneOperation)99).MinLevel);
    }

    [Fact]
    public void ZeroValuesOfDecisionEnums_AreTheLeastPrivileged()
    {
        Assert.Equal(RequirementKind.PhoneApproval, default(RequirementKind));
        Assert.Equal(TrustEnforcement.Enforce, default(TrustEnforcement));
        Assert.Equal(DelayRule.TwentyFourHours, default(DelayRule));
        Assert.Equal(ScopeExemption.None, default(ScopeExemption));
        Assert.Equal(ZoneOperation.Read, default(ZoneOperation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCellOpens_NoZoneIsClosed(bool insideScope)
    {
        var zones = ZoneIds.All.Append("no-such-zone").ToList();
        foreach (var zone in zones)
        {
            foreach (var place in Enum.GetValues<Place>())
            {
                foreach (var op in Enum.GetValues<ZoneOperation>())
                {
                    var session = new TrustSnapshot("k", place, TrustLevel.L3, FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Now.AddMinutes(10), false, LockdownKind.None);
                    var proof = new OperationProof("c1", "session:k", Sha(Text), FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), place, Now);
                    var ctx = new AuthorizationContext(Text, Now, Proof: proof);

                    var decision = ZoneRuleSet.Default.Authorize(zone, place, op, session, ctx, insideScope);

                    Assert.True(decision is ZoneDecision.Allowed or ZoneDecision.Delayed, $"{zone}/{place}/{op} gave {decision}");
                }
            }
        }
    }

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
