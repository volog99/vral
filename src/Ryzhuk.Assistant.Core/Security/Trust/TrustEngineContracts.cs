namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>
/// A session's trust at one instant. A class, not a record (no <c>with</c> copy that would bypass the constructor): the constructor is
/// <c>internal</c>, so only the engine creates snapshots; a caller can read one but never state a level, place or session.
/// </summary>
public sealed class TrustSnapshot
{
    internal TrustSnapshot(string sessionKey, Place place, TrustLevel level, FactorSet factors, DateTimeOffset? expiresAt, bool freshProofRequired, LockdownKind lockdown)
    {
        ArgumentNullException.ThrowIfNull(sessionKey);
        SessionKey = sessionKey;
        Place = place;
        Level = level;
        Factors = factors;
        ExpiresAt = expiresAt;
        FreshProofRequired = freshProofRequired;
        Lockdown = lockdown;
    }

    public string SessionKey { get; }

    public Place Place { get; }

    public TrustLevel Level { get; }

    public FactorSet Factors { get; }

    public DateTimeOffset? ExpiresAt { get; }

    public bool FreshProofRequired { get; }

    public LockdownKind Lockdown { get; }
}

/// <summary>What a proven challenge authorizes, once: only the engine creates it and <see cref="ITrustEngine.TryConsumeOperationProof"/> accepts it once.</summary>
public sealed class OperationProof
{
    internal OperationProof(string challengeId, string sessionKey, string transactionTextSha256, FactorSet factors, Place place, DateTimeOffset verifiedAt)
    {
        ArgumentNullException.ThrowIfNull(challengeId);
        ArgumentNullException.ThrowIfNull(sessionKey);
        ArgumentNullException.ThrowIfNull(transactionTextSha256);
        ChallengeId = challengeId;
        SessionKey = sessionKey;
        TransactionTextSha256 = transactionTextSha256;
        Factors = factors;
        Place = place;
        VerifiedAt = verifiedAt;
    }

    public string ChallengeId { get; }

    public string SessionKey { get; }

    public string TransactionTextSha256 { get; }

    public FactorSet Factors { get; }

    public Place Place { get; }

    public DateTimeOffset VerifiedAt { get; }
}

public sealed record ProofResult(TrustSnapshot Session, TrustSnapshot Shown, IReadOnlyList<FactorVerification> Results, OperationProof? Operation);

public enum RiskSignalKind
{
    Normal,
    NewDevice,
    NewNetwork,
    IntegrityFailed,
}

public sealed record RiskSignal(RiskSignalKind Kind, string ReasonCode);

/// <summary>The request the engine acts for. Its only implementation lives in the Api (TRUST10); without an HTTP request: Sconosciuto, ephemeral, no request id.</summary>
public interface ITrustRequestContext
{
    string SessionKey { get; }

    Place Place { get; }

    bool IsEphemeral { get; }

    /// <summary>128 random bits the server makes per request, never taken from a header; null outside a request.</summary>
    string? RequestId { get; }
}

/// <summary>Durations and enabled factors; TRUST8 binds it to the signed rules.</summary>
public interface ITrustSettingsSource
{
    TrustDurations Durations { get; }

    FactorSet EnabledFactors { get; }
}

public interface ITrustEngine
{
    /// <summary>The trust for decisions: real values only.</summary>
    TrustSnapshot Current();

    /// <summary>The trust for the client: under duress the values a true proof would have given (VO-21).</summary>
    TrustSnapshot Shown();

    /// <exception cref="TrustException"><c>invalid_transaction_text</c>.</exception>
    ProofChallenge IssueChallenge(string transactionText);

    ValueTask<ProofResult> SubmitProofAsync(FactorProof proof, CancellationToken ct);

    /// <summary>Only lowers.</summary>
    void ApplySignal(RiskSignal signal);

    /// <summary>True once, and only when every field equals the engine's own record.</summary>
    bool TryConsumeOperationProof(OperationProof proof);

    /// <summary>Reads a session by key without a request (streams); null when absent or expired. Never raises a level.</summary>
    TrustSnapshot? Peek(string sessionKey);

    /// <summary>+1 on suspicion, red alarm, factor revocation and rule activation (Shadow to Enforce included); never on duress (VO-21).</summary>
    long SecurityEpoch { get; }

    /// <summary>+1 on every duress and on nothing else; read only by the flows, never shown to the client or in /status.</summary>
    long DuressEpoch { get; }
}

/// <summary>identity.suspect(reason) (VO-18).</summary>
public interface IIdentitySuspicion
{
    void Suspect(string reason, string reporter);
}

public enum TrustAlertKind
{
    Suspicion,
    SensitiveAccess,
    PendingStarted,
    PendingHalfway,
    PendingEnded,
    PendingCancelled,
    PendingFailed,
    RedAlarm,
    RedAlarmClosed,
    RulesTampered,
    FactorLocked,
    CheckUnavailable,
}

public sealed record TrustAlert(TrustAlertKind Kind, string Code, string Text, DateTimeOffset At);

/// <summary>A visible notice (PC and Telegram).</summary>
public interface ITrustAlertSink
{
    void Raise(TrustAlert alert);
}

public sealed class TrustException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// Epoch bumps for the trust components inside Core (TRUST7 alarms, TRUST8 rule changes). Internal on purpose and implemented
/// explicitly by the engine: no public <c>Bump</c> exists for the Api to resolve; a user casts <c>(ITrustEpoch)engine</c> inside Core.
/// </summary>
internal interface ITrustEpoch
{
    void Bump(string reason);

    void BumpDuress();
}
