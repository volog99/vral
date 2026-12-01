namespace Ryzhuk.Assistant.Core.Audit.Witness;

/// <summary>The closed set of result codes of the witness (AUDITANCHOR2B); nothing else ever leaves the core.</summary>
public static class AuditWitnessCodes
{
    public const string Ok = "ok";
    public const string NotEnrolled = "not_enrolled";
    public const string BadSignature = "bad_signature";
    public const string BadRequest = "bad_request";
    public const string Conflict = "conflict";
    public const string BadProof = "bad_proof";
    public const string Fork = "fork";
    public const string Unavailable = "unavailable";
}

/// <summary>The first conflicting checkpoint seen at a seq the witness already holds (kept once, never overwritten).</summary>
public sealed record AuditWitnessFork(long Seq, byte[] Head);

/// <summary>
/// The witness state of one SID. <see cref="Origin"/>, <see cref="KeyName"/> and <see cref="PublicKey"/> are written only by the elevated
/// enrolment (a later slice), never by the core; <see cref="Version"/> is the compare-and-swap token of the store.
/// </summary>
public sealed record AuditWitnessState(
    string Origin,
    string KeyName,
    byte[] PublicKey,
    long Seq,
    byte[] Head,
    long Version,
    long? LastAcceptedUnixSeconds,
    bool HasAcceptedUnderOrigin,
    long Conflicts,
    long Forks,
    AuditWitnessFork? FirstFork,
    string? LastCosignature = null);

/// <summary>
/// The answer of <c>AddCheckpoint</c>: a fixed code, plus the stored seq and head when a state exists (ok, conflict, fork).
/// <see cref="Cosignature"/> is the witness cosignature line and is set only on <c>ok</c>, for the state that was just persisted.
/// </summary>
public sealed record AuditWitnessResult(string Code, long Seq = 0, byte[]? Head = null, string? Cosignature = null);

/// <summary>
/// What <c>Status</c> reports about the caller's own origin: the last cosignature and the witness PUBLIC key (32 bytes) only, never private key material.
/// </summary>
public sealed record AuditWitnessSnapshot(
    string Origin,
    long Seq,
    byte[] Head,
    long? LastAcceptedUnixSeconds,
    bool HasAcceptedUnderOrigin,
    long Conflicts,
    long Forks,
    AuditWitnessFork? FirstFork,
    string? LastCosignature = null,
    byte[]? WitnessPublicKey = null);

/// <summary>The answer of <c>Status</c>: <c>ok</c> with a snapshot, or a code without one.</summary>
public sealed record AuditWitnessStatusResult(string Code, AuditWitnessSnapshot? Snapshot = null);
