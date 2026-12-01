using System.Text.Json;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Signed Fabric peer envelope (<c>ryzhuk.peer.envelope</c> on <c>rz.integration.peer</c> 1.2, TASK-019b, RFC-022). It is the
/// Ryzhuk OS <c>PeerEnvelope</c> 1.0 field set with <c>protocolVersion</c> "1.2" plus the signing fields. The signature covers the
/// canonical JSON of every other field, so tampering with any of them (including the nonce and the validity window) breaks it.
/// </summary>
/// <param name="MessageId">Unique message id (at most 64 characters).</param>
/// <param name="CorrelationId">Id that ties requests, events and replies of one exchange together.</param>
/// <param name="SenderPeerId">Id of the sending peer (the assistant uses its key fingerprint: there is no separate peer id yet).</param>
/// <param name="RecipientPeerId">Id of the intended receiver; a receiver refuses envelopes addressed to someone else.</param>
/// <param name="MessageType">One of <see cref="PeerEnvelope12Contract.MessageTypes"/>.</param>
/// <param name="ProtocolVersion">Always <see cref="PeerEnvelope12Contract.ProtocolVersion"/>.</param>
/// <param name="IssuedAt">UTC, <c>yyyy-MM-ddTHH:mm:ss.fffZ</c>.</param>
/// <param name="ExpiresAt">UTC, same format; at most <see cref="PeerEnvelope12Contract.MaxLifetime"/> after <paramref name="IssuedAt"/>.</param>
/// <param name="Nonce">Unique per sender, base64url without padding (at least 16 random bytes).</param>
/// <param name="Payload">JSON object, canonicalisable (integers only).</param>
/// <param name="PayloadSha256">Lowercase hex SHA-256 of the canonical JSON of <paramref name="Payload"/>.</param>
/// <param name="SchemaVersion">Always <see cref="PeerEnvelope12Contract.SchemaVersion"/>.</param>
/// <param name="KeyFingerprint"><c>sha256:</c> + hex SHA-256 of the sender's raw Ed25519 public key.</param>
/// <param name="Scope">What the message is allowed to be used for, <c>^[a-z0-9._:-]{1,64}$</c>.</param>
/// <param name="Signature">Ed25519 signature of the canonical bytes, base64url without padding (64 bytes decoded).</param>
public sealed record PeerEnvelope12(
    string MessageId,
    string CorrelationId,
    string SenderPeerId,
    string RecipientPeerId,
    string MessageType,
    string ProtocolVersion,
    string IssuedAt,
    string ExpiresAt,
    string Nonce,
    JsonElement Payload,
    string PayloadSha256,
    string SchemaVersion,
    string KeyFingerprint,
    string Scope,
    string Signature);

/// <summary>Constants of the 1.2 envelope contract.</summary>
public static class PeerEnvelope12Contract
{
    public const string ProtocolVersion = "1.2";
    public const string SchemaVersion = "1.0";
    public const string FingerprintPrefix = "sha256:";

    /// <summary>Message types shared with Ryzhuk OS <c>PeerEnvelope</c> 1.0.</summary>
    public static readonly IReadOnlyList<string> MessageTypes =
        ["peer.card", "work-order.submit", "work-order.event", "approval.request", "approval.decision"];

    /// <summary>Longest allowed distance between <c>issuedAt</c> and <c>expiresAt</c>.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan MinLifetime = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Tolerated difference between the sender's and the receiver's clock.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
}
