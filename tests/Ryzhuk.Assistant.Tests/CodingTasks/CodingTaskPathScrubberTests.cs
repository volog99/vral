using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-029: the host-path scrubber applied to every text of the dataset.</summary>
public sealed class CodingTaskPathScrubberTests
{
    private static CodingTaskPathScrubber Scrubber(string? home = @"C:\Users\Alice", Func<string, string?>? shortNameOf = null) =>
        new([@"C:\Users\Alice\AppData\Local\RyzhukAssistant", @"D:\work\rz"], home, shortNameOf ?? (_ => null));

    [Theory]
    [InlineData(@"C:\Users/Alice/AppData\Local/RyzhukAssistant\x", @"<data>\x")]
    [InlineData(@"C:/Users\Alice\AppData/Local\RyzhukAssistant/x", "<data>/x")]
    [InlineData(@"d:\work/rz/coding", @"<data>/coding")]
    [InlineData(@"in C:\Users/Alice\notes", @"in <home>\notes")]
    public void Scrub_MatchesMixedSeparatorsAtEveryBoundary(string text, string expected) =>
        Assert.Equal(expected, Scrubber().Scrub(text));

    [Theory]
    [InlineData("/c/Users/Alice/AppData/Local/RyzhukAssistant/assistant.db", "<data>/assistant.db")]
    [InlineData("/mnt/c/Users/Alice/AppData/Local/RyzhukAssistant/assistant.db", "<data>/assistant.db")]
    [InlineData("/MNT/C/users/alice/notes", "<home>/notes")]
    [InlineData("cd /d/work/rz/coding && ls", "cd <data>/coding && ls")]
    [InlineData("/mnt/d/work/rz", "<data>")]
    [InlineData("/c/Users/Alice", "<home>")]
    public void Scrub_MatchesGitBashAndWslForms(string text, string expected) =>
        Assert.Equal(expected, Scrubber().Scrub(text));

    [Theory]
    [InlineData(@"""C:\\\\Users\\\\Alice\\\\AppData\\\\Local\\\\RyzhukAssistant\\\\x""", @"""<data>\\\\x""")]
    [InlineData(@"C:\\\\Users\\\\Alice\\\\notes", @"<home>\\\\notes")]
    public void Scrub_MatchesDoubleEscapedJson(string text, string expected) =>
        Assert.Equal(expected, Scrubber().Scrub(text));

    [Theory]
    [InlineData(@"C:\Users\ALICE~1\notes", @"<home>\notes")]
    [InlineData(@"c:/users/alice~1/notes", "<home>/notes")]
    [InlineData(@"C:\\Users\\ALICE~1\\APPDA~1\\Local\\RYZHUK~1\\x", @"<data>\\x")]
    [InlineData(@"/mnt/c/Users/ALICE~1/notes", "<home>/notes")]
    public void Scrub_MatchesTheShortNameOfEachRoot(string text, string expected)
    {
        // A stand-in for GetShortPathName, so the test does not depend on the machine.
        static string? Shorten(string root) => root
            .Replace("AppData", "APPDA~1", StringComparison.Ordinal)
            .Replace("RyzhukAssistant", "RYZHUK~1", StringComparison.Ordinal)
            .Replace("Alice", "ALICE~1", StringComparison.Ordinal) is var shortened && shortened != root ? shortened : null;

        Assert.Equal(expected, Scrubber(shortNameOf: Shorten).Scrub(text));
    }

    [Fact]
    public void Scrub_AFailingShortNameLookup_DoesNotBreakTheLongForms()
    {
        var scrubber = Scrubber(shortNameOf: _ => throw new IOException("no 8.3 names"));

        Assert.Equal(@"<home>\x", scrubber.Scrub(@"C:\Users\Alice\x"));
    }

