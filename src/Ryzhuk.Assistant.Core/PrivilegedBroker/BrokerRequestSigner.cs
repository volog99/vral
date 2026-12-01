using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.PrivilegedBroker;

/// <summary>
/// HMAC-SHA256 over a length-prefixed canonical form of a <see cref="BrokerRequest"/>. The key is ephemeral and handed over by the
/// broker service (spec §4 "Custodia della chiave HMAC", handover in BROKERSVC1); this class never persists or prints it.
/// </summary>
public sealed class BrokerRequestSigner
{
    public const int KeyBytes = 32;
    private const int MacBytes = 32;
    // Throws on an unpaired surrogate instead of mapping it to U+FFFD (two values would otherwise sign alike).
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly byte[] _key;

    public BrokerRequestSigner(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != KeyBytes)
            throw new ArgumentException($"Broker key must be {KeyBytes} bytes.", nameof(key));
        _key = (byte[])key.Clone();
    }

    public static byte[] GenerateKey() => RandomNumberGenerator.GetBytes(KeyBytes);

    public string Sign(BrokerRequest request) => Convert.ToBase64String(HMACSHA256.HashData(_key, Canonical(request)));

    /// <summary>False for a signature that is not base64 or not exactly one MAC long; the comparison is constant-time.</summary>
    public bool Verify(BrokerRequest request)
    {
        Span<byte> given = stackalloc byte[MacBytes + 3];
        if (request.Signature is null || request.Signature.Length > 64
            || !Convert.TryFromBase64String(request.Signature, given, out var written) || written != MacBytes)
            return false;
        return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_key, Canonical(request)), given[..MacBytes]);
    }

    // Every field is a 4-byte big-endian length followed by its UTF-8 bytes, so no field boundary can shift ("a"+"bc" vs "ab"+"c").
    internal static byte[] Canonical(BrokerRequest request)
    {
        using var stream = new MemoryStream();
        Field(stream, request.Version);
        Field(stream, request.Operation);
        stream.Write(CanonicalArgs(request.Args));
        Field(stream, request.LeaseId);
        Field(stream, request.Nonce);
        Field(stream, request.IssuedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return stream.ToArray();
    }

    /// <summary>Count, then key/value pairs sorted by key (ordinal), each length-prefixed; also the material of a lease's args hash.</summary>
    internal static byte[] CanonicalArgs(IReadOnlyDictionary<string, string> args)
    {
        using var stream = new MemoryStream();
        Field(stream, args.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var pair in args.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Field(stream, pair.Key);
            Field(stream, pair.Value);
        }
        return stream.ToArray();
    }

    private static void Field(MemoryStream stream, string value)
    {
        var bytes = StrictUtf8.GetBytes(value);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
        stream.Write(length);
        stream.Write(bytes);
    }
}
