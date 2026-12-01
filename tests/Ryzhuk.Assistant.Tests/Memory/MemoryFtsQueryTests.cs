using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Memory;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMLOCAL1C1: the FTS5 MATCH string is built only from quoted letter/digit runs with a prefix star (<c>"run"*</c>), so no user character reaches FTS5 syntax.</summary>
public sealed class MemoryFtsQueryTests
{
    private static readonly Regex Shape = new("""^("[\p{L}\p{N}]{2,}"\*( OR "[\p{L}\p{N}]{2,}"\*){0,11})?$""", RegexOptions.CultureInvariant);

    public static TheoryData<string> Hostile => new()
    {
        "\"",
        "*",
        "NEAR(a b)",
        "-x",
        "a OR b",
        "col:x",
        "\0",
        "\"unterminated ab",
        "ab\0cd \u0001 ef",
        new string('a', 5000),
        string.Join(' ', Enumerable.Range(0, 100).Select(i => "term" + i)),
        "perché",
        "x{y}(z)^w ~v",
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Build_HostileInput_OnlyQuotedLetterDigitRuns(string q)
    {
        var match = MemoryFtsQuery.Build(q);

        Assert.True(match is null || Shape.IsMatch(match), $"Build produced '{match}'");
    }

    [Fact]
    public void Build_KeepsLettersAndDigitsAsPrefixTerms_AtMostTwelve()
    {
        Assert.Equal("\"perch\u00e9\"* OR \"ab12\"*", MemoryFtsQuery.Build("perch\u00e9, a ab12"));
        var many = MemoryFtsQuery.Build(string.Join(' ', Enumerable.Range(10, 40)));

        Assert.Equal(12, MemoryFtsQuery.TermCount(many));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("a b c")]
    [InlineData("\"*-:()")]
    public void Build_NoUsableRun_ReturnsNull(string q)
    {
        Assert.Null(MemoryFtsQuery.Build(q));
        Assert.Equal(0, MemoryFtsQuery.TermCount(null));
    }
}
