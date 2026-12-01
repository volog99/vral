using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>Fixed refusal codes of the 1.2 envelope verifier. They never echo any part of the refused input.</summary>
public static class PeerEnvelopeRefusal
{
    public const string Malformed = "envelope_malformed";
    public const string Noncanonical = "envelope_noncanonical";
    public const string VersionUnsupported = "envelope_version_unsupported";
    public const string TypeUnknown = "envelope_type_unknown";
    public const string PayloadHashMismatch = "envelope_payload_hash_mismatch";
    public const string RecipientMismatch = "envelope_recipient_mismatch";
    public const string WindowInvalid = "envelope_window_invalid";
    public const string Expired = "envelope_expired";
    public const string NotYetValid = "envelope_not_yet_valid";
    public const string KeyUnknown = "envelope_key_unknown";
    public const string FingerprintMismatch = "envelope_fingerprint_mismatch";
    public const string SenderMismatch = "envelope_sender_mismatch";
    public const string SignatureInvalid = "envelope_signature_invalid";
    public const string Replayed = "envelope_replayed";
    public const string ReplayCacheFull = "envelope_replay_cache_full";
    public const string ReplayStoreUnavailable = "envelope_replay_store_unavailable";
    public const string AuditUnavailable = "envelope_audit_unavailable";
}

/// <summary>Outcome of <see cref="PeerEnvelopeVerifier.VerifyAsync"/>: either the verified envelope or one fixed refusal code.</summary>
public sealed record PeerEnvelopeVerification
{
    private PeerEnvelopeVerification(string? refusalCode, PeerEnvelope12? envelope)
    {
        RefusalCode = refusalCode;
        Envelope = envelope;
    }

    public bool Accepted => RefusalCode is null;

    /// <summary>One of the <see cref="PeerEnvelopeRefusal"/> constants; null when accepted.</summary>
    public string? RefusalCode { get; }

    /// <summary>The authenticated, fresh, first-seen envelope; null when refused.</summary>
    public PeerEnvelope12? Envelope { get; }

    internal static PeerEnvelopeVerification Accept(PeerEnvelope12 envelope) => new(null, envelope);

    internal static PeerEnvelopeVerification Refuse(string code) => new(code, null);
}

/// <summary>
/// Receiver side of the signed 1.2 peer envelope (TASK-019b). Checks run in a fixed order so a given input always yields the same
/// code: shape, canonical form, version, message type, payload hash, recipient, validity window, freshness (with clock skew),
/// trusted key, key fingerprint, Ed25519 signature, and last the nonce. The nonce is recorded only after the signature verified, so
/// an unauthenticated sender cannot burn nonces, and recording is atomic, so two concurrent copies of one envelope cannot both pass.
/// Every outcome is written to the audit ledger (sender, message type, message id, outcome; never the payload).
/// </summary>
public sealed class PeerEnvelopeVerifier
{
    internal const string VerifyAuditAction = "peer_envelope_verify";

    private readonly IPeerKeyResolver _keys;
    private readonly IPeerNonceStore _nonces;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;

