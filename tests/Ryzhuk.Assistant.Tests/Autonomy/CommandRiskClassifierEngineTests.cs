using System.Reflection;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Autonomy;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// CMDRISKLOAD1 fix round: switching a regex to NonBacktracking must not change what it matches. The options-only inventory
/// cannot see a different match span (a lazy loop), so every switched regex is compared with its backtracking twin.
/// </summary>
public sealed class CommandRiskClassifierEngineTests
{
    private static readonly TimeSpan TwinTimeout = TimeSpan.FromSeconds(10);

    // Shell tokens of the brief plus the characters the classifier splits, quotes and normalizes on.
    private static readonly string[] ShellTokens =
    [
        "cmd", "cmd.exe", "/c", "/k", "/r", "/q", "/x", ";", "|", "&", "&&", "||", "\"", "'", " ", "\n", "\r\n", "`", "^", "$", "@", "{", "}", "(", ")", "=", ",", "#", "<#", "#>",
        "-enc", "-EncodedCommand", "powershell", "New-LocalUser", "Set-MpPreference", "AAAA", "c:", "\\", "/", "..", ".", "~", "x", "-Direction", "Outbound",
    ];

    // Path-shaped tokens, for the dot-segment normalizer and the separator patterns.
    private static readonly string[] PathTokens =
    [
        "/", "\\", "//", "\\\\", ".", "..", "/.", "/..", "\\..", "c:", "C:", "a", "b", "usr", "$env:x", "~", ",", ":", " ", "\t", "\n", "é", "_", "5", "\u200D", "\u200C", "\u00A0", "\u2003", "\u0903", "\u0300", "\u203F", "\u2028", "(", ")",
    ];