    [Theory]
    [InlineData(@"C:\Users\Alice2\notes")]
    [InlineData(@"C:\Users\Alice_old")]
    [InlineData(@"C:\Users/Alicia/notes")]
    [InlineData("/c/Users/Alice2/notes")]
    [InlineData("/mnt/c/Users/Alice_old/notes")]
    [InlineData("/mnt/e/Users/Alice/notes")]
    [InlineData("/cc/Users/Alice/notes")]
    [InlineData("x/c/Users/Alice/notes")]
    [InlineData(@"E:\Users\Alice\notes")]
    [InlineData(@"C:\Users\ALICE~2\notes")]
    [InlineData(@"C:\Users\Alice2\AppData\Local\RyzhukAssistant")]
    [InlineData(@"C:\\\\Users\\\\Alice2\\\\x")]
    public void Scrub_LeavesSimilarButDifferentPathsAlone(string text) =>
        Assert.Equal(text, Scrubber(shortNameOf: r => r.Replace("Alice", "ALICE~1", StringComparison.Ordinal)).Scrub(text));

    [Fact]
    public void Scrub_ReplacesTheMostSpecificRootFirst_AcrossSpellings()
    {
        Assert.Equal(
            "<data>/x and <home>/other",
            Scrubber().Scrub("/mnt/c/Users/Alice/AppData/Local/RyzhukAssistant/x and /c/Users/Alice/other"));
    }

    [Theory]
    [InlineData(@"open C:\Users\Alice\AppData\Local\RyzhukAssistant\assistant.db now", @"open <data>\assistant.db now")]
    [InlineData("open C:/Users/Alice/AppData/Local/RyzhukAssistant/assistant.db", "open <data>/assistant.db")]
    [InlineData(@"""C:\\Users\\Alice\\AppData\\Local\\RyzhukAssistant\\x""", @"""<data>\\x""")]
    [InlineData(@"c:\users\ALICE\appdata\local\ryzhukassistant\x", @"<data>\x")]
    [InlineData(@"clone in D:\work\rz\coding\t1", @"clone in <data>\coding\t1")]
    [InlineData(@"profile C:\Users\Alice\.ssh\id and C:/Users/alice/notes", @"profile <home>\.ssh\id and <home>/notes")]
    [InlineData(@"C:\Users\Alice\AppData\Local\RyzhukAssistant", "<data>")]
    public void Scrub_ReplacesEverySpellingOfARoot(string text, string expected) =>
        Assert.Equal(expected, Scrubber().Scrub(text));

    [Fact]
    public void Scrub_DoesNotMatchAMereNamePrefix()
    {
        const string text = @"C:\Users\Alice2\notes and D:\work\rz_old\x";

        Assert.Equal(text, Scrubber().Scrub(text));
    }

    [Fact]
    public void Scrub_TheDataRootBelowTheProfileBecomesData_NotHomePlusSuffix()
    {
        var result = Scrubber().Scrub(@"C:\Users\Alice\AppData\Local\RyzhukAssistant\x and C:\Users\Alice\other");

        Assert.Equal(@"<data>\x and <home>\other", result);
    }

    [Fact]
    public void Scrub_WithoutHome_LeavesTheProfileAlone()
    {
        const string text = @"C:\Users\Alice\notes";

        Assert.Equal(text, Scrubber(home: null).Scrub(text));
        Assert.Equal(text, Scrubber(home: "  ").Scrub(text));
    }

    [Fact]
    public void Scrub_IgnoresDegenerateRoots()
    {
        var scrubber = new CodingTaskPathScrubber(["", "/", @"\"], "/");

        Assert.Equal("/usr/bin and \\x", scrubber.Scrub("/usr/bin and \\x"));
    }

    [Fact]
    public void Scrub_TrailingSeparatorOfARoot_IsTolerated()
    {
        var scrubber = new CodingTaskPathScrubber([@"D:\work\rz\"], null);

        Assert.Equal(@"<data>\coding", scrubber.Scrub(@"D:\work\rz\coding"));
    }
}
