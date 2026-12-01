using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using NetArchTest.Rules;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class ZoneRuleSetTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 8, 0, 0, TimeSpan.Zero);
    private const string Text = "Reveal the ACME password";
    private static readonly ZoneRuleSet Rules = ZoneRuleSet.Default;

    private static FactorSet F(params FactorId[] f) => FactorSet.Of(f);

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static TrustSnapshot Session(Place place, TrustLevel level, FactorSet factors, LockdownKind lockdown = LockdownKind.None, bool fresh = false, DateTimeOffset? expires = null) =>
        new("k", place, level, factors, level == TrustLevel.L0 ? null : expires ?? Now.AddMinutes(5), fresh, lockdown);

    private static OperationProof Proof(Place place, FactorSet factors, string text = Text, string key = "session:k", DateTimeOffset? at = null) =>
        new("c1", key, Sha(text), factors, place, at ?? Now);

    private static AuthorizationContext Ctx(OperationProof? proof = null, string text = Text) => new(text, Now, Proof: proof);

    private static ZoneDecision Run(string zone, Place place, ZoneOperation op, TrustSnapshot session, AuthorizationContext ctx, bool inside = false) =>
        Rules.Authorize(zone, place, op, session, ctx, inside);

    [Fact]
    public void TelegramWithoutPhoneSignature_PasswordReveal_GivesPhoneApproval()
    {
        var decision = Run(ZoneIds.Accounts, Place.Sconosciuto, ZoneOperation.Reveal, Session(Place.Sconosciuto, TrustLevel.L0, FactorSet.None), Ctx());

        var phone = Assert.IsType<ZoneDecision.PhoneApproval>(decision);
        Assert.Equal(Text, phone.TransactionText);
        Assert.True(phone.Notify);
    }

    [Fact]
    public void PhoneApproval_NeedsFactorAOnTheSamePlaceAndText()
    {
        var s = Session(Place.Sconosciuto, TrustLevel.L0, FactorSet.None);
        Assert.IsType<ZoneDecision.Allowed>(Run(ZoneIds.Memory, Place.Sconosciuto, ZoneOperation.Read, s, Ctx(Proof(Place.Sconosciuto, F(FactorId.A)))));
        Assert.IsType<ZoneDecision.PhoneApproval>(Run(ZoneIds.Memory, Place.Sconosciuto, ZoneOperation.Read, s, Ctx(Proof(Place.Sconosciuto, F(FactorId.B, FactorId.C)))));
        Assert.IsType<ZoneDecision.PhoneApproval>(Run(ZoneIds.Memory, Place.Sconosciuto, ZoneOperation.Read, s, Ctx(Proof(Place.Fuori, F(FactorId.A)))));
        Assert.IsType<ZoneDecision.PhoneApproval>(Run(ZoneIds.Memory, Place.Sconosciuto, ZoneOperation.Read, s, Ctx(Proof(Place.Sconosciuto, F(FactorId.A), "other text"))));
    }

    [Fact]
    public void ChatRead_FromUnknown_IsAllowed()
    {
        var decision = Run(ZoneIds.Chat, Place.Sconosciuto, ZoneOperation.Read, Session(Place.Sconosciuto, TrustLevel.L0, FactorSet.None), Ctx());

        Assert.Equal(new ZoneDecision.Allowed(false), decision);
    }

    [Fact]
    public void MemoryAtHome_WithB_IsAllowed()
    {
        Assert.IsType<ZoneDecision.Allowed>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Casa, TrustLevel.L2, F(FactorId.B)), Ctx()));
    }

    [Fact]
    public void MemoryOutside_WithBOnly_NeedsProofA()
    {
        var decision = Run(ZoneIds.Memory, Place.Fuori, ZoneOperation.Read, Session(Place.Fuori, TrustLevel.L0, F(FactorId.B)), Ctx());

        var need = Assert.IsType<ZoneDecision.NeedsProof>(decision);
        Assert.Equal([F(FactorId.A)], need.AnyOf);
        Assert.Equal(TrustLevel.L2, need.MinLevel);
    }

    [Fact]
    public void RevealAtHome_SessionL3WithoutOperationProof_NeedsProof()
    {
        var decision = Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B)), Ctx());

        var need = Assert.IsType<ZoneDecision.NeedsProof>(decision);
        Assert.True(need.OperationSignature);
        Assert.Equal(Text, need.TransactionText);
    }

    [Fact]
    public void RevealOutside_WithCOnly_NeedsProof()
    {
        var decision = Run(ZoneIds.Accounts, Place.Fuori, ZoneOperation.Reveal, Session(Place.Fuori, TrustLevel.L1, F(FactorId.C)), Ctx(Proof(Place.Fuori, F(FactorId.C))));

        Assert.IsType<ZoneDecision.NeedsProof>(decision);
    }

    [Fact]
    public void RevealAtHome_WithSignedProof_IsAllowed()
    {
        var decision = Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L0, FactorSet.None), Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B))));

        Assert.Equal(new ZoneDecision.Allowed(false), decision);
    }

    [Fact]
    public void OperationProofForOtherText_IsNotAccepted()
    {
        var decision = Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B)),
            Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B), "Pay 1 EUR")));

        Assert.IsType<ZoneDecision.NeedsProof>(decision);
    }

    [Theory]
    [InlineData("session:other")]
    [InlineData("")]
    [InlineData("ephemeral:other")]
    public void OperationProofOfAnotherSession_IsNotAccepted(string key)
    {
        var decision = Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B)),
            Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B), key: key)));

        Assert.IsType<ZoneDecision.NeedsProof>(decision);
    }

    [Fact]
    public void OperationProofPastItsLifetime_IsNotAccepted()
    {
        var old = Proof(Place.Casa, F(FactorId.A, FactorId.B), at: Now - TrustSessionTable.OperationLifetime - TimeSpan.FromSeconds(1));

        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B)), Ctx(old)));
    }

    [Fact]
    public async Task OperationProof_IsSingleUse()
    {
        using var rig = new TrustEngineRig();
        var result = await rig.ProveAllAsync(FactorId.A, FactorId.B);
        var proof = result.Operation!;
        var ctx = new AuthorizationContext(TrustEngineRig.Text, rig.Clock.GetUtcNow(), Proof: proof);

        var first = Rules.Authorize(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, rig.Engine.Current(), ctx, false);

        Assert.Equal(new ZoneDecision.Allowed(false), first);
        Assert.True(rig.Engine.TryConsumeOperationProof(proof));
        Assert.False(rig.Engine.TryConsumeOperationProof(proof));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EngineProof_IsAcceptedForTheEnginesOwnSessionBinding(bool ephemeral)
    {
        using var rig = new TrustEngineRig();
        rig.Context.IsEphemeral = ephemeral;
        var result = await rig.ProveAllAsync(FactorId.A, FactorId.B);
        var ctx = new AuthorizationContext(TrustEngineRig.Text, rig.Clock.GetUtcNow(), Proof: result.Operation);

        var decision = Rules.Authorize(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, rig.Engine.Current(), ctx, false);

        Assert.Equal(new ZoneDecision.Allowed(false), decision);
    }

    [Fact]
    public void InsideBinding_UseIsAllowedWithoutProof()
    {
        var s = Session(Place.Casa, TrustLevel.L0, FactorSet.None);

        Assert.Equal(new ZoneDecision.Allowed(false), Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Use, s, Ctx(), inside: true));
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Use, s, Ctx(), inside: false));
    }

    [Fact]
    public void OutsideMandate_PayNeedsSignedA()
    {
        var s = Session(Place.Casa, TrustLevel.L2, F(FactorId.A));

        var need = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, s, Ctx(), inside: false));
        Assert.True(need.OperationSignature);
        Assert.Equal([F(FactorId.A)], need.AnyOf);
        Assert.Equal(new ZoneDecision.Allowed(false), Run(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, s, Ctx(Proof(Place.Casa, F(FactorId.A))), inside: false));
        Assert.Equal(new ZoneDecision.Allowed(false), Run(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, s, Ctx(), inside: true));
    }

    [Fact]
    public void AuthorizationContext_HasNoBooleanScope()
    {
        Assert.DoesNotContain(typeof(AuthorizationContext).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance), p => p.PropertyType == typeof(bool));
        Assert.DoesNotContain(typeof(AuthorizationContext).GetConstructors().SelectMany(c => c.GetParameters()), p => p.ParameterType == typeof(bool));
    }

    [Fact]
    public void IsAtLeastAsStrong_ComparesEffectiveDelay()
    {
        var oneHour = Cell(DelayRule.OneHour);
        var standard = Cell(DelayRule.Standard);
        var day = Cell(DelayRule.TwentyFourHours);

        Assert.False(RequirementOrder.IsAtLeastAsStrong(oneHour, standard, Place.Fuori));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(standard, oneHour, Place.Fuori));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(oneHour, standard));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(day, standard));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(standard, day));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(Cell(DelayRule.None), oneHour));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(Cell((DelayRule)99), Cell(DelayRule.None)));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(Cell(DelayRule.None), Cell((DelayRule)99)));
    }

    private static ZoneRequirement Cell(DelayRule delay) => new(RequirementKind.Proof, TrustLevel.L2, [F(FactorId.A, FactorId.C)], false, true, delay);

    [Fact]
    public void IsAtLeastAsStrong_RemovingExemptionScope()
    {
        var pay = Rules.RequirementFor(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay);
        var none = new ZoneRequirement(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None);

        Assert.False(RequirementOrder.IsAtLeastAsStrong(none, pay));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(pay, none));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(pay, pay));
    }

    [Fact]
    public void IsAtLeastAsStrong_DifferentKindsAreNotComparable_AndEmptyProofSetsNeverCount()
    {
        var proof = Cell(DelayRule.None);
        var tel = new ZoneRequirement(RequirementKind.PhoneApproval, TrustLevel.L0, [], false, true, DelayRule.None);
        var emptyProof = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [], false, true, DelayRule.None);

        Assert.False(RequirementOrder.IsAtLeastAsStrong(tel, proof));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(proof, tel));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(emptyProof, proof));
    }

    [Fact]
    public void Lockdown_MemoryAtHomeNeedsAB()
    {
        var s = Session(Place.Casa, TrustLevel.L2, F(FactorId.A), LockdownKind.Duress);

        var need = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx(Proof(Place.Casa, F(FactorId.A)))));
        Assert.Equal([F(FactorId.A, FactorId.B)], need.AnyOf);
        Assert.Equal(TrustLevel.L3, need.MinLevel);
        Assert.True(need.Notify);
        Assert.IsType<ZoneDecision.Allowed>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B)))));
    }

    [Fact]
    public void Lockdown_InsideAMandateStillNeedsABAndNotifies()
    {
        var s = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B), LockdownKind.Duress);

        var use = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Use, s, Ctx(), inside: true));
        Assert.Equal([F(FactorId.A, FactorId.B)], use.AnyOf);
        Assert.Equal(TrustLevel.L3, use.MinLevel);
        Assert.True(use.Notify);

        var pay = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, s, Ctx(), inside: true));
        Assert.Equal([F(FactorId.A, FactorId.B)], pay.AnyOf);
        Assert.Equal(TrustLevel.L3, pay.MinLevel);
        Assert.True(pay.Notify);
    }

    [Fact]
    public void Lockdown_DoesNotTouchChat()
    {
        var s = Session(Place.Casa, TrustLevel.L0, FactorSet.None, LockdownKind.RedAlarm);

        Assert.Equal(new ZoneDecision.Allowed(false), Run(ZoneIds.Chat, Place.Casa, ZoneOperation.Write, s, Ctx()));
    }

    [Fact]
    public void Lockdown_KeepsTheSignatureOfTheCell()
    {
        var s = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B), LockdownKind.Duress);

        var need = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, s, Ctx()));
        Assert.True(need.OperationSignature);
    }

    [Fact]
    public void FreshProofRequired_IgnoresSessionFactors()
    {
        var s = Session(Place.Casa, TrustLevel.L2, F(FactorId.A), fresh: true);

        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx()));
        Assert.IsType<ZoneDecision.Allowed>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx(Proof(Place.Casa, F(FactorId.A)))));
    }

    [Fact]
    public void RedAlarm_LoosenFromOutside_StillDelayed24h()
    {
        var s = Session(Place.Fuori, TrustLevel.L2, F(FactorId.A, FactorId.C), LockdownKind.RedAlarm);

        var decision = Run(ZoneIds.Rules, Place.Fuori, ZoneOperation.Loosen, s, Ctx(Proof(Place.Fuori, F(FactorId.A, FactorId.C))));

        Assert.Equal(new ZoneDecision.Delayed(TimeSpan.FromHours(24), Now.AddHours(24), true, null), decision);
    }

    [Fact]
    public void Duress_CreateMandate_StillDelayed()
    {
        var s = Session(Place.Fuori, TrustLevel.L2, F(FactorId.A, FactorId.C), LockdownKind.Duress);

        var decision = Run(ZoneIds.Cards, Place.Fuori, ZoneOperation.CreateOrWidenMandate, s, Ctx(Proof(Place.Fuori, F(FactorId.A, FactorId.C))));

        Assert.Equal(new ZoneDecision.Delayed(TimeSpan.FromHours(1), Now.AddHours(1), true, null), decision);
    }

    [Fact]
    public void Lockdown_AtHome_KeepsTheCellDelayAndForcesNotice()
    {
        var s = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B), LockdownKind.RedAlarm);

        var decision = Run(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen, s, Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B))));

        Assert.Equal(new ZoneDecision.Delayed(TimeSpan.FromHours(1), Now.AddHours(1), true, null), decision);
    }

    [Fact]
    public void Lockdown_OnWeakCellWithDelay_RaisesProofButKeepsDelayAndNotice()
    {
        var weak = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [F(FactorId.A)], false, false, DelayRule.OneHour);
        var rules = new ZoneRuleSet(1, TrustEnforcement.Enforce, TrustDurations.Default, FactorSet.None, [new ZoneCell(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, weak)]);
        var s = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B), LockdownKind.RedAlarm);

        var onlyA = rules.Authorize(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx(Proof(Place.Casa, F(FactorId.A))), false);
        var both = rules.Authorize(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, s, Ctx(Proof(Place.Casa, F(FactorId.A, FactorId.B))), false);

        Assert.IsType<ZoneDecision.NeedsProof>(onlyA);
        Assert.Equal(new ZoneDecision.Delayed(TimeSpan.FromHours(1), Now.AddHours(1), true, null), both);
    }

    [Fact]
    public void IsAtLeastAsStrong_NoticeAndSignatureCannotBeRemoved()
    {
        var strong = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [F(FactorId.A)], true, true, DelayRule.None);

        Assert.False(RequirementOrder.IsAtLeastAsStrong(strong with { Notify = false }, strong));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(strong with { OperationSignature = false }, strong));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(strong with { MinLevel = TrustLevel.L1 }, strong));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(strong with { AnyOf = [F(FactorId.B)] }, strong));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(strong with { AnyOf = [F(FactorId.A, FactorId.B)] }, strong));
    }

    [Fact]
    public void Parse_RejectsEmptySetEvenWhenTheLevelIsZero()
    {
        AssertInvalid(Mutate(root =>
        {
            var req = Req(root, "memory", "Casa", "Read");
            req["minLevel"] = "L0";
            req["anyOf"] = new JsonArray("A", "");
        }));
    }

    [Fact]
    public void LoosenOutside_WithAC_IsDelayed24h()
    {
        var s = Session(Place.Fuori, TrustLevel.L2, F(FactorId.A, FactorId.C));

        // DEC-048: the level alone is not enough, the loosening needs a proof of this operation.
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Rules, Place.Fuori, ZoneOperation.Loosen, s, Ctx()));
        var decision = Run(ZoneIds.Rules, Place.Fuori, ZoneOperation.Loosen, s, Ctx(Proof(Place.Fuori, F(FactorId.A, FactorId.C))));

        Assert.Equal(new ZoneDecision.Delayed(TimeSpan.FromHours(24), Now.AddHours(24), true, null), decision);
    }

    [Fact]
    public void LoosenAtHome_WithL3_IsDelayedOneHour()
    {
        var l3 = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B));
        var l2 = Session(Place.Casa, TrustLevel.L2, F(FactorId.A));

        var proof = Proof(Place.Casa, F(FactorId.A, FactorId.B));
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen, l3, Ctx())); // DEC-048: a held L3 is not enough
        Assert.Equal(TimeSpan.FromHours(1), Assert.IsType<ZoneDecision.Delayed>(Run(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen, l3, Ctx(proof))).Wait);
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Rules, Place.Casa, ZoneOperation.Loosen, l2, Ctx(Proof(Place.Casa, F(FactorId.A)))));
    }

    [Fact]
    public void RulesTightenAtHome_SessionL0_NeedsAOrB()
    {
        var need = Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Rules, Place.Casa, ZoneOperation.Tighten, Session(Place.Casa, TrustLevel.L0, FactorSet.None), Ctx()));

        Assert.Equal([F(FactorId.A), F(FactorId.B)], need.AnyOf);
        Assert.Equal(TrustLevel.L2, need.MinLevel);
    }

    [Fact]
    public void ProofFromOtherPlace_IsNotAccepted()
    {
        var decision = Run(ZoneIds.Accounts, Place.Casa, ZoneOperation.Reveal, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B)), Ctx(Proof(Place.Fuori, F(FactorId.A, FactorId.B))));

        Assert.IsType<ZoneDecision.NeedsProof>(decision);
    }

    [Fact]
    public void SessionOfAnotherPlaceOrExpired_GivesNothing()
    {
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Fuori, TrustLevel.L2, F(FactorId.A)), Ctx()));
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Casa, TrustLevel.L2, F(FactorId.A), expires: Now), Ctx()));
    }

    [Fact]
    public void SessionFactorsNeverOutrankTheirLevel()
    {
        // A suspicion cap leaves factors A+B but level L1: the level decides.
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Casa, TrustLevel.L1, F(FactorId.A, FactorId.B)), Ctx()));
    }

    [Fact]
    public void UndefinedValues_FailClosed()
    {
        var s = Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B));

        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, (ZoneOperation)99, Session(Place.Casa, TrustLevel.L2, F(FactorId.A)), Ctx(), true));
        Assert.IsType<ZoneDecision.Allowed>(Run(ZoneIds.Memory, Place.Casa, (ZoneOperation)99, s, Ctx(), true));
        Assert.IsType<ZoneDecision.PhoneApproval>(Run(ZoneIds.Memory, (Place)9, ZoneOperation.Read, Session((Place)9, TrustLevel.L3, F(FactorId.A, FactorId.B)), Ctx()));
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Casa, (TrustLevel)9, F(FactorId.A, FactorId.B)), Ctx()));
        Assert.IsType<ZoneDecision.NeedsProof>(Run(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Session(Place.Casa, TrustLevel.L3, F(FactorId.A, FactorId.B), (LockdownKind)9), Ctx()));
    }

    [Fact]
    public void Authorize_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => Rules.Authorize(ZoneIds.Chat, Place.Casa, ZoneOperation.Read, null!, Ctx(), false));
        Assert.Throws<ArgumentNullException>(() => Rules.Authorize(ZoneIds.Chat, Place.Casa, ZoneOperation.Read, Session(Place.Casa, TrustLevel.L0, FactorSet.None), null!, false));
    }

    [Fact]
    public void AuthorizeHasNoCallerOutsideTrust()
    {
        var outside = Types.InAssembly(typeof(ZoneRuleSet).Assembly).That().DoNotResideInNamespace("Ryzhuk.Assistant.Core.Security.Trust")
            .And().HaveDependencyOn(typeof(ZoneRuleSet).FullName!).GetTypes().ToList();
        var method = typeof(ZoneRuleSet).GetMethod("Authorize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.Empty(outside);
        Assert.NotNull(method);
        Assert.False(method.IsPublic);
        Assert.Null(typeof(ZoneRuleSet).GetMethod("Authorize", BindingFlags.Instance | BindingFlags.Public));
    }

    [Fact]
    public void Parse_RejectsEmptyFactorSet()
    {
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["anyOf"] = new JsonArray("")));
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["anyOf"] = new JsonArray()));
    }

    [Fact]
    public void Parse_RejectsUnknownFactor()
    {
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["anyOf"] = new JsonArray("D")));
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["anyOf"] = new JsonArray("A+D")));
        AssertInvalid(Mutate(root => root["enabledFactors"] = "A+X"));
    }

    [Fact]
    public void Parse_RejectsDuplicateKeys()
    {
        var json = Rules.ToCanonicalJson();

        AssertInvalid(json.Replace("{\"version\":1,", "{\"version\":1,\"version\":1,", StringComparison.Ordinal));
        AssertInvalid(json.Replace("\"zone\":\"chat\"", "\"zone\":\"chat\",\"zone\":\"chat\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_RejectsDelayOnJobs()
    {
        AssertInvalid(Mutate(root => Req(root, "jobs", "Fuori", "Write")["delay"] = "OneHour"));
        AssertInvalid(Mutate(root => Req(root, "chat", "Casa", "Read")["delay"] = "TwentyFourHours"));
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["delay"] = "Standard"));
    }

    [Fact]
    public void Parse_RejectsDuplicateCells()
    {
        AssertInvalid(Mutate(root => root["cells"]!.AsArray().Add(root["cells"]![0]!.DeepClone())));
    }

    [Fact]
    public void Parse_RejectsMinLevelAboveWhatSetsCanGive()
    {
        AssertInvalid(Mutate(root => Req(root, "memory", "Fuori", "Read")["minLevel"] = "L3"));
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["minLevel"] = "L9"));
    }

    [Fact]
    public void Parse_RejectsExemptionWithoutOutsideScope()
    {
        AssertInvalid(Mutate(root => Req(root, "accounts", "Casa", "Use").Remove("outsideScope")));
        AssertInvalid(Mutate(root => Req(root, "memory", "Casa", "Read")["outsideScope"] = Req(root, "accounts", "Casa", "Use")["outsideScope"]!.DeepClone()));
    }

    [Fact]
    public void Parse_RejectsDurationShorterThanChallengeLifetime_AndUnknownKeys_AndBadShapes()
    {
        AssertInvalid(Mutate(root => root["durations"]!["l3"] = (int)TrustDefaults.ChallengeLifetime.TotalSeconds - 1));
        AssertInvalid(Mutate(root => root["extra"] = 1));
        AssertInvalid(Mutate(root => root["cells"]![0]!["requirement"]!["extra"] = 1));
        AssertInvalid(Mutate(root => root.AsObject().Remove("enforcement")));
        AssertInvalid(Mutate(root => root["enforcement"] = 0));
        AssertInvalid(Mutate(root => root["enforcement"] = "enforce"));
        AssertInvalid(Mutate(root => root["version"] = 0));
        AssertInvalid(Mutate(root => root["cells"]![0]!["zone"] = "no-such-zone"));
        AssertInvalid("[]");
        AssertInvalid("null");
        AssertInvalid("");
        AssertInvalid("{");
        AssertInvalid(Rules.ToCanonicalJson() + " {}");
        AssertInvalid(new string(' ', 300_000) + Rules.ToCanonicalJson());
        Assert.Equal("invalid_rules", Assert.Throws<TrustException>(() => ZoneRuleSet.Parse(null!)).Code);
    }

    [Fact]
    public void CanonicalJson_RoundTripsAndIsStable()
    {
        var json = Rules.ToCanonicalJson();
        var parsed = ZoneRuleSet.Parse(json);

        Assert.Equal(json, parsed.ToCanonicalJson());
        Assert.Equal(json, Rules.ToCanonicalJson());
        Assert.Equal((Rules.Version, Rules.Enforcement, Rules.Durations, Rules.EnabledFactors), (parsed.Version, parsed.Enforcement, parsed.Durations, parsed.EnabledFactors));
        Assert.Equal(Rules.Cells.Count, parsed.Cells.Count);
        foreach (var cell in Rules.Cells)
        {
            var a = cell.Requirement;
            var b = parsed.RequirementFor(cell.Zone, cell.Place, cell.Op);
            Assert.True(RequirementOrder.IsAtLeastAsStrong(a, b) && RequirementOrder.IsAtLeastAsStrong(b, a), $"{cell.Zone}/{cell.Place}/{cell.Op}");
            Assert.Equal((a.Kind, a.MinLevel, a.OperationSignature, a.Notify, a.Delay, a.Exemption), (b.Kind, b.MinLevel, b.OperationSignature, b.Notify, b.Delay, b.Exemption));
        }

        Assert.DoesNotContain("\n", json, StringComparison.Ordinal);
    }

    [Fact]
    public void CanonicalJson_IgnoresCellOrder()
    {
        var shuffled = new ZoneRuleSet(Rules.Version, Rules.Enforcement, Rules.Durations, Rules.EnabledFactors, [.. Rules.Cells.Reverse()]);

        Assert.Equal(Rules.ToCanonicalJson(), shuffled.ToCanonicalJson());
    }

    [Fact]
    public void Parse_RejectsATableWithAMissingDefaultCell()
    {
        Assert.Equal(42, ZoneRuleSet.Default.Cells.Count);
        for (var i = 0; i < Rules.Cells.Count; i++)
        {
            var index = i;
            AssertInvalid(Mutate(root => root["cells"]!.AsArray().RemoveAt(index)));
        }

        AssertInvalid(Mutate(root => root["cells"]!.AsArray().Clear()));
    }

    private static ZoneRequirement None(bool notify = false, bool sign = false, DelayRule delay = DelayRule.None) =>
        new(RequirementKind.None, TrustLevel.L0, [], sign, notify, delay);

    [Fact]
    public void IsAtLeastAsStrong_AnAlertCannotBeDroppedFromAnOpenCell()
    {
        var alerted = None(notify: true);

        Assert.False(RequirementOrder.IsAtLeastAsStrong(None(), alerted));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [F(FactorId.A)], true, false, DelayRule.TwentyFourHours), alerted));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(new ZoneRequirement(RequirementKind.PhoneApproval, TrustLevel.L0, [], true, false, DelayRule.TwentyFourHours), alerted));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(alerted, alerted));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [F(FactorId.A)], false, true, DelayRule.None), alerted));
        Assert.True(RequirementOrder.IsAtLeastAsStrong(alerted, None()));
        Assert.False(RequirementOrder.IsAtLeastAsStrong(None(), None(delay: DelayRule.OneHour)));
    }

    public static TheoryData<RequirementKind> AllKinds => new() { RequirementKind.None, RequirementKind.PhoneApproval, RequirementKind.Proof };

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void IsAtLeastAsStrong_RemovingAnyFieldIsNeverAtLeastAsStrong(RequirementKind kind)
    {
        FactorSet[] sets = kind == RequirementKind.Proof ? [F(FactorId.A, FactorId.B)] : [];
        var level = kind == RequirementKind.Proof ? TrustLevel.L2 : TrustLevel.L0;
        var delays = new[] { DelayRule.None, DelayRule.OneHour, DelayRule.Standard, DelayRule.TwentyFourHours };
        var checkedCombinations = 0;
        foreach (var notify in new[] { false, true })
        {
            foreach (var sign in new[] { false, true })
            {
                foreach (var delay in delays)
                {
                    var b = new ZoneRequirement(kind, level, sets, sign, notify, delay);
                    Assert.True(RequirementOrder.IsAtLeastAsStrong(b, b));
                    var weaker = new List<ZoneRequirement>();
                    if (notify)
                    {
                        weaker.Add(b with { Notify = false });
                    }

                    if (sign)
                    {
                        weaker.Add(b with { OperationSignature = false });
                    }

                    foreach (var lower in delays.Where(d => DelayPolicy.For(d, Place.Fuori, TrustLevel.L2) < DelayPolicy.For(delay, Place.Fuori, TrustLevel.L2)))
                    {
                        weaker.Add(b with { Delay = lower });
                    }

                    if (kind == RequirementKind.Proof)
                    {
                        weaker.Add(b with { MinLevel = TrustLevel.L1 });
                        weaker.Add(b with { AnyOf = [F(FactorId.A)] });
                        weaker.Add(b with { AnyOf = [] });
                    }

                    if (kind != RequirementKind.None)
                    {
                        // An open cell with the same notice, signature and wait is not at least as strong as a gated one.
                        weaker.Add(b with { Kind = RequirementKind.None });
                    }

                    foreach (var a in weaker)
                    {
                        Assert.False(RequirementOrder.IsAtLeastAsStrong(a, b), $"{kind} notify={notify} sign={sign} delay={delay} vs {a}");
                        checkedCombinations++;
                    }
                }
            }
        }

        Assert.True(checkedCombinations > 0);
    }

    private static JsonObject Req(JsonNode root, string zone, string place, string op)
    {
        var cell = root["cells"]!.AsArray().Single(c => (string?)c!["zone"] == zone && (string?)c["place"] == place && (string?)c["op"] == op)!;
        return cell["requirement"]!.AsObject();
    }

    private static string Mutate(Action<JsonNode> edit)
    {
        var root = JsonNode.Parse(Rules.ToCanonicalJson())!;
        edit(root);
        return root.ToJsonString();
    }

    private static void AssertInvalid(string json) =>
        Assert.Equal("invalid_rules", Assert.Throws<TrustException>(() => ZoneRuleSet.Parse(json)).Code);
}
