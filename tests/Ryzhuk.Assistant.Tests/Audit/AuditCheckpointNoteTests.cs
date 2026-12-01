using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using Ryzhuk.Assistant.Core.Audit;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITANCHOR2A: C2SP signed-note checkpoint (origin, seq, head) signed with Ed25519.</summary>
public sealed class AuditCheckpointNoteTests
{
    private const string KeyName = "ryzhuk-audit/test";
    private const string Origin = "ryzhuk-audit/node-1";
    private const string Dash = "—";
    private static readonly byte[] Head = SHA256.HashData("head"u8.ToArray());

    private static Key NewKey() => Key.Create(SignatureAlgorithm.Ed25519);

    private static string Signed(Key key, long seq = 42) => AuditCheckpointNote.Sign(key, KeyName, Origin, seq, Head);

    [Fact]
    public void KeyId_matches_the_known_answer()
    {
        var pub = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        Assert.Equal("55fc3cdb", Convert.ToHexStringLower(AuditCheckpointNote.KeyId(KeyName, pub)));
    }

    [Fact]
    public void Round_trip_returns_the_same_checkpoint_and_has_the_signed_note_shape()
    {
        using var key = NewKey();
        var note = Signed(key);

        var lines = note.Split('\n');
        Assert.Equal(Origin, lines[0]);
        Assert.Equal("42", lines[1]);
        Assert.Equal(Convert.ToBase64String(Head), lines[2]);
        Assert.Equal("", lines[3]);
        Assert.StartsWith(Dash + " " + KeyName + " ", lines[4], StringComparison.Ordinal);
        Assert.Equal("", lines[5]);
        Assert.Equal(6, lines.Length);

        Assert.True(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out var cp));
        Assert.Equal(Origin, cp.Origin);
        Assert.Equal(42, cp.Seq);
        Assert.Equal(Head, cp.Head);
    }

    [Fact]
    public void Seq_zero_round_trips()
    {
        using var key = NewKey();
        Assert.True(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, Signed(key, 0), out var cp));
        Assert.Equal(0, cp.Seq);
    }

    public static TheoryData<string> Tampered() => new()
    {
        "seq", "head", "origin", "keyname", "blank", "extra", "zero", "plus", "base64", "crlf", "empty", "nosig", "badsiglen",
    };

    [Theory]
    [MemberData(nameof(Tampered))]
    public void Tampering_is_refused_without_throwing(string kind)
    {
        using var key = NewKey();
        var note = Signed(key);
        var otherHead = Convert.ToBase64String(SHA256.HashData("other"u8.ToArray()));
        var text = kind switch
        {
            "seq" => note.Replace("\n42\n", "\n43\n", StringComparison.Ordinal),
            "head" => note.Replace(Convert.ToBase64String(Head), otherHead, StringComparison.Ordinal),
            "origin" => note.Replace(Origin, "ryzhuk-audit/node-2", StringComparison.Ordinal),
            "keyname" => note.Replace(Dash + " " + KeyName, Dash + " other-key", StringComparison.Ordinal),
            "blank" => note.Replace("\n\n", "\n", StringComparison.Ordinal),
            "extra" => note + "extra\n",
            "zero" => note.Replace("\n42\n", "\n042\n", StringComparison.Ordinal),
            "plus" => note.Replace("\n42\n", "\n+42\n", StringComparison.Ordinal),
            "base64" => note.Replace(Convert.ToBase64String(Head), "!!!notbase64!!!", StringComparison.Ordinal),
            "crlf" => note.Replace("\n", "\r\n", StringComparison.Ordinal),
            "empty" => "",
            "nosig" => note[..note.IndexOf(Dash, StringComparison.Ordinal)],
            "badsiglen" => note.Replace(Dash + " " + KeyName + " ", Dash + " " + KeyName + " AAAA", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Assert.NotEqual(note, text);
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, text, out _));
    }

    private const string Base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    /// <summary>Signs ANY body text (so the signature is valid) and builds the note with the right key id: reaches the canonical checks.</summary>
    private static string SignedBody(Key key, string body, string keyName = KeyName, Func<string, string>? blobText = null)
    {
        var signature = SignatureAlgorithm.Ed25519.Sign(key, Encoding.UTF8.GetBytes(body));
        var blob = AuditCheckpointNote.KeyId(keyName, key.PublicKey.Export(KeyBlobFormat.RawPublicKey)).Concat(signature).ToArray();
        var text = Convert.ToBase64String(blob);
        return $"{body}\n{Dash} {keyName} {(blobText is null ? text : blobText(text))}\n";
    }

    private static string Body(string origin, string seq, string head) => $"{origin}\n{seq}\n{head}\n";

    /// <summary>Same bytes, different text: sets a non-zero padding bit in the last base64 character of a canonical value with one '=' pad.</summary>
    private static string WithPaddingBits(string base64)
    {
        Assert.EndsWith("=", base64, StringComparison.Ordinal);
        Assert.DoesNotContain("==", base64, StringComparison.Ordinal);
        var index = base64.Length - 2;
        var altered = base64[..index] + Base64Alphabet[Base64Alphabet.IndexOf(base64[index], StringComparison.Ordinal) + 1] + "=";
        Assert.Equal(Convert.FromBase64String(base64), Convert.FromBase64String(altered));
        return altered;
    }

    [Fact]
    public void The_helper_builds_a_note_that_verifies_when_the_body_is_canonical()
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin, "42", Convert.ToBase64String(Head)));
        Assert.True(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out var cp));
        Assert.Equal(42, cp.Seq);
    }

    public static TheoryData<string> NonCanonicalSeqs() => new() { "042", "00", "20000000000000000000", "18446744073709551615", "99999999999999999999" };

    [Theory]
    [MemberData(nameof(NonCanonicalSeqs))]
    public void A_validly_signed_note_with_a_non_canonical_or_oversized_seq_is_refused(string seq)
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin, seq, Convert.ToBase64String(Head)));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out _));
    }

    [Fact]
    public void A_validly_signed_note_with_head_base64_padding_bits_set_is_refused()
    {
        using var key = NewKey();
        var altered = WithPaddingBits(Convert.ToBase64String(Head));
        var note = SignedBody(key, Body(Origin, "42", altered));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out _));
    }

    [Fact]
    public void A_validly_signed_note_with_signature_base64_padding_bits_set_is_refused()
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin, "42", Convert.ToBase64String(Head)), blobText: WithPaddingBits);
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out _));
    }

    [Theory]
    [InlineData("a\uD800")]
    [InlineData("a\uDC00b")]
    [InlineData("caf\u00e9")]
    [InlineData("\u0430bc")]
    [InlineData("a\u007fb")]
    public void Sign_and_TryVerify_refuse_a_non_ascii_origin_or_key_name(string name)
    {
        using var key = NewKey();
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, KeyName, name, 1, Head));
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, name, Origin, 1, Head));

        var badOrigin = SignedBody(key, Body(name, "42", Convert.ToBase64String(Head)));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, badOrigin, out _));

        var badKeyName = SignedBody(key, Body(Origin, "42", Convert.ToBase64String(Head)), keyName: name);
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, name, badKeyName, out _));
    }

    [Fact]
    public void Other_public_key_and_other_key_name_are_refused()
    {
        using var key = NewKey();
        using var stranger = NewKey();
        var note = Signed(key);
        Assert.False(AuditCheckpointNote.TryVerify(stranger.PublicKey, KeyName, note, out _));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, "other-key", note, out _));
    }

    [Fact]
    public void Null_and_hostile_text_is_refused_without_throwing()
    {
        using var key = NewKey();
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, null!, out _));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, new string('x', 1_000_000), out _));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, "a\0b\n1\nAAAA\n\n" + Dash + " " + KeyName + " AAAA\n", out _));
    }

    [Theory]
    [InlineData("", KeyName)]
    [InlineData(" ", KeyName)]
    [InlineData("a b", KeyName)]
    [InlineData("a+b", KeyName)]
    [InlineData(Origin, "")]
    [InlineData(Origin, " ")]
    [InlineData(Origin, "a+b")]
    [InlineData(Origin, "a\tb")]
    public void Sign_rejects_a_bad_origin_or_key_name(string origin, string keyName)
    {
        using var key = NewKey();
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, keyName, origin, 1, Head));
    }

    [Fact]
    public void Sign_rejects_a_name_longer_than_200_chars()
    {
        using var key = NewKey();
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, KeyName, new string('a', 201), 1, Head));
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, new string('a', 201), Origin, 1, Head));
        Assert.NotEmpty(AuditCheckpointNote.Sign(key, KeyName, new string('a', 200), 1, Head));
    }

    [Theory]
    [InlineData(-1L, 32)]
    [InlineData(1L, 31)]
    [InlineData(1L, 33)]
    public void Sign_rejects_a_negative_seq_and_a_head_that_is_not_32_bytes(long seq, int headLength)
    {
        using var key = NewKey();
        Assert.ThrowsAny<ArgumentException>(() => AuditCheckpointNote.Sign(key, KeyName, Origin, seq, new byte[headLength]));
    }

    [Fact]
    public void The_signature_covers_the_body_bytes_only()
    {
        using var key = NewKey();
        var note = Signed(key);
        var body = Encoding.UTF8.GetBytes(note[..(note.IndexOf("\n\n", StringComparison.Ordinal) + 1)]);
        var sigLine = note.Split('\n')[4];
        var blob = Convert.FromBase64String(sigLine[(sigLine.LastIndexOf(' ') + 1)..]);
        Assert.Equal(68, blob.Length);
        Assert.Equal(AuditCheckpointNote.KeyId(KeyName, key.PublicKey.Export(KeyBlobFormat.RawPublicKey)), blob[..4]);
        Assert.True(SignatureAlgorithm.Ed25519.Verify(key.PublicKey, body, blob[4..]));
    }

    [Fact]
    public void Sign_rejects_a_null_key_with_ArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => AuditCheckpointNote.Sign(null!, KeyName, Origin, 1, Head));
        Assert.Equal("key", ex.ParamName);
    }

    [Fact]
    public void Sign_rejects_a_key_that_is_not_Ed25519_before_signing()
    {
        using var other = Key.Create(KeyAgreementAlgorithm.X25519);
        var ex = Assert.Throws<ArgumentException>(() => AuditCheckpointNote.Sign(other, KeyName, Origin, 1, Head));
        Assert.Equal("key", ex.ParamName);
        Assert.Contains("must be Ed25519", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("!", "~")]
    [InlineData("~", "!")]
    [InlineData("!~!~", "~!~!")]
    public void The_printable_ASCII_boundary_characters_are_valid_in_names(string origin, string keyName)
    {
        using var key = NewKey();
        var note = AuditCheckpointNote.Sign(key, keyName, origin, 1, Head);
        Assert.True(AuditCheckpointNote.TryVerify(key.PublicKey, keyName, note, out var cp));
        Assert.Equal(origin, cp.Origin);
    }

    [Fact]
    public void The_largest_seq_round_trips_and_has_19_digits()
    {
        using var key = NewKey();
        var note = Signed(key, long.MaxValue);
        Assert.Equal("9223372036854775807", note.Split('\n')[1]);
        Assert.True(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out var cp));
        Assert.Equal(long.MaxValue, cp.Seq);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("4a")]
    [InlineData("\u0664\u0662")]
    [InlineData("9223372036854775808")]
    [InlineData("42\u0000")]
    [InlineData("\u000042")]
    public void A_validly_signed_note_with_a_malformed_seq_is_refused(string seq)
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin, seq, Convert.ToBase64String(Head)));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out _));
    }

    [Fact]
    public void A_validly_signed_note_with_a_head_of_the_wrong_length_or_bad_base64_is_refused()
    {
        using var key = NewKey();
        foreach (var head in new[] { "", "AAAA", "!!!!" + new string('A', 40), Convert.ToBase64String(new byte[33]) })
        {
            var note = SignedBody(key, Body(Origin, "42", head));
            Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out var cp), head);
            Assert.Null(cp.Head);
        }
    }

    [Fact]
    public void TryVerify_refuses_a_null_key_and_a_key_of_another_algorithm_without_throwing()
    {
        using var key = NewKey();
        using var other = Key.Create(KeyAgreementAlgorithm.X25519);
        var note = Signed(key);
        Assert.False(AuditCheckpointNote.TryVerify(null!, KeyName, note, out var cp));
        Assert.Null(cp.Origin);
        Assert.False(AuditCheckpointNote.TryVerify(other.PublicKey, KeyName, note, out cp));
        Assert.Null(cp.Origin);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    [InlineData("a+b")]
    public void TryVerify_refuses_an_invalid_key_name_even_for_a_note_signed_under_it(string name)
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin, "42", Convert.ToBase64String(Head)), keyName: name);
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, name, note, out _));
    }

    [Fact]
    public void A_note_containing_a_carriage_return_is_refused_even_when_signed()
    {
        using var key = NewKey();
        var note = SignedBody(key, Body(Origin + "\r", "42", Convert.ToBase64String(Head)));
        Assert.False(AuditCheckpointNote.TryVerify(key.PublicKey, KeyName, note, out _));
    }
}
