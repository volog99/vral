using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class RedAlarmTests : IDisposable
{
    private readonly TrustEngineRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private bool RedAlerts(TrustAlertKind kind) => _rig.Alerts.Alerts.Any(a => a.Kind == kind);

    private async Task ProveOnOneChallenge(params FactorId[] factors) => await _rig.ProveAllAsync(factors);

    [Fact]
    public async Task TenFailedProofsInOneHour_RaisesAlarm()
    {
        await _rig.ProveAllAsync(FactorId.A);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);

        await _rig.FailAsync(9);
        Assert.Equal(LockdownKind.None, _rig.Engine.Current().Lockdown);
        Assert.False(RedAlerts(TrustAlertKind.RedAlarm));

        await _rig.FailAsync(1);
        Assert.Equal(LockdownKind.RedAlarm, _rig.Engine.Current().Lockdown);
        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Shown().Level);
        Assert.True(RedAlerts(TrustAlertKind.RedAlarm));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alarm.red" && r.Detail.Contains("too_many_failed_proofs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailuresOlderThanOneHour_DoNotCount()
    {
        await _rig.FailAsync(9);
        _rig.Clock.Advance(TimeSpan.FromMinutes(61));

        await _rig.FailAsync(1);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
        Assert.False(RedAlerts(TrustAlertKind.RedAlarm));
    }

    [Fact]
    public async Task FailuresRecordedByAnotherEngineInstance_CountTowardsTheAlarm()
    {
        for (var i = 0; i < 6; i++)
        {
            _rig.Store.RecordProofFailure(FactorId.A, _rig.Clock.GetUtcNow());
        }

        await _rig.FailAsync(3);
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);

        await _rig.FailAsync(1);
        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task SingleFactorProof_DoesNotClose()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(FactorId.A);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        Assert.False(RedAlerts(TrustAlertKind.RedAlarmClosed));
    }

    [Fact]
    public async Task AC_FromOutside_Closes()
    {
        _rig.Context.Place = Place.Fuori;
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(FactorId.A, FactorId.C);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
        Assert.Equal(LockdownKind.None, _rig.Engine.Current().Lockdown);
        Assert.True(RedAlerts(TrustAlertKind.RedAlarmClosed));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alarm.closed");
    }

    [Fact]
    public async Task AB_AtHome_Closes()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(FactorId.A, FactorId.B);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
        Assert.True(RedAlerts(TrustAlertKind.RedAlarmClosed));
    }

    [Fact]
    public async Task FromUnknown_CannotClose()
    {
        _rig.Context.Place = Place.Sconosciuto;
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(FactorId.A, FactorId.B, FactorId.C);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        Assert.False(RedAlerts(TrustAlertKind.RedAlarmClosed));
    }

    [Theory]
    [InlineData(Place.Casa, FactorId.A, FactorId.C)]
    [InlineData(Place.Fuori, FactorId.A, FactorId.B)]
    [InlineData(Place.Fuori, FactorId.B, FactorId.C)]
    public async Task PairOfTheOtherPlace_DoesNotClose(Place place, FactorId first, FactorId second)
    {
        _rig.Context.Place = place;
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(first, second);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task TwoFactorsOnTwoChallenges_DoNotClose()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        await ProveOnOneChallenge(FactorId.A);
        await ProveOnOneChallenge(FactorId.B);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task DuressFactorOnTheChallenge_NeverClosesARedAlarm()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        var challenge = _rig.Issue();
        await _rig.ProveAsync(FactorId.A, challenge);
        _rig.C.Duress = true;
        await _rig.ProveAsync(FactorId.C, challenge);

        var last = await _rig.ProveAsync(FactorId.B, challenge);

        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        Assert.False(RedAlerts(TrustAlertKind.RedAlarmClosed));
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(last.Operation);
    }

    [Fact]
    public async Task RedAlarm_SurvivesRestart()
    {
        await _rig.FailAsync(10);
        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
        Assert.Equal(LockdownKind.RedAlarm, new TrustAlarms(_rig.Store, engine).Current);
    }

    [Fact]
    public void ExternalRaise_DecoyUsed_SetsAlarm()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy_hit");

        var alarm = _rig.Store.GetAlarm();
        Assert.Equal(LockdownKind.RedAlarm, alarm.Kind);
        Assert.Equal("decoy_used", alarm.ReasonCode);
        Assert.Equal(_rig.Clock.GetUtcNow(), alarm.Since);
        Assert.True(RedAlerts(TrustAlertKind.RedAlarm));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alarm.red" && r.Detail.Contains("decoy_hit", StringComparison.Ordinal));
    }

    [Fact]
    public void ExternalRaise_DetailCodeWithFreeText_IsNotAuditedVerbatim()
    {
        _rig.Alarms.Raise(RedAlarmReason.InjectorBypassed, "token sk-live-abc123\nline2");

        var record = Assert.Single(_rig.TrustAudit(), r => r.Action == "trust.alarm.red");
        Assert.DoesNotContain("sk-live", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', record.Detail);
    }

    [Fact]
    public void ExternalRaise_UnknownReason_IsRefusedAndRaisesNothing()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _rig.Alarms.Raise((RedAlarmReason)99, "x"));
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task RedAlarm_IncrementsSecurityEpoch()
    {
        await _rig.FailAsync(10);
        Assert.Equal(1, _rig.Engine.SecurityEpoch);

        await _rig.FailAsync(2);
        _rig.Alarms.Raise(RedAlarmReason.RulesSignatureInvalid, "again");

        Assert.Equal(1, _rig.Engine.SecurityEpoch);
        Assert.Equal(0, _rig.Engine.DuressEpoch);
    }

    [Fact]
    public async Task RedAlarm_KillsOutstandingChallenges()
    {
        var challenge = _rig.Issue();
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");

        var result = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.NotEqual(FactorOutcome.Verified, Assert.Single(result.Results).Outcome);
    }

    [Fact]
    public async Task RedAlarm_AuditFailure_StillLowersAndPersists()
    {
        var root = TrustTestPaths.NewRoot();
        try
        {
            var paths = new AssistantDataPaths(root);
            var clock = new MutableClock();
            var store = new TrustStore(paths, clock);
            var audit = new ThrowingAudit(paths);
            var verifier = new FakeFactorVerifier(FactorId.A);
            var context = new FakeTrustRequestContext();
            var engine = new TrustEngine(new FactorRegistry([verifier]), store, new FakeTrustSettings(), context, new RecordingAlertSink(), audit, clock);
            var challenge = engine.IssueChallenge("Pay 1 EUR to ACME");
            await engine.SubmitProofAsync(new FactorProof(FactorId.A, challenge.ChallengeId, new byte[] { 1 }), CancellationToken.None);
            Assert.Equal(TrustLevel.L2, engine.Current().Level);

            audit.Fail = true;
            Assert.ThrowsAny<Exception>(() => new TrustAlarms(store, engine).Raise(RedAlarmReason.DecoyUsed, "decoy"));

            Assert.Equal(TrustLevel.L0, engine.Current().Level);
            Assert.Equal(LockdownKind.RedAlarm, store.GetAlarm().Kind);
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public async Task FifthWrongTotpCode_RaisesFactorLockedAtOnce()
    {
        var seeds = new InMemoryTotpSeedStore(Encoding.ASCII.GetBytes("12345678901234567890"));
        using var rig = new TrustEngineRig(r => [r.A, r.B, new TotpFactorVerifier(seeds, r.Store, r.Clock)]);

        for (var i = 0; i < 4; i++)
        {
            var wrong = await rig.ProveAsync(FactorId.C, rig.Issue());
            Assert.Equal(FactorOutcome.Rejected, Assert.Single(wrong.Results).Outcome);
        }

        Assert.DoesNotContain(rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.FactorLocked);

        var fifth = await rig.ProveAsync(FactorId.C, rig.Issue());

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(fifth.Results).Outcome);
        Assert.Single(rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.FactorLocked);
        Assert.NotNull(rig.Store.GetFactorState(FactorId.C).LockedUntil);
    }

    [Fact]
    public async Task RejectedWithoutLock_DoesNotRaiseFactorLocked()
    {
        _rig.C.Outcome = FactorOutcome.Rejected;

        await _rig.ProveAsync(FactorId.C, _rig.Issue());

        Assert.DoesNotContain(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.FactorLocked);
    }

    [Fact]
    public void DeletedAlarmRow_IsRestoredFromTheAuditLog()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alarm.reconciled");
    }

    [Fact]
    public async Task ClosedAlarm_IsNotRestoredFromTheAuditLog()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        await ProveOnOneChallenge(FactorId.A, FactorId.B);
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.None, engine.Current().Lockdown);
        Assert.DoesNotContain(_rig.TrustAudit(), r => r.Action == "trust.alarm.reconciled");
    }

    private void ForgetTheAlarmRow() => _rig.Store.SetAlarm(new AlarmState(LockdownKind.None, null, null));

    [Fact]
    public void RestoreIgnoresAForgedUnsignedClosedLine_AndFailsClosed()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        ForgetTheAlarmRow();
        var last = _rig.Audit.ReadAll()[^1];
        var forged = new AuditRecord
        {
            Seq = last.Seq + 1,
            At = DateTimeOffset.UtcNow.ToString("O"),
            Actor = "trust",
            Action = "trust.alarm.closed",
            Outcome = "ok",
            Detail = "kind=RedAlarm;challenge=forged",
            Prev = last.Mac,
            Mac = "00",
        };
        File.AppendAllText(_rig.Paths.AuditLogPath, JsonSerializer.Serialize(forged) + "\n");

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public void RestoreFromATruncatedAuditLog_FailsClosedToTheRedAlarm()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        ForgetTheAlarmRow();
        var lines = TestDirectories.ReadSharedLines(_rig.Paths.AuditLogPath);
        var cut = Array.FindLastIndex(lines, l => l.Contains("trust.alarm.red", StringComparison.Ordinal));
        Assert.True(cut > 0);
        File.WriteAllText(_rig.Paths.AuditLogPath, string.Join("\n", lines.Take(cut)) + "\n");

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
    }

    [Fact]
    public void RestoreFindsTheRaise_EvenWhenMoreThanFiveThousandRecordsCameAfterIt()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        ForgetTheAlarmRow();
        for (var i = 0; i < 5100; i++)
        {
            _rig.Audit.Write("test", "test.filler", "ok");
        }

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
        Assert.Equal("decoy_used", _rig.Store.GetAlarm().ReasonCode);
    }

    [Fact]
    public void RestoreAfterADuressReportDuringARedAlarm_PicksTheRedAlarm()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        _rig.Alarms.ReportDuress(DuressSource.Phrase);
        ForgetTheAlarmRow();

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.RedAlarm, engine.Current().Lockdown);
        Assert.Equal("decoy_used", _rig.Store.GetAlarm().ReasonCode);
    }

    [Fact]
    public async Task RestoreAfterTheRedAlarmWasClosedAndThenADuress_PicksTheDuress()
    {
        _rig.Alarms.Raise(RedAlarmReason.DecoyUsed, "decoy");
        await ProveOnOneChallenge(FactorId.A, FactorId.B);
        _rig.Alarms.ReportDuress(DuressSource.Pin);
        ForgetTheAlarmRow();

        var (engine, _) = _rig.Restart();

        Assert.Equal(LockdownKind.Duress, engine.Current().Lockdown);
        Assert.Equal(LockdownKind.None, engine.Shown().Lockdown);
        Assert.Equal(LockdownKind.Duress, _rig.Store.GetAlarm().Kind);
    }

    [Fact]
    public async Task ClosingTheRedAlarm_ClearsTheFailuresThatRaisedIt()
    {
        await _rig.FailAsync(10);
        Assert.Equal(LockdownKind.RedAlarm, _rig.Store.GetAlarm().Kind);
        await ProveOnOneChallenge(FactorId.A, FactorId.B);
        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);

        await _rig.FailAsync(1);

        Assert.Equal(LockdownKind.None, _rig.Store.GetAlarm().Kind);
        Assert.Single(_rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.RedAlarm);
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public bool Fail { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            Fail ? throw new IOException("audit down") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
