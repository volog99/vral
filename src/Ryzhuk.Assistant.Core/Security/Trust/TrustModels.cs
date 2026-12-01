namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Trust level of a session (VO-01): L0 is "nothing proven"; a level expires back to L0 (VO-07).</summary>
public enum TrustLevel
{
    L0 = 0,
    L1 = 1,
    L2 = 2,
    L3 = 3,
}

/// <summary>
/// Where a request comes from. Only the trust subsystem computes it; a caller never supplies it (VO-02, VO-23).
/// The zero value is <see cref="Sconosciuto"/> so an unset field never means <see cref="Casa"/>. The digest hashes the member
/// name, never the number: keep the names.
/// </summary>
public enum Place
{
    Sconosciuto = 0,
    Casa = 1,
    Fuori = 2,
}

/// <summary>The proof factors. No personal datum is ever a factor (VO-03): the catalog is exactly A, B, C.</summary>
public enum FactorId
{
    A,
    B,
    C,
}

/// <summary>A set of verified factors (one bit per <see cref="FactorId"/>); bits outside the catalog are never set by this API.</summary>
public readonly record struct FactorSet(byte Mask)
{
    private const byte KnownBits = 0b111;

    public static FactorSet None => default;

    public static FactorSet Of(params FactorId[] factors)
    {
        var set = None;
        foreach (var factor in factors)
        {
            set = set.With(factor);
        }

        return set;
    }

    public bool Has(FactorId f) => IsKnown(f) && (Mask & Bit(f)) != 0;

    public bool Contains(FactorSet other) => (other.Mask & KnownBits & ~Mask) == 0;

    public FactorSet With(FactorId f)
    {
        if (!IsKnown(f))
        {
            throw new ArgumentOutOfRangeException(nameof(f), f, "Unknown factor.");
        }

        return new FactorSet((byte)(Mask | Bit(f)));
    }

    /// <summary>Fixed order A, B, C joined by '+'; empty for <see cref="None"/>.</summary>
    public override string ToString()
    {
        var self = this;
        return string.Join('+', Enum.GetValues<FactorId>().Where(self.Has).Select(f => f.ToString()));
    }

    /// <summary>Accepts only "A", "B", "C" (exact case, no spaces, no repeats) joined by '+'; the empty text is <see cref="None"/>.</summary>
    public static bool TryParse(string? text, out FactorSet set)
    {
        set = None;
        if (text is null)
        {
            return false;
        }

        if (text.Length == 0)
        {
            return true;
        }

        var parsed = None;
        foreach (var part in text.Split('+'))
        {
            if (part is not ("A" or "B" or "C"))
            {
                return false;
            }

            var factor = Enum.Parse<FactorId>(part);
            if (parsed.Has(factor))
            {
                return false;
            }

            parsed = parsed.With(factor);
        }

        set = parsed;
        return true;
    }

    private static bool IsKnown(FactorId f) => Enum.IsDefined(f);

    private static int Bit(FactorId f) => 1 << (int)f;
}

/// <summary>Default durations, limits and thresholds of the trust engine (plan Global Constraints, spec section 10).</summary>
public static class TrustDefaults
{
    public static readonly TimeSpan L3Lifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan L2Lifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan L1Lifetime = TimeSpan.FromHours(8);

    /// <summary>Factor C: this many consecutive errors lock it for <see cref="CLockout"/>.</summary>
    public const int CMaxConsecutiveErrors = 5;

    public static readonly TimeSpan CLockout = TimeSpan.FromMinutes(15);

    /// <summary>Red alarm: this many failed proofs inside <see cref="RedAlarmWindow"/> (sliding, all factors).</summary>
    public const int RedAlarmFailures = 10;

    public static readonly TimeSpan RedAlarmWindow = TimeSpan.FromHours(1);

    public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(2);

    public const int MaxTransactionText = 500;
    public const int MaxReason = 500;
    public const int MaxSessions = 64;
}

/// <summary>How long a level lasts before the session returns to L0.</summary>
public sealed record TrustDurations(TimeSpan L3, TimeSpan L2, TimeSpan L1)
{
    public static TrustDurations Default { get; } = new(TrustDefaults.L3Lifetime, TrustDefaults.L2Lifetime, TrustDefaults.L1Lifetime);

    /// <summary>The lifetime of <paramref name="level"/>; L0 and any unknown level last zero (fail closed).</summary>
    public TimeSpan For(TrustLevel level) => level switch
    {
        TrustLevel.L3 => L3,
        TrustLevel.L2 => L2,
        TrustLevel.L1 => L1,
        _ => TimeSpan.Zero,
    };
}

/// <summary>
/// A challenge the phone signs. A class, not a record: no <c>with</c> copy that would bypass the constructor; the constructor is
/// <c>internal</c> so only the engine issues challenges, and every property is get-only.
/// </summary>
public sealed class ProofChallenge
{
    internal ProofChallenge(string challengeId, string transactionText, ReadOnlyMemory<byte> nonce, Place place, DateTimeOffset issuedAt, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(challengeId);
        ArgumentNullException.ThrowIfNull(transactionText);
        ChallengeId = challengeId;
        TransactionText = transactionText;
        Nonce = nonce.ToArray();
        Place = place;
        IssuedAt = issuedAt;
        ExpiresAt = expiresAt;
    }

    public string ChallengeId { get; }

    public string TransactionText { get; }

    public ReadOnlyMemory<byte> Nonce { get; }

    public Place Place { get; }

    public DateTimeOffset IssuedAt { get; }

    public DateTimeOffset ExpiresAt { get; }
}

/// <summary>A proof for one factor (C: six ASCII digits; A and B: defined by their own sub-plans).</summary>
public sealed record FactorProof(FactorId Factor, string ChallengeId, ReadOnlyMemory<byte> Payload);

public enum FactorOutcome
{
    Verified,
    Rejected,
    Locked,
    Disabled,
    Unavailable,
}

public sealed record FactorVerification(FactorId Factor, FactorOutcome Outcome, bool Duress = false, string? DeviceId = null, DateTimeOffset? LockedUntil = null);

/// <summary>Verifies one factor; implementations live only in <c>Ryzhuk.Assistant.Core.Security.Trust</c> (architecture test).</summary>
public interface IFactorVerifier
{
    FactorId Factor { get; }

    ValueTask<FactorVerification> VerifyAsync(ProofChallenge challenge, FactorProof proof, CancellationToken ct);
}
