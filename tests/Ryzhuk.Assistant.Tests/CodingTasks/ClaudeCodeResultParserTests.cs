using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// TASK-003c Task 8 (spec §3.6 step 7, §8 #11): the Claude Code result is the LAST complete top-level JSON object of stdout;
/// its text is untrusted, bounded and redacted; stderr is redacted too.
/// </summary>
public sealed class ClaudeCodeResultParserTests
{
    // Assembled at runtime so no literal secret sits in the repository; matches the github-personal-token pattern.
    private static readonly string Secret = "ghp_" + new string('a', 36);

    private const string FullResult =
        """{"type":"result","subtype":"success","is_error":false,"duration_ms":4321,"num_turns":7,"result":"All done","total_cost_usd":0.125,"usage":{"input_tokens":1200,"output_tokens":340}}""";

    [Fact]
    public void FullResult_AllFieldsMapped()
    {
        var summary = ClaudeCodeResultParser.Parse(FullResult, "");

        Assert.True(summary.Parsed);
        Assert.False(summary.IsError);
        Assert.Equal("All done", summary.ResultExcerpt);
        Assert.Equal(0.125m, summary.CostUsd);
        Assert.Equal(1200, summary.InputTokens);
        Assert.Equal(340, summary.OutputTokens);
        Assert.Equal(7, summary.NumTurns);
        Assert.Equal(TimeSpan.FromMilliseconds(4321), summary.Duration);
    }

    [Fact]
    public void TwoJsonObjects_UsesLast()
    {
        var first = """{"type":"result","is_error":true,"result":"first","num_turns":1}""";
        var second = """{"type":"result","is_error":false,"result":"second","num_turns":2}""";

        var summary = ClaudeCodeResultParser.Parse(first + "\n" + second + "\n", "");

        Assert.True(summary.Parsed);
        Assert.Equal("second", summary.ResultExcerpt);
        Assert.Equal(2, summary.NumTurns);
        Assert.False(summary.IsError);
    }

    [Fact]
    public void LogLinesBeforeAndBraceTextInsideResultString_LastObjectStillWins()
    {
        var withBraces = """{"type":"result","is_error":false,"result":"use {\"a\":1} and } and { here"}""";

        var summary = ClaudeCodeResultParser.Parse("warning: {not json}\nupdating\n" + withBraces, "");

        Assert.True(summary.Parsed);
        Assert.Equal("""use {"a":1} and } and { here""", summary.ResultExcerpt);
    }

    [Fact]
    public void ArrayOfEvents_UsesLastResultObject()
    {
        var events = """[{"type":"system","subtype":"init"},{"type":"result","is_error":false,"result":"from array"}]""";

        var summary = ClaudeCodeResultParser.Parse(events, "");

        Assert.True(summary.Parsed);
        Assert.Equal("from array", summary.ResultExcerpt);
    }

    [Fact]
    public void TruncatedJson_ParsedFalse()
    {
        var truncated = FullResult[..(FullResult.Length - 40)];

        var summary = ClaudeCodeResultParser.Parse(truncated, "");

        Assert.False(summary.Parsed);
        Assert.Equal("", summary.ResultExcerpt);
        Assert.Null(summary.CostUsd);
    }

