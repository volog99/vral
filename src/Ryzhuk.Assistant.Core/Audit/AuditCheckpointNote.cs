using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace Ryzhuk.Assistant.Core.Audit;

/// <summary>
/// A C2SP signed-note checkpoint (AUDITANCHOR2A): body <c>origin\nseq\nbase64(head)\n</c>, a blank line, then one signature line
/// <c>— keyName base64(keyId(4) || ed25519(body))\n</c>. Pure: it signs and verifies text and touches no file or ledger.
/// </summary>
public static class AuditCheckpointNote
{
    private const int HeadLength = 32;
    private const int KeyIdLength = 4;
    private const int SignatureLength = 64;
    private const int MaxNoteLength = 2048;
    private const string Dash = "—";

    private static readonly SignatureAlgorithm Algorithm = SignatureAlgorithm.Ed25519;

    /// <summary>The 4-byte key id: the first bytes of SHA-256(keyName || 0x0A || 0x01 || public key).</summary>
    public static byte[] KeyId(string keyName, ReadOnlySpan<byte> publicKey)
    {
        var name = Encoding.UTF8.GetBytes(keyName);
        var data = new byte[name.Length + 2 + publicKey.Length];
        name.CopyTo(data, 0);
        data[name.Length] = 0x0A;
        data[name.Length + 1] = 0x01;
        publicKey.CopyTo(data.AsSpan(name.Length + 2));
        return SHA256.HashData(data)[..KeyIdLength];
    }

    /// <summary>Signs the checkpoint and returns the note text.</summary>
    /// <exception cref="ArgumentException">A bad origin or key name, a negative seq, a head that is not 32 bytes, or a key that is not Ed25519.</exception>
    public static string Sign(Key key, string keyName, string origin, long seq, ReadOnlySpan<byte> head)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Algorithm != Algorithm)
        {
            throw new ArgumentException("key must be Ed25519", nameof(key));
        }

        if (!SignedNoteText.ValidName(keyName))
        {
            throw new ArgumentException("invalid key name", nameof(keyName));
        }

        if (!SignedNoteText.ValidName(origin))
        {
            throw new ArgumentException("invalid origin", nameof(origin));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(seq);
        if (head.Length != HeadLength)
        {
            throw new ArgumentException($"head must be {HeadLength} bytes", nameof(head));
        }

        var body = $"{origin}\n{seq.ToString(CultureInfo.InvariantCulture)}\n{Convert.ToBase64String(head)}\n";
        var signature = Algorithm.Sign(key, Encoding.UTF8.GetBytes(body));
        var blob = KeyId(keyName, key.PublicKey.Export(KeyBlobFormat.RawPublicKey)).Concat(signature).ToArray();
        return $"{body}\n{Dash} {keyName} {Convert.ToBase64String(blob)}\n";
    }

    /// <summary>Verifies a note; false (never an exception) for anything malformed, foreign or altered.</summary>
    public static bool TryVerify(PublicKey key, string keyName, string noteText, out (string Origin, long Seq, byte[] Head) checkpoint)
    {
        checkpoint = default;
        try
        {
            return Verify(key, keyName, noteText, out checkpoint);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or CryptographicException or OverflowException)
        {
            checkpoint = default;
            return false;
        }
    }

    private static bool Verify(PublicKey key, string keyName, string noteText, out (string Origin, long Seq, byte[] Head) checkpoint)
    {
        checkpoint = default;
        if (key is null || key.Algorithm != Algorithm || !SignedNoteText.ValidName(keyName) || noteText is null
            || noteText.Length > MaxNoteLength || noteText.Contains('\r', StringComparison.Ordinal))
        {
            return false;
        }

        // origin, seq, head, blank, signature, and the empty tail after the final newline.
        var lines = noteText.Split('\n');
        if (lines.Length != 6 || lines[3].Length != 0 || lines[5].Length != 0)
        {
            return false;
        }

        var origin = lines[0];
        if (!SignedNoteText.ValidName(origin) || !CanonicalSeq(lines[1], out var seq) || !SignedNoteText.CanonicalBase64(lines[2], out var head) || head.Length != HeadLength)
        {
            return false;
        }

        var prefix = $"{Dash} {keyName} ";
        if (!lines[4].StartsWith(prefix, StringComparison.Ordinal)
            || !SignedNoteText.CanonicalBase64(lines[4][prefix.Length..], out var blob)
            || blob.Length != KeyIdLength + SignatureLength)
        {
            return false;
        }

        var publicKey = key.Export(KeyBlobFormat.RawPublicKey);
        if (!CryptographicOperations.FixedTimeEquals(blob.AsSpan(0, KeyIdLength), KeyId(keyName, publicKey)))
        {
            return false;
        }

        var body = Encoding.UTF8.GetBytes($"{lines[0]}\n{lines[1]}\n{lines[2]}\n");
        if (!Algorithm.Verify(key, body, blob.AsSpan(KeyIdLength)))
        {
            return false;
        }

        checkpoint = (origin, seq, head);
        return true;
    }

    /// <summary>ASCII decimal, no sign, no leading zeros except "0", fits a long.</summary>
    private static bool CanonicalSeq(string text, out long seq)
    {
        seq = 0;
        if (text.Length == 0 || text.Length > 19 || (text.Length > 1 && text[0] == '0') || !text.All(char.IsAsciiDigit))
        {
            return false;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out seq);
    }
}
