using Ryzhuk.Assistant.Core.Audit;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITANCHOR2A: the running SHA-256 head over (seq, mac); known answers were computed independently of the implementation.</summary>
public sealed class AuditChainHeadTests
{
    private const string InitialHex = "accbf8ee512cfb94a8ce8bcf8ce24531423f3163c8e4ee7e6aaf58e1aa81eaf6";
    private const string ThirdHex = "a23a5de3c0d41e96b5b6e9222509db581a9345d0c420883bce7f8c9f27dcbf97";

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static string MacOf(Func<int, byte> f) => Convert.ToHexStringLower(Enumerable.Range(0, 32).Select(f).ToArray());

    private static readonly string Mac1 = MacOf(i => (byte)i);
    private static readonly string Mac2 = MacOf(_ => 0xff);
    private static readonly string Mac3 = MacOf(_ => 0x00);

    private static AuditRecord Rec(long seq, string mac) => new()
    {
        Seq = seq, At = "2026-01-01T00:00:00Z", Actor = "a", Action = "x", Outcome = "ok", Prev = "", Mac = mac,
    };

    [Fact]
    public void Initial_matches_the_known_answer_and_is_a_fresh_copy()
    {
        Assert.Equal(InitialHex, Hex(AuditChainHead.Initial));
        var a = AuditChainHead.Initial;
        a[0] ^= 0xff;
        Assert.Equal(InitialHex, Hex(AuditChainHead.Initial));
    }

    [Fact]
    public void Next_matches_the_known_answers()
    {
        var h1 = AuditChainHead.Next(AuditChainHead.Initial, 1, Mac1);
        Assert.Equal("9155b9b8a19d88915e81338207d202462a542b3a57a2de85ca90886f5b23fbd2", Hex(h1));
        var h3 = AuditChainHead.Next(AuditChainHead.Next(h1, 2, Mac2), 3, Mac3);
        Assert.Equal(ThirdHex, Hex(h3));
    }

    [Fact]
    public void Next_accepts_only_lowercase_hex()
    {
        Assert.NotEqual(Mac1, Mac1.ToUpperInvariant());
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, Mac1.ToUpperInvariant()));
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, "A" + Mac1[1..]));
    }

    [Fact]
    public void Compute_equals_the_chained_Next()
    {
        var (seq, head) = AuditChainHead.Compute([Rec(1, Mac1), Rec(2, Mac2), Rec(3, Mac3)]);
        Assert.Equal(3, seq);
        Assert.Equal(ThirdHex, Hex(head));
    }

    [Fact]
    public void Compute_requires_the_first_record_to_have_seq_one()
    {
        Assert.Throws<ArgumentException>(() => AuditChainHead.Compute([Rec(7, Mac1), Rec(8, Mac2)]));
        Assert.Throws<ArgumentException>(() => AuditChainHead.Compute([Rec(2, Mac1)]));
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Compute([Rec(0, Mac1)]));
    }

    [Fact]
    public void Compute_rejects_a_null_sequence_with_ArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => AuditChainHead.Compute(null!));
        Assert.Equal("records", ex.ParamName);
    }

    [Fact]
    public void Compute_of_nothing_is_zero_and_Initial()
    {
        var (seq, head) = AuditChainHead.Compute([]);
        Assert.Equal(0, seq);
        Assert.Equal(AuditChainHead.Initial, head);
    }

    [Fact]
    public void Compute_rejects_a_gap_a_repeat_and_a_decreasing_seq()
    {
        Assert.Throws<ArgumentException>(() => AuditChainHead.Compute([Rec(1, Mac1), Rec(3, Mac2)]));
        Assert.Throws<ArgumentException>(() => AuditChainHead.Compute([Rec(1, Mac1), Rec(1, Mac2)]));
        Assert.Throws<ArgumentException>(() => AuditChainHead.Compute([Rec(2, Mac1), Rec(1, Mac2)]));
    }

    [Fact]
    public void Compute_changes_when_one_mac_changes()
    {
        var other = MacOf(i => (byte)(i == 5 ? 0x77 : 0xff));
        var a = AuditChainHead.Compute([Rec(1, Mac1), Rec(2, Mac2), Rec(3, Mac3)]).Head;
        var b = AuditChainHead.Compute([Rec(1, Mac1), Rec(2, other), Rec(3, Mac3)]).Head;
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(0)]
    public void Next_rejects_a_head_that_is_not_32_bytes(int length)
        => Assert.Throws<ArgumentException>(() => AuditChainHead.Next(new byte[length], 1, Mac1));

    [Theory]
    [InlineData(62)]
    [InlineData(66)]
    [InlineData(0)]
    public void Next_rejects_a_mac_of_the_wrong_length(int length)
        => Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, new string('a', length)));

    [Fact]
    public void Next_rejects_a_non_hex_mac()
    {
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, new string('g', 64)));
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, " " + new string('a', 63)));
        Assert.ThrowsAny<ArgumentException>(() => AuditChainHead.Next(AuditChainHead.Initial, 1, null!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void Next_rejects_a_seq_below_one(long seq)
        => Assert.Throws<ArgumentOutOfRangeException>(() => AuditChainHead.Next(AuditChainHead.Initial, seq, Mac1));
}
