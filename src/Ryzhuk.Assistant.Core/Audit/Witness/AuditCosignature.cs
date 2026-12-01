using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Audit.Witness;

/// <summary>
/// The witness cosignature (AUDITANCHOR2C, spec 5.2 step 5) in the C2SP tlog-cosignature Ed25519 format, no extension lines. Signed message:
/// <c>cosignature/v1\ntime T\n</c> followed by the 3-line body of the checkpoint. Line: <c>— name base64(keyId(4) || u64be time || signature(64))\n</c>.
/// Pure: it signs and verifies text; the private key is only ever a call argument.
/// </summary>
public static class AuditCosignature
{
    private const int HeadLength = 32;
    private const int KeyIdLength = 4;
    private const int TimeLength = 8;
    private const int SignatureLength = 64;
    private const int MaxLineLength = 1024;
    private const byte KeyTypeTimestampedEd25519 = 0x04;
    private const string Dash = "—";

    private static readonly SignatureAlgorithm Algorithm = SignatureAlgorithm.Ed25519;

    /// <summary>The 4-byte key id: the first bytes of SHA-256(name || 0x0A || 0x04 || public key); type 0x04 is the timestamped cosignature (not 0x01).</summary>
    public static byte[] KeyId(string name, ReadOnlySpan<byte> publicKey)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var data = new byte[nameBytes.Length + 2 + publicKey.Length];
        nameBytes.CopyTo(data, 0);
        data[nameBytes.Length] = 0x0A;
        data[nameBytes.Length + 1] = KeyTypeTimestampedEd25519;
        publicKey.CopyTo(data.AsSpan(nameBytes.Length + 2));
        return SHA256.HashData(data)[..KeyIdLength];
    }

    /// <summary>Cosigns the checkpoint at <paramref name="unixTime"/> and returns the signature line.</summary>
    /// <exception cref="ArgumentException">A bad name or origin, a negative time or seq, a head that is not 32 bytes, or a key that is not Ed25519.</exception>
    public static string Sign(Key witnessKey, string name, long unixTime, string origin, long seq, ReadOnlySpan<byte> head)
    {
        ArgumentNullException.ThrowIfNull(witnessKey);
        if (witnessKey.Algorithm != Algorithm)
        {
            throw new ArgumentException("key must be Ed25519", nameof(witnessKey));
        }

        if (!SignedNoteText.ValidName(name))
        {
            throw new ArgumentException("invalid name", nameof(name));
        }

        if (!SignedNoteText.ValidName(origin))
        {
            throw new ArgumentException("invalid origin", nameof(origin));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(unixTime);
        ArgumentOutOfRangeException.ThrowIfNegative(seq);
        if (head.Length != HeadLength)
        {
            throw new ArgumentException($"head must be {HeadLength} bytes", nameof(head));
        }

        var signature = Algorithm.Sign(witnessKey, Message(unixTime, origin, seq, head));
        var blob = new byte[KeyIdLength + TimeLength + SignatureLength];
        KeyId(name, witnessKey.PublicKey.Export(KeyBlobFormat.RawPublicKey)).CopyTo(blob, 0);
        BinaryPrimitives.WriteUInt64BigEndian(blob.AsSpan(KeyIdLength, TimeLength), (ulong)unixTime);
        signature.CopyTo(blob, KeyIdLength + TimeLength);
        return $"{Dash} {name} {Convert.ToBase64String(blob)}\n";
    }

    /// <summary>Verifies a cosignature line; false (never an exception) for anything malformed, foreign or altered.</summary>
    public static bool TryVerify(PublicKey key, string name, string line, string origin, long seq, ReadOnlySpan<byte> head, out long unixTime)
    {
        unixTime = 0;
        try
        {
            return Verify(key, name, line, origin, seq, head, out unixTime);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or CryptographicException or OverflowException)
        {
            unixTime = 0;
            return false;
        }
    }

    private static bool Verify(PublicKey key, string name, string line, string origin, long seq, ReadOnlySpan<byte> head, out long unixTime)
    {
        unixTime = 0;
        if (key is null || key.Algorithm != Algorithm || !SignedNoteText.ValidName(name) || !SignedNoteText.ValidName(origin) || seq < 0 || head.Length != HeadLength
            || line is null || line.Length > MaxLineLength)
        {
            return false;
        }

        var prefix = $"{Dash} {name} ";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith('\n') || line.IndexOf('\n') != line.Length - 1)
        {
            return false;
        }

        if (line.Contains('\r', StringComparison.Ordinal) || !SignedNoteText.CanonicalBase64(line[prefix.Length..^1], out var blob)
            || blob.Length != KeyIdLength + TimeLength + SignatureLength)
        {
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(blob.AsSpan(0, KeyIdLength), KeyId(name, key.Export(KeyBlobFormat.RawPublicKey))))
        {
            return false;
        }

        var time = BinaryPrimitives.ReadUInt64BigEndian(blob.AsSpan(KeyIdLength, TimeLength));
        if (time > long.MaxValue)
        {
            return false;
        }

        if (!Algorithm.Verify(key, Message((long)time, origin, seq, head), blob.AsSpan(KeyIdLength + TimeLength)))
        {
            return false;
        }

        unixTime = (long)time;
        return true;
    }

    private static byte[] Message(long unixTime, string origin, long seq, ReadOnlySpan<byte> head)
        => Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"cosignature/v1\ntime {unixTime}\n{origin}\n{seq}\n{Convert.ToBase64String(head)}\n"));
}
