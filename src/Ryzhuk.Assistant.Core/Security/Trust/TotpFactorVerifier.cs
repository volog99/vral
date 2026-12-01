using System.Security.Cryptography;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// Factor C. The seed is read (async) before the database transaction; lock check, comparison, replay check and the state write
/// are one synchronous <see cref="TrustStore.UpdateFactorState{T}"/> callback, so concurrent callers are serialized by the database
/// and a code is accepted once. The outcome never depends on whether the secret was right except Verified versus Rejected: an
/// unavailable seed store, a revoked factor and a cancellation are decided before the code is looked at.
/// </summary>
public sealed class TotpFactorVerifier(ITotpSeedStore seeds, TrustStore store, TimeProvider time) : IFactorVerifier
{
    public const int MaxConsecutiveFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public FactorId Factor => FactorId.C;

    public async ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ct.ThrowIfCancellationRequested();
        if (!seeds.IsAvailable)
        {
            return new FactorVerification(FactorId.C, FactorOutcome.Unavailable);
        }

        byte[]? seed;
        try
        {
            seed = await seeds.ReadSeedAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new FactorVerification(FactorId.C, FactorOutcome.Unavailable);
        }

        if (seed is null || seed.Length == 0)
        {
            return new FactorVerification(FactorId.C, FactorOutcome.Unavailable);
        }

        try
        {
            var payload = proof.Payload;
            return store.UpdateFactorState(FactorId.C, state => Decide(state, seed, payload.Span));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    private (FactorState Next, FactorVerification Result) Decide(FactorState state, byte[] seed, ReadOnlySpan<byte> payload)
    {
        var now = time.GetUtcNow();
        if (state.RevokedAt is not null)
        {
            return (state, new FactorVerification(FactorId.C, FactorOutcome.Disabled));
        }

        if (state.LockedUntil is { } until && now < until)
        {
            return (state, new FactorVerification(FactorId.C, FactorOutcome.Locked, LockedUntil: until));
        }

        if (MatchStep(seed, payload, Totp.StepAt(now), state.LastAcceptedStep) is { } step)
        {
            return (state with { ConsecutiveFailures = 0, LockedUntil = null, LastAcceptedStep = step }, new FactorVerification(FactorId.C, FactorOutcome.Verified));
        }

        var failures = state.ConsecutiveFailures + 1;
        // The error that sets the lock is still a rejection, but it names the lock so the engine can alert at once (DEC-045).
        return failures >= MaxConsecutiveFailures
            ? (state with { ConsecutiveFailures = 0, LockedUntil = now + LockDuration }, new FactorVerification(FactorId.C, FactorOutcome.Rejected, LockedUntil: now + LockDuration))
            : (state with { ConsecutiveFailures = failures, LockedUntil = null }, new FactorVerification(FactorId.C, FactorOutcome.Rejected));
    }

    /// <summary>The highest step in <c>now-1..now+1</c> above <paramref name="lastAccepted"/> whose code equals the payload; all three are always compared.</summary>
    private static long? MatchStep(byte[] seed, ReadOnlySpan<byte> payload, long current, long lastAccepted)
    {
        if (payload.Length != Totp.Digits || payload.IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0)
        {
            return null;
        }

        long? match = null;
        Span<byte> expected = stackalloc byte[Totp.Digits];
        for (var step = current - 1; step <= current + 1; step++)
        {
            var code = Totp.Compute(seed, step);
            for (var i = 0; i < Totp.Digits; i++)
            {
                expected[i] = (byte)code[i];
            }

            if (CryptographicOperations.FixedTimeEquals(payload, expected) && step > lastAccepted)
            {
                match = step;
            }
        }

        CryptographicOperations.ZeroMemory(expected);
        return match;
    }
}
