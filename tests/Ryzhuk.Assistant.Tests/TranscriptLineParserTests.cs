using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Broker;
using static Ryzhuk.Assistant.Tests.TranscriptFixtures;

namespace Ryzhuk.Assistant.Tests;

public sealed class TranscriptLineParserTests
{
    private static readonly SecretRedactor Redactor =
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    private static readonly TranscriptFileContext Main = new("sess-1", "main:sess-1", "Ryzhuk-Assistant", null);

    private const string Cwd = @"C:\r";
    private const string Branch = "task/006-agent-activity";

    private static TranscriptBatch Parse(params string[] lines) => TranscriptLineParser.ParseLines(Main, lines, Redactor);

    private static TranscriptBatch Parse(TranscriptFileContext context, params string[] lines) =>
        TranscriptLineParser.ParseLines(context, lines, Redactor);

    [Fact]
    public void SameMessageIdRepeatedPerBlock_CountsOnce()
    {
        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":10,\"output_tokens\":5}", Cwd, Branch),
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":10,\"output_tokens\":20,\"cache_read_input_tokens\":7}", Cwd, Branch),
            AssistantLine("msg_2", "claude-x", "{\"input_tokens\":1,\"output_tokens\":2}", Cwd, Branch));

        Assert.Equal(2, batch.ApiCalls.Count);
        var first = Assert.Single(batch.ApiCalls, c => c.MessageId == "msg_1");
        Assert.Equal(10, first.Usage.Input);
        Assert.Equal(20, first.Usage.Output);
        Assert.Equal(7, first.Usage.CacheRead);
        Assert.Equal("main:sess-1", first.RunId);
        Assert.Equal("claude-x", first.Model);
    }

    [Fact]
    public void CacheCreationSplit_5mAnd1h()
    {
        var usage = "{\"input_tokens\":1,\"output_tokens\":2,\"cache_creation_input_tokens\":300,"
            + "\"cache_creation\":{\"ephemeral_5m_input_tokens\":100,\"ephemeral_1h_input_tokens\":200}}";

        var call = Assert.Single(Parse(AssistantLine("msg_1", "claude-x", usage, Cwd, Branch)).ApiCalls);

        Assert.Equal(100, call.Usage.CacheWrite5m);
        Assert.Equal(200, call.Usage.CacheWrite1h);
    }

    [Fact]
    public void CacheCreationObjectAbsent_WholeTotalIsFiveMinute()
    {
        var usage = "{\"input_tokens\":1,\"output_tokens\":2,\"cache_creation_input_tokens\":300}";

        var call = Assert.Single(Parse(AssistantLine("msg_1", "claude-x", usage, Cwd, Branch)).ApiCalls);

        Assert.Equal(300, call.Usage.CacheWrite5m);
        Assert.Null(call.Usage.CacheWrite1h);
    }

    [Fact]
    public void AbsentUsageField_IsNullNotZero()
    {
        var call = Assert.Single(Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":5}", Cwd, Branch)).ApiCalls);

        Assert.Equal(5, call.Usage.Input);
        Assert.Null(call.Usage.Output);
        Assert.Null(call.Usage.CacheRead);
        Assert.Null(call.Usage.CacheWrite5m);
        Assert.Null(call.Usage.CacheWrite1h);
        Assert.Null(call.Usage.Thinking);
    }

    [Fact]
    public void MissingUsageObject_YieldsAllNullUsage()
    {
        var call = Assert.Single(Parse(AssistantLine("msg_1", "claude-x", null, Cwd, Branch)).ApiCalls);

        Assert.Equal(new TokenUsage(null, null, null, null, null, null), call.Usage);
    }

    [Fact]
    public void ThinkingTokens_AreInformationalAndNeverAddedToOutput()
    {
        var usage = "{\"input_tokens\":1,\"output_tokens\":50,\"output_tokens_details\":{\"thinking_tokens\":30}}";

        var call = Assert.Single(Parse(AssistantLine("msg_1", "claude-x", usage, Cwd, Branch)).ApiCalls);

        Assert.Equal(50, call.Usage.Output);
        Assert.Equal(30, call.Usage.Thinking);
    }

    [Fact]
    public void Meta_StoppedByUser_SetsOutcome()
    {
        var meta = TranscriptLineParser.ParseMeta(MetaJson("code-reviewer", "Review it", "toolu_9", stoppedByUser: true));
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", meta);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal(RunOutcome.StoppedByUser, batch.Run!.Outcome);
    }

    [Fact]
    public void Meta_NotStopped_OutcomeUnknown()
    {
        var meta = TranscriptLineParser.ParseMeta(MetaJson("code-reviewer", "Review it", "toolu_9", stoppedByUser: false));
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", meta);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal(RunOutcome.Unknown, batch.Run!.Outcome);
        Assert.Equal("code-reviewer", batch.Run.AgentType);
        Assert.Equal("agent-a1", batch.Run.RunId);
        Assert.Equal("sess-1", batch.Run.SessionId);
    }

    [Fact]
    public void Meta_ToolUseId_BecomesParentToolUseId()
    {
        var meta = TranscriptLineParser.ParseMeta(MetaJson("explorer", "Look around", "toolu_parent", stoppedByUser: false));
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", meta);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal("toolu_parent", batch.Run!.ParentToolUseId);
    }

    [Fact]
    public void Meta_Description_SanitizedAndBounded()
    {
        var token = "ghp_" + new string('a', 36);
        var description = "Rev\u202Eiew " + token + " " + new string('x', 500);
        var meta = TranscriptLineParser.ParseMeta(MetaJson("code-reviewer", description, "toolu_9", stoppedByUser: false));
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", meta);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        var clean = batch.Run!.Description!;
        Assert.True(clean.Length <= 200);
        Assert.DoesNotContain('\u202E', clean);
        Assert.DoesNotContain(token, clean, StringComparison.Ordinal);
        Assert.StartsWith("Review", clean, StringComparison.Ordinal);
    }

    [Fact]
    public void Meta_MissingAgentType_IsUnknown()
    {
        var meta = TranscriptLineParser.ParseMeta(MetaJson(null, null, null, stoppedByUser: false));
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", meta);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal("unknown", batch.Run!.AgentType);
        Assert.Null(batch.Run.Description);
        Assert.Null(batch.Run.ParentToolUseId);
    }

    [Fact]
    public void ParseMeta_InvalidJson_ReturnsNull()
    {
        Assert.Null(TranscriptLineParser.ParseMeta("{not json"));
        Assert.Null(TranscriptLineParser.ParseMeta("[1,2]"));
    }

    [Fact]
    public void MainRun_HasMainAgentTypeAndNoDescription()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal("main", batch.Run!.AgentType);
        Assert.Equal("main:sess-1", batch.Run.RunId);
        Assert.Null(batch.Run.Description);
        Assert.Null(batch.Run.ParentToolUseId);
        Assert.Equal(RunOutcome.Unknown, batch.Run.Outcome);
    }

    [Fact]
    public void Observations_TrackTimeRangeLastBranchVersionAndModel()
    {
        var batch = Parse(
            PlainLine("user", "2026-10-13T09:00:00.000Z", "2.1.280", null),
            AssistantLineAt("2026-10-13T11:00:00.000Z", "2.1.287", "msg_1", "model-a", "{\"input_tokens\":1}", Cwd, "main"),
            AssistantLineAt("2026-10-13T10:00:00.000Z", "2.1.287", "msg_2", "model-b", "{\"input_tokens\":1}", Cwd, Branch),
            PlainLine("system", "2026-10-13T10:30:00.000Z", "2.1.287", null));

        var session = batch.Session!;
        Assert.Equal("sess-1", session.SessionId);
        Assert.Equal("Ryzhuk-Assistant", session.ProjectLabel);
        Assert.Equal(Branch, session.GitBranch);
        Assert.Equal("2.1.287", session.ClientVersion);
        Assert.Equal(Utc("2026-10-13T09:00:00Z"), session.FirstAt);
        Assert.Equal(Utc("2026-10-13T11:00:00Z"), session.LastAt);
        var run = batch.Run!;
        Assert.Equal("model-b", run.Model);
        Assert.Equal(session.FirstAt, run.FirstAt);
        Assert.Equal(session.LastAt, run.LastAt);
    }

    [Fact]
    public void GitBranch_StoredBoundedToTwoHundred()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, "task/006-" + new string('b', 400)));

        Assert.True(batch.Session!.GitBranch!.Length <= 200);
    }

    [Fact]
    public void EmptyInput_HasNoObservations()
    {
        var batch = Parse();

        Assert.Null(batch.Session);
        Assert.Null(batch.Run);
        Assert.Empty(batch.ApiCalls);
        Assert.Empty(batch.Actions);
        Assert.Empty(batch.Issues);
    }

    [Fact]
    public void Edit_And_Write_BecomeFileActions()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_e", "Edit", "{\"file_path\":\"C:\\\\r\\\\src\\\\A.cs\",\"old_string\":\"x\",\"new_string\":\"y\"}"),
            ToolUse("toolu_m", "MultiEdit", "{\"file_path\":\"C:\\\\r\\\\src\\\\B.cs\",\"edits\":[]}"),
            ToolUse("toolu_n", "NotebookEdit", "{\"notebook_path\":\"C:\\\\r\\\\nb\\\\n.ipynb\",\"new_source\":\"x\"}"),
            ToolUse("toolu_w", "Write", "{\"file_path\":\"C:\\\\r\\\\docs\\\\new.md\",\"content\":\"hello\"}")));

        Assert.Equal(4, batch.Actions.Count);
        AssertAction(batch, "toolu_e", ActionKind.FileEdit, "Edit", "src/A.cs");
        AssertAction(batch, "toolu_m", ActionKind.FileEdit, "MultiEdit", "src/B.cs");
        AssertAction(batch, "toolu_n", ActionKind.FileEdit, "NotebookEdit", "nb/n.ipynb");
        AssertAction(batch, "toolu_w", ActionKind.FileCreate, "Write", "docs/new.md");
        Assert.All(batch.Actions, a =>
        {
            Assert.Equal("main:sess-1", a.RunId);
            Assert.Equal(Utc(DefaultTimestamp), a.At);
            Assert.Null(a.LinesAdded);
            Assert.Null(a.LinesRemoved);
            Assert.Null(a.CommitSha);
        });
        Assert.Empty(batch.ResultUpdates);
    }

    [Theory]
    [InlineData("Agent")]
    [InlineData("Task")]
    public void AgentTool_BecomesSpawnWithSubagentType(string tool)
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_a", tool, "{\"subagent_type\":\"code-reviewer\",\"description\":\"SENTINEL_SPAWN_DESC\",\"prompt\":\"SENTINEL_PROMPT\"}")));

        AssertAction(batch, "toolu_a", ActionKind.AgentSpawn, tool, "code-reviewer");
        var json = JsonSerializer.Serialize(batch, RyzhukJson.Options);
        Assert.DoesNotContain("SENTINEL_SPAWN_DESC", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_PROMPT", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentTool_SubagentTypeIsBoundedToSixty()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_a", "Agent", "{\"subagent_type\":\"" + new string('s', 300) + "\"}")));

        Assert.True(Assert.Single(batch.Actions).Target!.Length <= 60);
    }

    [Fact]
    public void BashTool_ProducesNoRecord_AndCommandNeverStored()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1,\"output_tokens\":2}", Cwd, Branch,
            ToolUse("toolu_b", "Bash", "{\"command\":\"echo SENTINEL_CMD_7f3a\",\"description\":\"SENTINEL_DESC_22aa\"}")));

        Assert.Empty(batch.Actions);
        Assert.Single(batch.ApiCalls);
        var json = JsonSerializer.Serialize(batch, RyzhukJson.Options);
        Assert.DoesNotContain("SENTINEL_CMD_7f3a", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_DESC_22aa", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SYNTHETIC_RESPONSE_TEXT", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bash", "\"just a string\"")]
    [InlineData("Read", "[1,2,3]")]
    [InlineData("Grep", "null")]
    [InlineData("mcp__x__tool", "{\"deeply\":{\"nested\":{\"file_path\":\"C:\\\\r\\\\src\\\\A.cs\"}}}")]
    public void IgnoredTools_NoRecordNoIssue(string tool, string input)
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch, ToolUse("toolu_x", tool, input)));

        Assert.Empty(batch.Actions);
        Assert.Empty(batch.Issues);
    }

    [Fact]
    public void FileToolWithMalformedInput_HasNullTargetAndNoIssue()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_e", "Edit", "\"not an object\"")));

        var action = Assert.Single(batch.Actions);
        Assert.Null(action.Target);
        Assert.Empty(batch.Issues);
    }

    [Fact]
    public void PathOutsideCwd_IsFuoriDalRepo()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_e", "Edit", "{\"file_path\":\"D:\\\\other\\\\secret.txt\"}")));

        Assert.Equal(ActivityPaths.OutsideRepo, Assert.Single(batch.Actions).Target);
        Assert.Equal("(fuori dal repo)", ActivityPaths.OutsideRepo);
    }

    [Fact]
    public void WorktreePrefixStripped()
    {
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_e", "Edit", "{\"file_path\":\"C:\\\\r\\\\.claude\\\\worktrees\\\\t1\\\\src\\\\A.cs\"}")));

        Assert.Equal("src/A.cs", Assert.Single(batch.Actions).Target);
    }

    [Fact]
    public void RepeatedToolUseId_CountsOnce()
    {
        var edit = ToolUse("toolu_e", "Edit", "{\"file_path\":\"C:\\\\r\\\\src\\\\A.cs\"}");

        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch, edit),
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch, edit));

        Assert.Single(batch.Actions);
    }

    [Theory]
    [InlineData(@"C:\r\src\A.cs", @"C:\r", "src/A.cs")]
    [InlineData(@"c:\R\src\A.cs", @"C:\r", "src/A.cs")]
    [InlineData(@"C:/r/src/A.cs", @"C:\r", "src/A.cs")]
    [InlineData(@"C:\r\.claude\worktrees\t1\src\A.cs", @"C:\r", "src/A.cs")]
    [InlineData(@"C:\r\.claude\worktrees\t1", @"C:\r", ".claude/worktrees/t1")]
    [InlineData(@"C:\r", @"C:\r", ".")]
    [InlineData(@"C:\x\a.cs", @"C:\", @"(fuori dal repo)")]
    [InlineData("/etc/passwd", "/", @"(fuori dal repo)")]
    [InlineData(@"C:\r\..\x\a.cs", @"C:\r", @"(fuori dal repo)")]
    [InlineData(@"C:\rr\a.cs", @"C:\r", @"(fuori dal repo)")]
    [InlineData(@"C:\r\src\A.cs", null, @"(fuori dal repo)")]
    [InlineData("/home/u/r/src/A.cs", "/home/u/r", "src/A.cs")]
    [InlineData("/home/u/r/.claude/worktrees/t1/src/A.cs", "/home/u/r", "src/A.cs")]
    [InlineData("/home/u/x/A.cs", "/home/u/r", @"(fuori dal repo)")]
    [InlineData(@"src\A.cs", @"C:\r", null)]
    [InlineData("", @"C:\r", null)]
    [InlineData(null, @"C:\r", null)]
    public void ToRepoRelative_Maps(string? path, string? cwd, string? expected) =>
        Assert.Equal(expected, ActivityPaths.ToRepoRelative(path, cwd));

    [Theory]
    [InlineData("task/006-agent-activity", "TASK-006")]
    [InlineData("task/003b-self-inspection", "TASK-003b")]
    [InlineData("task/006", "TASK-006")]
    [InlineData("task/p0-panel-smoke-fixes", null)]
    [InlineData("main", null)]
    [InlineData("docs/agent-activity-spec", null)]
    [InlineData("task/0061-x", null)]
    [InlineData("Task/006-x", null)]
    [InlineData("task/006\n", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TaskBranch_Maps(string? branch, string? expected) =>
        Assert.Equal(expected, TaskBranch.ToTaskId(branch));

    [Fact]
    public void UnknownVersion_RecordsIssueAndStillParses()
    {
        var batch = Parse(
            AssistantLineAt(DefaultTimestamp, "3.0.1", "msg_1", "claude-x", "{\"input_tokens\":1,\"output_tokens\":2}", Cwd, Branch),
            AssistantLineAt(DefaultTimestamp, "3.0.1", "msg_2", "claude-x", "{\"input_tokens\":3,\"output_tokens\":4}", Cwd, Branch));

        Assert.Equal(2, batch.ApiCalls.Count);
        var issue = Assert.Single(batch.Issues);
        Assert.Equal("transcript", issue.Source);
        Assert.Equal("3.0.1", issue.ClientVersion);
        Assert.Equal(IngestIssueKind.UnknownVersion, issue.Kind);
        Assert.Equal(1, issue.Count);
    }

    [Fact]
    public void KnownVersion_RecordsNoIssue()
    {
        Assert.Equal(new[] { "2.1." }, TranscriptLineParser.KnownClientVersionPrefixes);

        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Empty(batch.Issues);
    }

    [Fact]
    public void GarbageLine_CountsUnparsed()
    {
        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch),
            "this is not json",
            "[1,2,3]",
            "42",
            "{\"type\":\"assistant\",",
            "   ",
            string.Empty);

        Assert.Single(batch.ApiCalls);
        var issue = Assert.Single(batch.Issues);
        Assert.Equal(IngestIssueKind.UnparsedLine, issue.Kind);
        Assert.Equal("transcript", issue.Source);
        Assert.Equal(KnownVersion, issue.ClientVersion);
        Assert.Equal(4, issue.Count);
    }

    [Fact]
    public void MalformedKnownField_CountsUnparsedAndDropsTheLine()
    {
        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch),
            AssistantLine("msg_2", "claude-x", "{\"input_tokens\":\"many\"}", Cwd, Branch),
            AssistantLine("msg_3", "claude-x", "{\"input_tokens\":-5}", Cwd, Branch),
            AssistantLineAt("not-a-date", KnownVersion, "msg_4", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal("msg_1", Assert.Single(batch.ApiCalls).MessageId);
        var issue = Assert.Single(batch.Issues);
        Assert.Equal(IngestIssueKind.UnparsedLine, issue.Kind);
        Assert.Equal(3, issue.Count);
    }

    [Fact]
    public void TokenCountAboveTheCap_IsMalformedButTheCapItselfIsAccepted()
    {
        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":10000000000}", Cwd, Branch),
            AssistantLine("msg_2", "claude-x", "{\"input_tokens\":10000000001}", Cwd, Branch),
            AssistantLine("msg_3", "claude-x", "{\"output_tokens\":5000000000000000000}", Cwd, Branch));

        Assert.Equal("msg_1", Assert.Single(batch.ApiCalls).MessageId);
        var issue = Assert.Single(batch.Issues);
        Assert.Equal(IngestIssueKind.UnparsedLine, issue.Kind);
        Assert.Equal(2, issue.Count);
    }

    [Fact]
    public void GarbageIsKeyedByClientVersion()
    {
        var batch = Parse(
            AssistantLineAt(DefaultTimestamp, "2.1.280", "msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch),
            "garbage-a",
            AssistantLineAt(DefaultTimestamp, "2.1.287", "msg_2", "claude-x", "{\"input_tokens\":1}", Cwd, Branch),
            "garbage-b",
            "garbage-c");

        Assert.Equal(2, batch.Issues.Count);
        Assert.Equal(1, batch.Issues.Single(i => i.ClientVersion == "2.1.280").Count);
        Assert.Equal(2, batch.Issues.Single(i => i.ClientVersion == "2.1.287").Count);
    }

    [Fact]
    public void Batch_NeverContainsPromptTextOrResponseText()
    {
        var batch = Parse(
            PlainLine("user", DefaultTimestamp, KnownVersion, Branch),
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        var json = JsonSerializer.Serialize(batch, RyzhukJson.Options);
        Assert.DoesNotContain("SYNTHETIC_PROMPT_TEXT", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SYNTHETIC_RESPONSE_TEXT", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LaterLineWithLowerTokens_KeepsTheHigherValue()
    {
        var batch = Parse(
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":10,\"output_tokens\":20}", Cwd, Branch),
            AssistantLine("msg_1", "claude-x", "{\"input_tokens\":4,\"output_tokens\":5}", Cwd, Branch));

        var call = Assert.Single(batch.ApiCalls);
        Assert.Equal(10, call.Usage.Input);
        Assert.Equal(20, call.Usage.Output);
    }

    [Fact]
    public void SubagentWithoutMeta_IsUnknownAgentType()
    {
        var context = new TranscriptFileContext("sess-1", "agent-a1", "Ryzhuk-Assistant", null);

        var batch = Parse(context, AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal("unknown", batch.Run!.AgentType);
        Assert.Null(batch.Run.Description);
    }

    [Fact]
    public void SecretInPathOrSubagentType_IsRedacted()
    {
        var token = "ghp_" + new string('a', 36);
        var batch = Parse(AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch,
            ToolUse("toolu_e", "Edit", "{\"file_path\":\"C:\\\\r\\\\src\\\\" + token + ".cs\"}"),
            ToolUse("toolu_a", "Agent", "{\"subagent_type\":\"" + token + "\"}")));

        Assert.Equal(2, batch.Actions.Count);
        var json = JsonSerializer.Serialize(batch, RyzhukJson.Options);
        Assert.DoesNotContain(token, json, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseMeta_LoneSurrogateEscape_ReturnsNullWithoutThrowing()
    {
        Assert.Null(TranscriptLineParser.ParseMeta("{\"description\":\"\\ud800\"}"));
        Assert.Null(TranscriptLineParser.ParseMeta("{\"agentType\":\"\\udc00x\"}"));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("model")]
    [InlineData("cwd")]
    [InlineData("branch")]
    public void LoneSurrogateEscape_CountsUnparsedWithoutThrowing(string field)
    {
        const string lone = "\\ud800";
        var line = field switch
        {
            "version" => AssistantLineAt(DefaultTimestamp, "VALUE", "msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch),
            "model" => AssistantLine("msg_1", "VALUE", "{\"input_tokens\":1}", Cwd, Branch),
            "cwd" => AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", "VALUE", Branch),
            _ => AssistantLine("msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, "VALUE"),
        };

        var batch = Parse(line.Replace("VALUE", lone, StringComparison.Ordinal));

        AssertSingleUnparsedAndNothingElse(batch);
    }

    [Theory]
    [InlineData("{\"type\":\"assistant\",\"timestamp\":\"2026-10-13T10:00:00Z\",\"message\":\"s\"}")]
    [InlineData("{\"type\":\"assistant\",\"timestamp\":\"2026-10-13T10:00:00Z\",\"message\":{\"id\":\"m\",\"content\":123}}")]
    [InlineData("{\"type\":\"assistant\",\"timestamp\":\"2026-10-13T10:00:00Z\",\"message\":{\"id\":\"m\",\"usage\":[]}}")]
    [InlineData("{\"type\":\"assistant\",\"timestamp\":\"2026-10-13T10:00:00Z\",\"version\":5}")]
    [InlineData("{\"type\":\"user\",\"timestamp\":\"10:00\"}")]
    [InlineData("{\"type\":\"user\",\"timestamp\":\"2026-10-13\"}")]
    [InlineData("{\"type\":\"user\",\"timestamp\":12345}")]
    public void WrongTypedKnownField_CountsUnparsedWithoutThrowing(string line) =>
        AssertSingleUnparsedAndNothingElse(Parse(line));

    [Fact]
    public void DeeplyNestedLine_CountsUnparsedWithoutThrowing()
    {
        var line = "{\"type\":\"user\",\"x\":" + new string('[', 100) + new string(']', 100) + "}";

        AssertSingleUnparsedAndNothingElse(Parse(line));
    }

    [Fact]
    public void IsoTimestampWithoutFraction_IsAccepted()
    {
        var batch = Parse(AssistantLineAt("2026-10-13T10:00:00Z", KnownVersion, "msg_1", "claude-x", "{\"input_tokens\":1}", Cwd, Branch));

        Assert.Equal(Utc("2026-10-13T10:00:00Z"), Assert.Single(batch.ApiCalls).At);
        Assert.Empty(batch.Issues);
    }

    [Fact]
    public void ThousandDistinctVersions_ProduceBoundedIssues()
    {
        var lines = new List<string>();
        for (var i = 0; i < 1000; i++)
        {
            lines.Add(PlainLine("user", DefaultTimestamp, "2.1." + i.ToString(System.Globalization.CultureInfo.InvariantCulture), null));
            lines.Add("garbage");
        }

        var batch = Parse(lines.ToArray());

        var unparsed = batch.Issues.Where(i => i.Kind == IngestIssueKind.UnparsedLine).ToList();
        Assert.True(unparsed.Count <= 51);
        Assert.Equal(1000, unparsed.Sum(i => i.Count));
        Assert.Contains(unparsed, i => i.ClientVersion == "(other)");
    }

    [Fact]
    public void OversizedLine_CountsUnparsedAndIsNotParsed()
    {
        var line = "{\"type\":\"user\",\"timestamp\":\"" + DefaultTimestamp + "\",\"pad\":\"" + new string('x', 1_048_576) + "\"}";

        AssertSingleUnparsedAndNothingElse(Parse(line));
    }

    private static void AssertSingleUnparsedAndNothingElse(TranscriptBatch batch)
    {
        var issue = Assert.Single(batch.Issues);
        Assert.Equal(IngestIssueKind.UnparsedLine, issue.Kind);
        Assert.Equal(1, issue.Count);
        Assert.Empty(batch.ApiCalls);
        Assert.Empty(batch.Actions);
        Assert.Null(batch.Session);
    }

    private static void AssertAction(TranscriptBatch batch, string id, ActionKind kind, string tool, string? target)
    {
        var action = Assert.Single(batch.Actions, a => a.Id == id);
        Assert.Equal(kind, action.Kind);
        Assert.Equal(tool, action.ToolName);
        Assert.Equal(target, action.Target);
    }
}
