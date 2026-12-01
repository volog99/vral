using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>TOTP (RFC 6238 over HMAC-SHA1, RFC 4226 truncation) for factor C. Pure functions: the time always arrives as an argument.</summary>
public static class Totp
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;
    public const int SeedBytes = 20;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary><c>floor(unix seconds / 30)</c>, also for instants before 1970.</summary>
    public static long StepAt(DateTimeOffset t)
    {
        var (quotient, remainder) = long.DivRem(t.ToUnixTimeSeconds(), PeriodSeconds);
        return remainder < 0 ? quotient - 1 : quotient;
    }

    public static string Compute(ReadOnlySpan<byte> seed, long step, int digits = Digits)
    {
        if (seed.IsEmpty)
        {
            throw new ArgumentException("seed must not be empty", nameof(seed));
        }

        if (digits is < 1 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(digits));
        }

        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> mac = stackalloc byte[20];
#pragma warning disable CA5350 // RFC 6238 authenticator apps use HMAC-SHA1 as a keyed MAC; its collision weakness does not apply.
        HMACSHA1.HashData(seed, counter, mac);
#pragma warning restore CA5350
        var offset = mac[19] & 0x0F;
        var binary = BinaryPrimitives.ReadUInt32BigEndian(mac[offset..]) & 0x7FFFFFFF;
        CryptographicOperations.ZeroMemory(mac);
        var modulus = 1u;
        for (var i = 0; i < digits; i++)
        {
            modulus *= 10;
        }

        return (binary % modulus).ToString("D" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    public static byte[] NewSeed() => RandomNumberGenerator.GetBytes(SeedBytes);

    /// <summary>The provisioning URI the owner scans once; it contains the seed, so it is shown once and never stored or logged.</summary>
    public static string OtpAuthUri(ReadOnlySpan<byte> seed) =>
        $"otpauth://totp/Ryzhuk:owner?secret={Base32(seed)}&issuer=Ryzhuk&algorithm=SHA1&digits={Digits}&period={PeriodSeconds}";

    private static string Base32(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            sb.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return sb.ToString();
    }
}
