using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Fabric;

namespace Ryzhuk.Assistant.Tests.Fabric;

/// <summary>
/// TASK-019b: canonical JSON used for the signed bytes. Expected strings and hashes were produced by running the Ryzhuk OS
/// reference <c>json.dumps(v, ensure_ascii=False, separators=(",", ":"), sort_keys=True)</c> (Python 3.11) on the same values.
/// </summary>
public sealed class PeerCanonicalJsonTests
{
    private static string Canonical(string json)
    {
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(json), out var root, out var nonCanonical));
        Assert.False(nonCanonical);
        return Encoding.UTF8.GetString(PeerCanonicalJson.Serialize(root));
    }

    [Fact]
    public void Object_keys_are_sorted_by_code_point_recursively()
    {
        Assert.Equal(
            """{"-":"x","A":"y","_":null,"a":{"B":true,"z":[3,2,1]},"b":1}""",
            Canonical("""{"b":1,"a":{"z":[3,2,1],"B":true},"_":null,"-":"x","A":"y"}"""));
    }

    [Fact]
    public void Whitespace_is_removed_and_empty_containers_are_kept()
    {
        Assert.Equal("""{"a":[],"o":{}}""", Canonical(" {\r\n  \"o\" : { } ,\t\"a\" : [ ]\n} "));
    }

    [Fact]
    public void Non_ascii_text_is_emitted_raw_and_only_the_python_escapes_are_applied()
    {
        // Reference output: raw UTF-8 for e-acute, euro, U+1F600, U+2028 and U+007F (none of them escaped).
        Assert.Equal(
            "{\"s\":\"caf\u00e9 \u20ac \U0001F600 \u2028 \u007f\"}",
            Canonical("""{"s":"caf\u00e9 \u20ac \ud83d\ude00 \u2028 \u007f"}"""));

        Assert.Equal(
            """{"s":"q\"b\\s/ \b\f\n\r\t \u0000\u001f\u0001"}""",
            Canonical("""{"s":"q\"b\\s\/ \b\f\n\r\t \u0000\u001F\u0001"}"""));
    }

    [Fact]
    public void Integers_are_kept_and_the_safe_range_is_inclusive()
    {
        Assert.Equal(
            """{"arr":[1,-2,0],"max":9007199254740991,"min":-9007199254740991,"neg":-5,"zero":0}""",
            Canonical("""{"max":9007199254740991,"min":-9007199254740991,"zero":0,"neg":-5,"arr":[1,-2,0]}"""));
    }

    [Theory]
    [InlineData("""{"a":1.0}""")]
    [InlineData("""{"a":0.5}""")]
    [InlineData("""{"a":1e2}""")]
    [InlineData("""{"a":1E+2}""")]
    [InlineData("""{"a":-0}""")]
    [InlineData("""{"a":9007199254740992}""")]
    [InlineData("""{"a":-9007199254740992}""")]
    [InlineData("""{"a":18446744073709551616}""")]
    [InlineData("""{"a":[1,{"b":2.5}]}""")]
    public void Non_integer_or_out_of_range_numbers_are_non_canonical(string json)
    {
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(json), out _, out var nonCanonical));
        Assert.True(nonCanonical);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"o":{"k":1,"k":1}}""")]
    [InlineData("""{"a b":1}""")]
    [InlineData("""{"":1}""")]
    [InlineData("""{"caf\u00e9":1}""")]
    public void Duplicate_and_non_ascii_or_odd_keys_are_non_canonical(string json)
    {
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(json), out _, out var nonCanonical));
        Assert.True(nonCanonical);
    }

    [Fact]
    public void Key_longer_than_64_characters_is_non_canonical()
    {
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes("{\"" + new string('k', 65) + "\":1}"), out _, out var tooLong));
        Assert.True(tooLong);
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes("{\"" + new string('k', 64) + "\":1}"), out _, out var fits));
        Assert.False(fits);
    }

    [Fact]
    public void Nesting_deeper_than_32_levels_is_refused_as_non_canonical()
    {
        static string Nested(int depth) => string.Concat(Enumerable.Repeat("[", depth)) + string.Concat(Enumerable.Repeat("]", depth));

        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(Nested(32)), out _, out var atLimit));
        Assert.False(atLimit);

        Assert.False(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(Nested(33)), out _, out var tooDeep));
        Assert.True(tooDeep);

        Assert.False(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(Nested(5000)), out _, out var absurd));
        Assert.True(absurd);
    }

    [Fact]
    public void Input_over_256_KiB_is_refused_as_non_canonical()
    {
        var atLimit = "[\"" + new string('a', PeerCanonicalJson.MaxBytes - 4) + "\"]";
        Assert.Equal(PeerCanonicalJson.MaxBytes, Encoding.UTF8.GetByteCount(atLimit));
        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(atLimit), out _, out var ok));
        Assert.False(ok);

        Assert.False(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(atLimit + " "), out _, out var over));
        Assert.True(over);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"a":1,}""")]
    [InlineData("""{"a":1} {"b":2}""")]
    [InlineData("""{"a":1} x""")]
    [InlineData("""{"a":01}""")]
    [InlineData("""{"a":"\ud800"}""")]
    [InlineData("""{'a':1}""")]
    [InlineData("""{"a":NaN}""")]
    [InlineData("{\"a\":1} // c")]
    public void Invalid_json_is_not_parsed(string json)
    {
        Assert.False(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(json), out var root, out _));
        Assert.Null(root);
    }

    [Fact]
    public void Invalid_utf8_is_not_parsed_and_lone_surrogates_do_not_encode()
    {
        Assert.False(PeerCanonicalJson.TryParse([(byte)'"', 0xC3, 0x28, (byte)'"'], out _, out _));
        Assert.Null(PeerCanonicalJson.TryEncode("\ud800"));
        Assert.NotNull(PeerCanonicalJson.TryEncode("ok \U0001F600"));
    }

    [Fact]
    public void Cross_checked_vector_of_a_whole_envelope_matches_the_reference_implementation()
    {
        // Insertion order deliberately not sorted; hashes computed with Python hashlib over the reference canonical_json.
        const string payload = """{"task":"build","n":[1,2],"u":"\u00e9"}""";
        var envelope = $$"""
            {"messageId":"m-1","correlationId":"c-1","senderPeerId":"sha256:{{new string('a', 64)}}","recipientPeerId":"sha256:{{new string('b', 64)}}",
             "messageType":"work-order.submit","protocolVersion":"1.2","issuedAt":"2026-10-15T10:00:00.000Z","expiresAt":"2026-10-15T10:01:00.000Z",
             "nonce":"{{new string('A', 43)}}","payload":{{payload}},"payloadSha256":"bd8e3d2614f24ac1e3584f7f0af0b77ee048b05be75b48ccc8fec920a2784c3f",
             "schemaVersion":"1.0","keyFingerprint":"sha256:{{new string('a', 64)}}","scope":"work-order:submit"}
            """;

        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(payload), out var payloadTree, out _));
        Assert.Equal(
            "bd8e3d2614f24ac1e3584f7f0af0b77ee048b05be75b48ccc8fec920a2784c3f",
            Convert.ToHexStringLower(SHA256.HashData(PeerCanonicalJson.Serialize(payloadTree))));

        Assert.True(PeerCanonicalJson.TryParse(Encoding.UTF8.GetBytes(envelope), out var tree, out var nonCanonical));
        Assert.False(nonCanonical);
        Assert.Equal(
            "c59695f1901892bfa4b3a02b12ba2a83bec90a7e921a3e5c470cdab25ead0195",
            Convert.ToHexStringLower(SHA256.HashData(PeerCanonicalJson.Serialize(tree))));
    }
}
