using System.Text;
using Ryzhuk.Assistant.Core.Security.Trust;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security.Trust;

public sealed class TotpTests
{
    // RFC 6238 appendix B, SHA-1 seed "12345678901234567890", reduced to six digits.
    private static readonly byte[] RfcSeed = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void Rfc6238Vectors_AreReproduced(long unixSeconds, string expected)
    {
        var step = Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));

        Assert.Equal(expected, Totp.Compute(RfcSeed, step));
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(29L, 0L)]
    [InlineData(30L, 1L)]
    [InlineData(59L, 1L)]
    [InlineData(-1L, -1L)]
    [InlineData(-30L, -1L)]
    [InlineData(-31L, -2L)]
    public void StepAt_FloorsUnixSecondsByThirty(long unixSeconds, long expected) =>
        Assert.Equal(expected, Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixSeconds)));

    [Fact]
    public void OtpAuthUri_HasBase32SecretAndParameters()
    {
        var uri = Totp.OtpAuthUri(RfcSeed);

        Assert.Equal("otpauth://totp/Ryzhuk:owner?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Ryzhuk&algorithm=SHA1&digits=6&period=30", uri);
        var secret = uri.Split("secret=")[1].Split('&')[0];
        Assert.Equal(32, secret.Length);
        Assert.StartsWith("GEZDGNBV", secret, StringComparison.Ordinal);
        Assert.DoesNotContain('=', secret);
    }

    [Fact]
    public void NewSeed_Is20RandomBytes()
    {
        var first = Totp.NewSeed();
        var second = Totp.NewSeed();

        Assert.Equal(Totp.SeedBytes, first.Length);
        Assert.Equal(20, Totp.SeedBytes);
        Assert.NotEqual(first, second);
        Assert.Contains(first, b => b != 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void Compute_RejectsDigitsOutOfRange(int digits) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Totp.Compute(RfcSeed, 1, digits));

    [Fact]
    public void Compute_RejectsEmptySeed() =>
        Assert.Throws<ArgumentException>(() => Totp.Compute(ReadOnlySpan<byte>.Empty, 1));
}