    [Fact]
    public void TailThatStartsInsideTheObject_NestedObjectIsNotMistakenForTheResult()
    {
        // The head of the object was cut away: the only complete braces left are the nested "usage" object.
        var tail = FullResult[(FullResult.IndexOf("\"usage\"", StringComparison.Ordinal) - 1)..];

        var summary = ClaudeCodeResultParser.Parse(tail, "");

        Assert.False(summary.Parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"foo":"bar"}""")]
    [InlineData("""{"type":"result","is_error":""")]
    public void NoUsableResult_ParsedFalse(string stdout)
    {
        Assert.False(ClaudeCodeResultParser.Parse(stdout, "").Parsed);
    }

    [Fact]
    public void IsErrorTrue_Mapped()
    {
        var summary = ClaudeCodeResultParser.Parse("""{"type":"result","subtype":"error_max_turns","is_error":true,"result":"stopped"}""", "");

        Assert.True(summary.Parsed);
        Assert.True(summary.IsError);
        Assert.Equal("stopped", summary.ResultExcerpt);
    }

    [Fact]
    public void WrongTypedFields_AreIgnoredNotThrown()
    {
        var json = """{"type":"result","is_error":false,"result":42,"total_cost_usd":"free","usage":{"input_tokens":"many","output_tokens":-5},"num_turns":99999999999,"duration_ms":-1}""";

        var summary = ClaudeCodeResultParser.Parse(json, "");

        Assert.True(summary.Parsed);
        Assert.Equal("", summary.ResultExcerpt);
        Assert.Null(summary.CostUsd);
        Assert.Null(summary.InputTokens);
        Assert.Null(summary.OutputTokens);
        Assert.Null(summary.NumTurns);
        Assert.Null(summary.Duration);
    }

    [Fact]
    public void SecretInResult_Redacted()
    {
        var json = $$"""{"type":"result","is_error":false,"result":"token is {{Secret}} ok"}""";

        var summary = ClaudeCodeResultParser.Parse(json, "");

        Assert.True(summary.Parsed);
        Assert.DoesNotContain(Secret, summary.ResultExcerpt, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", summary.ResultExcerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void SecretStraddlingTheExcerptLimit_IsRedactedBeforeTruncation()
    {
        // The secret starts 10 characters before the 4000-character cut: truncating first would leave its first 10 characters.
        var text = new string('x', ClaudeCodeResultParser.MaxExcerptChars - 10) + Secret;
        var json = $$"""{"type":"result","is_error":false,"result":"{{text}}"}""";

        var summary = ClaudeCodeResultParser.Parse(json, "");

        Assert.DoesNotContain("ghp_", summary.ResultExcerpt, StringComparison.Ordinal);
        Assert.True(summary.ResultExcerpt.Length <= ClaudeCodeResultParser.MaxExcerptChars);
    }

    [Fact]
    public void LongResult_ExcerptBoundedTo4000()
    {
        var json = $$"""{"type":"result","is_error":false,"result":"{{new string('y', 50_000)}}"}""";

        var summary = ClaudeCodeResultParser.Parse(json, "");

        Assert.Equal(4_000, summary.ResultExcerpt.Length);
    }

    [Fact]
    public void ExcerptCutInsideSurrogatePair_NeverLeavesLoneSurrogate()
    {
        var emoji = char.ConvertFromUtf32(0x1F600);
        var text = new string('a', ClaudeCodeResultParser.MaxExcerptChars - 1) + emoji;
        var json = System.Text.Json.JsonSerializer.Serialize(new { type = "result", is_error = false, result = text });

        var summary = ClaudeCodeResultParser.Parse(json, "");

        Assert.Equal(ClaudeCodeResultParser.MaxExcerptChars - 1, summary.ResultExcerpt.Length);
        Assert.All(summary.ResultExcerpt, c => Assert.False(char.IsSurrogate(c)));
    }

    [Fact]
    public void HtmlInResult_KeptAsPlainText()
    {
        var html = "<img src=x onerror=alert(1)> & <b>bold</b>";
        var json = System.Text.Json.JsonSerializer.Serialize(new { type = "result", is_error = false, result = html });

        var summary = ClaudeCodeResultParser.Parse(json, "");

        // No encoding here: the panel renders with textContent.
        Assert.Equal(html, summary.ResultExcerpt);
    }

    [Fact]
    public void StderrRedacted()
    {
        var summary = ClaudeCodeResultParser.Parse("", $"error: auth failed with {Secret}\n");

        Assert.DoesNotContain(Secret, summary.StderrRedacted, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", summary.StderrRedacted, StringComparison.Ordinal);
    }

    [Fact]
    public void StderrBounded_KeepsTheEnd()
    {
        var stderr = new string('a', 20_000) + "END";

        var summary = ClaudeCodeResultParser.Parse(FullResult, stderr);

        Assert.Equal(ClaudeCodeResultParser.MaxStderrChars, summary.StderrRedacted.Length);
        Assert.EndsWith("END", summary.StderrRedacted, StringComparison.Ordinal);
    }

    [Fact]
    public void StderrIsRedactedEvenWhenStdoutIsUnparseable()
    {
        var summary = ClaudeCodeResultParser.Parse("garbage", $"leak {Secret}");

        Assert.False(summary.Parsed);
        Assert.DoesNotContain(Secret, summary.StderrRedacted, StringComparison.Ordinal);
    }

    private static IReadOnlyList<(string Name, int Count)> Denied(string permissionDenials)
    {
        var summary = ClaudeCodeResultParser.Parse($$"""{"type":"result","is_error":false,"result":"x","permission_denials":{{permissionDenials}}}""", "");
        Assert.True(summary.Parsed);
        return [.. summary.DeniedTools!.Select(d => (d.Name, d.Count))];
    }

    [Fact]
    public void DeniedTools_AbsentOrNotAnArray_Empty()
    {
        Assert.Empty(ClaudeCodeResultParser.Parse(FullResult, "").DeniedTools!);
        Assert.Empty(Denied("null"));
        Assert.Empty(Denied("""{"tool_name":"Bash"}"""));
        Assert.Empty(Denied("[]"));
    }

    [Fact]
    public void DeniedTools_ValidNames_DeduplicatedWithCounts_InFirstSeenOrder()
    {
        Assert.Equal(
            [("Write", 2), ("Bash", 1), ("mcp__srv__do.it:1-x", 1)],
            Denied("""[{"tool_name":"Write"},{"tool_name":"Bash"},{"tool_name":"Write"},{"tool_name":"mcp__srv__do.it:1-x"}]"""));
    }

    [Theory]
    [InlineData("""[{"tool_name":"has space"}]""")]
    [InlineData("""[{"tool_name":"C:\\Users\\x\\f.txt"}]""")]
    [InlineData("""[{"tool_name":"Bash\n"}]""")]
    [InlineData("""[{"tool_name":""}]""")]
    [InlineData("""[{"tool_name":7}]""")]
    [InlineData("""[{"tool_name":null}]""")]
    [InlineData("""[{"other":"Bash"}]""")]
    [InlineData("""["Bash"]""")]
    public void DeniedTools_InvalidNames_BecomeOther(string denials) =>
        Assert.Equal([("other", 1)], Denied(denials));

    [Fact]
    public void DeniedTools_NameOver64Chars_BecomesOther_And64IsAccepted()
    {
        Assert.Equal([("other", 1)], Denied($$"""[{"tool_name":"{{new string('a', 65)}}"}]"""));
        Assert.Equal([(new string('a', 64), 1)], Denied($$"""[{"tool_name":"{{new string('a', 64)}}"}]"""));
    }

    [Fact]
    public void DeniedTools_CappedAtTwentyDistinctNames_ButKnownNamesStillCounted()
    {
        var names = Enumerable.Range(0, 25).Select(i => $$"""{"tool_name":"T{{i}}"}""").Append("""{"tool_name":"T0"}""");

        var result = Denied("[" + string.Join(',', names) + "]");

        Assert.Equal(ClaudeCodeResultParser.MaxDeniedToolNames, result.Count);
        Assert.Equal(("T0", 2), result[0]);
        Assert.DoesNotContain(result, d => d.Name == "T20");
    }

    [Fact]
    public void DeniedTools_NameThatLooksLikeASecret_BecomesOther()
    {
        var aws = "AKIA" + new string('A', 16);
        Assert.Equal([("other", 2), ("Bash", 1)], Denied($$"""[{"tool_name":"{{Secret}}"},{"tool_name":"{{aws}}"},{"tool_name":"Bash"}]"""));
    }

    [Theory]
    [InlineData("""{"type":"result","is_error":false,"result":"\ud800"}""")]
    [InlineData("""{"type":"result","is_error":false,"result":"x","permission_denials":[{"tool_name":"\ud800"}]}""")]
    public void LoneSurrogateEscape_IsUnparsed_NotAnException(string stdout)
    {
        var summary = ClaudeCodeResultParser.Parse(stdout, "");

        Assert.False(summary.Parsed);
    }

    [Fact]
    public void DeniedTools_UnparsedResult_HasNone() =>
        Assert.Empty(ClaudeCodeResultParser.Parse("garbage", "").DeniedTools ?? []);
}
