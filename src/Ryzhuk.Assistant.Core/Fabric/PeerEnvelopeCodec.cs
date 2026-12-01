using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>
/// Reads, validates and canonically writes <see cref="PeerEnvelope12"/> (TASK-019b). The signed bytes are the UTF-8 canonical JSON
/// (see <see cref="PeerCanonicalJson"/>) of the whole envelope object without its <c>signature</c> member.
/// </summary>
internal static class PeerEnvelopeCodec
{
    private const int MaxIdLength = 128;
    private const int MaxMessageIdLength = 64;
    private const int MaxScopeLength = 64;
    private const int MinNonceBytes = 16;
    private const int MaxNonceBytes = 64;
    private const int SignatureBytes = 64;
    private const int Sha256HexLength = 64;

    internal static readonly string[] FieldNames =
    [
        "messageId", "correlationId", "senderPeerId", "recipientPeerId", "messageType", "protocolVersion", "issuedAt", "expiresAt",
        "nonce", "payload", "payloadSha256", "schemaVersion", "keyFingerprint", "scope", "signature",
    ];

    /// <summary>Result of reading a parsed JSON tree as an envelope.</summary>
    internal sealed record ReadEnvelope(PeerEnvelope12 Envelope, byte[] SigningBytes, byte[] CanonicalPayload, byte[] SignatureBytes);

    /// <summary>
    /// Shape check of a parsed tree: exactly the 15 members, string members are strings of a sane syntax, payload is an object.
    /// Version and message type values are only checked for being strings here; their meaning is checked by the verifier.
    /// </summary>
    internal static ReadEnvelope? TryRead(object? root)
    {
        if (root is not SortedDictionary<string, object?> members || members.Count != FieldNames.Length)
        {
            return null;
        }

        foreach (var name in FieldNames)
        {
            if (!members.ContainsKey(name))
            {
                return null;
            }
        }

        if (members["payload"] is not SortedDictionary<string, object?> payloadTree)
        {
            return null;
        }

        string? Text(string name) => members[name] as string;

        var messageId = Text("messageId");
        var correlationId = Text("correlationId");
        var senderPeerId = Text("senderPeerId");
        var recipientPeerId = Text("recipientPeerId");
        var messageType = Text("messageType");
        var protocolVersion = Text("protocolVersion");
        var issuedAt = Text("issuedAt");
        var expiresAt = Text("expiresAt");
        var nonce = Text("nonce");
        var payloadSha256 = Text("payloadSha256");
        var schemaVersion = Text("schemaVersion");
        var keyFingerprint = Text("keyFingerprint");
        var scope = Text("scope");
        var signature = Text("signature");

        if (messageId is null || correlationId is null || senderPeerId is null || recipientPeerId is null || messageType is null
            || protocolVersion is null || issuedAt is null || expiresAt is null || nonce is null || payloadSha256 is null
            || schemaVersion is null || keyFingerprint is null || scope is null || signature is null)
        {
            return null;
        }

        if (!IsId(messageId, MaxMessageIdLength) || !IsId(correlationId, MaxIdLength) || !IsId(senderPeerId, MaxIdLength)
            || !IsId(recipientPeerId, MaxIdLength) || !IsScope(scope) || !IsFingerprint(keyFingerprint)
            || TryParseTimestamp(issuedAt) is null || TryParseTimestamp(expiresAt) is null
            || !IsHex64(payloadSha256) || !TryDecodeBase64Url(nonce, MinNonceBytes, MaxNonceBytes, out _)
            || !TryDecodeBase64Url(signature, SignatureBytes, SignatureBytes, out var signatureBytes))
        {
            return null;
        }

        var canonicalPayload = PeerCanonicalJson.Serialize(payloadTree);
        PeerEnvelope12 envelope;
        try
        {
            using var document = JsonDocument.Parse(canonicalPayload);
            envelope = new PeerEnvelope12(
                messageId, correlationId, senderPeerId, recipientPeerId, messageType, protocolVersion, issuedAt, expiresAt, nonce,
                document.RootElement.Clone(), payloadSha256, schemaVersion, keyFingerprint, scope, signature);
        }
        catch (JsonException)
        {
            return null;
        }

        var unsigned = new SortedDictionary<string, object?>(members, StringComparer.Ordinal);
        unsigned.Remove("signature");
        return new ReadEnvelope(envelope, PeerCanonicalJson.Serialize(unsigned), canonicalPayload, signatureBytes!);
    }

    /// <summary>Canonical wire JSON of a complete envelope (signature included).</summary>
    internal static string ToCanonicalJson(PeerEnvelope12 envelope)
        => System.Text.Encoding.UTF8.GetString(PeerCanonicalJson.Serialize(ToTree(envelope, includeSignature: true)));

