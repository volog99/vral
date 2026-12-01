using System.Text;
using Ryzhuk.Assistant.Core.Security.Trust;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

internal sealed class InMemoryTotpSeedStore(byte[]? seed, bool available = true) : ITotpSeedStore
{
    public byte[]? Handed { get; private set; }

    public bool Throws { get; set; }

    public bool IsAvailable => available;

    public ValueTask<byte[]?> ReadSeedAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Throws)
        {
            throw new InvalidOperationException("vault down");
        }

        Handed = seed?.ToArray();
        return ValueTask.FromResult(Handed);
    }

    public ValueTask WriteSeedAsync(ReadOnlyMemory<byte> value, CancellationToken ct) => ValueTask.CompletedTask;
}

public sealed class TotpFactorVerifierTests : IDisposable
{
    private static readonly byte[] Seed = Encoding.ASCII.GetBytes("12345678901234567890");
    private readonly string _root = TrustTestPaths.NewRoot();
    private readonly MutableClock _clock = new();
    private readonly TrustStore _store;
    private readonly InMemoryTotpSeedStore _seeds = new(Seed);
    private readonly TotpFactorVerifier _verifier;

    public TotpFactorVerifierTests()
    {
        _store = new TrustStore(new AssistantDataPaths(_root), _clock);
        _verifier = new TotpFactorVerifier(_seeds, _store, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private long Step => Totp.StepAt(_clock.GetUtcNow());

    private string CodeAt(long step) => Totp.Compute(Seed, step);

    // A six-digit code that is not valid for the current step or its two neighbours.
    private string WrongCode()
    {
        var valid = new[] { CodeAt(Step - 1), CodeAt(Step), CodeAt(Step + 1) };
        for (var i = 0; ; i++)
        {
            var candidate = i.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            if (!valid.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private static ProofChallenge Challenge(DateTimeOffset now) =>
        new("challenge-1", "Pay 42.90 EUR to ACME", new byte[32], Place.Casa, now, now.AddMinutes(2));

    private ValueTask<FactorVerification> Verify(string code, TotpFactorVerifier? verifier = null, CancellationToken ct = default) =>
        VerifyBytes(Encoding.UTF8.GetBytes(code), verifier, ct);

    private ValueTask<FactorVerification> VerifyBytes(byte[] payload, TotpFactorVerifier? verifier = null, CancellationToken ct = default) =>
        (verifier ?? _verifier).VerifyAsync(Challenge(_clock.GetUtcNow()), new FactorProof(FactorId.C, "challenge-1", payload), ct);

    [Fact]
    public async Task CorrectCode_IsVerified_AndStoresTheStep()
    {
        var result = await Verify(CodeAt(Step));

        Assert.Equal(new FactorVerification(FactorId.C, FactorOutcome.Verified), result);
        var state = _store.GetFactorState(FactorId.C);
        Assert.Equal(Step, state.LastAcceptedStep);
        Assert.Equal(0, state.ConsecutiveFailures);
    }

    [Fact]
    public async Task SameCodeTwice_SecondIsRejected()
    {
        var code = CodeAt(Step);

        Assert.Equal(FactorOutcome.Verified, (await Verify(code)).Outcome);
        Assert.Equal(FactorOutcome.Rejected, (await Verify(code)).Outcome);
    }

    [Fact]
    public async Task FifthWrongCode_NamesTheLockAndEarlierErrorsDoNot()
    {
        var wrong = WrongCode();
        for (var i = 0; i < 4; i++)
        {
            Assert.Null((await Verify(wrong)).LockedUntil);
        }

        var fifth = await Verify(wrong);

        Assert.Equal(FactorOutcome.Rejected, fifth.Outcome);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(15), fifth.LockedUntil);
    }

    [Fact]
    public async Task SixthAttemptAfterFiveErrors_IsLocked()
    {
        var wrong = WrongCode();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(FactorOutcome.Rejected, (await Verify(wrong)).Outcome);
        }

        var lockedAt = _clock.GetUtcNow();
        var sixth = await Verify(CodeAt(Step));

        Assert.Equal(FactorOutcome.Locked, sixth.Outcome);
        Assert.Equal(lockedAt.AddMinutes(15), sixth.LockedUntil);
        Assert.Equal(-1, _store.GetFactorState(FactorId.C).LastAcceptedStep);
    }

    [Fact]
    public async Task AfterLockout_CorrectCodeIsVerified()
    {
        await LockAsync();

        _clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(FactorOutcome.Verified, (await Verify(CodeAt(Step))).Outcome);
    }

    [Fact]
    public async Task OneTickBeforeLockoutEnds_IsStillLocked()
    {
        await LockAsync();

        _clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromMilliseconds(1));

        Assert.Equal(FactorOutcome.Locked, (await Verify(CodeAt(Step))).Outcome);
    }

    [Fact]
    public async Task AfterLockoutExpires_FiveMoreErrors_LockAgain()
    {
        await LockAsync();
        _clock.Advance(TimeSpan.FromMinutes(16));

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(FactorOutcome.Rejected, (await Verify(WrongCode())).Outcome);
        }

        Assert.Equal(FactorOutcome.Locked, (await Verify(CodeAt(Step))).Outcome);
    }

    [Fact]
    public async Task SuccessResetsErrorCount()
    {
        for (var i = 0; i < 4; i++)
        {
            await Verify(WrongCode());
        }

        Assert.Equal(FactorOutcome.Verified, (await Verify(CodeAt(Step))).Outcome);
        Assert.Equal(0, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
        _clock.Advance(TimeSpan.FromSeconds(90));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(FactorOutcome.Rejected, (await Verify(WrongCode())).Outcome);
        }

        Assert.Equal(4, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
    }

    [Fact]
    public async Task PreviousAndNextStep_AreAccepted_TwoStepsAway_Rejected()
    {
        var step = Step;

        Assert.Equal(FactorOutcome.Rejected, (await Verify(CodeAt(step - 2))).Outcome);
        Assert.Equal(FactorOutcome.Rejected, (await Verify(CodeAt(step + 2))).Outcome);
        Assert.Equal(FactorOutcome.Verified, (await Verify(CodeAt(step - 1))).Outcome);

        using var other = new TotpFixture();
        Assert.Equal(FactorOutcome.Verified, (await other.Verify(other.CodeAt(other.Step + 1))).Outcome);
    }

    [Fact]
    public async Task ClockMovedBack_DoesNotReopenUsedStep()
    {
        var used = CodeAt(Step);
        Assert.Equal(FactorOutcome.Verified, (await Verify(used)).Outcome);

        _clock.Advance(TimeSpan.FromSeconds(-90));

        Assert.Equal(FactorOutcome.Rejected, (await Verify(used)).Outcome);
        Assert.Equal(FactorOutcome.Rejected, (await Verify(CodeAt(Step))).Outcome);
        Assert.Equal(FactorOutcome.Rejected, (await Verify(CodeAt(Step + 1))).Outcome);
    }

    [Fact]
    public async Task Lockout_SurvivesNewVerifierInstance()
    {
        await LockAsync();
        var fresh = new TotpFactorVerifier(new InMemoryTotpSeedStore(Seed), _store, _clock);

        var result = await Verify(CodeAt(Step), fresh);

        Assert.Equal(FactorOutcome.Locked, result.Outcome);
    }

    [Fact]
    public async Task SameCodeFromSixteenCallers_IsAcceptedOnce()
    {
        var code = CodeAt(Step);
        using var start = new Barrier(16);
        var tasks = Enumerable.Range(0, 16).Select(_ => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            return Verify(code).AsTask().GetAwaiter().GetResult().Outcome;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var outcomes = await Task.WhenAll(tasks);

        Assert.Equal(1, outcomes.Count(o => o == FactorOutcome.Verified));
        Assert.All(outcomes.Where(o => o != FactorOutcome.Verified), o => Assert.True(o is FactorOutcome.Rejected or FactorOutcome.Locked, $"unexpected outcome {o}"));
        Assert.Equal(Step, _store.GetFactorState(FactorId.C).LastAcceptedStep);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12 456")]
    [InlineData("١٢٣٤٥٦")]
    [InlineData("12345\0")]
    [InlineData("\0\0\0\0\0\0")]
    [InlineData("+12345")]
    public async Task NonDigitOrWrongLengthPayload_IsRejected(string payload)
    {
        var result = await Verify(payload);

        Assert.Equal(FactorOutcome.Rejected, result.Outcome);
        Assert.Equal(1, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
    }

    [Fact]
    public async Task OversizeAndInvalidUtf8Payload_IsRejected()
    {
        Assert.Equal(FactorOutcome.Rejected, (await VerifyBytes(new byte[4096])).Outcome);
        Assert.Equal(FactorOutcome.Rejected, (await VerifyBytes([0xFF, 0xFE, 0x31, 0x32, 0x33, 0x34])).Outcome);
    }

    [Fact]
    public async Task UnavailableSeedStore_GivesUnavailable_ForCorrectAndWrongCodeAlike()
    {
        var down = new TotpFactorVerifier(new InMemoryTotpSeedStore(Seed, available: false), _store, _clock);
        var noSeed = new TotpFactorVerifier(new InMemoryTotpSeedStore(null), _store, _clock);
        var broken = new TotpFactorVerifier(new InMemoryTotpSeedStore(Seed) { Throws = true }, _store, _clock);
        var empty = new TotpFactorVerifier(new InMemoryTotpSeedStore([]), _store, _clock);

        foreach (var verifier in new[] { down, noSeed, broken, empty })
        {
            Assert.Equal(FactorOutcome.Unavailable, (await Verify(CodeAt(Step), verifier)).Outcome);
            Assert.Equal(FactorOutcome.Unavailable, (await Verify(WrongCode(), verifier)).Outcome);
        }

        Assert.Equal(0, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
        Assert.Equal(-1, _store.GetFactorState(FactorId.C).LastAcceptedStep);
    }

    [Fact]
    public async Task RevokedFactor_GivesDisabled()
    {
        _store.UpdateFactorState(FactorId.C, s => (s with { RevokedAt = _clock.GetUtcNow() }, 0));

        Assert.Equal(FactorOutcome.Disabled, (await Verify(CodeAt(Step))).Outcome);
        Assert.Equal(FactorOutcome.Disabled, (await Verify(WrongCode())).Outcome);
        Assert.Equal(-1, _store.GetFactorState(FactorId.C).LastAcceptedStep);
        Assert.Equal(0, _store.GetFactorState(FactorId.C).ConsecutiveFailures);
    }

    [Fact]
    public async Task ProductionDefault_IsUnavailableUntilVault()
    {
        var seeds = new UnavailableTotpSeedStore();
        var verifier = new TotpFactorVerifier(seeds, _store, _clock);

        Assert.False(seeds.IsAvailable);
        Assert.Null(await seeds.ReadSeedAsync(CancellationToken.None));
        await Assert.ThrowsAsync<TrustException>(async () => await seeds.WriteSeedAsync(Seed, CancellationToken.None));
        Assert.Equal(FactorOutcome.Unavailable, (await Verify(CodeAt(Step), verifier)).Outcome);
    }

    [Fact]
    public async Task SeedCopy_IsZeroedAfterEveryUse()
    {
        await Verify(CodeAt(Step));
        Assert.All(_seeds.Handed!, b => Assert.Equal(0, b));

        await Verify(WrongCode());
        Assert.All(_seeds.Handed!, b => Assert.Equal(0, b));

        _store.UpdateFactorState(FactorId.C, s => (s with { RevokedAt = _clock.GetUtcNow() }, 0));
        await Verify(CodeAt(Step));
        Assert.All(_seeds.Handed!, b => Assert.Equal(0, b));
        Assert.Equal(Seed, Encoding.ASCII.GetBytes("12345678901234567890"));
    }

    [Fact]
    public async Task CancelledToken_ThrowsForCorrectAndWrongCodeAlike_AndChangesNoState()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Verify(CodeAt(Step), ct: cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Verify(WrongCode(), ct: cts.Token));

        var state = _store.GetFactorState(FactorId.C);
        Assert.Equal(0, state.ConsecutiveFailures);
        Assert.Equal(-1, state.LastAcceptedStep);
    }

    [Fact]
    public async Task TimeComesOnlyFromTheInjectedClock()
    {
        // A step far from the real wall clock verifies because only the injected clock counts.
        _clock.Set(new DateTimeOffset(2001, 9, 9, 1, 46, 49, TimeSpan.Zero));

        Assert.Equal(FactorOutcome.Verified, (await Verify(CodeAt(Step))).Outcome);
        Assert.Equal(Totp.StepAt(new DateTimeOffset(2001, 9, 9, 1, 46, 49, TimeSpan.Zero)), _store.GetFactorState(FactorId.C).LastAcceptedStep);
    }

    [Fact]
    public async Task EngineWithTotpVerifier_ReplayIsRejected_AndLockRaisesFactorLockedAlert()
    {
        using var rig = new TrustEngineRig(r => [new TotpFactorVerifier(new InMemoryTotpSeedStore(Seed), r.Store, r.Clock)]);
        rig.Context.Place = Place.Casa;

        async Task<FactorOutcome> Submit(string code)
        {
            var challenge = rig.Issue();
            var result = await rig.Engine.SubmitProofAsync(new FactorProof(FactorId.C, challenge.ChallengeId, Encoding.ASCII.GetBytes(code)), CancellationToken.None);
            return Assert.Single(result.Results).Outcome;
        }

        var step = Totp.StepAt(rig.Clock.GetUtcNow());
        var good = Totp.Compute(Seed, step);
        Assert.Equal(FactorOutcome.Verified, await Submit(good));
        Assert.Equal(TrustLevel.L1, rig.Engine.Current().Level);
        Assert.Equal(FactorOutcome.Rejected, await Submit(good));
        Assert.DoesNotContain(rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.FactorLocked);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(FactorOutcome.Rejected, await Submit("000000" == good ? "000001" : "000000"));
        }

        // The fifth error (the replay above plus four wrong codes) set the lock: the alert is already out (DEC-045).
        var alert = Assert.Single(rig.Alerts.Alerts, a => a.Kind == TrustAlertKind.FactorLocked);
        Assert.DoesNotContain(good, alert.Text, StringComparison.Ordinal);
        Assert.Equal(FactorOutcome.Locked, await Submit(Totp.Compute(Seed, step + 1)));
        Assert.Equal(2, rig.Alerts.Alerts.Count(a => a.Kind == TrustAlertKind.FactorLocked));
    }

    private async Task LockAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            await Verify(WrongCode());
        }
    }

    // A second verifier on its own store and clock, for cases that need a pristine state inside one test.
    private sealed class TotpFixture : IDisposable
    {
        private readonly string _root = TrustTestPaths.NewRoot();
        private readonly MutableClock _clock = new();
        private readonly TotpFactorVerifier _verifier;

        public TotpFixture() =>
            _verifier = new TotpFactorVerifier(new InMemoryTotpSeedStore(Seed), new TrustStore(new AssistantDataPaths(_root), _clock), _clock);

        public long Step => Totp.StepAt(_clock.GetUtcNow());

        public string CodeAt(long step) => Totp.Compute(Seed, step);

        public ValueTask<FactorVerification> Verify(string code) =>
            _verifier.VerifyAsync(Challenge(_clock.GetUtcNow()), new FactorProof(FactorId.C, "challenge-1", Encoding.ASCII.GetBytes(code)), CancellationToken.None);

        public void Dispose() => TestDirectories.DeleteRecursive(_root);
    }
}