    public PeerEnvelopeVerifier(IPeerKeyResolver keys, IPeerNonceStore nonces, AuditLedger audit, TimeProvider? timeProvider = null)
    {
        _keys = keys;
        _nonces = nonces;
        _audit = audit;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <param name="rawJson">The envelope exactly as received.</param>
    /// <param name="expectedRecipient">Our own peer id; envelopes addressed to anyone else are refused.</param>
    public async Task<PeerEnvelopeVerification> VerifyAsync(string rawJson, string expectedRecipient, CancellationToken cancellationToken = default)
    {
        (PeerEnvelopeVerification Result, AuditContext Context) evaluated;
        try
        {
            evaluated = await EvaluateAsync(rawJson, expectedRecipient, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing a hostile envelope or a failing collaborator does may escape as an exception: it is a refusal, and it is audited.
            evaluated = (Refuse(PeerEnvelopeRefusal.Malformed), AuditContext.Unknown);
        }

        return RecordAudit(evaluated.Result, evaluated.Context);
    }

    private async Task<(PeerEnvelopeVerification Result, AuditContext Context)> EvaluateAsync(string rawJson, string expectedRecipient, CancellationToken cancellationToken)
    {
        // A UTF-8 byte is at least one UTF-16 char, so this bounds the work before any allocation or parsing.
        if (rawJson.Length > PeerCanonicalJson.MaxBytes)
        {
            return (Refuse(PeerEnvelopeRefusal.Noncanonical), AuditContext.Unknown);
        }

        var bytes = PeerCanonicalJson.TryEncode(rawJson);
        if (bytes is null)
        {
            return (Refuse(PeerEnvelopeRefusal.Malformed), AuditContext.Unknown);
        }

        if (!PeerCanonicalJson.TryParse(bytes, out var root, out var nonCanonical))
        {
            return (Refuse(nonCanonical ? PeerEnvelopeRefusal.Noncanonical : PeerEnvelopeRefusal.Malformed), AuditContext.Unknown);
        }

        var context = AuditContext.From(root);
        var read = PeerEnvelopeCodec.TryRead(root);
        if (read is null)
        {
            return (Refuse(PeerEnvelopeRefusal.Malformed), context);
        }

        if (nonCanonical)
        {
            return (Refuse(PeerEnvelopeRefusal.Noncanonical), context);
        }

        var envelope = read.Envelope;
        if (envelope.ProtocolVersion != PeerEnvelope12Contract.ProtocolVersion || envelope.SchemaVersion != PeerEnvelope12Contract.SchemaVersion)
        {
            return (Refuse(PeerEnvelopeRefusal.VersionUnsupported), context);
        }

        if (!PeerEnvelope12Contract.MessageTypes.Contains(envelope.MessageType))
        {
            return (Refuse(PeerEnvelopeRefusal.TypeUnknown), context);
        }

        if (!string.Equals(PeerEnvelopeCodec.Sha256Hex(read.CanonicalPayload), envelope.PayloadSha256, StringComparison.Ordinal))
        {
            return (Refuse(PeerEnvelopeRefusal.PayloadHashMismatch), context);
        }

        if (!string.Equals(envelope.RecipientPeerId, expectedRecipient, StringComparison.Ordinal))
        {
            return (Refuse(PeerEnvelopeRefusal.RecipientMismatch), context);
        }

        var issuedAt = PeerEnvelopeCodec.TryParseTimestamp(envelope.IssuedAt)!.Value;
        var expiresAt = PeerEnvelopeCodec.TryParseTimestamp(envelope.ExpiresAt)!.Value;
        if (expiresAt <= issuedAt || expiresAt - issuedAt > PeerEnvelope12Contract.MaxLifetime)
        {
            return (Refuse(PeerEnvelopeRefusal.WindowInvalid), context);
        }

        var now = _time.GetUtcNow();
        // Skew is only ever added to our own clock: arithmetic on the sender's timestamps could overflow near DateTimeOffset limits.
        if (now - PeerEnvelope12Contract.ClockSkew >= expiresAt)
        {
            return (Refuse(PeerEnvelopeRefusal.Expired), context);
        }

        if (issuedAt > now + PeerEnvelope12Contract.ClockSkew)
        {
            return (Refuse(PeerEnvelopeRefusal.NotYetValid), context);
        }

        var fingerprint = PeerEnvelopeCodec.NormalizeFingerprint(envelope.KeyFingerprint);
        if (!TryResolve(fingerprint, out var publicKey))
        {
            return (Refuse(PeerEnvelopeRefusal.KeyUnknown), context);
        }

        if (!string.Equals(PeerIdentityStore.ComputeFingerprint(publicKey), fingerprint, StringComparison.Ordinal))
        {
            return (Refuse(PeerEnvelopeRefusal.FingerprintMismatch), context);
        }

        // The sender id is part of what the recipient acts on, so it must be the authenticated key's own id, not a claim of someone else's.
        if (!string.Equals(envelope.SenderPeerId, fingerprint, StringComparison.Ordinal))
        {
            return (Refuse(PeerEnvelopeRefusal.SenderMismatch), context);
        }

        if (!PeerIdentityStore.Verify(publicKey, read.SigningBytes, read.SignatureBytes))
        {
            return (Refuse(PeerEnvelopeRefusal.SignatureInvalid), context);
        }

        var outcome = await _nonces.TryRecordAsync(fingerprint, envelope.Nonce, expiresAt, now, cancellationToken);
        return outcome switch
        {
            PeerNonceOutcome.Recorded => (PeerEnvelopeVerification.Accept(envelope), context),
            PeerNonceOutcome.Replayed => (Refuse(PeerEnvelopeRefusal.Replayed), context),
            PeerNonceOutcome.CacheFull => (Refuse(PeerEnvelopeRefusal.ReplayCacheFull), context),
            _ => (Refuse(PeerEnvelopeRefusal.ReplayStoreUnavailable), context),
        };
    }

    private bool TryResolve(string fingerprint, out byte[] publicKey)
    {
        try
        {
            if (_keys.TryResolve(fingerprint, out var resolved))
            {
                publicKey = resolved;
                return true;
            }
        }
        catch (Exception)
        {
            // A failing key source must not turn into trust: treat it as "no such key".
        }

        publicKey = [];
        return false;
    }

    private static PeerEnvelopeVerification Refuse(string code) => PeerEnvelopeVerification.Refuse(code);

    private PeerEnvelopeVerification RecordAudit(PeerEnvelopeVerification result, AuditContext context)
    {
        try
        {
            _audit.Write(
                PeerEnvelopeSigner.AuditActor,
                VerifyAuditAction,
                result.Accepted ? "accepted" : "refused",
                reason: result.RefusalCode ?? string.Empty,
                detail: $"sender={context.Sender} type={context.MessageType} id={context.MessageId}");
            return result;
        }
        catch (Exception)
        {
            // An accepted message that cannot be audited is not accepted (fail closed, the nonce stays consumed).
            // A refusal stays a refusal; the missing audit line must not change its code.
            return result.Accepted ? PeerEnvelopeVerification.Refuse(PeerEnvelopeRefusal.AuditUnavailable) : result;
        }
    }

    /// <summary>
    /// What the audit line may say about an envelope: only values that pass their syntax check, so hostile text never reaches the
    /// ledger. <c>sender</c> is the fingerprint the envelope claims; it is authenticated only when the outcome is "accepted".
    /// </summary>
    private readonly record struct AuditContext(string Sender, string MessageType, string MessageId)
    {
        internal static AuditContext Unknown => new("-", "-", "-");

        internal static AuditContext From(object? root)
        {
            if (root is not SortedDictionary<string, object?> members)
            {
                return Unknown;
            }

            string Pick(string name, Func<string, bool> isValid, Func<string, string>? normalize = null)
                => members.TryGetValue(name, out var value) && value is string text && isValid(text) ? (normalize?.Invoke(text) ?? text) : "-";

            return new AuditContext(
                Pick("keyFingerprint", PeerEnvelopeCodec.IsFingerprint, PeerEnvelopeCodec.NormalizeFingerprint),
                Pick("messageType", text => PeerEnvelope12Contract.MessageTypes.Contains(text)),
                Pick("messageId", text => PeerEnvelopeCodec.IsId(text, 64)));
        }
    }
}
