namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Lockdown kind of the owner-verification engine; persisted by name, never by number.</summary>
public enum LockdownKind
{
    None,
    Duress,
    RedAlarm,
}

/// <summary>Life cycle of a delayed change; <see cref="Waiting"/> (the zero value) is the only state that may still be cancelled or applied.</summary>
public enum PendingState
{
    Waiting,
    Applied,
    Cancelled,
    Failed,
}

/// <summary>Per-factor counters: consecutive failures, lock end, last accepted time step (-1 = none), enrolled device and revocation.</summary>
public sealed record FactorState(FactorId Factor, int ConsecutiveFailures, DateTimeOffset? LockedUntil, long LastAcceptedStep,
    string? DeviceId, DateTimeOffset? RevokedAt);

/// <summary>The single alarm row: kind, a reason code and when it started. No free text, no secret.</summary>
public sealed record AlarmState(LockdownKind Kind, string? ReasonCode, DateTimeOffset? Since);

/// <summary>One signed version of the zone rules. <c>PrevBodySha256</c> is the <c>BodySha256</c> of the previous seq ("" only for seq 1).</summary>
public sealed record SignedRuleSet(long Seq, string PrevBodySha256, string BodyJson, string BodySha256, string Signature, string KeyId,
    DateTimeOffset CreatedAt, string? ProofRef);

/// <summary>A change waiting for its delay to pass (§10): a summary for the owner, the payload and its digest, never a secret.</summary>
public sealed record PendingChange(string Id, string Kind, string Summary, string PayloadJson, string PayloadSha256,
    DateTimeOffset RequestedAt, DateTimeOffset ActivatesAt, PendingState State, bool HalfwayNotified);

/// <summary>The trust database cannot be trusted (unreadable, unknown schema, corrupt row) or a rule chain write is refused; the engine treats it as a fault.</summary>
public sealed class TrustStoreUnavailableException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
