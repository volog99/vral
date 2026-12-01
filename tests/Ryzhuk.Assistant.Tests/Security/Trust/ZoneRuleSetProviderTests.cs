using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class ZoneRuleSetProviderTests : IDisposable
{
    private readonly Rig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task Save_blocking_waits_are_safe_today_the_signer_completes_inline_and_the_missing_anchor_throws_synchronously()
    {
        // ZoneRuleSetProvider.Save waits on these two calls inside lock (_gate): that never blocks only while both finish before returning.
        var signer = new Ed25519RuleSetSigner(_rig.Paths);
        var pending = signer.SignAsync(RuleSigning.Digest(1, string.Empty, RuleSigning.Sha256Hex("body")), CancellationToken.None);
        Assert.True(pending.IsCompletedSuccessfully, "the software signer must hand back an already completed ValueTask");
        Assert.Equal(64, (await pending).Length);

        var anchor = new NoRuleVersionAnchor();
        ValueTask returned = default;
        var ex = Assert.Throws<TrustException>(() => returned = anchor.AdvanceAsync(new RuleAnchor(1, "hash"), CancellationToken.None));
        Assert.Equal("rules_anchor_unavailable", ex.Code);
        Assert.Equal(default, returned);
    }

    [Fact]
    public void EmptyStore_WritesSignedGenesisInShadow()
    {
        // The production signer (real Ed25519 key file), not a fake.
        var signer = new Ed25519RuleSetSigner(_rig.Paths);
        var provider = _rig.Provider(signer);

        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.Genesis, result.Status);
        Assert.False(result.IsFailed);
        Assert.Equal(TrustEnforcement.Shadow, provider.Active.Enforcement);
        var row = Assert.Single(_rig.Store.ListRuleVersionsNewestFirst(10));
        Assert.Equal(signer.KeyId, row.KeyId);
        Assert.Equal(1, row.Seq);
        Assert.True(signer.Verify(RuleSigning.Digest(row.Seq, row.PrevBodySha256, row.BodySha256), Convert.FromBase64String(row.Signature)));
        Assert.False(signer.Verify(RuleSigning.Digest(2, row.PrevBodySha256, row.BodySha256), Convert.FromBase64String(row.Signature)));
        Assert.Equal(signer.KeyId, new Ed25519RuleSetSigner(_rig.Paths).KeyId);
    }

    [Fact]
    public void Genesis_WritesAuditAndAlert()
    {
        var provider = _rig.Provider();
        provider.Reload();

        var audit = _rig.Audit.ReadAll().Where(r => r.Action.StartsWith("trust.rules.", StringComparison.Ordinal)).ToList();
        Assert.Contains(audit, r => r.Action == "trust.rules.genesis");
        var saved = Assert.Single(audit, r => r.Action == "trust.rules.saved");
        Assert.Contains("seq=1", saved.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("cells", string.Join('|', audit.Select(r => r.Detail)), StringComparison.Ordinal);
        Assert.Contains(_rig.Alerts.Alerts, a => a.Code == "trust.rules.genesis");
    }

    [Fact]
    public void ByteAlteredInNewestVersion_LoadsPreviousSignedAndWarns()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, 'chat', 'chaT') WHERE seq = 2");

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal(RuleLoadStatus.FellBackToOlderVersion, result.Status);
        Assert.Equal("newest_invalid", result.FailureReason);
        Assert.Contains(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.RulesTampered);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action == "trust.rules.tampered");
    }

    [Fact]
    public void WrongKeySignature_IsIgnored()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, new FakeRuleSetSigner(SignerAssurance.Software, _rig.Soft.KeyId, "other-secret"));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void TamperAlert_IsNotRepeatedOnSecondReload_AndRepeatsAfterAFailedAlert()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, 'chat', 'chaT') WHERE seq = 2");
        var failing = new ThrowingOnceAlertSink();
        var provider = new ZoneRuleSetProvider(_rig.Store, [_rig.Soft], _rig.Anchor, failing, _rig.Audit, _rig.Paths, _rig.Clock);

        Assert.True(provider.Reload().IsFailed);
        Assert.True(provider.Reload().IsFailed);
        Assert.True(provider.Reload().IsFailed);

        // The first alert threw, so its marker was never set and the second reload alerted again; the third stays quiet.
        Assert.Equal(2, failing.Attempts);
    }

    [Fact]
    public void DeletedDatabase_WithEnforcedMarker_StaysEnforced()
    {
        _rig.Seed();
        _rig.WriteMarker();
        File.Delete(_rig.Paths.TrustDatabasePath);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("marker_without_rules", result.FailureReason);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void EmptyDatabase_WithEnforcedMarker_StaysEnforced()
    {
        _rig.WriteMarker();

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Equal("marker_without_rules", result.FailureReason);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void AllVersionsInvalid_UsesDefaultsAndFails()
    {
        _rig.Seed();
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, 'chat', 'chaT')");

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("no_valid_version", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void CorruptDatabase_IsStoreUnavailable()
    {
        Directory.CreateDirectory(_rig.Paths.TrustDirectory);
        File.WriteAllText(_rig.Paths.TrustDatabasePath, "this is not a database, it is long enough to be read as a bad header ........................");

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.StoreUnavailable, result.Status);
        Assert.False(result.IsFailed);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void Genesis_WithPriorRulesAudit_IsTamper()
    {
        _rig.Audit.Write("trust", "trust.rules.saved", "ok", detail: "seq=1;sha256=" + new string('a', 64));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.True(result.IsFailed);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void Genesis_WithPriorTamperedAuditOnly_IsTamper()
    {
        _rig.Audit.Write("trust", "trust.rules.tampered", "deny", detail: "code=newest_invalid;seq=2");

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal("rollback_audit", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void Genesis_WithAnchorAtDefaultVersionOne_CompletesTheInterruptedGenesis()
    {
        // A crash after the anchor advanced and before the row was appended: the anchor is the starting table at seq 1, nothing else exists.
        _rig.Anchor.Current = new RuleAnchor(1, RuleSigning.Sha256Hex(ZoneRuleSet.Default.ToCanonicalJson()));

        var provider = _rig.Provider(_rig.Presence);
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.Genesis, result.Status);
        Assert.False(result.IsFailed);
        Assert.Equal(1, Assert.Single(_rig.Store.ListRuleVersionsNewestFirst(10)).Seq);
    }

    [Fact]
    public void Genesis_WithAnchorAtAnotherBody_IsStillTamper()
    {
        _rig.Anchor.Current = new RuleAnchor(1, new string('b', 64));

        var result = _rig.Provider(_rig.Presence).Reload();

        Assert.Equal("genesis_after_anchor", result.FailureReason);
    }

    [Fact]
    public void SoftwareSignedWeakerThanDefault_IsRejectedOnLoad()
    {
        _rig.Seed();
        var open = new ZoneRequirement(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None);
        var weaker = ZoneRuleSet.Default with
        {
            Cells = [.. ZoneRuleSet.Default.Cells.Select(c => c.Zone == ZoneIds.Memory && c.Place == Place.Casa && c.Op == ZoneOperation.Read ? c with { Requirement = open } : c)],
        };
        _rig.Append(weaker, _rig.Soft);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void SoftwareSignedEnforceVersion_IsRejectedOnLoad()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default with { Enforcement = TrustEnforcement.Enforce }, _rig.Soft);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal(TrustEnforcement.Shadow, provider.Active.Enforcement);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void SoftwareSignedShadowAfterEnforce_IsTamper()
    {
        var provider0 = _rig.Provider(_rig.Presence, _rig.Soft);
        provider0.Reload();
        _rig.Append(ZoneRuleSet.Default with { Enforcement = TrustEnforcement.Enforce }, _rig.Presence);
        _rig.WriteMarker();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);

        var provider = _rig.Provider(_rig.Presence, _rig.Soft);
        var result = provider.Reload();

        Assert.Equal(2, provider.Active.Version);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Equal(RuleLoadStatus.FellBackToOlderVersion, result.Status);
        Assert.True(result.IsFailed);
    }

    [Fact]
    public void NewestVersionDeleted_WithAnchor_IsTamper()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Anchor.Current = new RuleAnchor(5, new string('b', 64));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Equal("rollback_anchor", result.FailureReason);
    }

    [Fact]
    public void AnchorHashDiffers_IsTamper()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Anchor.Current = new RuleAnchor(2, new string('b', 64));

        var result = _rig.Provider().Reload();

        Assert.Equal("rollback_anchor", result.FailureReason);
    }

    [Fact]
    public void NewestVersionDeleted_AuditShowsHigherSeq_IsTamper()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Audit.Write("trust", "trust.rules.saved", "ok", detail: "seq=3;sha256=" + new string('c', 64));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("rollback_audit", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void TrustDirAndAuditDeleted_WithAnchor_IsTamperNotGenesis()
    {
        _rig.Anchor.Current = new RuleAnchor(2, new string('d', 64));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal("genesis_after_anchor", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
        Assert.DoesNotContain(_rig.Audit.ReadAll(), r => r.Action == "trust.rules.genesis");
    }

    [Fact]
    public void ChainBreak_PrevHashMismatch_IsTamper()
    {
        _rig.Seed();
        _rig.Forge(2, new string('e', 64), ZoneRuleSet.Default, _rig.Soft);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void ChainGap_IsTamper()
    {
        _rig.Seed();
        var genesis = _rig.Store.ListRuleVersionsNewestFirst(1)[0];
        _rig.Forge(3, genesis.BodySha256, ZoneRuleSet.Default, _rig.Soft);

        var result = _rig.Provider().Reload();

        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void VersionsWithoutGenesisAudit_IsTamper()
    {
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.True(result.IsFailed);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void Genesis_WithUserPresenceSigner_IsSignedUserPresenceAndAnchored()
    {
        var provider = _rig.Provider(_rig.Soft, _rig.Presence);

        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.Genesis, result.Status);
        Assert.Equal(_rig.Presence.KeyId, _rig.Store.ListRuleVersionsNewestFirst(1)[0].KeyId);
        Assert.Equal(1, _rig.Anchor.Current?.Seq);
        Assert.Equal(_rig.Store.ListRuleVersionsNewestFirst(1)[0].BodySha256, _rig.Anchor.Current?.BodySha256);
    }

    [Fact]
    public void Genesis_AnchorAdvanceFails_NothingIsActivated()
    {
        _rig.Anchor.FailNextAdvance = true;

        var provider = _rig.Provider(_rig.Presence);
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.StoreUnavailable, result.Status);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void BodyAlteredToAParseableValue_IsRejectedByItsHash()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, '\"l1\":28800', '\"l1\":28801') WHERE seq = 2");

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void ValidVersionOlderThanTheAnchor_IsTamper()
    {
        _rig.Provider(_rig.Presence).Reload();
        _rig.Append(ZoneRuleSet.Default, _rig.Presence);
        _rig.Append(ZoneRuleSet.Default, _rig.Presence);
        var third = _rig.Store.ListRuleVersionsNewestFirst(1)[0];
        _rig.Anchor.Current = new RuleAnchor(third.Seq, third.BodySha256);
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, '\"l1\":28800', '\"l1\":28801') WHERE seq = 3");

        var provider = _rig.Provider(_rig.Presence);
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("rollback_anchor", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void SoftwareVersionAfterUserPresenceVersion_WithoutMarkerOrAnchor_IsTamper()
    {
        _rig.Provider(_rig.Presence, _rig.Soft).Reload();
        _rig.Anchor.Current = null;
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);

        var provider = _rig.Provider(_rig.Presence, _rig.Soft);
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void RowWithUnregisteredKeyId_IsIgnored()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, new FakeRuleSetSigner(SignerAssurance.UserPresence, "unknown-key"));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void ZoneRuleSetProvider_HasNoAlarmDependency()
    {
        var banned = new[] { typeof(IRedAlarm), typeof(IDuressSignal), typeof(TrustAlarms), typeof(ITrustEngine), typeof(TrustEngine) };
        foreach (var ctor in typeof(ZoneRuleSetProvider).GetConstructors())
        {
            foreach (var parameter in ctor.GetParameters())
            {
                Assert.DoesNotContain(banned, b => b.IsAssignableFrom(parameter.ParameterType) || parameter.ParameterType.IsAssignableFrom(b) && parameter.ParameterType != typeof(object));
            }
        }
    }

    [Fact]
    public void BeforeFirstReload_IsStoreUnavailable()
    {
        var provider = _rig.Provider();

        Assert.Equal(RuleLoadStatus.StoreUnavailable, provider.Status);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public async Task Startup_FailedLoad_RaisesRulesSignatureInvalidOnce()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Sql("UPDATE rule_versions SET body_json = replace(body_json, 'chat', 'chaT') WHERE seq = 2");
        var alarm = new FakeRedAlarm();

        await new TrustRulesStartup(_rig.Provider(), alarm).StartAsync(CancellationToken.None);

        var raised = Assert.Single(alarm.Raised);
        Assert.Equal((RedAlarmReason.RulesSignatureInvalid, "newest_invalid"), raised);
    }

    [Fact]
    public async Task Startup_GoodLoad_RaisesNothing()
    {
        _rig.Seed();
        var alarm = new FakeRedAlarm();

        await new TrustRulesStartup(_rig.Provider(), alarm).StartAsync(CancellationToken.None);

        Assert.Empty(alarm.Raised);
    }

    private static ZoneRuleSet LongerDurations(TimeSpan span) => ZoneRuleSet.Default with { Durations = new TrustDurations(span, TrustDurations.Default.L2, TrustDurations.Default.L1) };

    [Fact]
    public void SoftwareSignedLongerDuration_IsRejectedOnLoad()
    {
        _rig.Seed();
        var thirtyDays = TimeSpan.FromDays(30);
        _rig.Append(ZoneRuleSet.Default with { Durations = new TrustDurations(thirtyDays, thirtyDays, thirtyDays) }, _rig.Soft);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(1, provider.Active.Version);
        Assert.Equal(TrustDurations.Default, provider.Active.Durations);
        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(1)]
    public void SoftwareSignedLongerDuration_EachLevel_IsRejectedOnLoad(int level)
    {
        _rig.Seed();
        var d = TrustDurations.Default;
        var longer = new TrustDurations(level == 3 ? d.L3 + TimeSpan.FromSeconds(1) : d.L3, level == 2 ? d.L2 + TimeSpan.FromSeconds(1) : d.L2, level == 1 ? d.L1 + TimeSpan.FromSeconds(1) : d.L1);
        _rig.Append(ZoneRuleSet.Default with { Durations = longer }, _rig.Soft);

        var result = _rig.Provider().Reload();

        Assert.Equal("newest_invalid", result.FailureReason);
    }

    [Fact]
    public void SoftwareSignedShorterDuration_IsAccepted()
    {
        _rig.Seed();
        _rig.Append(LongerDurations(TrustDurations.Default.L3 - TimeSpan.FromSeconds(1)), _rig.Soft);

        var provider = _rig.Provider();

        Assert.Equal(RuleLoadStatus.Ok, provider.Reload().Status);
        Assert.Equal(2, provider.Active.Version);
    }

    [Fact]
    public void Save_SoftwareSignerWithLongerDuration_IsRefused()
    {
        var provider = _rig.Provider();
        provider.Reload();

        var ex = Assert.Throws<TrustException>(() => provider.Save(LongerDurations(TimeSpan.FromDays(30)), null));

        Assert.Equal("signer_without_user_presence", ex.Message);
        Assert.Single(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void FaultOnFirstReload_ThenRecovered_WritesGenesis()
    {
        _rig.Anchor.FailNextAdvance = true;
        var provider = _rig.Provider(_rig.Presence);

        Assert.Equal(RuleLoadStatus.StoreUnavailable, provider.Reload().Status);
        var second = provider.Reload();
        var restarted = _rig.Provider(_rig.Presence).Reload();

        Assert.Equal(RuleLoadStatus.Genesis, second.Status);
        Assert.False(second.IsFailed);
        Assert.Equal(RuleLoadStatus.Ok, restarted.Status);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action.StartsWith("trust.rules_store.", StringComparison.Ordinal));
        Assert.DoesNotContain(_rig.Audit.ReadAll(), r => r.Action == "trust.rules.tampered");
    }

    [Fact]
    public void CorruptDatabaseDeleted_AfterFault_WritesGenesis()
    {
        Directory.CreateDirectory(_rig.Paths.TrustDirectory);
        File.WriteAllText(_rig.Paths.TrustDatabasePath, "this is not a database, it is long enough to be read as a bad header ........................");
        Assert.Equal(RuleLoadStatus.StoreUnavailable, _rig.Provider().Reload().Status);
        File.Delete(_rig.Paths.TrustDatabasePath);

        var result = _rig.Provider().Reload();

        Assert.Equal(RuleLoadStatus.Genesis, result.Status);
    }

    [Fact]
    public void ProcessDiesBetweenGenesisAuditAndAppend_NextLoadRecovers()
    {
        // The state a crash leaves: the genesis intent record is in the audit, no row was appended, no saved record exists.
        _rig.Audit.Write("trust", "trust.rules.genesis", "ok", detail: "seq=1;sha256=" + new string('a', 64));

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.Genesis, result.Status);
        Assert.Single(_rig.Store.ListRuleVersionsNewestFirst(10));
        Assert.Equal(RuleLoadStatus.Ok, _rig.Provider().Reload().Status);
    }

    [Fact]
    public void Genesis_WritesTheAuditRecordBeforeTheRow()
    {
        var order = new List<string>();
        var provider = _rig.Provider(_rig.Presence);
        _rig.Anchor.OnAdvance = () => order.Add("anchor:audit=" + _rig.Audit.ReadAll().Any(r => r.Action == "trust.rules.genesis") + ":rows=" + _rig.Store.ListRuleVersionsNewestFirst(10).Count);

        provider.Reload();

        Assert.Equal(["anchor:audit=True:rows=0"], order);
    }

    [Fact]
    public void MarkerOnly_SoftwareOnlyChain_IsNoValidVersion()
    {
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.WriteMarker();

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("no_valid_version", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void AnchorMatchedByForgedRow_SoftwareRewrite_IsTamper()
    {
        // Rows 1..3 all signed with the software key; row 2 keeps the hash the anchor holds, so the anchor lookup passes and row 3 is a valid Default.
        _rig.Seed();
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        var second = _rig.Store.ListRuleVersionsNewestFirst(1)[0];
        _rig.Append(ZoneRuleSet.Default, _rig.Soft);
        _rig.Anchor.Current = new RuleAnchor(second.Seq, second.BodySha256);

        var provider = _rig.Provider();
        var result = provider.Reload();

        Assert.Equal(RuleLoadStatus.FellBackToDefaults, result.Status);
        Assert.Equal("no_valid_version", result.FailureReason);
        Assert.Equal(TrustEnforcement.Enforce, provider.Active.Enforcement);
    }

    [Fact]
    public void Save_AnchorAlreadyHoldsThisVersion_IsRetriedWithoutError()
    {
        // The state a failed append leaves: the anchor advanced to (1, hash), the row was never stored.
        var hash = RuleSigning.Sha256Hex((ZoneRuleSet.Default with { Version = 1 }).ToCanonicalJson());
        _rig.Anchor.Current = new RuleAnchor(1, hash);
        var provider = _rig.Provider(_rig.Presence);

        var saved = provider.Save(ZoneRuleSet.Default, null);

        Assert.Equal(1, saved.Seq);
        Assert.Equal(hash, saved.BodySha256);
        Assert.Equal(new RuleAnchor(1, hash), _rig.Anchor.Current);
        Assert.Single(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void Save_AnchorHoldsADifferentVersionAtTheSameSeq_StaysNotMonotonic()
    {
        _rig.Anchor.Current = new RuleAnchor(1, new string('f', 64));
        var provider = _rig.Provider(_rig.Presence);

        var ex = Assert.Throws<TrustException>(() => provider.Save(ZoneRuleSet.Default, null));

        Assert.Equal("anchor_not_monotonic", ex.Message);
        Assert.Empty(_rig.Store.ListRuleVersionsNewestFirst(10));
    }

    [Fact]
    public void KeyFileWrite_FailsMidWay_LeavesNoPartialKey()
    {
        var path = _rig.Paths.TrustRulesKeyPath;

        Assert.Throws<IOException>(() => Ed25519RuleSetSigner.WriteKeyFile(path, new byte[64], () => throw new IOException("disk full")));

        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!));
        // A later signer creates a complete key.
        Assert.StartsWith("sw-", new Ed25519RuleSetSigner(_rig.Paths).KeyId, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyFileWrite_WhenAnotherCreatorWonTheRace_KeepsItsKey()
    {
        var path = _rig.Paths.TrustRulesKeyPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        Ed25519RuleSetSigner.WriteKeyFile(path, [1, 2, 3], () => File.WriteAllBytes(path, [9, 9]));

        Assert.Equal([9, 9], File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    private sealed class ThrowingOnceAlertSink : ITrustAlertSink
    {
        public int Attempts { get; private set; }

        public void Raise(TrustAlert alert)
        {
            Attempts++;
            if (Attempts == 1)
            {
                throw new InvalidOperationException("sink down");
            }
        }
    }

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Root = TrustTestPaths.NewRoot();
            Paths = new AssistantDataPaths(Root);
            Store = new TrustStore(Paths, Clock);
            Audit = new AuditLedger(Paths);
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

        public ZoneRuleSetProvider Provider(params IRuleSetSigner[] signers) =>
            new(Store, signers.Length == 0 ? [Soft] : signers, Anchor, Alerts, Audit, Paths, Clock);

        /// <summary>A signed genesis written by a provider (store, audit and anchor in step), with its own alert sink.</summary>
        public void Seed() =>
            new ZoneRuleSetProvider(Store, [Soft], Anchor, new RecordingAlertSink(), Audit, Paths, Clock).Reload();

        /// <summary>The next version, correctly chained and signed, written to the store only (no audit).</summary>
        public void Append(ZoneRuleSet rules, IRuleSetSigner signer)
        {
            var newest = Store.ListRuleVersionsNewestFirst(1).FirstOrDefault();
            var seq = (newest?.Seq ?? 0) + 1;
            Store.AppendRuleVersion(Build(seq, newest?.BodySha256 ?? string.Empty, rules, signer));
        }

        /// <summary>A row inserted straight into the database, as a same-user attacker would.</summary>
        public void Forge(long seq, string prev, ZoneRuleSet rules, IRuleSetSigner signer)
        {
            var v = Build(seq, prev, rules, signer);
            Sql("INSERT INTO rule_versions(seq, prev_body_sha256, body_json, body_sha256, signature, key_id, created_at, proof_ref) " +
                $"VALUES ({v.Seq}, '{v.PrevBodySha256}', '{v.BodyJson}', '{v.BodySha256}', '{v.Signature}', '{v.KeyId}', {Clock.GetUtcNow().ToUnixTimeMilliseconds()}, NULL)");
        }

        public void WriteMarker()
        {
            Directory.CreateDirectory(Paths.TrustDirectory);
            File.WriteAllText(Paths.TrustEnforcedMarkerPath, "enforced");
        }

        public void Sql(string sql)
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Paths.TrustDatabasePath, Pooling = false }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
#pragma warning disable CA2100 // test helper: the statements are written in this file and use no user input
            cmd.CommandText = sql;
#pragma warning restore CA2100
            cmd.ExecuteNonQuery();
        }

        public void Dispose() => TestDirectories.DeleteRecursive(Root);

        private SignedRuleSet Build(long seq, string prev, ZoneRuleSet rules, IRuleSetSigner signer)
        {
            var body = (rules with { Version = (int)seq }).ToCanonicalJson();
            var hash = RuleSigning.Sha256Hex(body);
            var signature = signer.SignAsync(RuleSigning.Digest(seq, prev, hash), CancellationToken.None).AsTask().GetAwaiter().GetResult();
            return new SignedRuleSet(seq, prev, body, hash, Convert.ToBase64String(signature), signer.KeyId, Clock.GetUtcNow(), null);
        }
    }
}
