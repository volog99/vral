using System.Text;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>A reversible stand-in for DPAPI that remembers what it was asked to protect, so a test can scan the files for it.</summary>
internal sealed class FakeDuressKeyProtector : IDuressKeyProtector
{
    public List<byte[]> Plain { get; } = [];

    public bool Broken { get; set; }

    public byte[] Protect(byte[] key)
    {
        Plain.Add(key.ToArray());
        return [.. key.Select(b => (byte)(b ^ 0x5A)), 0x7E];
    }

    public byte[] Unprotect(byte[] stored) =>
        Broken ? throw new InvalidOperationException("dpapi down") : [.. stored.Take(stored.Length - 1).Select(b => (byte)(b ^ 0x5A))];
}

public sealed class DuressTests : IDisposable
{
    private const string Phrase = "the blue heron flies at dawn";
    private readonly TrustEngineRig _rig = new();
    private readonly FakeDuressKeyProtector _keys = new();
    private readonly PendingChangeQueue _queue;
    private readonly DuressPhraseMatcher _matcher;

    public DuressTests()
    {
        _queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _rig.Alerts, _rig.Audit, _rig.Clock);
        _matcher = new DuressPhraseMatcher(_rig.Store, _keys, _rig.Audit, _queue, _rig.Engine, _rig.Alerts, _rig.Clock);
    }

    public void Dispose() => _rig.Dispose();

    private static string Describe(TrustSnapshot s) => $"{s.SessionKey}|{s.Place}|{s.Level}|{s.Factors}|{s.ExpiresAt:O}|{s.FreshProofRequired}|{s.Lockdown}";

    [Fact]
    public async Task Phrase_SendsSilentAlarmAndZeroesLevels()
    {
        await _rig.ProveAllAsync(FactorId.A);

        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        var sent = Assert.Single(_rig.Silent.Alarms);
        Assert.Equal(DuressSource.Phrase, sent.Source);
        Assert.Equal(_rig.Clock.GetUtcNow(), sent.At);
        Assert.Empty(_rig.Alerts.Alerts);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Shown().Level);
        Assert.Equal(LockdownKind.None, _rig.Engine.Shown().Lockdown);
        var alarm = _rig.Store.GetAlarm();
        Assert.Equal(LockdownKind.Duress, alarm.Kind);
        Assert.Equal("phrase", alarm.ReasonCode);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress" && r.Detail.Contains("phrase", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DuressPinProof_LooksVerifiedButDoesNotRaise()
    {
        _rig.A.Duress = true;

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(FactorOutcome.Verified, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L2, result.Shown.Level);
        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal("pin", _rig.Store.GetAlarm().ReasonCode);
        Assert.Equal(DuressSource.Pin, Assert.Single(_rig.Silent.Alarms).Source);
        Assert.Empty(_rig.Alerts.Alerts);
        Assert.Equal(LockdownKind.None, result.Shown.Lockdown);
    }

    [Fact]
    public async Task AfterDuress_NextZoneNeedsTwoFactors()
    {
        await _rig.ProveAllAsync(FactorId.A);
        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        var decision = ZoneRuleSet.Default.Authorize(ZoneIds.Memory, Place.Casa, ZoneOperation.Read, _rig.Engine.Current(), new AuthorizationContext("Read memory", _rig.Clock.GetUtcNow()), false);

        var need = Assert.IsType<ZoneDecision.NeedsProof>(decision);
        Assert.Equal([FactorSet.Of(FactorId.A, FactorId.B)], need.AnyOf);
    }

    [Fact]
    public async Task NonDuressAB_ClosesDuress()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        await _rig.ProveAllAsync(FactorId.A, FactorId.B);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alarm.closed");
        Assert.DoesNotContain(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.RedAlarmClosed);
    }

    [Fact]
    public async Task SingleGenuineFactor_DoesNotCloseDuress()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(result.Operation);
    }

    [Fact]
    public async Task DuressFactorOnTheChallenge_NeverClosesAndAGenuineFactorAfterItDoesNotRaiseReal()
    {
        var challenge = _rig.Issue();
        await _rig.ProveAsync(FactorId.A, challenge);
        _rig.C.Duress = true;
        await _rig.ProveAsync(FactorId.C, challenge);
        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);

        var last = await _rig.ProveAsync(FactorId.B, challenge);

        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(last.Operation);
    }

    [Fact]
    public async Task GenuineFactorBeforeAPhraseDuress_NeverCountsTowardClosingIt()
    {
        var challenge = _rig.Issue();
        await _rig.ProveAsync(FactorId.A, challenge);
        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        var last = await _rig.ProveAsync(FactorId.B, challenge);

        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L3, last.Shown.Level);
        Assert.Equal(LockdownKind.None, last.Shown.Lockdown);
        Assert.Null(last.Operation);
        Assert.DoesNotContain(_rig.TrustAudit(), r => r.Action == "trust.alarm.closed");
    }

    [Fact]
    public async Task GenuineFactorsOnAnOpenChallenge_AfterADuressPinOnAnotherChallenge_NeverCloseIt()
    {
        var x = _rig.Issue();
        var y = _rig.Issue();
        _rig.A.Duress = true;
        await _rig.ProveAsync(FactorId.A, y);
        _rig.A.Duress = false;
        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);

        await _rig.ProveAsync(FactorId.A, x);
        var last = await _rig.ProveAsync(FactorId.B, x);

        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L3, last.Shown.Level);
        Assert.Null(last.Operation);
    }

    [Fact]
    public async Task ChallengeIssuedAfterTheDuress_StillClosesItWithAB()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        await _rig.ProveAllAsync(FactorId.A, FactorId.B);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task DuressPin_ZeroesRealBeforeAnyAuditWrite()
    {
        var root = TrustTestPaths.NewRoot();
        try
        {
            var paths = new AssistantDataPaths(root);
            var clock = new MutableClock();
            var store = new TrustStore(paths, clock);
            var audit = new FailableAudit(paths);
            var a = new FakeFactorVerifier(FactorId.A);
            var engine = new TrustEngine(new FactorRegistry([a]), store, new FakeTrustSettings(), new FakeTrustRequestContext(), new RecordingAlertSink(), audit, clock);
            await engine.SubmitProofAsync(new FactorProof(FactorId.A, engine.IssueChallenge(TrustEngineRig.Text).ChallengeId, new byte[] { 1 }), CancellationToken.None);
            Assert.Equal(TrustLevel.L2, engine.Current().Level);

            audit.Fail = true;
            a.Duress = true;
            await Assert.ThrowsAnyAsync<IOException>(async () =>
                await engine.SubmitProofAsync(new FactorProof(FactorId.A, engine.IssueChallenge(TrustEngineRig.Text).ChallengeId, new byte[] { 1 }), CancellationToken.None));

            Assert.Equal(TrustLevel.L0, engine.Current().Level);
            Assert.Equal(LockdownKind.Duress, store.GetAlarm().Kind);
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public void Matches_WithAPhraseButNoKey_RaisesAnOwnerNoticeWithoutThePhrase()
    {
        _matcher.SetPhrase(Phrase);
        _keys.Broken = true;

        Assert.False(_matcher.Matches(Phrase));

        var alert = Assert.Single(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.CheckUnavailable);
        Assert.DoesNotContain("heron", alert.Text + alert.Code, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("trust.check_unavailable", alert.Code);
    }

    [Fact]
    public void Matches_WithADeletedPhraseRow_RaisesAnOwnerNotice_AndAClearedPhraseDoesNot()
    {
        _matcher.SetPhrase(Phrase);
        DeleteSetting("duress_hmac");

        Assert.False(_matcher.Matches(Phrase));

        Assert.Single(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.CheckUnavailable);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
    }

    [Fact]
    public async Task Matches_WithAClearedPhrase_RaisesNoNotice()
    {
        _matcher.SetPhrase(Phrase);
        _matcher.ClearPhrase();
        Assert.Equal(1, await ApplyAfterTheWaitAsync());

        Assert.False(_matcher.Matches(Phrase));

        Assert.DoesNotContain(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.CheckUnavailable);
    }

    [Fact]
    public void Matches_WithNoPhraseEverSet_RaisesNoNotice()
    {
        Assert.False(_matcher.Matches(Phrase));

        Assert.Empty(_rig.Alerts.Alerts);
    }

    private void DeleteSetting(string key)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _rig.Paths.TrustDatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM settings WHERE key = $k";
        command.Parameters.AddWithValue("$k", key);
        command.ExecuteNonQuery();
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Fail ? throw new IOException("audit down") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public async Task DuressProof_ShownEqualsGenuineRun()
    {
        using var genuine = new TrustEngineRig();
        genuine.Engine.Suspect("test", "unit");
        _rig.Engine.Suspect("test", "unit");
        _rig.A.Duress = true;

        var real = await genuine.ProveAllAsync(FactorId.A);
        var coerced = await _rig.ProveAllAsync(FactorId.A);

        Assert.True(real.Shown.FreshProofRequired == false);
        Assert.Equal(Describe(real.Shown), Describe(coerced.Shown));
        Assert.Equal(Describe(genuine.Engine.Shown()), Describe(_rig.Engine.Shown()));
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(LockdownKind.Duress, _rig.Engine.Current().Lockdown);
        Assert.True(_rig.Engine.Current().FreshProofRequired);
    }

    [Fact]
    public void PhraseMatch_IsWholeMessageAfterNormalization()
    {
        _matcher.SetPhrase(Phrase);

        Assert.True(_matcher.HasPhrase);
        Assert.True(_matcher.Matches(Phrase));
        Assert.True(_matcher.Matches("  The  BLUE heron\tflies   at dawn \n"));
        Assert.True(_matcher.Matches("ＴＨＥ blue heron flies at dawn"));
        Assert.False(_matcher.Matches("please say the blue heron flies at dawn now"));
        Assert.False(_matcher.Matches("the blue heron flies"));
        Assert.False(_matcher.Matches(string.Empty));
        Assert.False(_matcher.Matches(null!));
    }

    [Fact]
    public void Matches_WithoutAPhrase_IsFalse()
    {
        Assert.False(_matcher.HasPhrase);
        Assert.False(_matcher.Matches(Phrase));
        Assert.False(_matcher.Matches(string.Empty));
    }

    [Theory]
    [InlineData("eleven char")]
    [InlineData("   too   short  ")]
    [InlineData("")]
    public void Phrase_TooShort_IsRefused(string phrase)
    {
        var ex = Assert.Throws<TrustException>(() => _matcher.SetPhrase(phrase));

        Assert.Equal("duress_phrase_too_short", ex.Code);
        Assert.False(_matcher.HasPhrase);
    }

    [Fact]
    public void Phrase_OfExactlyTwelveCharacters_IsAcceptedAndMore_Than200IsRefused()
    {
        _matcher.SetPhrase("twelve chars");
        Assert.True(_matcher.Matches("twelve chars"));

        var ex = Assert.Throws<TrustException>(() => _matcher.SetPhrase(new string('x', DuressPhraseMatcher.MaxChars + 1)));
        Assert.Equal("duress_phrase_too_long", ex.Code);
    }

    private async Task<int> ApplyAfterTheWaitAsync()
    {
        // The halfway notice goes out first (DEC-045); only then does the change apply.
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        await _queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        return await _queue.TickAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ReplacePhrase_IsDelayedAndAlerts()
    {
        _matcher.SetPhrase(Phrase);
        Assert.Empty(_rig.Alerts.Alerts);

        _matcher.SetPhrase("a completely different phrase");

        var pending = Assert.Single(_queue.ListWaiting());
        Assert.Equal("trust.duress.replace", pending.Kind);
        Assert.Equal(TrustAlertKind.PendingStarted, Assert.Single(_rig.Alerts.Alerts).Kind);
        Assert.Equal(DelayPolicy.For(ChangeKind.Loosen, _rig.Context.Place, TrustLevel.L0), pending.ActivatesAt - pending.RequestedAt);
        Assert.DoesNotContain("different", pending.PayloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.True(_matcher.Matches(Phrase));
        Assert.False(_matcher.Matches("a completely different phrase"));

        Assert.Equal(1, await ApplyAfterTheWaitAsync());

        Assert.False(_matcher.Matches(Phrase));
        Assert.True(_matcher.Matches("a completely different phrase"));
    }

    // R1 twin: the row a first phrase queues (so the queue looks the same with and without a phrase) never changes the phrase, even applied after a later replacement.
    [Fact]
    public async Task NoOpTwin_AppliedAfterALaterReplacement_LeavesTheReplacementInPlace()
    {
        _matcher.SetPhrase(Phrase);
        _matcher.SetPhrase("a completely different phrase");
        _queue.Enqueue(new PendingRequest("trust.duress.replace", "Replace the duress phrase", "{\"noop\":true}"), TimeSpan.FromHours(48));

        Assert.Equal(1, await ApplyAfterTheWaitAsync());
        Assert.True(_matcher.Matches("a completely different phrase"));
        _rig.Clock.Advance(TimeSpan.FromHours(12));
        await _queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromHours(12));

        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));
        Assert.True(_matcher.Matches("a completely different phrase"));
        Assert.False(_matcher.Matches(Phrase));
        Assert.Empty(_queue.ListWaiting());
    }

    [Fact]
    public async Task ClearPhrase_IsDelayedLikeAReplacement()
    {
        _matcher.SetPhrase(Phrase);

        _matcher.ClearPhrase();

        Assert.Equal("trust.duress.replace", Assert.Single(_queue.ListWaiting()).Kind);
        Assert.True(_matcher.Matches(Phrase));
        Assert.Equal(1, await ApplyAfterTheWaitAsync());
        Assert.False(_matcher.HasPhrase);
        Assert.False(_matcher.Matches(Phrase));
    }

    [Fact]
    public void Phrase_NotStoredInClear()
    {
        _matcher.SetPhrase(Phrase);
        _matcher.SetPhrase("another phrase to replace it");

        // The -shm index is memory-mapped by SQLite and a plain read of it is refused on Windows: only the database and the wal can hold a secret.
        var files = Directory.GetFiles(_rig.Paths.TrustDirectory).Where(f => !f.EndsWith("-shm", StringComparison.Ordinal)).Select(ReadShared).ToList();
        Assert.NotEmpty(files);
        var secrets = new[] { Phrase, "another phrase to replace it", "heron", "another phrase" }.Select(Encoding.UTF8.GetBytes).Concat(_keys.Plain).ToList();
        foreach (var file in files)
        {
            foreach (var secret in secrets)
            {
                Assert.False(file.AsSpan().IndexOf(secret) >= 0, "a secret reached trust.db or its wal");
            }
        }

        Assert.DoesNotContain(_rig.Audit.ReadRecent(500), r => r.Detail.Contains("heron", StringComparison.Ordinal) || r.Detail.Contains("another", StringComparison.Ordinal));
    }

    [Fact]
    public void KeyUnavailable_NoMatchAndAudit()
    {
        _matcher.SetPhrase(Phrase);
        _keys.Broken = true;

        Assert.False(_matcher.Matches(Phrase));

        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.key_unavailable");
    }

    [Fact]
    public void KeyMissingOrWrongLength_NoMatchAndAudit()
    {
        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_key", [1, 2, 3]);

        Assert.False(_matcher.Matches(Phrase));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.key_unavailable");

        _rig.Store.SetSetting("duress_key", []);
        Assert.False(_matcher.Matches(Phrase));
    }

    [Fact]
    public void Duress_DoesNotChangeSecurityEpoch()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);
        _rig.Alarms.ReportDuress(DuressSource.Pin);

        Assert.Equal(0, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public async Task Duress_IncrementsDuressEpochOnly()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);
        Assert.Equal(1, _rig.Engine.DuressEpoch);

        _rig.Alarms.ReportDuress(DuressSource.Pin);
        Assert.Equal(2, _rig.Engine.DuressEpoch);

        _rig.A.Duress = true;
        await _rig.ProveAllAsync(FactorId.A);
        await _rig.ProveAllAsync(FactorId.A);
        Assert.Equal(4, _rig.Engine.DuressEpoch);
        Assert.Equal(0, _rig.Engine.SecurityEpoch);

        _rig.Engine.Suspect("test", "unit");
        ((ITrustEpoch)_rig.Engine).Bump("revocation");
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        Assert.Equal(4, _rig.Engine.DuressEpoch);
    }

    [Fact]
    public void Duress_WhileRedAlarm_KeepsTheRedAlarm()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        _rig.Alarms.ReportDuress(DuressSource.Phrase);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        Assert.Equal(1, _rig.Engine.DuressEpoch);
    }

    [Fact]
    public void ReportDuress_UnknownSource_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _rig.Alarms.ReportDuress((DuressSource)9));
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public void LocalSecretBoxProtector_NeverHandsBackAnUnprotectedKey()
    {
        var protector = new LocalSecretBoxDuressKeyProtector();
        var key = new byte[32];
        key.AsSpan().Fill(7);

        if (OperatingSystem.IsWindows())
        {
            var stored = protector.Protect(key);
            Assert.NotEqual(key, stored);
            Assert.Equal(key, protector.Unprotect(stored));
        }
        else
        {
            Assert.Throws<PlatformNotSupportedException>(() => protector.Protect(key));
            Assert.Throws<PlatformNotSupportedException>(() => protector.Unprotect(key));
        }
    }

    [Fact]
    public async Task AuditOnlySender_WritesAnAuditRecordAndNoSecret()
    {
        var sender = new AuditOnlySilentAlarmSender(_rig.Audit);

        await sender.SendAsync(new SilentAlarm(DuressSource.Pin, _rig.Clock.GetUtcNow()), CancellationToken.None);

        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.silent_sent" && r.Detail.Contains("pin", StringComparison.Ordinal));
    }
}
