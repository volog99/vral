using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>
/// Creates signed 1.2 peer envelopes with this assistant's <see cref="PeerIdentityStore"/> key (TASK-019b). Each envelope gets a fresh
/// message id and a 32-byte random nonce, a short validity window, and is audited (type, recipient, id; never the payload) before it
/// is handed out. There is no separate peer id yet, so <c>senderPeerId</c> is the key fingerprint.
/// </summary>
public sealed class PeerEnvelopeSigner
{
    internal const string AuditActor = "ryzhuk-assistant";
    internal const string SignAuditAction = "peer_envelope_sign";

    private const int NonceBytes = 32;

    private readonly PeerIdentityStore _identity;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;

    public PeerEnvelopeSigner(PeerIdentityStore identity, AuditLedger audit, TimeProvider? timeProvider = null)
    {
        _identity = identity;
        _audit = audit;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The id this peer puts in <c>senderPeerId</c> and expects in <c>recipientPeerId</c> (its key fingerprint).</summary>
    public string LocalPeerId => _identity.GetPublicIdentity().KeyFingerprint;

    /// <param name="ttl">Validity window, 1 second to 5 minutes; null = 60 seconds.</param>
    /// <exception cref="ArgumentException">An argument is outside its allowed syntax or range, or the payload is not canonical JSON.</exception>
    /// <exception cref="PeerIdentityUnavailableException">The peer key is not available (fail closed).</exception>
    public PeerEnvelope12 Create(string recipientPeerId, string messageType, string scope, string correlationId, JsonElement payload, TimeSpan? ttl = null)
    {
        var lifetime = ttl ?? PeerEnvelope12Contract.DefaultLifetime;
        if (lifetime < PeerEnvelope12Contract.MinLifetime || lifetime > PeerEnvelope12Contract.MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "The envelope lifetime must be between 1 second and 5 minutes.");
        }

        if (!PeerEnvelopeCodec.IsId(recipientPeerId, 128))
        {
            throw new ArgumentException("The recipient peer id has an invalid syntax.", nameof(recipientPeerId));
        }

        if (!PeerEnvelope12Contract.MessageTypes.Contains(messageType))
        {
            throw new ArgumentException("Unknown message type.", nameof(messageType));
        }

        if (!PeerEnvelopeCodec.IsScope(scope))
        {
            throw new ArgumentException("The scope has an invalid syntax.", nameof(scope));
        }

        if (!PeerEnvelopeCodec.IsId(correlationId, 128))
        {
            throw new ArgumentException("The correlation id has an invalid syntax.", nameof(correlationId));
        }

        var canonicalPayload = PeerEnvelopeCodec.CanonicalPayloadBytes(payload);
        var identity = _identity.GetPublicIdentity();
        var issuedAt = _time.GetUtcNow();
        var messageId = Guid.NewGuid().ToString("n");
        using var payloadDocument = JsonDocument.Parse(canonicalPayload);

        var unsigned = new PeerEnvelope12(
            messageId,
            correlationId,
            identity.KeyFingerprint,
            recipientPeerId,
            messageType,
            PeerEnvelope12Contract.ProtocolVersion,
            PeerEnvelopeCodec.FormatTimestamp(issuedAt),
            PeerEnvelopeCodec.FormatTimestamp(issuedAt + lifetime),
            Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(NonceBytes)),
            payloadDocument.RootElement.Clone(),
            PeerEnvelopeCodec.Sha256Hex(canonicalPayload),
            PeerEnvelope12Contract.SchemaVersion,
            identity.KeyFingerprint,
            scope,
            Signature: string.Empty);

        var signature = _identity.Sign(PeerEnvelopeCodec.SigningBytes(unsigned));
        var signed = unsigned with { Signature = Base64Url.EncodeToString(signature) };

        // Audit before the envelope leaves this method: a signed message that is not in the audit must not exist.
        _audit.Write(AuditActor, SignAuditAction, "signed", detail: $"type={messageType} recipient={recipientPeerId} id={messageId}");
        return signed;
    }

    /// <summary>Canonical wire JSON of a signed envelope.</summary>
    public static string ToJson(PeerEnvelope12 envelope) => PeerEnvelopeCodec.ToCanonicalJson(envelope);
}
