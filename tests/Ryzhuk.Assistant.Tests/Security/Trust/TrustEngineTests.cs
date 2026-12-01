using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TrustEngineTests : IDisposable
{
    private readonly TrustEngineRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static string Sha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    [Fact]
    public void NormalSignal_AtL0_StaysL0()
    {
        _rig.Engine.ApplySignal(new RiskSignal(RiskSignalKind.Normal, "normal"));

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(FactorSet.None, _rig.Engine.Current().Factors);
    }

    [Fact]
    public async Task ProofA_GivesL2()
    {
        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(TrustLevel.L2, result.Session.Level);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
        Assert.Equal(FactorSet.Of(FactorId.A), _rig.Engine.Current().Factors);
        Assert.Equal(_rig.Clock.GetUtcNow() + TrustDefaults.L2Lifetime, _rig.Engine.Current().ExpiresAt);
        Assert.Equal(_rig.Context.SessionKey, _rig.Engine.Current().SessionKey);
    }

    [Fact]
    public async Task L3_At11Minutes_IsL0()
    {
        await _rig.ProveAllAsync(FactorId.A, FactorId.B);
        Assert.Equal(TrustLevel.L3, _rig.Engine.Current().Level);

        _rig.Clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(TrustLevel.L3, _rig.Engine.Current().Level);

        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        var now = _rig.Engine.Current();
        Assert.Equal(TrustLevel.L0, now.Level);
        Assert.Equal(FactorSet.None, now.Factors);
    }

    [Fact]
    public async Task L2_At29MinutesStillL2_At31MinutesL0()
    {
        await _rig.ProveAllAsync(FactorId.A);

        _rig.Clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);

        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task L1_At8HoursAndOneMinute_IsL0()
    {
        await _rig.ProveAllAsync(FactorId.C);
        _rig.Clock.Advance(TimeSpan.FromHours(7) + TimeSpan.FromMinutes(59));
        Assert.Equal(TrustLevel.L1, _rig.Engine.Current().Level);

        _rig.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task RejectedProof_DoesNotRaiseAndRecordsFailure()
    {
        _rig.A.Outcome = FactorOutcome.Rejected;

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(result.Operation);
        // One failure was recorded by the engine; this probe is the second row inside the hour.
        Assert.Equal(2, _rig.Store.RecordProofFailure(null, _rig.Clock.GetUtcNow()));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.proof.rejected");
    }

    [Fact]
    public async Task LockedProof_RecordsFailureAndDoesNotRaise()
    {
        _rig.A.Outcome = FactorOutcome.Locked;

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(FactorOutcome.Locked, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(2, _rig.Store.RecordProofFailure(null, _rig.Clock.GetUtcNow()));
    }

    [Fact]
    public async Task DuressProof_DoesNotRaise()
    {
        _rig.A.Duress = true;

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L0, result.Session.Level);
        Assert.Equal(TrustLevel.L2, result.Shown.Level);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Shown().Level);
        Assert.Null(result.Operation);
        Assert.Equal(0, _rig.Engine.SecurityEpoch);
    }

    [Fact]
    public async Task DuressLockdown_RealProofDoesNotRaise_ShownDoes()
    {
        _rig.Store.SetAlarm(new AlarmState(LockdownKind.Duress, "duress", _rig.Clock.GetUtcNow()));

        var result = await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L2, result.Shown.Level);
        Assert.Equal(LockdownKind.Duress, _rig.Engine.Current().Lockdown);
        Assert.Null(result.Operation);
    }

    [Fact]
    public async Task ProofOnExpiredChallenge_IsRejected()
    {
        var challenge = _rig.Issue();
        _rig.Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));

        var result = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, _rig.A.Calls);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task ProofFromOtherSession_IsRejected()
    {
        var challenge = _rig.Issue();
        _rig.Context.SessionKey = "other-session";

        var result = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, _rig.A.Calls);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task ProofFromOtherPlace_IsRejected()
    {
        var challenge = _rig.Issue();
        _rig.Context.Place = Place.Fuori;

        var result = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, _rig.A.Calls);
    }

    [Fact]
    public async Task UnknownChallengeId_IsRejected_VerifierNotCalled()
    {
        var result = await _rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, "no-such-challenge", new byte[] { 1 }), CancellationToken.None);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, _rig.A.Calls);
    }

    [Fact]
    public async Task NewDeviceSignal_DropsToL0()
    {
        var operation = (await _rig.ProveAllAsync(FactorId.A)).Operation;
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);

        _rig.Engine.ApplySignal(new RiskSignal(RiskSignalKind.NewDevice, "new_device"));

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(_rig.Engine.Peek(_rig.Context.SessionKey));
        Assert.False(_rig.Engine.TryConsumeOperationProof(operation!));
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.signal");
    }

    [Fact]
    public async Task IntegrityFailedSignal_DropsEverySession()
    {
        await _rig.ProveAllAsync(FactorId.A);
        _rig.Context.SessionKey = "second";
        await _rig.ProveAllAsync(FactorId.A);

        _rig.Engine.ApplySignal(new RiskSignal(RiskSignalKind.IntegrityFailed, "integrity"));

        Assert.Null(_rig.Engine.Peek("second"));
        Assert.Null(_rig.Engine.Peek("session-test"));
    }

    [Fact]
    public async Task NewNetworkSignal_DropsOnlyThisSession()
    {
        await _rig.ProveAllAsync(FactorId.A);
        _rig.Context.SessionKey = "second";
        await _rig.ProveAllAsync(FactorId.A);

        _rig.Engine.ApplySignal(new RiskSignal(RiskSignalKind.NewNetwork, "new_network"));

        Assert.Null(_rig.Engine.Peek("second"));
        Assert.Equal(TrustLevel.L2, _rig.Engine.Peek("session-test")!.Level);
    }

    [Fact]
    public async Task SameFactorTwiceOnOneChallenge_SecondRejected()
    {
        var challenge = _rig.Issue();
        await _rig.ProveAsync(FactorId.A, challenge);

        var second = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(second.Results).Outcome);
        Assert.Equal(1, _rig.A.Calls);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
        // Not an error: only this probe is in the failure window.
        Assert.Equal(1, _rig.Store.RecordProofFailure(null, _rig.Clock.GetUtcNow()));
        Assert.Contains(_rig.TrustAudit(), r => r.Detail.Contains("factor_repeated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectedFactor_CannotBeRetriedOnTheSameChallenge()
    {
        _rig.A.Outcome = FactorOutcome.Rejected;
        var challenge = _rig.Issue();
        await _rig.ProveAsync(FactorId.A, challenge);
        _rig.A.Outcome = FactorOutcome.Verified;

        var retry = await _rig.ProveAsync(FactorId.A, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(retry.Results).Outcome);
        Assert.Equal(1, _rig.A.Calls);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task ConsumedChallenge_AcceptsNoMoreProofs()
    {
        var challenge = _rig.Issue();
        var operation = (await _rig.ProveAsync(FactorId.A, challenge)).Operation;
        Assert.True(_rig.Engine.TryConsumeOperationProof(operation!));

        var late = await _rig.ProveAsync(FactorId.B, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(late.Results).Outcome);
        Assert.Equal(0, _rig.B.Calls);
        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task DisabledFactor_VerifierNotCalled()
    {
        _rig.Settings.EnabledFactors = FactorSet.Of(FactorId.A);

        var result = await _rig.ProveAllAsync(FactorId.B);

        Assert.Equal(FactorOutcome.Disabled, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, _rig.B.Calls);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task UnregisteredFactor_IsUnavailable_NothingRaised()
    {
        using var rig = new TrustEngineRig(r => [r.A]);

        var result = await rig.ProveAllAsync(FactorId.B);

        Assert.Equal(FactorOutcome.Unavailable, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
    }

    [Fact]
    public async Task VerifierFault_IsUnavailable_NothingRaised()
    {
        using var rig = new TrustEngineRig(r => [new ThrowingVerifier(FactorId.A), r.B]);

        var result = await rig.ProveAllAsync(FactorId.A);

        Assert.Equal(FactorOutcome.Unavailable, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
    }

    [Fact]
    public async Task VerifierAnswerForOtherFactor_IsUnavailable()
    {
        using var rig = new TrustEngineRig(r => [new MislabelledVerifier(FactorId.A, FactorId.B)]);

        var result = await rig.ProveAllAsync(FactorId.A);

        Assert.Equal(FactorOutcome.Unavailable, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
    }

    [Fact]
    public async Task EphemeralSession_LevelNotKept()
    {
        _rig.Context.IsEphemeral = true;
        _rig.Context.SessionKey = "ephemeral-1";
        var challenge = _rig.Issue();
        var result = await _rig.ProveAsync(FactorId.A, challenge);
        Assert.Equal(TrustLevel.L0, result.Session.Level);
        Assert.NotNull(result.Operation);

        _rig.Context.SessionKey = "ephemeral-2";
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(_rig.Engine.Peek("ephemeral-1"));

        // The proof of the same class (bearer) and place is usable by the next ephemeral request; a stored session is not.
        _rig.Context.IsEphemeral = false;
        Assert.False(_rig.Engine.TryConsumeOperationProof(result.Operation!));
        _rig.Context.IsEphemeral = true;
        Assert.True(_rig.Engine.TryConsumeOperationProof(result.Operation!));
    }

    [Fact]
    public async Task ForgedOperationProof_NotConsumed()
    {
        var real = (await _rig.ProveAllAsync(FactorId.A)).Operation!;
        var forged = new[]
        {
            new OperationProof("invented-id", real.SessionKey, real.TransactionTextSha256, real.Factors, real.Place, real.VerifiedAt),
            new OperationProof(real.ChallengeId, real.SessionKey, real.TransactionTextSha256, FactorSet.Of(FactorId.A, FactorId.B), real.Place, real.VerifiedAt),
            new OperationProof(real.ChallengeId, real.SessionKey, real.TransactionTextSha256, real.Factors, Place.Fuori, real.VerifiedAt),
            new OperationProof(real.ChallengeId, "other-session", real.TransactionTextSha256, real.Factors, real.Place, real.VerifiedAt),
            new OperationProof(real.ChallengeId, real.SessionKey, Sha256Hex("another text"), real.Factors, real.Place, real.VerifiedAt),
            new OperationProof(real.ChallengeId, real.SessionKey, real.TransactionTextSha256, real.Factors, real.Place, real.VerifiedAt.AddSeconds(1)),
        };

        foreach (var proof in forged)
        {
            Assert.False(_rig.Engine.TryConsumeOperationProof(proof));
        }

        Assert.False(_rig.Engine.TryConsumeOperationProof(null!));
        _rig.Context.SessionKey = "other-session";
        Assert.False(_rig.Engine.TryConsumeOperationProof(real));
        _rig.Context.SessionKey = "session-test";
        Assert.True(_rig.Engine.TryConsumeOperationProof(real));
        Assert.False(_rig.Engine.TryConsumeOperationProof(real));
    }

    [Fact]
    public async Task OperationProof_HoldsTheTextHash_AndExpiresAfterTwoMinutes()
    {
        var operation = (await _rig.ProveAllAsync(FactorId.A)).Operation!;

        Assert.Equal(Sha256Hex(TrustEngineRig.Text), operation.TransactionTextSha256);
        _rig.Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        Assert.False(_rig.Engine.TryConsumeOperationProof(operation));
    }

    [Fact]
    public async Task ProofsOfDifferentFactors_CombineIntoOneOperationProof()
    {
        var challenge = _rig.Issue();
        var first = (await _rig.ProveAsync(FactorId.A, challenge)).Operation!;
        var second = (await _rig.ProveAsync(FactorId.B, challenge)).Operation!;

        Assert.Equal(first.ChallengeId, second.ChallengeId);
        Assert.Equal(FactorSet.Of(FactorId.A, FactorId.B), second.Factors);
        Assert.Equal(TrustLevel.L3, _rig.Engine.Current().Level);
        Assert.False(_rig.Engine.TryConsumeOperationProof(first));
        Assert.True(_rig.Engine.TryConsumeOperationProof(second));
    }

    [Fact]
    public async Task ProofsAwayFromHome_GiveL2ForAandB()
    {
        _rig.Context.Place = Place.Fuori;

        await _rig.ProveAllAsync(FactorId.A, FactorId.B);

        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
    }

    [Fact]
    public async Task WeakerProof_DoesNotExtendAHigherLevel()
    {
        await _rig.ProveAllAsync(FactorId.A, FactorId.B);
        var expiry = _rig.Engine.Current().ExpiresAt;
        _rig.Clock.Advance(TimeSpan.FromMinutes(5));

        await _rig.ProveAllAsync(FactorId.C);

        Assert.Equal(TrustLevel.L3, _rig.Engine.Current().Level);
        Assert.Equal(expiry, _rig.Engine.Current().ExpiresAt);
    }

    [Fact]
    public async Task StrongerProof_RaisesAndRestartsTheLifetime()
    {
        await _rig.ProveAllAsync(FactorId.C);
        _rig.Clock.Advance(TimeSpan.FromHours(1));

        await _rig.ProveAllAsync(FactorId.A);

        Assert.Equal(TrustLevel.L2, _rig.Engine.Current().Level);
        Assert.Equal(_rig.Clock.GetUtcNow() + TrustDefaults.L2Lifetime, _rig.Engine.Current().ExpiresAt);
    }

    [Fact]
    public async Task ConcurrentSameFactor_VerifierCalledOnce()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated, r.B]);
        var challenge = rig.Issue();

        var first = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        var second = await rig.ProveAsync(FactorId.A, challenge);
        gated.Release();
        await first;

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(second.Results).Outcome);
        Assert.Equal(1, gated.Calls);
        Assert.Equal(TrustLevel.L2, rig.Engine.Current().Level);
    }

    [Fact]
    public async Task CancelledVerification_ReleasesTheFactor_NothingRaised()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();
        using var cts = new CancellationTokenSource();

        var pending = rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, challenge.ChallengeId, new byte[] { 1 }), cts.Token).AsTask();
        await gated.Entered;
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        gated.Release();
        var retry = await rig.ProveAsync(FactorId.A, challenge);
        Assert.Equal(TrustLevel.L2, retry.Session.Level);
    }

    [Fact]
    public async Task SecurityEpochChangedDuringVerification_DoesNotRaise()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();

        var pending = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        ((ITrustEpoch)rig.Engine).Bump("test-revocation");
        gated.Release();
        var result = await pending;

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        Assert.Null(result.Operation);
    }

    [Fact]
    public async Task ChallengeIssuedBeforeBump_IsRejected_VerifierNotCalled()
    {
        var challenge = _rig.Issue();

        ((ITrustEpoch)_rig.Engine).Bump("test-revocation");
        var result = await _rig.ProveAsync(FactorId.A, challenge);

        AssertRejectedWithoutVerifier(_rig, result);
    }

    [Fact]
    public async Task ChallengeSurvivingBump_IsRejectedByTheEpochCheckAlone_VerifierNotCalled()
    {
        var challenge = _rig.Issue();
        var survivor = TrustEngineRig.ChallengeEntryOf(_rig.Engine, challenge);

        ((ITrustEpoch)_rig.Engine).Bump("test-revocation");
        TrustEngineRig.PutBack(_rig.Engine, survivor);
        var result = await _rig.ProveAsync(FactorId.A, challenge);

        AssertRejectedWithoutVerifier(_rig, result);
        Assert.Contains(_rig.TrustAudit(), r => r.Detail.Contains("code=challenge_stale_epoch", StringComparison.Ordinal));
    }

    internal static void AssertRejectedWithoutVerifier(TrustEngineRig rig, ProofResult result)
    {
        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(0, rig.A.Calls);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        Assert.Null(result.Operation);
        Assert.Equal(0, rig.Store.GetFactorState(FactorId.A).ConsecutiveFailures);
    }

    [Fact]
    public async Task FactorLockedDuringVerification_DoesNotRaise()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();

        var pending = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        rig.Store.UpdateFactorState(FactorId.A, s => (s with { LockedUntil = rig.Clock.GetUtcNow().AddMinutes(15) }, 0));
        gated.Release();
        var result = await pending;

        Assert.Equal(FactorOutcome.Locked, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
    }

    [Fact]
    public async Task AlarmBecomesDuressDuringVerification_DoesNotRaiseReal()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();

        var pending = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        rig.Store.SetAlarm(new AlarmState(LockdownKind.Duress, "duress", rig.Clock.GetUtcNow()));
        gated.Release();
        var result = await pending;

        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        Assert.Equal(TrustLevel.L2, result.Shown.Level);
    }

    [Fact]
    public async Task EpochBumpedDuringVerification_EntryPutBack_IsRejectedByTheCommitEpochCheckAlone()
    {
        var gated = new GatedFactorVerifier(FactorId.A);
        using var rig = new TrustEngineRig(r => [gated]);
        var challenge = rig.Issue();
        var survivor = TrustEngineRig.ChallengeEntryOf(rig.Engine, challenge);

        var pending = rig.ProveAsync(FactorId.A, challenge);
        await gated.Entered;
        ((ITrustEpoch)rig.Engine).Bump("test-revocation");
        TrustEngineRig.PutBack(rig.Engine, survivor);
        gated.Release();
        var result = await pending;

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
        Assert.Equal(TrustLevel.L0, rig.Engine.Current().Level);
        Assert.Null(result.Operation);
    }

    [Fact]
    public async Task CorruptStore_FailsClosed()
    {
        Directory.CreateDirectory(_rig.Paths.TrustDirectory);
        await File.WriteAllTextAsync(_rig.Paths.TrustDatabasePath, "this is not a sqlite database, at all");

        Assert.Throws<TrustStoreUnavailableException>(() => _rig.Engine.Current());
        await Assert.ThrowsAsync<TrustStoreUnavailableException>(() => _rig.ProveAllAsync(FactorId.A));

        File.Delete(_rig.Paths.TrustDatabasePath);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(_rig.Engine.Peek(_rig.Context.SessionKey));
    }

    [Fact]
    public async Task IssueChallenge_RejectsBidiControlAndOversizeText()
    {
        await Task.CompletedTask;
        string[] hostile =
        [
            "pay \u202E evil", "bell\u0007", "nul\0byte", new string('a', 501), string.Empty, "   ", "line\r\nbreak", "tab\there", "zero\u200Bwidth",
            "bom\uFEFF", "tag\U000E0041", "variation\U000E0100", "lone\uD800surrogate", "\u2028separator", new string('a', 1_000_000),
        ];

        foreach (var text in hostile)
        {
            var ex = Assert.Throws<TrustException>(() => _rig.Engine.IssueChallenge(text));
            Assert.Equal("invalid_transaction_text", ex.Code);
        }

        Assert.Throws<TrustException>(() => _rig.Engine.IssueChallenge(null!));
    }

    [Fact]
    public void IssueChallenge_AcceptsExactly500_NormalizesToNfc_AndIsRandom()
    {
        Assert.Equal(500, _rig.Engine.IssueChallenge(new string('a', 500)).TransactionText.Length);
        var nfd = _rig.Engine.IssueChallenge("cafe\u0301 42,90 \u20AC");
        var other = _rig.Engine.IssueChallenge("cafe\u0301 42,90 \u20AC");

        Assert.Equal("caf\u00E9 42,90 \u20AC", nfd.TransactionText);
        Assert.Equal(32, nfd.Nonce.Length);
        Assert.NotEqual(nfd.ChallengeId, other.ChallengeId);
        Assert.False(nfd.Nonce.Span.SequenceEqual(other.Nonce.Span));
        Assert.Equal(_rig.Clock.GetUtcNow(), nfd.IssuedAt);
        Assert.Equal(_rig.Clock.GetUtcNow() + TrustDefaults.ChallengeLifetime, nfd.ExpiresAt);
        Assert.Equal(Place.Casa, nfd.Place);
        Assert.Equal(32, nfd.ChallengeId.Length);
    }

    [Fact]
    public async Task AuditFailure_LevelDoesNotRise()
    {
        var challenge = _rig.Issue();
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        await Assert.ThrowsAnyAsync<Exception>(() => _rig.ProveAsync(FactorId.A, challenge));

        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(_rig.Engine.Peek(_rig.Context.SessionKey));
    }

    [Fact]
    public async Task AuditRecords_HoldNoCodeNoPayloadNoTransactionText()
    {
        var challenge = _rig.Issue();
        var result = await _rig.Engine.SubmitProofAsync(new FactorProof(FactorId.A, challenge.ChallengeId, "Zq7!Xk"u8.ToArray()), CancellationToken.None);
        Assert.Equal(TrustLevel.L2, result.Session.Level);

        var audit = TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath);
        Assert.DoesNotContain("Zq7!Xk", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("42.90", audit, StringComparison.Ordinal);
        Assert.DoesNotContain(_rig.Context.SessionKey, audit, StringComparison.Ordinal);
        Assert.Contains(Sha256Hex(TrustEngineRig.Text), audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Peek_ByKey_NullWhenUnknownOrExpired()
    {
        Assert.Null(_rig.Engine.Peek("nobody"));
        await _rig.ProveAllAsync(FactorId.A);

        var peeked = _rig.Engine.Peek("session-test");
        Assert.NotNull(peeked);
        Assert.Equal(TrustLevel.L2, peeked.Level);
        Assert.Equal(Place.Casa, peeked.Place);

        _rig.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Null(_rig.Engine.Peek("session-test"));
    }

    [Fact]
    public async Task SessionTable_KeepsAtMost64_OldestLeaves()
    {
        for (var i = 0; i <= TrustDefaults.MaxSessions; i++)
        {
            _rig.Context.SessionKey = $"s-{i}";
            await _rig.ProveAllAsync(FactorId.C);
        }

        Assert.Null(_rig.Engine.Peek("s-0"));
        Assert.NotNull(_rig.Engine.Peek("s-1"));
        Assert.NotNull(_rig.Engine.Peek($"s-{TrustDefaults.MaxSessions}"));
    }

    [Fact]
    public async Task ChallengeTable_IsBounded()
    {
        var first = _rig.Issue();
        for (var i = 0; i < 1000; i++)
        {
            _rig.Issue();
        }

        var result = await _rig.ProveAsync(FactorId.A, first);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(result.Results).Outcome);
    }

    [Fact]
    public async Task SixteenConcurrentConsumers_OnlyOneWins()
    {
        var operation = (await _rig.ProveAllAsync(FactorId.A)).Operation!;

        var wins = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => _rig.Engine.TryConsumeOperationProof(operation))));

        Assert.Equal(1, wins.Count(w => w));
    }

    [Fact]
    public async Task EnrollmentChallenge_AcceptsOnlyItsFactor_RaisesNothing()
    {
        _rig.Settings.EnabledFactors = FactorSet.Of(FactorId.A);
        var challenge = _rig.Engine.IssueEnrollmentChallenge(FactorId.B);

        var other = await _rig.ProveAsync(FactorId.A, challenge);
        var enrolled = await _rig.ProveAsync(FactorId.B, challenge);

        Assert.Equal(FactorOutcome.Rejected, Assert.Single(other.Results).Outcome);
        Assert.Equal(FactorOutcome.Verified, Assert.Single(enrolled.Results).Outcome);
        Assert.Equal(0, _rig.A.Calls);
        Assert.Equal(1, _rig.B.Calls);
        Assert.Equal(TrustLevel.L0, _rig.Engine.Current().Level);
        Assert.Null(enrolled.Operation);
    }

    [Fact]
    public void Epochs_MoveOnlyThroughTheirOwnDoors()
    {
        var epoch = (ITrustEpoch)_rig.Engine;

        epoch.Bump("rules-activated");
        Assert.Equal(1, _rig.Engine.SecurityEpoch);
        Assert.Equal(0, _rig.Engine.DuressEpoch);

        epoch.BumpDuress();
        Assert.Equal(1, _rig.Engine.SecurityEpoch);
        Assert.Equal(1, _rig.Engine.DuressEpoch);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.epoch");
    }

    [Fact]
    public void NoPublicMemberRaisesLevelExceptSubmitProof()
    {
        string[] engineMembers = ["Current", "Shown", "IssueChallenge", "SubmitProofAsync", "ApplySignal", "TryConsumeOperationProof", "Peek", "get_SecurityEpoch", "get_DuressEpoch"];
        Assert.Equal(engineMembers.Order(), typeof(ITrustEngine).GetMethods().Select(m => m.Name).Order());
        Assert.Equal(["Suspect"], typeof(IIdentitySuspicion).GetMethods().Select(m => m.Name));

        var methods = typeof(ITrustEngine).GetMethods().Concat(typeof(IIdentitySuspicion).GetMethods()).ToList();
        foreach (var method in methods)
        {
            foreach (var parameter in method.GetParameters())
            {
                Assert.NotEqual(typeof(Place), parameter.ParameterType);
                Assert.NotEqual(typeof(TrustSnapshot), parameter.ParameterType);
                Assert.False(parameter.Name!.Contains("session", StringComparison.OrdinalIgnoreCase) && method.Name != "Peek", $"{method.Name} takes a session key");
            }
        }

        Assert.False(typeof(ITrustEpoch).IsVisible);
        var concrete = typeof(TrustEngine).GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(m => m.Name).ToList();
        Assert.DoesNotContain("Bump", concrete);
        Assert.DoesNotContain("BumpDuress", concrete);
        var hidden = typeof(TrustEngine).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance).Select(m => m.Name).ToList();
        Assert.Contains("Ryzhuk.Assistant.Core.Security.Trust.ITrustEpoch.Bump", hidden);
        Assert.Contains("Ryzhuk.Assistant.Core.Security.Trust.ITrustEpoch.BumpDuress", hidden);
        Assert.DoesNotContain(typeof(TrustEngine).GetMethods(BindingFlags.Public | BindingFlags.Instance), m => m.Name == "IssueEnrollmentChallenge");

        foreach (var type in typeof(TrustEngine).Assembly.GetExportedTypes())
        {
            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.All(ctor.GetParameters(), p => Assert.True(p.ParameterType.IsVisible, $"{type.Name} has a public constructor with a non-public parameter"));
            }
        }
    }

    [Fact]
    public void TrustRecords_HaveNoPublicConstructorOrSetter()
    {
        foreach (var type in new[] { typeof(ProofChallenge), typeof(TrustSnapshot), typeof(OperationProof) })
        {
            Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            Assert.All(type.GetProperties(), p => Assert.Null(p.SetMethod));
            Assert.DoesNotContain(type.GetMethods(), m => m.Name == "<Clone>$");
            Assert.True(type.IsSealed);
        }
    }

    [Fact]
    public void AlertSink_PublishesHighRiskEvent_AfterTheAuditRecord()
    {
        var events = new AssistantEventBus();
        var sink = new EventBusTrustAlertSink(_rig.Audit, events, _rig.Clock);

        sink.Raise(new TrustAlert(TrustAlertKind.Suspicion, "trust.suspicion", "lost laptop", _rig.Clock.GetUtcNow()));

        var published = Assert.Single(events.GetRecent());
        Assert.Equal("rz.assistant.trust.alert", published.Type);
        Assert.Equal(EventRisk.High, published.RzRisk);
        Assert.Contains(_rig.TrustAudit(), r => r.Action == "trust.alert");
    }

    [Fact]
    public void AlertSink_AuditFailure_PublishesNothing()
    {
        var events = new AssistantEventBus();
        var sink = new EventBusTrustAlertSink(_rig.Audit, events, _rig.Clock);
        TestDirectories.ReplaceFileWithDirectory(_rig.Paths.AuditLogPath);

        Assert.ThrowsAny<Exception>(() => sink.Raise(new TrustAlert(TrustAlertKind.Suspicion, "trust.suspicion", "x", _rig.Clock.GetUtcNow())));

        Assert.Empty(events.GetRecent());
    }

    private sealed class ThrowingVerifier(FactorId factor) : IFactorVerifier
    {
        public FactorId Factor { get; } = factor;

        public ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct) => throw new InvalidOperationException("verifier fault");
    }

    private sealed class MislabelledVerifier(FactorId registeredAs, FactorId answersFor) : IFactorVerifier
    {
        public FactorId Factor { get; } = registeredAs;

        public ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct) =>
            ValueTask.FromResult(new FactorVerification(answersFor, FactorOutcome.Verified));
    }
}
