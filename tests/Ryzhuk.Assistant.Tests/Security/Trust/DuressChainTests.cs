using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

/// <summary>Whether a duress phrase should exist is anchored in the verified audit chain, not in trust.db rows an attacker can rewrite (TRUST7 round 2).</summary>
public sealed class DuressChainTests : IDisposable
{
    private const string Phrase = "the blue heron flies at dawn";
    private const string NoticeCode = "trust.check_unavailable";
    private readonly TrustEngineRig _rig = new();
    private readonly FakeDuressKeyProtector _keys = new();
    private readonly PendingChangeQueue _queue;
    private readonly DuressPhraseMatcher _matcher;

    public DuressChainTests()
    {
        _queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _rig.Alerts, _rig.Audit, _rig.Clock);
        _matcher = new DuressPhraseMatcher(_rig.Store, _keys, _rig.Audit, _queue, _rig.Engine, _rig.Alerts, _rig.Clock);
    }

    public void Dispose() => _rig.Dispose();

    private IEnumerable<TrustAlert> Notices() => _rig.Alerts.Alerts.Where(a => a.Code == NoticeCode);

    private void DeleteSetting(string key)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _rig.Paths.TrustDatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM settings WHERE key = $k";
        command.Parameters.AddWithValue("$k", key);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void BlankedPhraseRow_AfterAVerifiedSet_RaisesTheNotice()
    {
        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);

        Assert.False(_matcher.Matches(Phrase));

        Assert.Single(Notices());
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
    }

    [Fact]
    public void BothRowsDeleted_AfterAVerifiedSet_RaisesTheNotice()
    {
        _matcher.SetPhrase(Phrase);
        DeleteSetting("duress_hmac");
        DeleteSetting("duress_key");

        Assert.False(_matcher.Matches(Phrase));

        Assert.Single(Notices());
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
    }

    [Fact]
    public async Task ARealAuditedClear_RaisesNoNotice()
    {
        _matcher.SetPhrase(Phrase);
        _matcher.ClearPhrase();
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        await _queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        Assert.Equal(1, await _queue.TickAsync(CancellationToken.None));

        Assert.False(_matcher.Matches(Phrase));
        Assert.False(_matcher.HasPhrase);

        Assert.Empty(Notices());
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_replaced" && r.Detail.Contains("cleared=True", StringComparison.Ordinal));
    }

    [Fact]
    public void ABlankedRow_AfterACheckThatSawNoPhraseAndANewSet_RaisesTheNotice()
    {
        Assert.False(_matcher.Matches("nothing was ever set here"));
        Assert.Empty(Notices());
        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);

        Assert.False(_matcher.Matches(Phrase));

        Assert.Single(Notices());
    }

    [Fact]
    public void ASecondBlanking_AfterTheOwnerSetsThePhraseAgain_IsAuditedAndNoticedAgain()
    {
        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(_matcher.Matches(Phrase));

        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(_matcher.Matches(Phrase));

        Assert.Equal(2, _rig.TrustAudit().Count(r => r.Action == "trust.duress.phrase_missing"));
        Assert.Equal(2, Notices().Count());
    }

    [Fact]
    public void ABlankedRow_WhenTheAuditWriteFails_IsAuditedByALaterCallOnceTheLedgerWorks()
    {
        _matcher.SetPhrase(Phrase);
        var saved = File.ReadAllBytes(_rig.Paths.AuditLogPath);
        _rig.Store.SetSetting("duress_hmac", []);
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        Assert.False(_matcher.Matches(Phrase));
        Directory.Delete(_rig.Paths.AuditLogPath);
        File.WriteAllBytes(_rig.Paths.AuditLogPath, saved);
        Assert.False(_matcher.Matches(Phrase));
        Assert.False(_matcher.Matches(Phrase));

        Assert.Single(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
    }

    [Fact]
    public void TheNotice_NeverNamesTheMechanism()
    {
        _matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);

        _matcher.Matches(Phrase);

        var alert = Assert.Single(Notices());
        Assert.Equal("Un controllo di sicurezza non è disponibile", alert.Text);
        var shown = $"{alert.Kind}|{alert.Code}|{alert.Text}";
        foreach (var word in new[] { "duress", "phrase", "frase", "allarme", "coerc" })
        {
            Assert.DoesNotContain(word, shown, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ARestoredRedAlarm_RaisesTheVisibleAlert()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        var before = _rig.Alerts.Alerts.Count(a => a.Kind == TrustAlertKind.RedAlarm);
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));

        _rig.Restart();

        Assert.Equal(before + 1, _rig.Alerts.Alerts.Count(a => a.Kind == TrustAlertKind.RedAlarm));
    }

    [Fact]
    public void ARestoredRedAlarm_FromAnUnverifiableLog_RaisesTheVisibleAlert()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));
        var last = _rig.Audit.ReadAll()[^1];
        var forged = new AuditRecord { Seq = last.Seq + 1, At = DateTimeOffset.UtcNow.ToString("O"), Actor = "trust", Action = "trust.note", Outcome = "ok", Prev = last.Mac, Mac = "00" };
        File.AppendAllText(_rig.Paths.AuditLogPath, JsonSerializer.Serialize(forged) + "\n");
        var before = _rig.Alerts.Alerts.Count(a => a.Kind == TrustAlertKind.RedAlarm);

        _rig.Restart();

        Assert.Equal(before + 1, _rig.Alerts.Alerts.Count(a => a.Kind == TrustAlertKind.RedAlarm));
    }

    [Fact]
    public void ARestoredDuress_RaisesNoAlert()
    {
        _rig.Alarms.ReportDuress(DuressSource.Phrase);
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
        Assert.Empty(_rig.Alerts.Alerts);
        Assert.NotNull(engine);
    }

    [Fact]
    public void Reconcile_UsesOnlyTheRecordsTheVerificationChecked()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        var audit = new AppendAfterReadAudit(_rig.Paths);
        // The alarm is closed for real, so the only way to a restored alarm is a line added after the verified read.
        audit.Write("trust", "trust.alarm.closed", "ok", detail: "kind=RedAlarm;challenge=c1");
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));
        audit.Armed = true;

        var engine = new TrustEngine(new FactorRegistry([_rig.A, _rig.B, _rig.C]), _rig.Store, _rig.Settings, _rig.Context, _rig.Alerts, audit, _rig.Clock, _rig.Silent);
        var alarms = new TrustAlarms(_rig.Store, engine);

        Assert.True(audit.Appended, "the seam must have appended a line after the read");
        Assert.Equal(LockdownKind.None, alarms.Current);
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
    }

    private DuressPhraseMatcher MatcherOver(AuditLedger audit) =>
        new(_rig.Store, _keys, audit, new PendingChangeQueue(_rig.Store, _rig.Engine, _rig.Alerts, audit, _rig.Clock), _rig.Engine, _rig.Alerts, _rig.Clock);

    [Fact]
    public void ABlankedRow_WhenTheFirstChainReadIsUnverifiable_RaisesTheNoticeOnceAndAuditsOnce()
    {
        var audit = new FlakyReadAudit(_rig.Paths) { Mode = FlakyMode.JunkOnce };
        var matcher = MatcherOver(audit);
        matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);
        audit.Armed = true;

        Assert.False(matcher.Matches(Phrase));
        Assert.False(matcher.Matches(Phrase));

        Assert.Single(Notices());
        Assert.Single(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
        Assert.True(audit.Reads >= 2, $"an unverified answer must not be cached, reads={audit.Reads}");
    }

    [Fact]
    public void ABlankedRow_WhenTheChainReadThrows_RaisesTheNotice()
    {
        var audit = new FlakyReadAudit(_rig.Paths) { Mode = FlakyMode.Throw };
        var matcher = MatcherOver(audit);
        matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);
        audit.Armed = true;

        Assert.False(matcher.Matches(Phrase));

        Assert.Single(Notices());
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.duress.phrase_missing");
    }

    [Fact]
    public void NoPhraseEverSet_WhenTheFirstChainReadIsUnverifiable_FailsClosedOnceThenCachesTheVerifiedAnswer()
    {
        var audit = new FlakyReadAudit(_rig.Paths) { Mode = FlakyMode.JunkOnce };
        var matcher = MatcherOver(audit);
        audit.Write("trust", "trust.note", "ok");
        audit.Armed = true;

        Assert.False(matcher.Matches("nothing was ever set here"));
        Assert.False(matcher.Matches("nothing was ever set here"));

        // The first read was unverifiable (fail closed: one notice); the second verified an empty chain and is cached as such.
        Assert.Single(Notices());
        Assert.Equal(2, audit.Reads);
        Assert.False(matcher.Matches("nothing was ever set here"));
        Assert.Equal(2, audit.Reads);
    }

    private (DuressPhraseMatcher Matcher, PendingChangeQueue Queue) Build(AuditLedger audit, ITrustAlertSink alerts)
    {
        var queue = new PendingChangeQueue(_rig.Store, _rig.Engine, _rig.Alerts, audit, _rig.Clock);
        return (new DuressPhraseMatcher(_rig.Store, _keys, audit, queue, _rig.Engine, alerts, _rig.Clock), queue);
    }

    private async Task ApplyPendingAsync(PendingChangeQueue queue)
    {
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        await queue.TickAsync(CancellationToken.None);
        _rig.Clock.Advance(TimeSpan.FromHours(13));
        await queue.TickAsync(CancellationToken.None);
    }

    [Fact]
    public void ANoticeSinkThatThrowsOnce_IsRetriedByTheNextCall_AndTheNoticeIsRaisedExactlyOnceOverall()
    {
        var sink = new FailFirstAlertSink();
        var (matcher, _) = Build(_rig.Audit, sink);
        matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);

        Assert.False(matcher.Matches(Phrase));
        Assert.False(matcher.Matches(Phrase));
        Assert.False(matcher.Matches(Phrase));

        Assert.Equal(2, sink.Attempts);
        Assert.Single(sink.Raised);
    }

    [Fact]
    public async Task ABlankingAfterAnAppliedPendingReplace_IsAuditedAndNoticedAgain()
    {
        var (matcher, queue) = Build(_rig.Audit, _rig.Alerts);
        matcher.SetPhrase(Phrase);
        matcher.SetPhrase("a different phrase for the owner");
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(matcher.Matches(Phrase));

        await ApplyPendingAsync(queue);
        Assert.True(matcher.HasPhrase);
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(matcher.Matches(Phrase));

        Assert.Equal(2, _rig.TrustAudit().Count(r => r.Action == "trust.duress.phrase_missing"));
        Assert.Equal(2, Notices().Count());
    }

    [Fact]
    public async Task AnAppliedPendingReplace_WhoseAuditWriteFails_StillEndsTheEpisode()
    {
        var audit = new ThrowOnActionAudit(_rig.Paths) { Action = "trust.duress.phrase_replaced" };
        var (matcher, queue) = Build(audit, _rig.Alerts);
        matcher.SetPhrase(Phrase);
        matcher.SetPhrase("a different phrase for the owner");
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(matcher.Matches(Phrase));
        audit.Armed = true;

        await ApplyPendingAsync(queue);
        Assert.True(audit.Threw, "the replace audit write must have failed after the store");
        Assert.True(matcher.HasPhrase);
        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(matcher.Matches(Phrase));

        Assert.Equal(2, _rig.TrustAudit().Count(r => r.Action == "trust.duress.phrase_missing"));
        Assert.Equal(2, Notices().Count());
    }

    [Fact]
    public void ABlankingSeenWhileTheOwnerSetsANewPhrase_DoesNotSuppressTheNextBlanking()
    {
        var audit = new SeamAudit(_rig.Paths);
        var (matcher, _) = Build(audit, _rig.Alerts);
        matcher.SetPhrase(Phrase);
        _rig.Store.SetSetting("duress_hmac", []);
        // The call has read the blank row; before it takes its lock the owner sets the phrase again.
        audit.OnRead = () => matcher.SetPhrase(Phrase);
        audit.Armed = true;
        Assert.False(matcher.Matches(Phrase));
        audit.Armed = false;

        _rig.Store.SetSetting("duress_hmac", []);
        Assert.False(matcher.Matches(Phrase));

        Assert.Equal(2, _rig.TrustAudit().Count(r => r.Action == "trust.duress.phrase_missing"));
        Assert.Equal(2, Notices().Count());
    }

    /// <summary>Fails the first Raise, then records.</summary>
    private sealed class FailFirstAlertSink : ITrustAlertSink
    {
        public int Attempts { get; private set; }

        public List<TrustAlert> Raised { get; } = [];

        public void Raise(TrustAlert alert)
        {
            Attempts++;
            if (Attempts == 1)
            {
                throw new InvalidOperationException("sink down");
            }

            Raised.Add(alert);
        }
    }

    /// <summary>Once armed, a write of <see cref="Action"/> throws; every other write goes through.</summary>
    private sealed class ThrowOnActionAudit : AuditLedger
    {
        public ThrowOnActionAudit(AssistantDataPaths paths)
            : base(paths)
        {
        }

        public string Action { get; set; } = string.Empty;

        public bool Armed { get; set; }

        public bool Threw { get; private set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (Armed && action == Action)
            {
                Threw = true;
                throw new IOException("audit write failed");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }

    /// <summary>Once armed, runs <see cref="OnRead"/> once during the first read of the log lines (inside the matcher, after it read the stored row).</summary>
    private sealed class SeamAudit : AuditLedger
    {
        public SeamAudit(AssistantDataPaths paths)
            : base(paths)
        {
        }

        public Action? OnRead { get; set; }

        public bool Armed { get; set; }

        protected override IReadOnlyList<string> ReadLogLines()
        {
            var lines = base.ReadLogLines();
            if (Armed && OnRead is { } seam)
            {
                OnRead = null;
                seam();
            }

            return lines;
        }
    }

    private enum FlakyMode
    {
        JunkOnce,
        Throw,
    }

    /// <summary>Once armed, the first read of the log lines returns a junk line (JunkOnce) or every read throws (Throw).</summary>
    private sealed class FlakyReadAudit : AuditLedger
    {
        public FlakyReadAudit(AssistantDataPaths paths)
            : base(paths)
        {
        }

        public FlakyMode Mode { get; set; }

        public bool Armed { get; set; }

        public int Reads { get; private set; }

        protected override IReadOnlyList<string> ReadLogLines()
        {
            if (!Armed)
            {
                return base.ReadLogLines();
            }

            Reads++;
            if (Mode == FlakyMode.Throw)
            {
                throw new IOException("log unreadable");
            }

            return Reads == 1 ? [.. base.ReadLogLines(), "{ not json"] : base.ReadLogLines();
        }
    }

    /// <summary>Appends a forged red alarm line to the log right after the single read of the log; a second read would see it.</summary>
    private sealed class AppendAfterReadAudit : AuditLedger
    {
        private readonly string _logPath;

        public AppendAfterReadAudit(AssistantDataPaths paths)
            : base(paths) => _logPath = paths.AuditLogPath;

        public bool Armed { get; set; }

        public bool Appended { get; private set; }

        protected override IReadOnlyList<string> ReadLogLines()
        {
            var lines = base.ReadLogLines();
            if (Armed && !Appended)
            {
                Appended = true;
                var forged = new AuditRecord { Seq = 9999, At = DateTimeOffset.UtcNow.ToString("O"), Actor = "trust", Action = "trust.alarm.red", Outcome = "deny", Detail = "reason=decoy_used;code=forged", Prev = "00", Mac = "00" };
                File.AppendAllText(_logPath, JsonSerializer.Serialize(forged) + "\n");
            }

            return lines;
        }
    }
}
