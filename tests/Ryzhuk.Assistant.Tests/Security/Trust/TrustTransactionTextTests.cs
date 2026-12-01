using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TrustTransactionTextTests : IDisposable
{
    private readonly TrustEngineRig _rig = new();

    public void Dispose() => _rig.Dispose();

    /// <summary>The known-answer tuple hash of the spec: len32 little-endian of the UTF-8 byte count, then the UTF-8 bytes, for action, resource, payload.</summary>
    internal static string TupleHash(string action, string resource, string? payload)
    {
        using var ms = new MemoryStream();
        foreach (var part in new[] { action, resource, payload ?? string.Empty })
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            var len = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(len, bytes.Length);
            ms.Write(len);
            ms.Write(bytes);
        }

        return Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));
    }

    private static string HashOf(string text) => text[(text.LastIndexOf("sha256:", StringComparison.Ordinal) + 7)..];

    private ProofChallenge Issue(string text) => _rig.Engine.IssueChallenge(text);

    private static int RuneCount(string s) => s.EnumerateRunes().Count();

    [Fact]
    public void Build_KnownAnswer_TupleHashAndShape()
    {
        var text = TrustTransactionText.Build("memory.propose", "memory:propose", "{\"b\":2,\"a\":[1,\"x\"]}");

        Assert.Equal("memory.propose memory:propose · {\"a\":[1,\"x\"],\"b\":2} · sha256:" + TupleHash("memory.propose", "memory:propose", "{\"b\":2,\"a\":[1,\"x\"]}"), text);
        Assert.NotEqual(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{\"b\":2,\"a\":[1,\"x\"]}"))), HashOf(text));
    }

    [Fact]
    public void PayloadWithBidiAndNul_TextStillValid()
    {
        var payload = "{\"note\":\"a\\u202Eb\\u0000c\",\"k\\u0000\":1}";

        var text = TrustTransactionText.Build("memory.propose", "memory:propose", payload);

        Assert.DoesNotContain('\u202E', text);
        Assert.DoesNotContain('\0', text);
        Assert.Contains("\\u202E", text, StringComparison.Ordinal);
        Assert.Contains("\\u0000", text, StringComparison.Ordinal);
        Assert.Equal(text, Issue(text).TransactionText);
    }

    [Fact]
    public void HostileBareText_NeverThrowsAndIsAccepted()
    {
        var hostile = "a\uD800b\r\n\u2028\uE000\u200B\U000E0041x\uFE0F";

        var text = TrustTransactionText.Build(hostile, hostile, hostile);

        Assert.Equal(text, Issue(text).TransactionText);
        Assert.Equal(TupleHash(hostile, hostile, hostile), HashOf(text));
    }

    [Fact]
    public void LongCyrillicResource_FitsAndStaysReadable()
    {
        var resource = new string('\u0436', 500);

        var text = TrustTransactionText.Build("memory.propose", resource, "{\"a\":1}");

        Assert.True(RuneCount(text) <= TrustDefaults.MaxTransactionText);
        Assert.Contains("\u0436\u0436\u0436\u0436", text, StringComparison.Ordinal);
        Assert.Matches("…\\[\\+\\d+\\]", text);
        Assert.Equal(text, Issue(text).TransactionText);
        Assert.Equal(TupleHash("memory.propose", resource, "{\"a\":1}"), HashOf(text));
    }

    [Fact]
    public void LongAstralResource_NeverSplitsSurrogates()
    {
        foreach (var resource in new[] { string.Concat(Enumerable.Repeat("\U0001F600", 500)), string.Concat(Enumerable.Repeat("e\u0301", 300)), string.Concat(Enumerable.Repeat("\U0001F600", 500)) + string.Concat(Enumerable.Repeat("e\u0301", 300)) })
        {
            var text = TrustTransactionText.Build("memory.propose", resource, "{\"payload\":\"" + new string('q', 900) + "\"}");

            for (var i = 0; i < text.Length; i++)
            {
                Assert.False(char.IsLowSurrogate(text[i]) && (i == 0 || !char.IsHighSurrogate(text[i - 1])), "isolated low surrogate");
                Assert.False(char.IsHighSurrogate(text[i]) && (i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1])), "isolated high surrogate");
            }

            Assert.True(RuneCount(text) <= TrustDefaults.MaxTransactionText);
            _ = text.Normalize(System.Text.NormalizationForm.FormC);
            Assert.Equal(text, Issue(text).TransactionText);
        }
    }

    [Fact]
    public void LongPayload_CutsSummaryFirst_ResourceStaysWhole_AndNCountsRemovedElements()
    {
        var payload = "{\"p\":\"" + new string('q', 900) + "\"}";

        var text = TrustTransactionText.Build("memory.propose", "memory:note-7", payload);

        var parts = text.Split(" \u00B7 ");
        Assert.Equal("memory.propose memory:note-7", parts[0]);
        var marker = System.Text.RegularExpressions.Regex.Match(parts[1], "\u2026\\[\\+(\\d+)\\]$");
        Assert.True(marker.Success, parts[1]);
        var kept = parts[1].Length - marker.Length;
        Assert.Equal(908 - kept, int.Parse(marker.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(TrustDefaults.MaxTransactionText, RuneCount(text));
        Assert.Equal(TupleHash("memory.propose", "memory:note-7", payload), HashOf(text));
    }

    [Fact]
    public void CommonLongPrefix_DifferentHash()
    {
        var prefix = new string('a', 490);

        var one = TrustTransactionText.Build("memory.propose", prefix + "ONE", "{}");
        var two = TrustTransactionText.Build("memory.propose", prefix + "TWO", "{}");

        Assert.NotEqual(HashOf(one), HashOf(two));
        Assert.NotEqual(Issue(one).TransactionText, Issue(two).TransactionText);
    }

    [Fact]
    public void TupleBoundary_DifferentHash()
    {
        var one = TrustTransactionText.Build("a b", "c", null);
        var two = TrustTransactionText.Build("a", "b c", null);

        Assert.NotEqual(HashOf(one), HashOf(two));
        Assert.Equal(TupleHash("a b", "c", null), HashOf(one));
        Assert.Equal(TupleHash("a", "b c", null), HashOf(two));
    }

    [Fact]
    public void NullPayload_AndEmptyPayload_ShareTheHashInput()
    {
        Assert.Equal(TupleHash("x", "y", null), HashOf(TrustTransactionText.Build("x", "y", null)));
        Assert.Equal(TupleHash("x", "y", string.Empty), HashOf(TrustTransactionText.Build("x", "y", string.Empty)));
    }

    [Fact]
    public void ShortInput_IsNotTruncated_AndNfcApplied()
    {
        var text = TrustTransactionText.Build("memory.propose", "cafe\u0301", null);

        Assert.DoesNotContain("…[+", text, StringComparison.Ordinal);
        Assert.Contains("caf\u00E9", text, StringComparison.Ordinal);
    }
}
