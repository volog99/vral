using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Canonical bytes of a challenge: factors A and B sign this digest, so the phone shows exactly what is approved.</summary>
public static class TrustCanonical
{
    // Strict UTF-8: invalid text (a lone surrogate) throws instead of being replaced by U+FFFD, so no two texts share a digest.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly byte[] Domain = Encoding.ASCII.GetBytes("ryzhuk-trust-v1");

    /// <summary>
    /// SHA-256 of the domain tag followed by length-prefixed (4 bytes, big-endian) fields: challenge id, nonce, UTF-8 transaction text,
    /// place name and expiry in Unix seconds. Length prefixes make the field boundaries unambiguous.
    /// </summary>
    public static byte[] ChallengeDigest(ProofChallenge c)
    {
        ArgumentNullException.ThrowIfNull(c);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Domain);
        Append(hash, StrictUtf8.GetBytes(c.ChallengeId));
        Append(hash, c.Nonce.Span);
        Append(hash, StrictUtf8.GetBytes(c.TransactionText));
        Append(hash, StrictUtf8.GetBytes(c.Place.ToString()));
        Append(hash, StrictUtf8.GetBytes(c.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        return hash.GetHashAndReset();
    }

    private static void Append(IncrementalHash hash, ReadOnlySpan<byte> field)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, field.Length);
        hash.AppendData(length);
        hash.AppendData(field);
    }
}
