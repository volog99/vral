using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class RuleChangeServiceTests : IDisposable
{
    private const int SignedAtSetup = 2; // the genesis and the version that turns A, B and C on
    private static readonly FactorSet AB = FactorSet.Of(FactorId.A, FactorId.B);
    private static readonly ZoneRequirement Open = new(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None);

    private readonly Rig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task LoosenFromHomeWithL3_NotActiveAt59Min_ActiveAt61Min()
    {
        var change = Loosening(_rig.Provider.Active);
        var proof = await _rig.ProveAsync(change, FactorId.A, FactorId.B);

        var decision = Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(change, proof));

        Assert.Equal(TimeSpan.FromHours(1), decision.Wait);
        Assert.NotNull(decision.PendingId);
        await _rig.HalfwayAsync(TimeSpan.FromHours(1));
        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(0, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(2, _rig.Provider.Active.Version);
        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(3, _rig.Provider.Active.Version);
        Assert.Equal(RequirementKind.None, MemoryRead(_rig.Provider.Active).Kind);
    }

    [Fact]
    public async Task LoosenCancelled_IsNeverApplied()
    {
        var change = Loosening(_rig.Provider.Active);
        var id = Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(change, await _rig.ProveAsync(change, FactorId.A, FactorId.B))).PendingId!;
        var cancel = await _rig.ProveTextAsync(PendingChangeQueue.CancelTextPrefix + id, FactorId.A, FactorId.B);

        Assert.True(_rig.Queue.Cancel(id, cancel));
        _rig.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await _rig.Queue.TickAsync(CancellationToken.None));

        Assert.Equal(2, _rig.Provider.Active.Version);
    }

    [Fact]
    public async Task TightenFromOutside_IsActiveImmediately()
    {
        _rig.Context.Place = Place.Fuori;
        var change = Tightening(_rig.Provider.Active);

        var decision = _rig.Service.Request(change, await _rig.ProveAsync(change, FactorId.A, FactorId.C));

        Assert.IsType<ZoneDecision.Allowed>(decision);
        Assert.Equal(3, _rig.Provider.Active.Version);
        Assert.Equal(TrustLevel.L3, MemoryRead(_rig.Provider.Active).MinLevel);
    }

    [Fact]
    public async Task LoosenFromOutside_NotActiveAt23h59_ActiveAt24h01()
    {
        _rig.Context.Place = Place.Fuori;
        var change = Loosening(_rig.Provider.Active);
        var decision = Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(change, await _rig.ProveAsync(change, FactorId.A, FactorId.C)));

        Assert.Equal(TimeSpan.FromHours(24), decision.Wait);
        await _rig.HalfwayAsync(TimeSpan.FromHours(24));
        _rig.Clock.Advance(TimeSpan.FromHours(11) + TimeSpan.FromMinutes(59));
        Assert.Equal(0, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(2, _rig.Provider.Active.Version);
        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(3, _rig.Provider.Active.Version);
    }

    [Fact]
    public void TightenAtHome_BearerOnly_NeedsProof()
    {
        _rig.Context.IsEphemeral = true;

        var decision = _rig.Service.Request(Tightening(_rig.Provider.Active), null);

        Assert.IsType<ZoneDecision.NeedsProof>(decision);
        Assert.Equal(2, _rig.Provider.Active.Version);
    }

    [Fact]
    public void Classify_MixedAndIncomparableAndExtendedAndRemovedExemptionAndWeakCellAndEnforceToShadow_AreLoosening()
    {
        var baseRules = _rig.Provider.Active;
        var both = Edit(Tightening(baseRules).Proposed, ZoneIds.Jobs, Place.Casa, ZoneOperation.Read, Open);
        Assert.Equal(ChangeKind.Loosen, RuleDiff.Classify(baseRules, both)); // MixedChange_IsLoosening

        var onlyC = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [FactorSet.Of(FactorId.C)], false, false, DelayRule.None);
        Assert.Equal(ChangeKind.Loosen, RuleDiff.Classify(baseRules, Edit(baseRules, ZoneIds.Memory, Place.Casa, ZoneOperation.Read, onlyC))); // IncomparableCell_IsLoosening

        var longer = baseRules with { Durations = baseRules.Durations with { L3 = baseRules.Durations.L3 + TimeSpan.FromMinutes(1) } };
        Assert.Equal(ChangeKind.ExtendDuration, RuleDiff.Classify(baseRules, longer)); // LongerDuration_IsLoosening
        Assert.True(DelayPolicy.For(ChangeKind.ExtendDuration, Place.Fuori, TrustLevel.L2) > TimeSpan.Zero);

        Assert.Equal(ChangeKind.Loosen, RuleDiff.Classify(baseRules, Edit(baseRules, ZoneIds.Cards, Place.Casa, ZoneOperation.Pay, Open))); // RemovingFreeInsideMandate_IsLoosening

        var extra = baseRules with { Cells = [.. baseRules.Cells, new ZoneCell("extra", Place.Casa, ZoneOperation.Read, Open)] };
        Assert.Equal(ChangeKind.Loosen, RuleDiff.Classify(baseRules, extra)); // AddedWeakCell_IsLoosening

        var enforced = baseRules with { Enforcement = TrustEnforcement.Enforce };
        Assert.Equal(ChangeKind.Loosen, RuleDiff.Classify(enforced, baseRules)); // EnforceToShadow_IsLoosening
        Assert.Equal(ChangeKind.Tighten, RuleDiff.Classify(baseRules, enforced));
    }

    [Fact]
    public async Task ShadowToEnforce_WithSoftwareSigner_IsRefused()
    {
        using var soft = new Rig(presence: false);
        var change = new RuleChangeRequest(soft.Provider.Active with { Enforcement = TrustEnforcement.Enforce }, "enforce");

        var ex = Assert.Throws<TrustException>(() => soft.Service.Request(change, null));

        Assert.Equal("signer_without_user_presence", ex.Code);
        Assert.Equal(2, soft.Provider.Active.Version);
        Assert.False(File.Exists(soft.Paths.TrustEnforcedMarkerPath));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ShadowToEnforce_WithUserPresenceSigner_IsImmediateAndWritesMarker()
    {
        var change = new RuleChangeRequest(_rig.Provider.Active with { Enforcement = TrustEnforcement.Enforce }, "enforce");
        var markerAtAdvance = true;
        _rig.Anchor.OnAdvance = () => markerAtAdvance = File.Exists(_rig.Paths.TrustEnforcedMarkerPath);
        var epoch = _rig.Engine.SecurityEpoch;

        Assert.IsType<ZoneDecision.Allowed>(_rig.Service.Request(change, await _rig.ProveAsync(change, FactorId.A, FactorId.B)));

        Assert.False(markerAtAdvance);
        Assert.True(File.Exists(_rig.Paths.TrustEnforcedMarkerPath));
        Assert.Equal(3, _rig.Anchor.Current?.Seq);
        Assert.Equal(TrustEnforcement.Enforce, _rig.Provider.Active.Enforcement);
        Assert.Equal(epoch + 1, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public async Task ShadowToEnforce_WithoutAnchor_IsRefused()
    {
        _rig.Anchor.IsAvailable = false;
        var change = new RuleChangeRequest(_rig.Provider.Active with { Enforcement = TrustEnforcement.Enforce }, "enforce");

        var ex = Assert.Throws<TrustException>(() => _rig.Service.Request(change, null));

        Assert.Equal("rules_anchor_unavailable", ex.Code);
        Assert.False(File.Exists(_rig.Paths.TrustEnforcedMarkerPath));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AnchorAdvanceFails_VersionNotActivated()
    {
        var change = Tightening(_rig.Provider.Active);
        var proof = await _rig.ProveAsync(change, FactorId.A, FactorId.B);
        _rig.Anchor.FailNextAdvance = true;
        var epoch = _rig.Engine.SecurityEpoch;

        Assert.Throws<InvalidOperationException>(() => _rig.Service.Request(change, proof));

        Assert.Equal(2, _rig.Provider.Active.Version);
        Assert.Equal(2, _rig.Store.ListRuleVersionsNewestFirst(10).Count);
        Assert.Equal(epoch, _rig.Engine.SecurityEpoch);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action == "trust.rules.change" && r.Detail == "error=InvalidOperationException");
    }

    [Fact]
    public async Task LoosenProofReused_NotQueuedTwice()
    {
        var change = Loosening(_rig.Provider.Active);
        var proof = await _rig.ProveAsync(change, FactorId.A, FactorId.B);

        Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(change, proof));
        Assert.IsType<ZoneDecision.NeedsProof>(_rig.Service.Request(change, proof));

        Assert.Single(_rig.Queue.ListWaiting());
    }

    [Fact]
    public async Task TightenThatClosesCell_And_DurationBelowChallengeLifetime_AreRefused()
    {
        var onlyC = new ZoneRequirement(RequirementKind.Proof, TrustLevel.L2, [FactorSet.Of(FactorId.C)], false, false, DelayRule.None);
        var closing = Edit(_rig.Provider.Active, ZoneIds.Memory, Place.Casa, ZoneOperation.Read, onlyC) with { EnabledFactors = AB };
        var proof = await _rig.ProveAsync(new RuleChangeRequest(closing, "close"), FactorId.A, FactorId.B);
        Assert.Equal("rules_unopenable", Assert.Throws<TrustException>(() => _rig.Service.Request(new RuleChangeRequest(closing, "close"), proof)).Code);

        var short3 = _rig.Provider.Active with { Durations = _rig.Provider.Active.Durations with { L3 = TimeSpan.FromSeconds(30) } };
        Assert.Equal("rules_unopenable", Assert.Throws<TrustException>(() => _rig.Service.Request(new RuleChangeRequest(short3, "short"), proof)).Code);
        Assert.Equal(2, _rig.Provider.Active.Version);
        Assert.Single(_rig.Audit.ReadAll().Where(r => r.Action == "trust.rules.change" && r.Detail == "code=rules_unopenable").Take(1));
    }

    [Fact]
    public async Task FirstFactorActivation_InShadow_HasNoDelay_And_NeedsTheProofOfThatFactor()
    {
        using var rig = new Rig(presence: false, enableAll: false);
        var change = new RuleChangeRequest(rig.Provider.Active with { EnabledFactors = FactorSet.Of(FactorId.A) }, "turn A on");
        Assert.Equal("enrollment_proof_required", Assert.Throws<TrustException>(() => rig.Service.Request(change, null)).Code); // EnableFactor_WithoutProofOfThatFactor_IsRefused

        var unproven = rig.Engine.IssueEnrollmentChallenge(FactorId.A);
        Assert.Equal("enrollment_proof_required", Assert.Throws<TrustException>(() => rig.Service.Request(new RuleChangeRequest(change.Proposed, change.Summary, unproven.ChallengeId), null)).Code);

        var other = rig.Engine.IssueEnrollmentChallenge(FactorId.B);
        await rig.Engine.SubmitProofAsync(new FactorProof(FactorId.B, other.ChallengeId, new byte[] { 1 }), CancellationToken.None);
        var wrong = new RuleChangeRequest(change.Proposed, change.Summary, other.ChallengeId);
        Assert.Equal("enrollment_proof_required", Assert.Throws<TrustException>(() => rig.Service.Request(wrong, null)).Code);

        var enrollment = rig.Engine.IssueEnrollmentChallenge(FactorId.A);
        await rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, enrollment.ChallengeId, new byte[] { 1 }), CancellationToken.None);
        var good = new RuleChangeRequest(change.Proposed, change.Summary, enrollment.ChallengeId);
        Assert.IsType<ZoneDecision.Allowed>(rig.Service.Request(good, null));

        Assert.True(rig.Provider.Active.EnabledFactors.Has(FactorId.A));
        Assert.Contains(rig.Alerts.Alerts, a => a.Code == "trust.rules.factor_enabled");
        Assert.False(rig.Engine.TryConsumeEnrollment(enrollment.ChallengeId, FactorId.A)); // the enrollment proof was consumed by the change
    }

    [Fact]
    public async Task BaseChangedWhileWaiting_PendingFails()
    {
        var loose = Loosening(_rig.Provider.Active);
        Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(loose, await _rig.ProveAsync(loose, FactorId.A, FactorId.B)));
        await _rig.HalfwayAsync(TimeSpan.FromHours(1));
        var tight = Tightening(_rig.Provider.Active) with { Summary = "tighten jobs" };
        var tighter = new RuleChangeRequest(Edit(tight.Proposed, ZoneIds.Jobs, Place.Casa, ZoneOperation.Read, ZoneRuleSet.Strongest(Place.Casa)), "tighten jobs");
        Assert.IsType<ZoneDecision.Allowed>(_rig.Service.Request(tighter, await _rig.ProveAsync(tighter, FactorId.A, FactorId.B)));

        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(0, await _rig.Queue.TickAsync(CancellationToken.None));

        Assert.NotEqual(RequirementKind.None, MemoryRead(_rig.Provider.Active).Kind);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action == "trust.pending.handler_failed");
    }

    [Fact]
    public async Task ActivatedVersion_IncrementsSecurityEpoch_AlsoFromTheDelayedHandler()
    {
        var change = Loosening(_rig.Provider.Active);
        Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(change, await _rig.ProveAsync(change, FactorId.A, FactorId.B)));
        var epoch = _rig.Engine.SecurityEpoch;

        await _rig.HalfwayAsync(TimeSpan.FromHours(1));
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        await _rig.Queue.TickAsync(CancellationToken.None);

        Assert.Equal(epoch + 1, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public async Task RevokeA_WithBC_ThenAProofsAreRejected_And_EpochIncrements()
    {
        var session = await _rig.ProveAllAsync(FactorId.A, FactorId.B); // a session that holds A
        Assert.NotEqual(TrustLevel.L0, _rig.Engine.Current().Level);
        var epoch = _rig.Engine.SecurityEpoch;
        var proof = await _rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B, FactorId.C);

        Assert.True(_rig.Service.RevokeFactor(FactorId.A, proof));

        Assert.NotNull(_rig.Store.GetFactorState(FactorId.A).RevokedAt);
        Assert.False(_rig.Provider.Active.EnabledFactors.Has(FactorId.A));
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.True(_rig.Engine.SecurityEpoch > epoch);
        var callsBefore = _rig.A.Calls;
        var next = await _rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, _rig.Engine.IssueChallenge(TrustEngineRig.Text).ChallengeId, new byte[] { 1 }), CancellationToken.None);
        Assert.Equal(FactorOutcome.Disabled, next.Results.Single().Outcome);
        Assert.Equal(callsBefore, _rig.A.Calls);
        Assert.NotNull(session);
    }

    [Fact]
    public async Task RevokeA_WithOnlyB_Or_WrongText_Or_Reused_IsRefused()
    {
        var onlyB = await _rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B);
        Assert.False(_rig.Service.RevokeFactor(FactorId.A, onlyB));
        var wrongText = await _rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.B), FactorId.B, FactorId.C);
        Assert.False(_rig.Service.RevokeFactor(FactorId.A, wrongText));
        var good = await _rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B, FactorId.C);
        Assert.True(_rig.Service.RevokeFactor(FactorId.A, good));
        Assert.False(_rig.Service.RevokeFactor(FactorId.A, good));
        Assert.Null(_rig.Store.GetFactorState(FactorId.B).RevokedAt);
    }

    [Fact]
    public async Task ReloadFailedAfterActivation_RaisesRedAlarm()
    {
        // Software signer only: no anchor, so a rejected newest version leaves the previous signed one active.
        using var rig = new Rig(presence: false);
        rig.Soft.FailVerifyFromSignCount = SignedAtSetup;
        var change = Tightening(rig.Provider.Active);

        rig.Service.Request(change, await rig.ProveAsync(change, FactorId.A, FactorId.B));

        Assert.Equal((RedAlarmReason.RulesSignatureInvalid, "newest_invalid"), Assert.Single(rig.Alarm.Raised));
        Assert.Equal(2, rig.Provider.Active.Version);
    }

    [Fact]
    public async Task DelayedApply_ReloadFailed_RaisesRedAlarm()
    {
        using var rig = new Rig(presence: false);
        var original = MemoryRead(rig.Provider.Active);
        var tight = Tightening(rig.Provider.Active);
        Assert.IsType<ZoneDecision.Allowed>(rig.Service.Request(tight, await rig.ProveAsync(tight, FactorId.A, FactorId.B)));
        var loose = new RuleChangeRequest(Edit(rig.Provider.Active, ZoneIds.Memory, Place.Casa, ZoneOperation.Read, original), "back to the starting rule");
        Assert.IsType<ZoneDecision.Delayed>(rig.Service.Request(loose, await rig.ProveAsync(loose, FactorId.A, FactorId.B)));
        rig.Soft.FailVerifyFromSignCount = SignedAtSetup + 1;

        await rig.HalfwayAsync(TimeSpan.FromHours(1));
        rig.Clock.Advance(TimeSpan.FromMinutes(31));
        await rig.Queue.TickAsync(CancellationToken.None);

        Assert.Equal((RedAlarmReason.RulesSignatureInvalid, "newest_invalid"), Assert.Single(rig.Alarm.Raised));
        Assert.Equal(3, rig.Provider.Active.Version);
    }

    [Fact]
    public async Task RevokeFactor_ReloadFailed_RaisesRedAlarm()
    {
        using var rig = new Rig(presence: false);
        rig.Soft.FailVerifyFromSignCount = SignedAtSetup;
        var proof = await rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B, FactorId.C);

        Assert.True(rig.Service.RevokeFactor(FactorId.A, proof));

        Assert.Equal(RedAlarmReason.RulesSignatureInvalid, Assert.Single(rig.Alarm.Raised).Reason);
        Assert.NotNull(rig.Store.GetFactorState(FactorId.A).RevokedAt);
    }

    [Fact]
    public async Task RevokeA_ThenEnrollmentOfA_IsRefused_VerifierNotCalled()
    {
        using var rig = new Rig(presence: false);
        Assert.True(rig.Service.RevokeFactor(FactorId.A, await rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B, FactorId.C)));
        var calls = rig.A.Calls;

        var enrollment = rig.Engine.IssueEnrollmentChallenge(FactorId.A);
        var result = await rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, enrollment.ChallengeId, new byte[] { 1 }), CancellationToken.None);
        var back = new RuleChangeRequest(rig.Provider.Active with { EnabledFactors = rig.Provider.Active.EnabledFactors.With(FactorId.A) }, "turn A on", enrollment.ChallengeId);
        var decision = rig.Service.Request(back, null);

        Assert.Equal(FactorOutcome.Disabled, result.Results.Single().Outcome);
        Assert.Equal(calls, rig.A.Calls);
        Assert.False(rig.Engine.TryConsumeEnrollment(enrollment.ChallengeId, FactorId.A));
        Assert.IsNotType<ZoneDecision.Allowed>(decision);
        Assert.False(rig.Provider.Active.EnabledFactors.Has(FactorId.A));
    }

    [Fact]
    public async Task RevokeA_AnchorAdvanceFails_ThenAProofsAreDisabled()
    {
        var proof = await _rig.ProveTextAsync(RuleChangeService.RevokeTextFor(FactorId.A), FactorId.B, FactorId.C);
        _rig.Anchor.FailNextAdvance = true;

        Assert.Throws<InvalidOperationException>(() => _rig.Service.RevokeFactor(FactorId.A, proof));

        Assert.True(_rig.Provider.Active.EnabledFactors.Has(FactorId.A)); // the version never changed: only RevokedAt keeps A out
        var calls = _rig.A.Calls;
        var next = await _rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, _rig.Engine.IssueChallenge(TrustEngineRig.Text).ChallengeId, new byte[] { 1 }), CancellationToken.None);
        Assert.Equal(FactorOutcome.Disabled, next.Results.Single().Outcome);
        Assert.Equal(calls, _rig.A.Calls);
        Assert.False(next.Session.Factors.Has(FactorId.A)); // the session keeps B and C from the revoke proof, never A
    }

    [Fact]
    public async Task ProvenTextAndQueueLabel_NameTheKind_WhateverTheSummary()
    {
        var loosening = Loosening(_rig.Provider.Active) with { Summary = "tighten memory" };
        var tightening = Tightening(_rig.Provider.Active) with { Summary = "tighten memory" };

        var looseText = _rig.Service.TransactionTextFor(loosening);
        var decision = Assert.IsType<ZoneDecision.Delayed>(_rig.Service.Request(loosening, await _rig.ProveAsync(loosening, FactorId.A, FactorId.B)));

        Assert.NotEqual(looseText.Replace("[" + RuleSigning.Sha256Hex(loosening.Proposed.ToCanonicalJson()) + "]", string.Empty, StringComparison.Ordinal),
            _rig.Service.TransactionTextFor(tightening).Replace("[" + RuleSigning.Sha256Hex(tightening.Proposed.ToCanonicalJson()) + "]", string.Empty, StringComparison.Ordinal));
        Assert.Contains("ALLENTAMENTO", looseText, StringComparison.Ordinal);
        Assert.Contains("STRINGIMENTO", _rig.Service.TransactionTextFor(tightening), StringComparison.Ordinal);
        var label = Assert.Single(_rig.Queue.ListWaiting(), p => p.Id == decision.PendingId).Summary;
        Assert.Contains("ALLENTAMENTO", label, StringComparison.Ordinal);
        Assert.DoesNotContain("STRINGIMENTO", label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActivateAuditFailsAfterAppend_StillReloadsAndBumpsEpoch()
    {
        var change = Tightening(_rig.Provider.Active);
        var proof = await _rig.ProveAsync(change, FactorId.A, FactorId.B);
        var epoch = _rig.Engine.SecurityEpoch;
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath); // the 'saved' audit line is the first write after the row is appended

        Assert.ThrowsAny<Exception>(() => _rig.Service.Request(change, proof));

        Assert.Equal(3, _rig.Store.ListRuleVersionsNewestFirst(10).Count);
        Assert.Equal(epoch + 1, _rig.Engine.SecurityEpoch);
        Assert.NotEmpty(_rig.Alarm.Raised); // the reload ran, could not verify the chain without its audit, and raised
    }

    [Fact]
    public async Task DelayedHandler_SameSeqDifferentBaseHash_Fails_WhileTheRightHashApplies()
    {
        var active = _rig.Provider.Active;
        var body = Loosening(active).Proposed.ToCanonicalJson();
        string Payload(string baseSha) => "{\"BaseSeq\":" + active.Version + ",\"BaseSha256\":\"" + baseSha + "\",\"ProofRef\":null,\"BodySha256\":\"" + RuleSigning.Sha256Hex(body) + "\",\"Body\":" + body + "}";
        _rig.Queue.Enqueue(new PendingRequest(RuleChangeService.ApplyKind, "forged base", Payload(new string('a', 64))), TimeSpan.FromHours(1));
        await _rig.HalfwayAsync(TimeSpan.FromHours(1));
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(0, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(active.Version, _rig.Provider.Active.Version);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action == "trust.pending.handler_failed");

        // Control: the same payload shape with the real base hash applies, so the refusal above came from the hash alone.
        _rig.Queue.Enqueue(new PendingRequest(RuleChangeService.ApplyKind, "right base", Payload(_rig.Store.ListRuleVersionsNewestFirst(1)[0].BodySha256)), TimeSpan.FromHours(1));
        await _rig.HalfwayAsync(TimeSpan.FromHours(1));
        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(1, await _rig.Queue.TickAsync(CancellationToken.None));
        Assert.Equal(active.Version + 1, _rig.Provider.Active.Version);
    }

    [Fact]
    public void Request_HostileSummaryAndNullArguments_FailClosed()
    {
        var active = _rig.Provider.Active;
        Assert.Throws<ArgumentNullException>(() => _rig.Service.Request(null!, null));
        Assert.Equal("invalid_summary", Assert.Throws<TrustException>(() => _rig.Service.TransactionTextFor(new RuleChangeRequest(active, " \t "))).Code);
        var longText = _rig.Service.TransactionTextFor(new RuleChangeRequest(active, new string('x', 100_000) + "‮"));
        Assert.True(longText.EnumerateRunes().Count() <= TrustDefaults.MaxTransactionText);
        Assert.Throws<ArgumentOutOfRangeException>(() => _rig.Service.RevokeFactor((FactorId)99, null!));
    }

    private static ZoneRequirement MemoryRead(ZoneRuleSet rules) => rules.RequirementFor(ZoneIds.Memory, Place.Casa, ZoneOperation.Read);

    private static ZoneRuleSet Edit(ZoneRuleSet rules, string zone, Place place, ZoneOperation op, ZoneRequirement req) =>
        rules with { Cells = [.. rules.Cells.Select(c => c.Zone == zone && c.Place == place && c.Op == op ? c with { Requirement = req } : c)] };

    private static RuleChangeRequest Loosening(ZoneRuleSet active) => new(Edit(active, ZoneIds.Memory, Place.Casa, ZoneOperation.Read, Open), "open memory");

    private static RuleChangeRequest Tightening(ZoneRuleSet active) =>
        new(Edit(active, ZoneIds.Memory, Place.Casa, ZoneOperation.Read, new ZoneRequirement(RequirementKind.Proof, TrustLevel.L3, [AB], false, false, DelayRule.None)), "tighten memory");

    private sealed class Rig : IDisposable
    {
        public Rig(bool presence = true, bool enableAll = true)
        {
            Root = TrustTestPaths.NewRoot();
            Paths = new AssistantDataPaths(Root);
            Store = new TrustStore(Paths, Clock);
            Audit = new AuditLedger(Paths);
            IRuleSetSigner[] signers = presence ? [Soft, Presence] : [Soft];
            Provider = new ZoneRuleSetProvider(Store, signers, Anchor, Alerts, Audit, Paths, Clock);
            Engine = new TrustEngine(new FactorRegistry([A, B, C]), Store, Provider, Context, Alerts, Audit, Clock);
            Queue = new PendingChangeQueue(Store, Engine, Alerts, Audit, Clock);
            Service = new RuleChangeService(Provider, signers, Anchor, Store, Engine, Queue, Alarm, Alerts, Audit, Paths, Clock);
            Provider.Reload();
            if (enableAll)
            {
                Provider.Save(Provider.Active with { EnabledFactors = FactorSet.Of(FactorId.A, FactorId.B, FactorId.C) }, null);
                Provider.Reload();
            }
        }

        public string Root { get; }

        public MutableClock Clock { get; } = new();

        public AssistantDataPaths Paths { get; }

        public TrustStore Store { get; }

        public AuditLedger Audit { get; }

        public RecordingAlertSink Alerts { get; } = new();

        public FakeRuleVersionAnchor Anchor { get; } = new();

        public FakeRuleSetSigner Soft { get; } = new(SignerAssurance.Software, "sw-key");

        public FakeRuleSetSigner Presence { get; } = new(SignerAssurance.UserPresence, "up-key");

        public FakeRedAlarm Alarm { get; } = new();

        public FakeTrustRequestContext Context { get; } = new();

        public FakeFactorVerifier A { get; } = new(FactorId.A);

        public FakeFactorVerifier B { get; } = new(FactorId.B);

        public FakeFactorVerifier C { get; } = new(FactorId.C);

        public ZoneRuleSetProvider Provider { get; }

        public TrustEngine Engine { get; }

        public PendingChangeQueue Queue { get; }

        public RuleChangeService Service { get; }

        public void Dispose() => TestDirectories.DeleteRecursive(Root);

        /// <summary>Ticks at the halfway instant of a change that waits <paramref name="wait"/>: a first tick far past halfway would reschedule it (Task 6), so tests walk through it.</summary>
        public async Task HalfwayAsync(TimeSpan wait)
        {
            Clock.Advance(wait / 2);
            await Queue.TickAsync(CancellationToken.None);
        }

        public Task<OperationProof> ProveAsync(RuleChangeRequest change, params FactorId[] factors) => ProveTextAsync(Service.TransactionTextFor(change), factors);

        public async Task<ProofResult> ProveAllAsync(params FactorId[] factors)
        {
            var challenge = Engine.IssueChallenge(TrustEngineRig.Text);
            ProofResult? last = null;
            foreach (var factor in factors)
            {
                last = await Engine.SubmitProofAsync(new FactorProof(factor, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);
            }

            return last!;
        }

        public async Task<OperationProof> ProveTextAsync(string text, params FactorId[] factors)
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
