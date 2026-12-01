using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-008: the allowed/forbidden path scope applied to a patch's file list. Pure string matching, no file system.</summary>
public sealed class CodingTaskPathScopeTests
{
    private static string[] Violating(string[]? allowed, string[]? forbidden, params string[] files) =>
        (CodingTaskPathScope.Create(allowed, forbidden)?.Check(files) ?? [])
            .Select(v => v.Path)
            .ToArray();

    private static string KindOf(string[]? allowed, string[]? forbidden, string file) =>
        CodingTaskPathScope.Create(allowed, forbidden)!.Check([file]).Single().Kind;

    [Fact]
    public void NoLists_NoScope_NothingIsChecked()
    {
        Assert.Null(CodingTaskPathScope.Create(null, null));
    }

    [Fact]
    public void EmptyAllowedList_AllowsNothing()
    {
        Assert.Equal(["a.txt", "src/b.cs"], Violating([], null, "a.txt", "src/b.cs"));
        Assert.Equal(CodingTaskPathScope.PathNotAllowed, KindOf([], null, "a.txt"));
    }

    [Fact]
    public void OnlyForbiddenList_EverythingElseIsAllowed()
    {
        Assert.Equal(["secrets/key.txt"], Violating(null, ["secrets"], "src/a.cs", "secrets/key.txt"));
        Assert.Equal(CodingTaskPathScope.PathForbidden, KindOf(null, ["secrets"], "secrets/key.txt"));
    }

    [Fact]
    public void EmptyForbiddenList_ForbidsNothing()
    {
        Assert.Empty(Violating(null, [], "anything/at/all.txt"));
    }

    [Theory]
    [InlineData("docs", "docs", true)]
    [InlineData("docs", "docs/a.md", true)]
    [InlineData("docs", "docs/deep/er/a.md", true)]
    [InlineData("docs/", "docs/a.md", true)]
    [InlineData("docs", "documents/a.md", false)]
    [InlineData("docs", "src/docs/a.md", false)]
    [InlineData("docs/a.md", "docs/a.md", true)]
    [InlineData("docs/a.md", "docs/b.md", false)]
    [InlineData("docs\\sub", "docs/sub/a.md", true)]
    public void Pattern_WithoutWildcards_MatchesThePathAndEverythingUnderIt(string pattern, string file, bool matches)
    {
        Assert.Equal(matches, Violating([pattern], null, file).Length == 0);
    }

    [Theory]
    [InlineData("src/*.cs", "src/a.cs", true)]
    [InlineData("src/*.cs", "src/a.txt", false)]
    [InlineData("src/*.cs", "src/sub/a.cs", false)]
    [InlineData("src/*", "src/a.cs", true)]
    [InlineData("src/*", "src/sub/a.cs", false)]
    [InlineData("src/*.cs", "src/a.cs/x.ps1", false)]
    [InlineData("src/a?", "src/ab/c.txt", false)]
    [InlineData("src/*/x", "src/a/x/y.txt", true)]
    [InlineData("src/**/*.cs", "src/a/b.cs/x.ps1", false)]
    [InlineData("src/**/*.cs", "src/a/b.cs", true)]
    [InlineData("src/a*", "src/abc", true)]
    [InlineData("src/a*c", "src/ac", true)]
    [InlineData("src/a*c", "src/abxc", true)]
    [InlineData("src/a*c", "src/abxd", false)]
    [InlineData("*.md", "readme.md", true)]
    [InlineData("*.md", "docs/readme.md", false)]
    [InlineData("src/?.cs", "src/a.cs", true)]
    [InlineData("src/?.cs", "src/ab.cs", false)]
    [InlineData("src/?.cs", "src/.cs", false)]
    [InlineData("src/*/x.cs", "src/a/x.cs", true)]
    [InlineData("src/*/x.cs", "src/a/b/x.cs", false)]
    public void SingleStarAndQuestionMark_StayInsideOneSegment(string pattern, string file, bool matches)
    {
        Assert.Equal(matches, Violating([pattern], null, file).Length == 0);
    }

    [Theory]
    [InlineData("src/*.cs", "src/a.cs/x.ps1")]
    [InlineData("src/*", "src/sub/a.cs")]
    [InlineData("src/a?", "src/ab/c.txt")]
    public void ForbiddenPattern_KeepsContainment_EvenWithAWildcardTail(string pattern, string file)
    {
        Assert.Equal(CodingTaskPathScope.PathForbidden, KindOf(null, [pattern], file));
    }

