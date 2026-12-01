using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class IdentitySuspicionTests : IDisposable
{
    private readonly TrustEngineRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private IIdentitySuspicion Suspicion => _rig.Engine;

    [Fact]
    public async Task Suspect_AtL3_GivesL1AndAlert()
    {
        await _rig.ProveAllAsync(FactorId.A, FactorId.B);
        Assert.Equal(TrustLevel.L3, _rig.Engine.Current().Level);

        Suspicion.Suspect("phone lost in a taxi", "identity.suspect");

        Assert.Equal(TrustLevel.L1, _rig.Engine.Current().Level);
        var alert = Assert.Single(_rig.Alerts.Alerts);
        Assert.Equal(TrustAlertKind.Suspicion, alert.Kind);
        Assert.Contains("phone lost in a taxi", alert.Text, StringComparison.Ordinal);
        Assert.Equal(_rig.Clock.GetUtcNow(), alert.At);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.suspect");
    }

    [Fact]
    public async Task ChallengeIssuedBeforeSuspect_IsRejected_VerifierNotCalled()
    {
        var challenge = _rig.Issue();

        Suspicion.Suspect("odd request", "identity.suspect");
        var result = await _rig.ProveAsync(FactorId.A, challenge);

        TrustEngineTests.AssertRejectedWithoutVerifier(_rig, result);
    }

    [Fact]
    public async Task ChallengeSurvivingSuspect_IsRejectedByTheEpochCheckAlone_VerifierNotCalled()
    {
        var challenge = _rig.Issue();
        var survivor = TrustEngineRig.ChallengeEntryOf(_rig.Engine, challenge);

        Suspicion.Suspect("odd request", "identity.suspect");
        TrustEngineRig.PutBack(_rig.Engine, survivor);
        var result = await _rig.ProveAsync(FactorId.A, challenge);

        TrustEngineTests.AssertRejectedWithoutVerifier(_rig, result);
        Assert.Contains(_rig.TrustAudit(), r => r.Detail.Contains("code=challenge_stale_epoch", StringComparison.Ordinal));
    }

    [Fact]
    public void Suspect_AtL0_StaysL0()
    {
        Suspicion.Suspect("odd request", "identity.suspect");

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task Suspect_AtL1_StaysL1_ExpiryNotExtended()
    {
        await _rig.ProveAllAsync(FactorId.C);
        var expiry = _rig.Engine.Current().ExpiresAt;
        _rig.Clock.Advance(TimeSpan.FromHours(1));

        Suspicion.Suspect("odd request", "identity.suspect");

        Assert.Equal(TrustLevel.L1, _rig.Engine.Current().Level);
        Assert.Equal(expiry, _rig.Engine.Current().ExpiresAt);
    }

    [Fact]
    public async Task Suspect_LowersEverySession()
    {
        await _rig.ProveAllAsync(FactorId.A);
        _rig.Context.SessionKey = "second";
        await _rig.ProveAllAsync(FactorId.A, FactorId.B);

        Suspicion.Suspect("odd request", "identity.suspect");

        Assert.Equal(TrustLevel.L1, _rig.Engine.Peek("session-test")!.Level);
        Assert.Equal(TrustLevel.L1, _rig.Engine.Peek("second")!.Level);
    }

    [Fact]
    public async Task Suspect_SetsFreshProofRequired_ClearedByNextProof()
    {
        await _rig.ProveAllAsync(FactorId.A);
        Assert.False(_rig.Engine.Current().FreshProofRequired);

        Suspicion.Suspect("odd request", "identity.suspect");
        Assert.True(_rig.Engine.Current().FreshProofRequired);
        Assert.True(_rig.Engine.Shown().FreshProofRequired);

        await _rig.ProveAllAsync(FactorId.A);

        Assert.False(_rig.Engine.Current().FreshProofRequired);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.suspect.closed");
    }

    [Fact]
    public async Task Suspect_NotClearedByDuressOrRejectedProof()
    {
        Suspicion.Suspect("odd request", "identity.suspect");
        _rig.A.Duress = true;
        await _rig.ProveAllAsync(FactorId.A);
        _rig.A.Duress = false;
        _rig.B.Outcome = FactorOutcome.Rejected;
        await _rig.ProveAllAsync(FactorId.B);

        Assert.True(_rig.Engine.Current().FreshProofRequired);
        Assert.DoesNotContain(_rig.TrustAudit(), r => r.Action == "trust.suspect.closed");
    }

    [Fact]
    public void Suspect_ReasonIsRedactedAndCapped()
    {
        var secret = "sk-" + new string('k', 24);

        Suspicion.Suspect($"leak {secret} " + new string('x', 2000), "identity.suspect");

        var alert = Assert.Single(_rig.Alerts.Alerts);
        Assert.DoesNotContain("sk-kkkk", alert.Text, StringComparison.Ordinal);
        Assert.True(alert.Text.Length <= TrustDefaults.MaxReason);
        Assert.DoesNotContain("sk-kkkk", TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Suspect_OddReason_IsCleanedAndNeverSkipsTheLowering()
    {
        Suspicion.Suspect("a\0b\u202Ec\r\nd\u0007", "rep\0orter");
        Suspicion.Suspect(null!, null!);

        Assert.Equal(2, _rig.Alerts.Alerts.Count);
        Assert.All(_rig.Alerts.Alerts, a => Assert.DoesNotContain(a.Text, c => char.IsControl(c) || c == '\u202E'));
        Assert.Equal(2, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public void Suspect_IncrementsSecurityEpoch()
    {
        Suspicion.Suspect("odd request", "identity.suspect");

        Assert.Equal(1, _rig.Engine.SecurityEpoch);
        Assert.Equal(0, _rig.Engine.DuressEpoch);
    }

    [Fact]
    public async Task Suspect_InvalidatesAnOutstandingOperationProof()
    {
        var operation = (await _rig.ProveAllAsync(FactorId.A)).Operation!;

        Suspicion.Suspect("odd request", "identity.suspect");

        Assert.False(_rig.Engine.TryConsumeOperationProof(operation));
    }

    [Fact]
    public async Task Suspect_AuditFailure_StillLowersAndAlerts()
    {
        await _rig.ProveAllAsync(FactorId.A, FactorId.B);
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        Assert.ThrowsAny<Exception>(() => Suspicion.Suspect("odd request", "identity.suspect"));

        Assert.Equal(TrustLevel.L1, _rig.Engine.Current().Level);
        Assert.Single(_rig.Alerts.Alerts);
        Assert.Equal(1, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public async Task Suspect_ProofInFlight_DoesNotRaiseOrClear()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();

        var pending = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        ((IIdentitySuspicion)rig.Engine).Suspect("odd request", "identity.suspect");
        gated.Release();
        await pending;

        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        Assert.True(rig.Engine.Current().FreshProofRequired);
    }
}
