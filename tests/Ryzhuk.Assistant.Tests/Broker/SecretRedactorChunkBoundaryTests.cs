using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Tests.Broker;

/// <summary>
/// TASK-013a: <see cref="SecretRedactor.RedactChunked"/> splits long text into 65 536-character chunks; a secret
/// straddling a chunk boundary must still be redacted, and the chunked result must equal the one-shot one.
/// </summary>
public sealed class SecretRedactorChunkBoundaryTests
{
    private const int Boundary = 65_536;

    private readonly SecretRedactor _redactor = SecretRedactor.FromFile(SecretPatternSamples.PatternsPath);

    /// <summary>Benign filler: no pattern matches it, and it has no long alphanumeric runs.</summary>
    private static string Filler(int length)
    {
        const string unit = "lorem ipsum dolor sit amet, consectetur.\n";
        var builder = new StringBuilder(length + unit.Length);
        while (builder.Length < length) builder.Append(unit);
        return builder.ToString(0, length);
    }

    private static string WithSecretAt(int position, string secret, int total) =>
        Filler(position) + secret + Filler(total - position - secret.Length);

    [Theory]
    [InlineData(-1)]
    [InlineData(-10)]
    [InlineData(-25)]
    [InlineData(-45)]
    public void A_token_straddling_the_boundary_is_redacted(int offsetFromBoundary)
    {
        var secret = "gh" + "p_" + new string('x', 40);
        var text = WithSecretAt(Boundary + offsetFromBoundary, secret, Boundary * 2 + 500);

        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.DoesNotContain("xxxx", result.Text);
        Assert.DoesNotContain("gh" + "p_", result.Text);
        Assert.Contains("[REDACTED:github-personal-token]", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
    }

    [Theory]
    [InlineData(-10)]    // inside the BEGIN marker
    [InlineData(-300)]   // inside the body
    [InlineData(-3_000)] // deep inside the body
    [InlineData(0)]      // inside the END marker
    public void A_private_key_block_straddling_the_boundary_is_redacted(int offsetFromBoundary)
    {
        var body = string.Join('\n', Enumerable.Range(0, 60).Select(static i => "FAKEBODY" + new string('Q', 50) + i.ToString(CultureInfo.InvariantCulture)));
        var block = SecretPatternSamples.Pem("RSA", body);
        // offset 0 places the block so that the boundary falls 20 characters before its end, i.e. inside the END marker.
        var position = offsetFromBoundary == 0 ? Boundary - block.Length + 20 : Boundary + offsetFromBoundary;
        var text = WithSecretAt(position, block, Boundary * 2 + 500);

        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.DoesNotContain("FAKEBODY", result.Text);
        Assert.DoesNotContain("BEGIN RSA", result.Text);
        Assert.DoesNotContain("END RSA", result.Text);
        Assert.Contains("[REDACTED:private-key-full-block]", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
    }

    [Fact]
    public void A_private_key_header_straddling_the_boundary_is_redacted()
    {
        var header = SecretPatternSamples.PemHeader("EC");
        var text = WithSecretAt(Boundary - 12, header, Boundary + 4_000);

        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.DoesNotContain("BEGIN EC", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
    }

    [Fact]
    public void A_token_longer_than_a_chunk_is_redacted_whole()
    {
        // 150 000 characters: far beyond a chunk; no tail may survive.
        var secret = "sk" + "-" + new string('z', 150_000);
        var text = WithSecretAt(Boundary - 30_000, secret, Boundary * 4);

        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.DoesNotContain("zzzz", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
    }

    [Fact]
    public void Several_secrets_across_several_boundaries_match_the_one_shot_result()
    {
        var token = "gh" + "s_" + new string('y', 36);
        var builder = new StringBuilder(Filler(Boundary - 20));
        for (var i = 0; i < 5; i++)
        {
            builder.Append(token).Append(Filler(Boundary - token.Length));
        }

        var text = builder.ToString();
        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.DoesNotContain("yyyy", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(Boundary)]
    [InlineData(Boundary + 1)]
    [InlineData(Boundary * 3 + 17)]
    public void Text_without_secrets_is_returned_unchanged(int length)
    {
        var text = Filler(length);

        var result = _redactor.RedactChunked(text);

        Assert.True(result.Complete);
        Assert.Equal(text, result.Text);
    }

    [Fact]
    public void Five_megabytes_are_redacted_in_a_few_seconds()
    {
        var secret = "gh" + "p_" + new string('w', 40);
        var builder = new StringBuilder(5 * 1024 * 1024 + 1024);
        var unit = Filler(1024 * 1024 - secret.Length);
        for (var i = 0; i < 5; i++) builder.Append(unit).Append(secret);
        builder.Append(Filler(100));
        var text = builder.ToString();

        var stopwatch = Stopwatch.StartNew();
        var result = _redactor.RedactChunked(text);
        stopwatch.Stop();

        Assert.True(result.Complete);
        Assert.DoesNotContain("wwww", result.Text);
        Assert.Equal(5, CountOccurrences(result.Text, "[REDACTED:github-personal-token]"));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public void A_chunk_that_times_out_is_dropped_and_only_that_chunk()
    {
        var slow = SecretRedactor.FromJson("""{"patterns":[{"name":"slow","regex":"^(a+)+$"}]}""");
        // First chunk: harmless (the anchored pattern fails at once); second chunk starts with a catastrophic run.
        var first = new string('b', Boundary);
        var text = first + new string('a', 45) + "!";

        var result = slow.RedactChunked(text);

        Assert.False(result.Complete);
        Assert.Equal(first, result.Text);
    }

    [Fact]
    public void Interleaving_matches_in_a_long_chain_are_redacted_in_linear_time()
    {
        // "token:" + 12 alnum + a JWT-shaped run: the secret-assignment and jwt matches interleave, which used to make
        // boundary probing quadratic. 1.2 MB of it must redact quickly and equal the one-shot result.
        var unit = "token" + ":" + "abcdefghijkl" + "ey" + "J" + "abcd" + "." + "efgh" + "." + "ijkl";
        var text = string.Concat(Enumerable.Repeat(unit, 1_200_000 / unit.Length + 1));

        var stopwatch = Stopwatch.StartNew();
        var result = _redactor.RedactChunked(text);
        stopwatch.Stop();

        Assert.True(result.Complete);
        Assert.Contains("[REDACTED:", result.Text);
        Assert.Equal(_redactor.Redact(text), result.Text);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public void A_match_longer_than_the_protected_span_cap_fails_closed_with_no_text()
    {
        var text = Filler(100) + "gh" + "p_" + new string('v', 4 * 1024 * 1024 + 10) + Filler(100);

        var result = _redactor.RedactChunked(text);

        Assert.False(result.Complete);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void A_timeout_while_locating_matches_fails_closed_and_emits_no_raw_text()
    {
        var slow = SecretRedactor.FromJson("""{"patterns":[{"name":"slow","regex":"(a+)+$"}]}""");
        var text = new string('b', Boundary + 100) + new string('a', 45) + "!";

        var result = slow.RedactChunked(text);

        Assert.False(result.Complete);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void A_clean_run_is_complete()
    {
        var result = _redactor.RedactChunked(Filler(Boundary * 2));

        Assert.True(result.Complete);
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var index = text.IndexOf(needle, StringComparison.Ordinal); index >= 0; index = text.IndexOf(needle, index + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