    [Fact]
    public void AllowedWildcardTail_DoesNotAllowADirectoryNamedLikeAFile()
    {
        Assert.Equal(["src/a.cs/x.ps1"], Violating(["src/*.cs"], null, "src/a.cs", "src/a.cs/x.ps1"));
    }

    [Theory]
    [InlineData("src/PROGRA~1/x.cs")]
    [InlineData("src/a.cs/LONGFI~2.PS1")]
    [InlineData("AB~1")]
    public void ShortNameAliasSegment_IsAViolation_EvenWhenEverythingIsAllowed(string file)
    {
        var violation = Assert.Single(CodingTaskPathScope.Create(["**"], null)!.Check([file]));

        Assert.Equal(CodingTaskPathScope.PathNotAllowed, violation.Kind);
        Assert.Equal(CodingTaskPathScope.PathNotAllowed, KindOf(null, ["other"], file));
    }

    [Theory]
    [InlineData("src/a‮b.txt", "src/a%202Eb.txt")]
    [InlineData("src/a​b.txt", "src/a%200Bb.txt")]
    [InlineData("src/a﻿b.txt", "src/a%FEFFb.txt")]
    public void ToFindings_EncodesFormatCharacters_SoTheyCannotReorderOrHideText(string path, string expectedEncoded)
    {
        var finding = Assert.Single(CodingTaskPathScope.ToFindings([new CodingTaskPathScope.Violation(path, CodingTaskPathScope.PathNotAllowed)]));

        Assert.Equal("path_not_allowed:" + expectedEncoded, finding);
    }

    [Theory]
    [InlineData("src/**", "src/a.cs", true)]
    [InlineData("src/**", "src/a/b/c.cs", true)]
    [InlineData("src/**", "src", true)]
    [InlineData("src/**", "other/a.cs", false)]
    [InlineData("**/x.cs", "x.cs", true)]
    [InlineData("**/x.cs", "a/b/x.cs", true)]
    [InlineData("**/x.cs", "a/b/y.cs", false)]
    [InlineData("src/**/x.cs", "src/x.cs", true)]
    [InlineData("src/**/x.cs", "src/a/b/x.cs", true)]
    [InlineData("src/**/x.cs", "lib/a/x.cs", false)]
    [InlineData("**", "any/thing.txt", true)]
    [InlineData("a/**/b/**/c", "a/b/c", true)]
    [InlineData("a/**/b/**/c", "a/x/b/y/z/c", true)]
    [InlineData("a/**/b/**/c", "a/x/c", false)]
    public void DoubleStar_MatchesZeroOrMoreSegments(string pattern, string file, bool matches)
    {
        Assert.Equal(matches, Violating([pattern], null, file).Length == 0);
    }

    [Theory]
    [InlineData("src/**", "SRC/A.cs")]
    [InlineData("SRC/A.CS", "src/a.cs")]
    [InlineData("src/*.CS", "Src/Util.Cs")]
    public void Matching_IsCaseInsensitive(string pattern, string file)
    {
        Assert.Empty(Violating([pattern], null, file));
    }

    [Fact]
    public void TrailingDotOrSpaceOnAPathSegment_IsTheSameDirectory()
    {
        // NTFS resolves "src./x" to "src/x": it must not slip past a forbidden "src".
        Assert.Equal(["src./x"], Violating(null, ["src"], "src./x"));
        Assert.Equal(["src /x"], Violating(null, ["src"], "src /x"));
        Assert.Empty(Violating(["src"], null, "src./x"));
    }

    [Fact]
    public void IgnorableUnicodeInAPathSegment_IsDropped()
    {
        Assert.Equal(["s\u200crc/x"], Violating(null, ["src"], "s\u200crc/x"));
    }

    [Fact]
    public void ForbiddenWinsOverAllowed()
    {
        var scope = CodingTaskPathScope.Create(["src/**"], ["src/secrets"])!;

        var violations = scope.Check(["src/a.cs", "src/secrets/key.txt", "src/SECRETS/other.txt"]);

        Assert.Equal(["src/secrets/key.txt", "src/SECRETS/other.txt"], violations.Select(v => v.Path));
        Assert.All(violations, v => Assert.Equal(CodingTaskPathScope.PathForbidden, v.Kind));
    }

