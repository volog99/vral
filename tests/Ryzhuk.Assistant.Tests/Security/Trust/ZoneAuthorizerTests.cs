using System.Globalization;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class ZoneAuthorizerTests : IDisposable
{
    private const string Text = "Reveal password ACME";
    private readonly List<IDisposable> _rigs = [];

    public void Dispose()
    {
        foreach (var rig in _rigs)
        {
            rig.Dispose();
        }
    }

    private Rig NewRig(TrustEnforcement mode = TrustEnforcement.Enforce, bool tpm = true, bool vault = true, bool reload = true, IScopeResolver? scopes = null, Func<TrustEngine, ITrustComponentProbe[]>? probes = null)
    {
        var rig = new Rig(mode, tpm, vault, reload, scopes, probes);
        _rigs.Add(rig);
        return rig;
    }

    private static ZoneAuthorization.Decided Decided(ZoneAuthorization a) => Assert.IsType<ZoneAuthorization.Decided>(a);

    [Fact]
    public void VaultDown_PasswordDenied_ChatWorks()
    {
        var rig = NewRig(vault: false);

        var denied = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text)));
        var chat = Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello")));

        Assert.Equal(TrustComponent.Vault, denied.Component);
        Assert.Equal(TrustEnforcement.Enforce, denied.Mode);
        Assert.IsType<ZoneDecision.Allowed>(chat.Decision);
    }

    [Fact]
    public void EngineStoreUnavailable_OnlyChat()
    {
        var rig = NewRig();
        rig.CorruptDb();
        rig.Provider.Reload();

        var memory = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("note")));

        Assert.Equal(TrustComponent.Engine, memory.Component);
        Assert.Equal(TrustEnforcement.Enforce, memory.Mode);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello"))).Decision);
    }

    [Fact]
    public void CorruptDatabase_LeavesOnlyChat()
    {
        var rig = NewRig();
        rig.CorruptDb();

        Assert.Equal(TrustComponent.Engine, Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Read, rig.Ctx("x"))).Component);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello"))).Decision);
    }

    [Fact]
    public void MissingProbe_CountsAsUnavailable_AndThrowingProbeToo()
    {
        var absent = NewRig(probes: e => [new EngineTrustProbe(e), new FakeProbe(TrustComponent.Vault, true)]);
        Assert.Equal(TrustComponent.Tpm, Assert.IsType<ZoneAuthorization.Unavailable>(absent.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, absent.Ctx("n"))).Component);

        var throwing = NewRig(probes: e => [new EngineTrustProbe(e), new ThrowingProbe(TrustComponent.Tpm), new FakeProbe(TrustComponent.Vault, true)]);
        Assert.Equal(TrustComponent.Tpm, Assert.IsType<ZoneAuthorization.Unavailable>(throwing.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, throwing.Ctx("n"))).Component);

        var control = NewRig();
        Assert.IsType<ZoneAuthorization.Decided>(control.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, control.Ctx("n")));
    }

    [Fact]
    public void EngineFault_ChatWriteFromUnknown_NeedsPhone()
    {
        var rig = NewRig();
        rig.Context.Place = Place.Sconosciuto;
        rig.CorruptDb();

        var chat = Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello")));

        Assert.IsType<ZoneDecision.PhoneApproval>(chat.Decision);
    }

    [Fact]
    public void CorruptDb_WithMarker_UnavailableModeIsEnforce()
    {
        var rig = NewRig(TrustEnforcement.Shadow, tpm: false);
        var control = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("n")));
        Assert.Equal(TrustEnforcement.Shadow, control.Mode); // no marker, readable store: the active mode

        File.WriteAllText(rig.Paths.TrustEnforcedMarkerPath, "enforced");
        Assert.Equal(TrustEnforcement.Enforce, Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("n"))).Mode); // marker alone
        rig.CorruptDb();
        rig.Provider.Reload();
        var marked = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("n")));

        Assert.Equal(TrustEnforcement.Enforce, marked.Mode);
    }

    [Fact]
    public void Shadow_AccountsReveal_NeedsProof()
    {
        var rig = NewRig(TrustEnforcement.Shadow);
        rig.Context.Place = Place.Sconosciuto;

        var decided = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text)));

        Assert.IsType<ZoneDecision.PhoneApproval>(decided.Decision);
        Assert.Equal(TrustEnforcement.Enforce, decided.Mode);
    }

    [Fact]
    public void TelegramCommand_PasswordReveal_GoesToPhoneApproval()
    {
        var rig = NewRig();
        rig.Context.Place = PlaceResolver.Resolve(PlaceSignal.None);

        Assert.IsType<ZoneDecision.PhoneApproval>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text))).Decision);
    }

    [Fact]
    public async Task NotifyOnAllowed_RaisesSensitiveAccess()
    {
        var rig = NewRig();
        rig.Context.Place = Place.Fuori;
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.C);

        var decided = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof)));

        Assert.Equal(new ZoneDecision.Allowed(true), decided.Decision);
        Assert.Contains(rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.SensitiveAccess);
    }

    [Fact]
    public async Task DelayedWithPending_EnqueuesAndReturnsId()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        var pending = new PendingRequest("test.kind", "summary", "{}");

        var delayed = Assert.IsType<ZoneDecision.Delayed>(Decided(rig.Zones.Authorize(ZoneIds.Rules, ZoneOperation.Loosen, rig.Ctx(Text, proof, pending: pending))).Decision);

        Assert.Equal(DelayPolicy.For(DelayRule.Standard, Place.Casa, TrustLevel.L3), delayed.Wait);
        Assert.Equal(TimeSpan.FromHours(1), delayed.Wait);
        Assert.Equal(rig.Queue.ListWaiting().Single().Id, delayed.PendingId);
        Assert.Equal(rig.Clock.GetUtcNow() + delayed.Wait, delayed.Until);
    }

    [Fact]
    public async Task OperationProofReplay_SecondTimeNeedsProof()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public void BeforeFirstReload_OrdinaryZoneIsUnavailableEnforce()
    {
        var rig = NewRig(reload: false);

        var result = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("n")));

        Assert.Equal(TrustEnforcement.Enforce, result.Mode);
    }

    [Fact]
    public void ShadowDefaults_PasswordRevealWithTpmMissing_IsUnavailableEnforce()
    {
        var rig = NewRig(TrustEnforcement.Shadow, tpm: false, vault: false);

        foreach (var (zone, op) in new[] { (ZoneIds.Accounts, ZoneOperation.Reveal), (ZoneIds.Cards, ZoneOperation.Reveal), (ZoneIds.Rules, ZoneOperation.Loosen) })
        {
            var result = Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(zone, op, rig.Ctx(Text)));
            Assert.Equal(TrustComponent.Tpm, result.Component);
            Assert.Equal(TrustEnforcement.Enforce, result.Mode);
        }

        Assert.Equal(TrustEnforcement.Shadow, Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("n"))).Mode);
    }

    [Fact]
    public async Task DelayedProofReplay_NotEnqueuedTwice()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        var pending = new PendingRequest("test.kind", "summary", "{}");

        var first = Decided(rig.Zones.Authorize(ZoneIds.Rules, ZoneOperation.Loosen, rig.Ctx(Text, proof, pending: pending)));
        var second = Decided(rig.Zones.Authorize(ZoneIds.Rules, ZoneOperation.Loosen, rig.Ctx(Text, proof, pending: pending)));

        Assert.NotNull(Assert.IsType<ZoneDecision.Delayed>(first.Decision).PendingId);
        Assert.IsType<ZoneDecision.NeedsProof>(second.Decision);
        Assert.Single(rig.Queue.ListWaiting());
    }

    [Fact]
    public void UnknownBindingId_NeedsProof_KnownBindingIsAllowed()
    {
        var scopes = new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1");
        var rig = NewRig(scopes: scopes);

        var unknown = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", binding: "nope")));
        var known = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", binding: "b1")));

        Assert.Equal(FactorSet.Of(FactorId.A, FactorId.B), Assert.Single(Assert.IsType<ZoneDecision.NeedsProof>(unknown.Decision).AnyOf));
        Assert.IsType<ZoneDecision.Allowed>(known.Decision);
    }

    [Fact]
    public void MandateId_IsNotResolvedAsBinding_AndBindingIdNotAsMandate()
    {
        var scopes = new FakeScopes((_, _, _) => true);
        var rig = NewRig(scopes: scopes);

        rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use", binding: "b1", mandate: "m1"));
        rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("pay", binding: "b1", mandate: "m1"));
        rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("note", binding: "b1", mandate: "m1"));

        Assert.Equal([(ScopeKind.Binding, "b1"), (ScopeKind.Mandate, "m1")], scopes.Calls);
    }

    [Fact]
    public void ExpiredMandate_PayNeedsSignedA()
    {
        var rig = NewRig(scopes: new FakeScopes((_, _, _) => false));

        var needs = Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("pay 10,00 X", mandate: "m1"))).Decision);

        Assert.Equal(FactorSet.Of(FactorId.A), Assert.Single(needs.AnyOf));
        Assert.True(needs.OperationSignature);
    }

    [Fact]
    public void MandateAmountMismatch_PayNeedsSignedA()
    {
        var scopes = new FakeScopes((kind, id, text) => kind == ScopeKind.Mandate && id == "m1" && decimal.Parse(text.Split(' ')[0], CultureInfo.InvariantCulture) <= 50m);
        var rig = NewRig(scopes: scopes);

        var within = Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("50.00 EUR X", mandate: "m1")));
        var over = Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("51.00 EUR X", mandate: "m1")));

        Assert.IsType<ZoneDecision.Allowed>(within.Decision);
        Assert.True(Assert.IsType<ZoneDecision.NeedsProof>(over.Decision).OperationSignature);
    }

    [Fact]
    public void ResolverThrows_IsOutsideScope()
    {
        var rig = NewRig(scopes: new FakeScopes((_, _, _) => throw new InvalidOperationException("vault down")));

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use", binding: "b1"))).Decision);
    }

    [Fact]
    public void ProductionDefault_NoScopeResolver_UseNeedsProof()
    {
        var rig = NewRig(scopes: new NoScopeResolver());

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use", binding: "b1"))).Decision);
    }

    [Fact]
    public async Task SameRequestSecondAuthorize_ReusesGrant()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
        Assert.Contains(rig.Audit.ReadRecent(100), r => r.Action == "trust.zone.reused");
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx("Reveal another", proof))).Decision);
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
        rig.Context.RequestId = "r2";
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public void SameRequest_OtherBindingId_IsDecidedAgain()
    {
        var scopes = new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1");
        var rig = NewRig(scopes: scopes);
        rig.Context.RequestId = "r1";

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", binding: "b1"))).Decision);
        var other = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", binding: "b2")));

        Assert.IsType<ZoneDecision.NeedsProof>(other.Decision);
        Assert.Contains((ScopeKind.Binding, "b2"), scopes.Calls);
    }

    [Fact]
    public void SameRequest_OtherMandateId_IsDecidedAgain()
    {
        var scopes = new FakeScopes((kind, id, _) => kind == ScopeKind.Mandate && id == "m1");
        var rig = NewRig(scopes: scopes);
        rig.Context.RequestId = "r1";

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("pay 10.00 EUR X", mandate: "m1"))).Decision);
        var other = Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("pay 10.00 EUR X", mandate: "m2")));

        Assert.IsType<ZoneDecision.NeedsProof>(other.Decision);
        Assert.Contains((ScopeKind.Mandate, "m2"), scopes.Calls);
    }

    [Fact]
    public async Task SameRequest_AfterRedAlarm_IsDecidedAgain()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);

        new TrustAlarms(rig.Store, rig.Engine).Raise(RedAlarmReason.DecoyUsed, "test");

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public async Task SameRequest_AfterSecurityEpochBump_IsDecidedAgain()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);

        ((ITrustEpoch)rig.Engine).Bump("factor_revoked");

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public async Task SameRequest_AfterDuress_IsDecidedAgain()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
        var epoch = rig.Engine.SecurityEpoch;

        rig.Engine.EnterDuress(DuressSource.Pin);

        Assert.Equal(epoch, rig.Engine.SecurityEpoch); // duress never bumps the security epoch, so only the lockdown comparison can stop the reuse
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    // M2 (DEC-046): a cell that is open inside a scope asks nothing there; under duress the 428 shows the cell's normal out-of-scope requirement, never the raised one a red alarm shows.
    [Fact]
    public void MandatePayUnderDuress_ShowsTheOutOfScopeRequirement()
    {
        var inside = NewRig(scopes: new FakeScopes((kind, id, _) => kind == ScopeKind.Mandate && id == "m1"));
        var outside = NewRig(scopes: new FakeScopes((_, _, _) => false));
        var normal = Decided(outside.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, outside.Ctx("pay 10,00 X", mandate: "m1"))).Decision;
        Assert.IsType<ZoneDecision.Allowed>(Decided(inside.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, inside.Ctx("pay 10,00 X", mandate: "m1"))).Decision);
        inside.Context.RequestId = "after-duress";

        inside.Engine.EnterDuress(DuressSource.Pin);
        var underDuress = Decided(inside.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, inside.Ctx("pay 10,00 X", mandate: "m1"))).Decision;

        Assert.IsType<ZoneDecision.NeedsProof>(normal);
        Assert.Equal(ShapeOf(normal), ShapeOf(underDuress));
    }

    // TRUST11B1: a proof taken for a whole request (GrantCoverage.Request) also serves the gate text and an equal or weaker cell of the same request.
    private const string GateText = "gate: other text of the same request";

    private static string Sha(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static int ReusedCount(Rig rig, string text) =>
        rig.Audit.ReadRecent(200).Count(r => r.Action == "trust.zone.reused" && (r.Detail ?? string.Empty).Contains(Sha(text), StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task CoveringGrant_StrongerCell_ReusedForGateText()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);
        var gate = Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(GateText)));

        Assert.IsType<ZoneDecision.Allowed>(gate.Decision);
        Assert.Equal(1, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task CoveringGrant_Reuse_DoesNotConsumeProof()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var filterProof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        var gateProof = await rig.ProveAsync(GateText, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, filterProof, coverage: GrantCoverage.Request))).Decision);

        // The reused call carries a proof for ITS OWN text: a reuse that consumed it would burn it.
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(GateText, gateProof))).Decision);

        Assert.Equal(1, ReusedCount(rig, GateText));
        Assert.True(rig.Engine.TryConsumeOperationProof(gateProof), "the reuse burned the proof of the reused call");
    }

    [Fact]
    public async Task CoveringGrant_SameCell_OtherText_Reused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.Equal(1, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task CoveringGrant_WeakerCell_NotReused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Read, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task PlainGrant_OtherText_NotReused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, proof))).Decision);

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(Text))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText) + ReusedCount(rig, Text));
    }

    [Theory]
    [InlineData("request")]
    [InlineData("epoch")]
    [InlineData("lockdown")]
    public async Task CoveringGrant_OtherRequestOrEpoch_NotReused(string change)
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        switch (change)
        {
            case "request":
                rig.Context.RequestId = "r2";
                break;
            case "epoch":
                ((ITrustEpoch)rig.Engine).Bump("factor_revoked");
                break;
            default:
                rig.Engine.EnterDuress(DuressSource.Pin);
                break;
        }

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task CoveringGrant_ScopedCall_NotReused()
    {
        var rig = NewRig(scopes: new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1"));
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        // The cell is open inside the binding and the control cell is at least as strong, so only the scope guard keeps it from a reuse.
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx(GateText, binding: "b1"))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task CoveringGrant_UnderLockdown_OtherCell_NotReused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.SetCasaCell(ZoneIds.Chat, ZoneOperation.Write, Signed(TrustLevel.L3, FactorSet.Of(FactorId.A, FactorId.B)));
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        rig.Engine.EnterDuress(DuressSource.Pin);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        // The chat cell is never raised by the lockdown, the jobs cell is: its own text and notice are still owed.
        var jobs = Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(GateText))).Decision;

        Assert.IsNotType<ZoneDecision.Allowed>(jobs);
        Assert.Equal(0, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task CoveringGrant_UnderLockdown_SameCell_OtherText_Reused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        rig.Engine.EnterDuress(DuressSource.Pin);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.Equal(1, ReusedCount(rig, GateText));
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("jobs")]
    public async Task CoveringGrant_ChatCell_NeverCoversOtherZone(string zone)
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.SetCasaCell(ZoneIds.Chat, ZoneOperation.Write, Signed(TrustLevel.L3, FactorSet.Of(FactorId.A, FactorId.B)));
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);

        // The chat cell is stronger than the other zone's cell, yet a chat grant never serves a non-chat cell.
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(zone, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText));
    }

    [Fact]
    public async Task Grant_RuleVersionChanged_NotReused()
    {
        var rig = NewRig();
        rig.SaveSignedCells();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text, proof, coverage: GrantCoverage.Request))).Decision);
        var before = rig.Provider.Active.Version;

        // The same cells under a new version: the epoch does not move, only the version of the rules the grant was earned under.
        rig.Provider.Save(rig.Provider.Active, null);
        rig.Provider.Reload();
        Assert.NotEqual(before, rig.Provider.Active.Version);

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Jobs, ZoneOperation.Write, rig.Ctx(GateText))).Decision);
        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Control, ZoneOperation.Write, rig.Ctx(Text))).Decision);
        Assert.Equal(0, ReusedCount(rig, GateText) + ReusedCount(rig, Text));
    }

    [Fact]
    public void EngineFault_ChatAllowed_StoresNoGrant()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var engine = new SwitchableFaultEngine(rig.Engine);
        var zones = rig.MakeWith(engine);
        engine.Fault = true;
        Assert.IsType<ZoneDecision.Allowed>(Decided(zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx(Text, coverage: GrantCoverage.Request))).Decision);

        engine.Fault = false;
        Assert.IsType<ZoneDecision.Allowed>(Decided(zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx(Text))).Decision);

        Assert.Equal(0, ReusedCount(rig, Text));
    }

    private static ZoneRequirement Signed(TrustLevel level, params FactorSet[] sets) => new(RequirementKind.Proof, level, sets, true, false, DelayRule.None);

    private sealed class SwitchableFaultEngine(ITrustEngine inner) : ITrustEngine
    {
        public bool Fault { get; set; }

        public TrustSnapshot Current() => Fault ? throw new InvalidOperationException("engine down") : inner.Current();

        public TrustSnapshot Shown() => inner.Shown();

        public ProofChallenge IssueChallenge(string transactionText) => inner.IssueChallenge(transactionText);

        public ValueTask<ProofResult> SubmitProofAsync(FactorProof proof, CancellationToken ct) => inner.SubmitProofAsync(proof, ct);

        public void ApplySignal(RiskSignal signal) => inner.ApplySignal(signal);

        public bool TryConsumeOperationProof(OperationProof proof) => inner.TryConsumeOperationProof(proof);

        public TrustSnapshot? Peek(string sessionKey) => inner.Peek(sessionKey);

        public long SecurityEpoch => inner.SecurityEpoch;

        public long DuressEpoch => inner.DuressEpoch;
    }

    private static string ShapeOf(ZoneDecision decision) => decision switch
    {
        ZoneDecision.NeedsProof n => $"proof|{string.Join(',', n.AnyOf)}|{n.MinLevel}|{n.OperationSignature}|{n.Notify}",
        ZoneDecision.PhoneApproval p => $"phone|{p.Notify}",
        _ => decision.GetType().Name,
    };

    [Fact]
    public async Task InScopeAllowed_WithProof_DoesNotBurnTheProof()
    {
        var rig = NewRig(scopes: new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1"));
        var proof = await rig.ProveAsync("use acme", FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", proof, binding: "b1"))).Decision);

        Assert.True(rig.Engine.TryConsumeOperationProof(proof));
    }

    [Fact]
    public async Task InScope_UnderLockdown_ProofConsumedOnce()
    {
        var rig = NewRig(scopes: new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1"));
        var proof = await rig.ProveAsync("use acme", FactorId.A, FactorId.B);
        rig.Engine.EnterDuress(DuressSource.Pin); // lockdown raises the in-scope cell to the strongest rule and asks a fresh proof
        rig.Context.RequestId = "r1";

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", proof, binding: "b1"))).Decision);
        rig.Context.RequestId = "r2";

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", proof, binding: "b1"))).Decision);
    }

    [Fact]
    public async Task InScope_CustomProofCell_ProofConsumedOnce()
    {
        var rig = NewRig(scopes: new FakeScopes((kind, id, _) => kind == ScopeKind.Binding && id == "b1"));
        rig.SaveCell(ZoneIds.Accounts, ZoneOperation.Use, ScopeExemption.InsideBinding, proofInside: true);
        var proof = await rig.ProveAsync("use acme", FactorId.A, FactorId.B);
        rig.Context.RequestId = "r1";

        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", proof, binding: "b1"))).Decision);
        rig.Context.RequestId = "r2";

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", proof, binding: "b1"))).Decision);
    }

    [Fact]
    public async Task SameRequest_OtherSessionKey_IsDecidedAgain()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);

        rig.Context.SessionKey = "session-other";

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public async Task SameRequest_AfterGrantLifetime_IsDecidedAgain()
    {
        var rig = NewRig();
        rig.Context.RequestId = "r1";
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);

        rig.Clock.Advance(TimeSpan.FromMinutes(3));

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof))).Decision);
    }

    [Fact]
    public async Task EnqueueThrows_IsUnavailable_NoPendingId()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        var zones = rig.Make(new ThrowingQueue());

        var result = zones.Authorize(ZoneIds.Rules, ZoneOperation.Loosen, rig.Ctx(Text, proof, pending: new PendingRequest("test.kind", "summary", "{}")));

        Assert.IsType<ZoneAuthorization.Unavailable>(result);
        Assert.Empty(rig.Queue.ListWaiting());
    }

    [Fact]
    public void ExemptionOfTheWrongKind_IsNotAScope_BindingCellWithMandateExemption()
    {
        var scopes = new FakeScopes((_, _, _) => true);
        var rig = NewRig(scopes: scopes);
        rig.SaveCell(ZoneIds.Accounts, ZoneOperation.Use, ScopeExemption.InsideMandate);

        var decided = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use acme", binding: "b1", mandate: "m1")));

        Assert.IsNotType<ZoneDecision.Allowed>(decided.Decision);
        Assert.Empty(scopes.Calls); // a mandate exemption on an accounts cell is never resolved, and the binding id is not used for it
    }

    [Fact]
    public void ExemptionOfTheWrongKind_IsNotAScope_MandateCellWithBindingExemption()
    {
        var scopes = new FakeScopes((_, _, _) => true);
        var rig = NewRig(scopes: scopes);
        rig.SaveCell(ZoneIds.Cards, ZoneOperation.Pay, ScopeExemption.InsideBinding);

        var decided = Decided(rig.Zones.Authorize(ZoneIds.Cards, ZoneOperation.Pay, rig.Ctx("pay 10.00 EUR X", binding: "b1", mandate: "m1")));

        Assert.IsNotType<ZoneDecision.Allowed>(decided.Decision);
        Assert.Empty(scopes.Calls);
    }

    [Fact]
    public async Task CallerNow_IsIgnored_TheInjectedClockDecides()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        var past = rig.Clock.GetUtcNow();
        rig.Clock.Advance(TimeSpan.FromHours(2));

        var decided = Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof) with { Now = past }));

        Assert.IsType<ZoneDecision.NeedsProof>(decided.Decision);
    }

    [Fact]
    public async Task ProofForOtherText_IsNotConsumed()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.NeedsProof>(Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx("Reveal other", proof))).Decision);
        // Allowed by the session alone: the proof of another text must stay unburned for its own operation.
        Assert.IsType<ZoneDecision.Allowed>(Decided(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, rig.Ctx("note", proof))).Decision);

        Assert.True(rig.Engine.TryConsumeOperationProof(proof));
    }

    [Fact]
    public void NullContext_OrNullZone_IsUnavailable_NeverAThrow()
    {
        var rig = NewRig();

        Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(ZoneIds.Memory, ZoneOperation.Write, null!));
        Assert.IsType<ZoneAuthorization.Unavailable>(rig.Zones.Authorize(null!, ZoneOperation.Write, rig.Ctx("n")));
    }

    private static List<AuditRecord> ZoneAudit(Rig rig) => [.. rig.Audit.ReadRecent(2000).Where(r => r.Action.StartsWith("trust.zone.", StringComparison.Ordinal))];

    [Fact]
    public void ZoneAudit_IdenticalDecisions_DedupedPerMinute()
    {
        var rig = NewRig();

        for (var i = 0; i < 10; i++)
        {
            Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello")));
        }

        var first = ZoneAudit(rig);
        Assert.True(first.Count == 1, $"10 identical decisions wrote {first.Count} trust.zone entries: {string.Join(",", first.Select(r => r.Action))}");
        rig.Clock.Advance(TimeSpan.FromSeconds(61));
        Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, rig.Ctx("hello")));

        var after = ZoneAudit(rig);
        Assert.Equal(2, after.Count);
        Assert.Contains(after, r => (r.Detail ?? string.Empty).Contains("suppressed=9", StringComparison.Ordinal));
    }

    [Fact]
    public void ZoneAudit_Reads_CappedPerMinute()
    {
        var rig = NewRig();

        for (var i = 0; i < 40; i++)
        {
            Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Read, rig.Ctx("read " + i.ToString(CultureInfo.InvariantCulture))));
        }

        Assert.Equal(30, ZoneAudit(rig).Count);
        rig.Clock.Advance(TimeSpan.FromSeconds(61));
        Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Read, rig.Ctx("read next")));

        var after = ZoneAudit(rig);
        Assert.Equal(31, after.Count);
        Assert.Single(after, r => (r.Detail ?? string.Empty).Contains(";suppressed=10", StringComparison.Ordinal));
    }

    [Fact]
    public void ZoneAudit_OtherKindOrWrite_NeverDropped()
    {
        var rig = NewRig();
        for (var i = 0; i < 40; i++)
        {
            Decided(rig.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Read, rig.Ctx("read " + i.ToString(CultureInfo.InvariantCulture))));
        }

        var kindOfReads = Assert.Single(ZoneAudit(rig).Select(r => r.Action).Distinct());
        Decided(rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text)));

        var otherKind = ZoneAudit(rig).Where(r => r.Action != kindOfReads).ToList();
        Assert.True(otherKind.Count == 1, $"the entry of another kind was dropped (reads wrote {kindOfReads}): {string.Join(",", ZoneAudit(rig).Select(r => r.Action).Distinct())}");

        var writes = NewRig();
        for (var i = 0; i < 40; i++)
        {
            Decided(writes.Zones.Authorize(ZoneIds.Chat, ZoneOperation.Write, writes.Ctx("write " + i.ToString(CultureInfo.InvariantCulture))));
        }

        Assert.Equal(40, ZoneAudit(writes).Count);
    }

    [Fact]
    public async Task FailingAuditWrite_IsUnavailable_NotAllowed()
    {
        var rig = NewRig();
        var proof = await rig.ProveAsync(Text, FactorId.A, FactorId.B);
        rig.Audit.FailZoneWrites = true;

        var result = rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Reveal, rig.Ctx(Text, proof));

        Assert.IsType<ZoneAuthorization.Unavailable>(result);
    }

    [Fact]
    public void Audit_HasZoneOpPlaceAndHash_NeverTheText_AndTheScopeIdIsCleaned()
    {
        var rig = NewRig(scopes: new FakeScopes((_, _, _) => true));

        rig.Zones.Authorize(ZoneIds.Accounts, ZoneOperation.Use, rig.Ctx("use ACME", binding: "bad\nid" + new string('x', 200)));

        var record = Assert.Single(rig.Audit.ReadRecent(500), r => r.Action == "trust.zone.allowed");
        Assert.Contains("zone=accounts", record.Detail);
        Assert.Contains("op=Use", record.Detail);
        Assert.Contains("place=Casa", record.Detail);
        Assert.Contains("sha256=", record.Detail);
        Assert.Contains("scope=binding:bad?idxxx", record.Detail);
        Assert.Contains(":inside", record.Detail);
        Assert.DoesNotContain("ACME", record.Detail);
        Assert.DoesNotContain('\n', record.Detail);
        Assert.True(record.Detail.Length < 400);
    }

    private sealed class FakeScopes(Func<ScopeKind, string, string, bool> answer) : IScopeResolver
    {
        public List<(ScopeKind Kind, string Id)> Calls { get; } = [];

        public bool IsInsideActiveScope(ScopeKind kind, string scopeId, string transactionText, DateTimeOffset now)
        {
            Calls.Add((kind, scopeId));
            return answer(kind, scopeId, transactionText);
        }
    }

    private sealed class FakeProbe(TrustComponent component, bool available) : ITrustComponentProbe
    {
        public TrustComponent Component => component;

        public bool IsAvailable() => available;
    }

    private sealed class ThrowingProbe(TrustComponent component) : ITrustComponentProbe
    {
        public TrustComponent Component => component;

        public bool IsAvailable() => throw new InvalidOperationException("probe fault");
    }

    private sealed class ThrowingQueue : IPendingChangeQueue
    {
        public PendingChange Enqueue(PendingRequest request, TimeSpan wait) => throw new IOException("queue down");

        public void RegisterHandler(string kind, Func<PendingChange, CancellationToken, Task> apply)
        {
        }

        public Task<int> TickAsync(CancellationToken ct) => Task.FromResult(0);

        public bool Cancel(string id, OperationProof proof) => false;

        public IReadOnlyList<PendingChange> ListWaiting() => [];
    }

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool FailZoneWrites { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (FailZoneWrites && action.StartsWith("trust.zone.", StringComparison.Ordinal))
            {
                throw new IOException("audit down");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    private sealed class Rig : IDisposable
    {
        private readonly string _root = TrustTestPaths.NewRoot();
        private readonly ITrustComponentProbe[] _allProbes;
        private readonly IScopeResolver _scopes;

        public Rig(TrustEnforcement mode, bool tpm, bool vault, bool reload, IScopeResolver? scopes, Func<TrustEngine, ITrustComponentProbe[]>? probes)
        {
            Paths = new AssistantDataPaths(_root);
            Store = new TrustStore(Paths, Clock);
            Audit = new FailableAudit(Paths);
            IRuleSetSigner[] signers = [new FakeRuleSetSigner(SignerAssurance.Software, "sw-key"), new FakeRuleSetSigner(SignerAssurance.UserPresence, "up-key")];
            Provider = new ZoneRuleSetProvider(Store, signers, new FakeRuleVersionAnchor(), Alerts, Audit, Paths, Clock);
            Engine = new TrustEngine(new FactorRegistry([new FakeFactorVerifier(FactorId.A), new FakeFactorVerifier(FactorId.B), new FakeFactorVerifier(FactorId.C)]), Store, Provider, Context, Alerts, Audit, Clock);
            Queue = new PendingChangeQueue(Store, Engine, Alerts, Audit, Clock);
            Provider.Reload();
            Provider.Save(Provider.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C), Enforcement = mode }, null);
            if (reload)
            {
                Provider.Reload();
            }
            else
            {
                Provider = new ZoneRuleSetProvider(Store, signers, new FakeRuleVersionAnchor(), Alerts, Audit, Paths, Clock);
            }

            _allProbes = probes?.Invoke(Engine) ?? [new EngineTrustProbe(Engine), new FakeProbe(TrustComponent.Tpm, tpm), new FakeProbe(TrustComponent.Vault, vault)];
            _scopes = scopes ?? new NoScopeResolver();
            Zones = Make(Queue);
        }

        public AssistantDataPaths Paths { get; }

        public MutableClock Clock { get; } = new();

        public TrustStore Store { get; }

        public FailableAudit Audit { get; }

        public RecordingAlertSink Alerts { get; } = new();

        public FakeTrustRequestContext Context { get; } = new();

        public ZoneRuleSetProvider Provider { get; private set; }

        public TrustEngine Engine { get; }

        public PendingChangeQueue Queue { get; }

        public ZoneAuthorizer Zones { get; }

        public void Dispose() => TestDirectories.DeleteRecursive(_root);

        public ZoneAuthorizer MakeWith(ITrustEngine engine) => new(Provider, engine, Queue, Alerts, _allProbes, _scopes, Context, Audit, Clock);

        /// <summary>Replaces one Casa cell of the active rules.</summary>
        public void SetCasaCell(string zone, ZoneOperation op, ZoneRequirement requirement)
        {
            var cells = Provider.Active.Cells.Select(c => c.Place == Place.Casa && c.Zone == zone && c.Op == op ? c with { Requirement = requirement } : c).ToList();
            Provider.Save(Provider.Active with { Cells = cells }, null);
            Provider.Reload();
        }

        public ZoneAuthorizer Make(IPendingChangeQueue queue) => new(Provider, Engine, queue, Alerts, _allProbes, _scopes, Context, Audit, Clock);

        /// <summary>Saves rules where one Casa cell carries an exemption of the given kind (the rule parser accepts any exemption on any cell).</summary>
        public void SaveCell(string zone, ZoneOperation op, ScopeExemption exemption, bool proofInside = false)
        {
            var outside = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L3, [FactorSet.Of(FactorId.A, FactorId.B)], false, false, DelayRule.None);
            var cell = proofInside
                ? new ZoneRequirement(RequirementKind.Proof, TrustLevel.L3, [FactorSet.Of(FactorId.A, FactorId.B)], true, false, DelayRule.None, exemption, outside)
                : new ZoneRequirement(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None, exemption, outside);
            var cells = Provider.Active.Cells.Select(c => c.Zone == zone && c.Place == Place.Casa && c.Op == op ? c with { Requirement = cell } : c).ToList();
            Provider.Save(Provider.Active with { Cells = cells }, null);
            Provider.Reload();
        }

        /// <summary>
        /// Casa cells that always ask a fresh signed proof, so a session that already holds the factors cannot satisfy them: control Write (A+B, L3) is stronger
        /// than jobs Write and memory Write (A or B, L2), which are stronger than jobs Read (A, L2).
        /// </summary>
        public void SaveSignedCells()
        {
            static ZoneRequirement Signed(TrustLevel level, params FactorSet[] sets) => new(RequirementKind.Proof, level, sets, true, false, DelayRule.None);
            var ab = FactorSet.Of(FactorId.A, FactorId.B);
            var replaced = new Dictionary<(string, ZoneOperation), ZoneRequirement>
            {
                [(ZoneIds.Control, ZoneOperation.Write)] = Signed(TrustLevel.L3, ab),
                [(ZoneIds.Jobs, ZoneOperation.Write)] = Signed(TrustLevel.L2, FactorSet.Of(FactorId.A), FactorSet.Of(FactorId.B)),
                [(ZoneIds.Memory, ZoneOperation.Write)] = Signed(TrustLevel.L2, FactorSet.Of(FactorId.A), FactorSet.Of(FactorId.B)),
                [(ZoneIds.Jobs, ZoneOperation.Read)] = Signed(TrustLevel.L2, FactorSet.Of(FactorId.A)),
            };
            var cells = Provider.Active.Cells.Where(c => !(c.Place == Place.Casa && replaced.ContainsKey((c.Zone, c.Op)))).ToList();
            cells.AddRange(replaced.Select(e => new ZoneCell(e.Key.Item1, Place.Casa, e.Key.Item2, e.Value)));
            Provider.Save(Provider.Active with { Cells = cells }, null);
            Provider.Reload();
        }

        public void CorruptDb() => File.WriteAllText(Paths.TrustDatabasePath, "this is not a database, it is long enough to be read as a bad header ........................");

        public AuthorizationContext Ctx(string text, OperationProof? proof = null, string? binding = null, string? mandate = null, PendingRequest? pending = null, GrantCoverage coverage = GrantCoverage.Operation) =>
            new(text, Clock.GetUtcNow(), binding, mandate, proof, pending, coverage);

        public async Task<OperationProof> ProveAsync(string text, params FactorId[] factors)
        {
            var challenge = Engine.IssueChallenge(text);
            ProofResult? last = null;
            foreach (var factor in factors)
            {
                last = await Engine.SubmitProofAsync(new FactorProof(factor, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);
            }

            return last!.Operation!;
        }
    }
}