    /// <summary>Every literal input of the existing classifier tests (InlineData and MemberData), a deterministic generated set, and hand-made hostile cases.</summary>
    internal static IReadOnlyList<string> Corpus()
    {
        var corpus = new List<string>();
        foreach (var method in typeof(CommandRiskClassifierTests).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            foreach (var attribute in method.GetCustomAttributes<Xunit.Sdk.DataAttribute>())
            {
                corpus.AddRange(attribute.GetData(method).SelectMany(row => row).OfType<string>());
            }
        }

        Assert.True(corpus.Count > 100, "existing test inputs not found: " + corpus.Count);
        corpus.AddRange(
        [
            "cmd /q /c /x;New-LocalUser /c", "cmd.exe /q /c  /trcmd.exe /q /c", "cmd /c net user x /add", "cmd /q /c /x(net user x /add) /k",
            @"Remove-Item C:\Windows\..\Users\o -Recurse", @"a\.\b\..\c", @"c:\..\x", @"C:\..", "a/..", "/./", "x/./y/../z/..", "..\\..\\a", ".\\..\\", "~/..", "a,b/..", "$x/..", "a:/..",
        ]);

        var random = new Seeded(20261127);
        for (var i = 0; i < 3500; i++)
        {
            corpus.Add(string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => ShellTokens[random.Next(ShellTokens.Length)] + (random.Next(3) == 0 ? "" : " "))));
        }

        for (var i = 0; i < 2000; i++)
        {
            // A cmd wrapper with switches before the first /c|/k|/r and slash-prefixed tail tokens: the shape that hid a span difference.
            var switches = string.Concat(Enumerable.Range(0, random.Next(0, 4)).Select(_ => " /" + new[] { "q", "x", "tr", "c", "k", "r", "d" }[random.Next(7)]));
            var tail = string.Concat(Enumerable.Range(0, random.Next(0, 5)).Select(_ => ShellTokens[random.Next(ShellTokens.Length)] + (random.Next(2) == 0 ? "" : " ")));
            corpus.Add("cmd" + (random.Next(2) == 0 ? ".exe" : "") + switches + " /" + "ckr"[random.Next(3)] + " " + tail);
        }

        for (var i = 0; i < 3000; i++)
        {
            corpus.Add(string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => PathTokens[random.Next(PathTokens.Length)])));
        }

        Assert.True(corpus.Count >= 5000);
        return corpus;
    }

    // Fixed-seed generator (xorshift): the corpus never changes between runs, and no System.Random in a security-test project.
    private sealed class Seeded(uint seed)
    {
        private uint state = seed;

        public int Next(int max) => Next(0, max);

        public int Next(int min, int max)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return min + (int)(state % (uint)(max - min));
        }
    }

    private static string Describe(Match m) => m.Index + ":" + m.Length + "[" + string.Join(",", m.Groups.Cast<Group>().Select(g => g.Success ? g.Index + ":" + g.Length : "-")) + "]";

    private static string Fingerprint(Regex regex, string input) => string.Join(
        "|",
        regex.IsMatch(input),
        string.Join(";", regex.Matches(input).Select(Describe)),
        regex.Replace(input, "<$&>"),
        regex.Replace(input, ""),
        string.Join("\u0001", regex.Split(input)));

    [Fact]
    public void SwitchedPatterns_MatchSameSpansAsBacktracking()
    {
        var switched = CommandRiskClassifier.AllRegexes.Where(r => (r.Regex.Options & RegexOptions.NonBacktracking) != 0).ToList();
        Assert.True(switched.Count > 20, "too few NonBacktracking regexes: " + switched.Count);
        var inputs = Corpus().SelectMany(s => new[] { s, s.ToLowerInvariant() }).Distinct(StringComparer.Ordinal).ToList();
        var differences = new List<string>();
        foreach (var (name, regex) in switched)
        {
            var twin = new Regex(regex.ToString(), regex.Options & ~RegexOptions.NonBacktracking, TwinTimeout);
            foreach (var input in inputs)
            {
                if (Fingerprint(regex, input) != Fingerprint(twin, input))
                {
                    differences.Add(name + " differs on: " + input.Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal));
                    break;
                }
            }
        }

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }

    // The regex the path normalizer replaced (DotSegment, before CMDRISKLOAD1 fix round 1), kept here as the reference.
    private static readonly Regex ReferenceDotSegment = new(
        @"[\\/]\.(?=[\\/]|\s|$)|(?<![^\\/\s])(?!\.\.?(?:[\\/]|\s|$))[^\\/\s,$~]*[^\\/\s:,$~][\\/]\.\.(?=[\\/]|\s|$)|(?<=\b[a-z]:)[\\/]\.\.(?=[\\/]|\s|$)",
        RegexOptions.CultureInvariant,
        TwinTimeout);

    [Fact]
    public void ResolveDotSegments_GivesSameResultAsTheReplacedRegex()
    {
        var differences = new List<string>();
        foreach (var input in Corpus().SelectMany(s => new[] { s, s.ToLowerInvariant() }).Distinct(StringComparer.Ordinal))
        {
            var expected = ReferenceDotSegment.Replace(input, "");
            var actual = CommandRiskClassifier.ResolveDotSegments(input);
            if (expected != actual && differences.Count < 20)
            {
                differences.Add("input [" + input + "] expected [" + expected + "] actual [" + actual + "]");
            }
        }

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }

    [Theory]
    [InlineData(@"c:\windows\..\users", @"c:\\users")]
    [InlineData(@"c:\a\..\users", @"c:\\users")]
    [InlineData(@"c:\..", "c:")]
    [InlineData(@"a\.\b", @"a\b")]
    [InlineData(@"$x\..\b", @"$x\..\b")]
    [InlineData(@"a,b\..", @"a,b\..")]
    [InlineData(@"..\..\a", @"..\..\a")]
    [InlineData("", "")]
    public void ResolveDotSegments_KnownPaths(string path, string expected)
    {
        Assert.Equal(expected, ReferenceDotSegment.Replace(path, ""));
        Assert.Equal(expected, CommandRiskClassifier.ResolveDotSegments(path));
    }

    [Theory]
    [InlineData("cmd /q /c /x;New-LocalUser /c")]
    [InlineData("cmd.exe /q /c /x;New-LocalUser /k")]
    [InlineData("cmd /d /c /x;New-LocalUser /r")]
    public void Classify_CmdWrapperWithSwitchBeforeC_KeepsInnerStatement(string command) =>
        Assert.Equal(CommandRiskFlags.ReducesSecurity, CommandRiskClassifier.Classify(command));

    [Fact]
    public void Corpus_IsDeterministic() => Assert.Equal(Corpus(), Corpus());
}