    /// <summary>The exact bytes that are signed: canonical JSON of the envelope without <c>signature</c>.</summary>
    internal static byte[] SigningBytes(PeerEnvelope12 envelope)
        => PeerCanonicalJson.Serialize(ToTree(envelope, includeSignature: false));

    /// <summary>Canonical UTF-8 bytes of a payload element; throws <see cref="ArgumentException"/> when it is not a canonicalisable JSON object.</summary>
    internal static byte[] CanonicalPayloadBytes(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The payload must be a JSON object.", nameof(payload));
        }

        var raw = PeerCanonicalJson.TryEncode(payload.GetRawText());
        if (raw is null || !PeerCanonicalJson.TryParse(raw, out var tree, out var nonCanonical) || nonCanonical || tree is null)
        {
            throw new ArgumentException("The payload is not canonical JSON (integers within +-(2^53-1) only, ASCII keys, bounded size and depth).", nameof(payload));
        }

        return PeerCanonicalJson.Serialize(tree);
    }

    internal static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static string FormatTimestamp(DateTimeOffset value)
        => value.UtcDateTime.ToString(PeerEnvelope12Contract.TimestampFormat, CultureInfo.InvariantCulture);

    internal static DateTimeOffset? TryParseTimestamp(string value)
        => value.Length == 24
            && DateTimeOffset.TryParseExact(
                value,
                PeerEnvelope12Contract.TimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed)
                ? parsed
                : null;

    /// <summary><c>sha256:</c> + 64 hex digits (any case).</summary>
    internal static bool IsFingerprint(string value)
        => value.Length == PeerEnvelope12Contract.FingerprintPrefix.Length + Sha256HexLength
            && value.StartsWith(PeerEnvelope12Contract.FingerprintPrefix, StringComparison.Ordinal)
            && IsHex64(value[PeerEnvelope12Contract.FingerprintPrefix.Length..]);

    /// <summary>Lowercase form used for lookups and as the nonce-store key.</summary>
    internal static string NormalizeFingerprint(string value) => value.ToLowerInvariant();

    /// <summary>Token of <c>[A-Za-z0-9._:-]</c>, 1..<paramref name="maxLength"/> characters.</summary>
    internal static bool IsId(string value, int maxLength)
    {
        if (value.Length == 0 || value.Length > maxLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or ':' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary><c>^[a-z0-9._:-]{1,64}$</c>.</summary>
    internal static bool IsScope(string value)
    {
        if (value.Length == 0 || value.Length > MaxScopeLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or ':' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryDecodeBase64Url(string value, int minBytes, int maxBytes, out byte[]? bytes)
    {
        bytes = null;
        foreach (var c in value)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
            {
                return false;
            }
        }

        try
        {
            var decoded = Base64Url.DecodeFromChars(value);
            // Round trip rejects non-zero trailing bits, so one byte string has exactly one accepted spelling.
            if (decoded.Length < minBytes || decoded.Length > maxBytes || !string.Equals(Base64Url.EncodeToString(decoded), value, StringComparison.Ordinal))
            {
                return false;
            }

            bytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsHex64(string value)
    {
        if (value.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
            {
                return false;
            }
        }

        return true;
    }

    private static SortedDictionary<string, object?> ToTree(PeerEnvelope12 envelope, bool includeSignature)
    {
        var raw = PeerCanonicalJson.TryEncode(envelope.Payload.GetRawText());
        if (envelope.Payload.ValueKind != JsonValueKind.Object || raw is null
            || !PeerCanonicalJson.TryParse(raw, out var payloadTree, out var nonCanonical) || nonCanonical)
        {
            throw new ArgumentException("The payload is not canonical JSON.", nameof(envelope));
        }

        var tree = new SortedDictionary<string, object?>(StringComparer.Ordinal)
        {
            ["messageId"] = envelope.MessageId,
            ["correlationId"] = envelope.CorrelationId,
            ["senderPeerId"] = envelope.SenderPeerId,
            ["recipientPeerId"] = envelope.RecipientPeerId,
            ["messageType"] = envelope.MessageType,
            ["protocolVersion"] = envelope.ProtocolVersion,
            ["issuedAt"] = envelope.IssuedAt,
            ["expiresAt"] = envelope.ExpiresAt,
            ["nonce"] = envelope.Nonce,
            ["payload"] = payloadTree,
            ["payloadSha256"] = envelope.PayloadSha256,
            ["schemaVersion"] = envelope.SchemaVersion,
            ["keyFingerprint"] = envelope.KeyFingerprint,
            ["scope"] = envelope.Scope,
        };
        if (includeSignature)
        {
            tree["signature"] = envelope.Signature;
        }

        return tree;
    }
}
