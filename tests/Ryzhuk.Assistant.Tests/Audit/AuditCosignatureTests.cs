using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Audit.Witness;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITANCHOR2C (W2b): the C2SP tlog-cosignature Ed25519 line of the witness (timestamped, key type 0x04).</summary>
public sealed class AuditCosignatureTests
{
    private const string Name = "ryzhuk-witness/test";
    private const string Origin = "ryzhuk-audit/test";
    private const long Seq = 3;
    private const long Time = 1_800_000_000;
    private const string HeadHex = "a23a5de3c0d41e96b5b6e9222509db581a9345d0c420883bce7f8c9f27dcbf97";
    private const string KnownValue = "G6NjmwAAAABrSdIA+WToa1t7rPMnZpYZjwT1PoJOit6b09eTE7AUAfZ05B9H82huPodz7shBwvYNyAfoHfQzhu5aCcvHrDJP6F++CQ==";

    private static readonly byte[] Head = Convert.FromHexString(HeadHex);

    private static Key KnownKey()
        => Key.Import(SignatureAlgorithm.Ed25519, Enumerable.Repeat((byte)0x42, 32).ToArray(), KeyBlobFormat.RawPrivateKey);

    private static Key Fresh() => Key.Create(SignatureAlgorithm.Ed25519);

    private static string Line(string value, string name = Name) => $"— {name} {value}\n";

    private static byte[] Blob(string line) => Convert.FromBase64String(line[(line.LastIndexOf(' ') + 1)..].TrimEnd('\n'));

    private static string ValueOf(byte[] blob) => Convert.ToBase64String(blob);

    private static bool Verify(Key key, string line, out long time, string name = Name, string origin = Origin, long seq = Seq, byte[]? head = null)
        => AuditCosignature.TryVerify(key.PublicKey, name, line, origin, seq, head ?? Head, out time);

    [Fact]
    public void Known_answer_matches_the_independent_python_vector()
    {
        using var key = KnownKey();

        Assert.Equal("2152f8d19b791d24453242e15f2eab6cb7cffa7b6a5ed30097960e069881db12",
            Convert.ToHexStringLower(key.PublicKey.Export(KeyBlobFormat.RawPublicKey)));
        Assert.Equal("1ba3639b", Convert.ToHexStringLower(AuditCosignature.KeyId(Name, key.PublicKey.Export(KeyBlobFormat.RawPublicKey))));
        var line = AuditCosignature.Sign(key, Name, Time, Origin, Seq, Head);
        Assert.Equal(Line(KnownValue), line);
        Assert.True(Verify(key, line, out var time));
        Assert.Equal(Time, time);
    }

    [Fact]
    public void Round_trip_with_a_fresh_key_returns_the_time()
    {
        using var key = Fresh();
        var line = AuditCosignature.Sign(key, Name, 12345, Origin, 9, Head);

        Assert.True(Verify(key, line, out var time, seq: 9));
        Assert.Equal(12345, time);
    }

    [Fact]
    public void Tampering_returns_false_without_throwing()
    {
        using var key = Fresh();
        using var other = Fresh();
        var line = AuditCosignature.Sign(key, Name, Time, Origin, Seq, Head);
        var blob = Blob(line);
        var otherHead = (byte[])Head.Clone();
        otherHead[0] ^= 1;

        var timeBlob = (byte[])blob.Clone();
        timeBlob[4 + 7] ^= 1;
        var type01 = (byte[])blob.Clone();
        Array.Copy(AuditCheckpointKeyId(Name, key), type01, 4);

        Assert.False(Verify(key, Line(ValueOf(timeBlob)), out _));
        Assert.False(Verify(key, line, out _, seq: Seq + 1));
        Assert.False(Verify(key, line, out _, head: otherHead));
        Assert.False(Verify(key, line, out _, origin: "ryzhuk-audit/other"));
        Assert.False(Verify(key, line, out _, name: "ryzhuk-witness/other"));
        Assert.False(AuditCosignature.TryVerify(other.PublicKey, Name, line, Origin, Seq, Head, out _));
        Assert.False(Verify(key, Line(ValueOf(type01)), out _));
        Assert.False(Verify(key, Line(ValueOf(blob[..75])), out _));
        Assert.False(Verify(key, Line(ValueOf([.. blob, 0])), out _));
        Assert.False(Verify(key, line.Replace("\n", "\r\n", StringComparison.Ordinal), out _));
        Assert.False(Verify(key, line.TrimEnd('\n'), out _));
        Assert.False(Verify(key, line + "\n", out _));
        Assert.False(Verify(key, line, out _, head: Head[..31]));
        Assert.False(AuditCosignature.TryVerify(key.PublicKey, Name, null!, Origin, Seq, Head, out _));
    }

    [Fact]
    public void Non_canonical_base64_with_padding_bits_set_is_refused()
    {
        using var key = Fresh();
        var value = AuditCosignature.Sign(key, Name, Time, Origin, Seq, Head)[(3 + Name.Length)..].TrimEnd('\n');
        Assert.EndsWith("==", value, StringComparison.Ordinal);
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        var last = value[^3];
        var altered = Alphabet[Alphabet.IndexOf(last, StringComparison.Ordinal) ^ 1];
        var variant = value[..^3] + altered + "==";

        Assert.True(Convert.TryFromBase64String(variant, new byte[80], out _));
        Assert.False(Verify(key, Line(variant), out _));
    }

    [Fact]
    public void Sign_rejects_bad_inputs()
    {
        using var key = Fresh();

        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, "bad name", Time, Origin, Seq, Head));
        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, "a+b", Time, Origin, Seq, Head));
        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, new string('a', 201), Time, Origin, Seq, Head));
        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, Name, Time, "bad\norigin", Seq, Head));
        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, Name, Time, "", Seq, Head));
        Assert.Throws<ArgumentOutOfRangeException>(() => AuditCosignature.Sign(key, Name, -1, Origin, Seq, Head));
        Assert.Throws<ArgumentOutOfRangeException>(() => AuditCosignature.Sign(key, Name, Time, Origin, -1, Head));
        Assert.Throws<ArgumentException>(() => AuditCosignature.Sign(key, Name, Time, Origin, Seq, Head[..31]));
    }

    [Fact]
    public void Hostile_lines_never_throw()
    {
        using var key = Fresh();
        var line = AuditCosignature.Sign(key, Name, Time, Origin, Seq, Head);

        foreach (var hostile in new[] { "", "\n", "—", "— " + Name + " ", Line("!!!!"), Line(""), "﻿" + line, line.Replace("—", "-", StringComparison.Ordinal),
            line + new string('A', 100_000), Line("AAAA\0AAAA"), line.Replace(Name, Name + "́", StringComparison.Ordinal) })
        {
            Assert.False(Verify(key, hostile, out _));
        }
    }

    private static byte[] AuditCheckpointKeyId(string name, Key key)
        => Ryzhuk.Assistant.Core.Audit.AuditCheckpointNote.KeyId(name, key.PublicKey.Export(KeyBlobFormat.RawPublicKey));

    [Fact]
    public void Type_04_key_id_differs_from_the_checkpoint_type_01_key_id()
    {
        using var key = Fresh();
        var pub = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);

        Assert.NotEqual(AuditCheckpointKeyId(Name, key), AuditCosignature.KeyId(Name, pub));
        var data = Encoding.UTF8.GetBytes(Name).Concat(new byte[] { 0x0A, 0x04 }).Concat(pub).ToArray();
        Assert.Equal(SHA256.HashData(data)[..4], AuditCosignature.KeyId(Name, pub));
    }
}
