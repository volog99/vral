using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Autonomy;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>CMDRISKLOAD1: a regex timeout must never lower the risk, and the classifier must not depend on wall-clock time where it can avoid it.</summary>
public sealed class CommandRiskClassifierTimeoutTests
{
    private const CommandRiskFlags MostRestrictive = CommandRiskFlags.ReducesSecurity | CommandRiskFlags.DeletesPersonalData;

    [Theory]
    [InlineData("Get-Date")]
    [InlineData("Set-MpPreference -DisableRealtimeMonitoring $true")]
    [InlineData(@"Remove-Item $env:USERPROFILE\Documents -Recurse")]
    [InlineData("powershell -enc VwByAGkAdABlAC0ASABvAHMAdAA=")]
    public void Classify_RegexTimeout_FailsClosedToMostRestrictive(string command) =>
        Assert.Equal(MostRestrictive, CommandRiskClassifier.Classify(command, () => throw new RegexMatchTimeoutException()));

    [Fact]
    public void Classify_TimeoutThenSuccess_NormalFlags()
    {
        var calls = 0;
        var flags = CommandRiskClassifier.Classify("net user x /add", () =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new RegexMatchTimeoutException();
            }
        });

        Assert.Equal(CommandRiskFlags.ReducesSecurity, flags);
        Assert.True(calls >= 2, "the classification was not retried: " + calls);
    }

    [Fact]
    public void Classify_TwoTimeouts_FailClosed()
    {
        var calls = 0;
        var flags = CommandRiskClassifier.Classify("Get-Date", () =>
        {
            if (Interlocked.Increment(ref calls) <= 2)
            {
                throw new RegexMatchTimeoutException();
            }
        });

        Assert.Equal(MostRestrictive, flags);
    }

    [Fact]
    public void Classify_ProbeThatDoesNotThrow_KeepsNormalFlags() =>
        Assert.Equal(CommandRiskFlags.ReducesSecurity, CommandRiskClassifier.Classify("net user x /add", () => { }));

    [Fact]
    public void EveryPattern_IsNonBacktrackingOrJustified()
    {
        var all = CommandRiskClassifier.AllRegexes;
        Assert.NotEmpty(all);
        foreach (var (name, regex) in all)
        {
            if ((regex.Options & RegexOptions.NonBacktracking) != 0)
            {
                Assert.Equal(Regex.InfiniteMatchTimeout, regex.MatchTimeout);
                continue;
            }

            Assert.True(CommandRiskClassifier.BacktrackingJustifications.TryGetValue(name, out var reason) && !string.IsNullOrWhiteSpace(reason),
                "backtracking regex without a justification: " + name);
            // A justification goes stale if the pattern changes class: "unsupported" must really be unsupported, "different span" must really be accepted.
            if (CommandRiskClassifier.SpanDiffersPatterns.Contains(name))
            {
                Assert.NotNull(new Regex(regex.ToString(), regex.Options | RegexOptions.NonBacktracking).ToString());
            }
            else
            {
                Assert.Throws<NotSupportedException>(new Action(() => new Regex(regex.ToString(), regex.Options | RegexOptions.NonBacktracking).ToString()));
            }

            Assert.NotEqual(Regex.InfiniteMatchTimeout, regex.MatchTimeout);
        }

        Assert.All(CommandRiskClassifier.BacktrackingJustifications.Keys, k => Assert.Contains(all, r => r.Name == k));
        Assert.All(CommandRiskClassifier.SpanDiffersPatterns, k => Assert.Contains(k, CommandRiskClassifier.BacktrackingJustifications.Keys));
    }

    [Fact]
    public void Budget_RetryTwinHasLargerTimeout_NonBacktrackingStaysUntouched()
    {
        foreach (var (_, regex) in CommandRiskClassifier.AllRegexes)
        {
            var retry = CommandRiskClassifier.Budget(regex, patient: true);
            if (regex.MatchTimeout == Regex.InfiniteMatchTimeout)
            {
                Assert.Same(regex, retry);
                continue;
            }

            Assert.True(retry.MatchTimeout > regex.MatchTimeout);
            Assert.Equal(regex.ToString(), retry.ToString());
            Assert.Equal(regex.Options, retry.Options);
            Assert.Same(regex, CommandRiskClassifier.Budget(regex, patient: false));
        }
    }
}
