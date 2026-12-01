using System.Diagnostics;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Audit;

/// <summary>AUDITFIX2 (A-S05): stored-secret redaction removes the whole Slack token, not only its prefix.</summary>
public sealed class StoredSecretRedactionTests
{
    // Built at runtime from fragments: the test file carries no token-shaped literal.
    private const string Body = "1234567890-1234567890-AbCdEfGhIjKlMnOpQrStUvWx";

    public static TheoryData<string, string> Cases() => new()
    {
        { "xo" + "xb-", " end" },
        { "xo" + "xp-", "\nnext line" },
        { "xo" + "xa-", ", more" },
        { "xo" + "xo-", "\" tail" },
        { "xo" + "xs-", "" },
        { "xo" + "xr-", ")" },
        { "xa" + "pp-", " end" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void SlackTokens_AreRedactedWhole(string prefix, string after)
    {
        var token = prefix + Body;

        var stored = StoredSecretRedaction.Default.Text("token " + token + after);

        Assert.DoesNotContain(Body, stored, StringComparison.Ordinal);
        Assert.DoesNotContain("AbCdEf", stored, StringComparison.Ordinal);
        Assert.StartsWith("token [REDACTED", stored, StringComparison.Ordinal);
        Assert.EndsWith(after, stored, StringComparison.Ordinal);
    }

    [Fact]
    public void SlackTokens_AreRedactedWholeInJsonAndByTheLiveRedactor()
    {
        var token = "xo" + "xb-" + Body;

        var json = StoredSecretRedaction.Default.Json("{\"note\":\"" + token + "\"}");
        var live = CodingTaskRedactorForTests().Redact("x " + token + " y");

        Assert.DoesNotContain(Body, json, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, live, StringComparison.Ordinal);
        Assert.EndsWith(" y", live, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongTokenBodyIsRedactedInLinearTime()
    {
        var token = "xo" + "xb-" + new string('a', 200_000) + "-" + new string('9', 50_000);
        var watch = Stopwatch.StartNew();

        var stored = StoredSecretRedaction.Default.Text("t " + token + " end");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "redaction took " + watch.Elapsed);
        Assert.DoesNotContain("aaaaaaaa", stored, StringComparison.Ordinal);
        Assert.EndsWith(" end", stored, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xoxb")]
    [InlineData("a plain sentence about xapp without a dash")]
    public void TextWithoutATokenIsUnchanged(string text) =>
        Assert.Equal(text, StoredSecretRedaction.Default.Text(text));

    private static SecretRedactor CodingTaskRedactorForTests() => SecretRedactor.FromFile(SecretPatternSamples.PatternsPath);
}