    [Fact]
    public void AllowedMatchingNothing_IsNotAllowed()
    {
        var violations = CodingTaskPathScope.Create(["docs/**"], null)!.Check(["docs/a.md", "src/x.cs"]);

        Assert.Equal([new CodingTaskPathScope.Violation("src/x.cs", CodingTaskPathScope.PathNotAllowed)], violations);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("docs/../src/x.cs")]
    [InlineData("docs/./x")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/x")]
    [InlineData("docs\\x.md")]
    [InlineData("docs//x.md")]
    [InlineData("docs/x.md:stream")]
    [InlineData("docs/...")]
    [InlineData("docs/\u0001x")]
    [InlineData("")]
    public void SuspiciousPatchPaths_AreViolations_EvenWhenEverythingIsAllowed(string file)
    {
        var scope = CodingTaskPathScope.Create(["**"], null)!;

        var violation = Assert.Single(scope.Check([file]));

        Assert.Equal(file, violation.Path);
        Assert.Equal(CodingTaskPathScope.PathNotAllowed, violation.Kind);
    }

    [Fact]
    public void ForbiddenOnlyScope_StillRefusesSuspiciousPaths()
    {
        Assert.Single(CodingTaskPathScope.Create(null, ["secrets"])!.Check(["../x"]));
    }

    [Theory]
    [InlineData("C:/x")]
    [InlineData("../x")]
    [InlineData("a//b")]
    [InlineData("/abs")]
    [InlineData("\\\\server\\share")]
    [InlineData("a/{b,c}")]
    [InlineData("")]
    public void AreValid_RejectsUnsafePatterns_FromEitherList(string pattern)
    {
        Assert.False(CodingTaskPathScope.AreValid([pattern], null));
        Assert.False(CodingTaskPathScope.AreValid(null, [pattern]));
        Assert.Throws<ArgumentException>(() => CodingTaskPathScope.Create([pattern], null));
    }

    [Fact]
    public void AreValid_RejectsAnUnpairedSurrogate_AndAcceptsNullAndEmptyLists()
    {
        Assert.False(CodingTaskPathScope.AreValid(["a\ud800b"], null));
        Assert.True(CodingTaskPathScope.AreValid(null, null));
        Assert.True(CodingTaskPathScope.AreValid([], []));
        Assert.True(CodingTaskPathScope.AreValid(["docs/**", "src/*.cs"], ["secrets"]));
    }

    [Fact]
    public void ToFindings_CapsTheRecordedViolations_AndCountsTheRest()
    {
        var violations = Enumerable.Range(0, 60)
            .Select(i => new CodingTaskPathScope.Violation($"f{i}.txt", CodingTaskPathScope.PathNotAllowed))
            .ToArray();

        var findings = CodingTaskPathScope.ToFindings(violations);

        Assert.Equal(CodingTaskPathScope.MaxRecordedViolations + 1, findings.Count);
        Assert.Equal("path_not_allowed:f0.txt", findings[0]);
        Assert.Equal("path_violations_truncated:10", findings[^1]);
        Assert.All(findings, f => Assert.Equal(CodingTaskTripwirePolicy.Tier.OwnerReview, CodingTaskTripwirePolicy.TierOf(f)));
    }

    [Fact]
    public void ToFindings_EncodesCommasAndControlCharacters_SoTheyCannotSplitTheStoredList()
    {
        var findings = CodingTaskPathScope.ToFindings([new CodingTaskPathScope.Violation("a,b%\n.txt", CodingTaskPathScope.PathForbidden)]);

        var finding = Assert.Single(findings);
        Assert.Equal("path_forbidden:a%002Cb%0025%000A.txt", finding);
        Assert.DoesNotContain(',', finding);
    }

    [Fact]
    public void OtherFindings_KeepTheirTier()
    {
        Assert.False(CodingTaskPathScope.IsFinding("owner_token"));
        Assert.Equal(CodingTaskTripwirePolicy.Tier.HardStop, CodingTaskTripwirePolicy.TierOf("owner_token"));
        Assert.Equal(CodingTaskTripwirePolicy.Tier.HardStop, CodingTaskTripwirePolicy.TierOf("path_other:x"));
    }
}
