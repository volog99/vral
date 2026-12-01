using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Storage;
using static Ryzhuk.Assistant.Tests.TranscriptFixtures;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-006 Task 8: bounded incremental transcript collector, options and scan coordinator.
/// Every test uses a temp projects root and a temp database; the real ~/.claude/projects is never scanned.
/// </summary>
[Trait("Category", "Slow")]
public sealed class TranscriptActivityCollectorTests : IDisposable
{
    private const string Project = "C--work-Ryzhuk-Assistant";
    private const string Sonnet = "claude-sonnet-5-5";
    private const string Cwd = @"C:\r";
    private const string TaskBranch = "task/006-agent-activity";
    private const string OldTime = "2026-10-13T11:00:00.000Z";
    private const string RecentTime = "2026-10-13T11:59:00.000Z";
    private const string Usage = "{\"input_tokens\":10,\"output_tokens\":5}";

    private static readonly DateTimeOffset Now = new(2026, 10, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly SecretRedactor Redactor =
        SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json"));

    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-collector-" + Guid.NewGuid().ToString("n"));
    private readonly string _root;
    private readonly string _dbPath;
    private readonly FakeClock _clock = new(Now);

    public TranscriptActivityCollectorTests()
    {
        _root = Path.Combine(_base, "projects");
        _dbPath = Path.Combine(_base, "agent-activity.db");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- helpers

    private SqliteAgentActivityStore NewStore() => new(_dbPath, _clock);

    private AgentActivityOptions Opts(
        bool noRoot = false,
        long? maxFileBytes = null,
        int? maxLineBytes = null,
        int? maxFiles = null,
        TimeSpan? timeout = null)
    {
        var defaults = new AgentActivityOptions { DatabasePath = _dbPath, PriceListPath = Path.Combine(_base, "agent-pricing.json") };
        return new AgentActivityOptions
        {
            ProjectsRoot = noRoot ? null : _root,
            MaxFileBytes = maxFileBytes ?? defaults.MaxFileBytes,
            MaxLineBytes = maxLineBytes ?? defaults.MaxLineBytes,
            MaxFiles = maxFiles ?? defaults.MaxFiles,
            ScanTimeout = timeout ?? defaults.ScanTimeout,
            DatabasePath = _dbPath,
            PriceListPath = defaults.PriceListPath,
        };
    }

    private TranscriptActivityCollector NewCollector(IAgentActivityStore? store = null, AgentActivityOptions? options = null, TimeProvider? time = null) =>
        new(options ?? Opts(), store ?? NewStore(), Redactor, time ?? _clock);

    private static string Stamp(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string Asst(string id, string timestamp = OldTime, string? branch = TaskBranch, params string[] tools) =>
        AssistantLineAt(timestamp, KnownVersion, id, Sonnet, Usage, Cwd, branch, tools);

    private string ProjectDir(string name = Project)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Writes the lines with '\n' terminators and pins the file's last-write time.</summary>
    private static string WriteFile(string path, IEnumerable<string> lines, string mtime = OldTime)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Concat(lines.Select(l => l + "\n")));
        File.SetLastWriteTimeUtc(path, Utc(mtime).UtcDateTime);
        return path;
    }

    private string MainFile(string session, IEnumerable<string> lines, string mtime = OldTime, string project = Project) =>
        WriteFile(Path.Combine(ProjectDir(project), session + ".jsonl"), lines, mtime);

    private string RelativePath(string absolute) => Path.GetRelativePath(_root, absolute).Replace('\\', '/');

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    private long Scalar(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private long IssueCount(string kind) => Scalar($"SELECT COALESCE(SUM(\"count\"), 0) FROM ingest_issues WHERE kind = '{kind}'");

    private IReadOnlyList<RunItem> AllRuns() =>
        NewStore().GetTaskActivity(AgentPriceList.Default, null).Tasks.SelectMany(t => t.Runs).ToList();

    // ---------------------------------------------------------------- scanning

    [Fact]
    public async Task Scan_MainAndSubagent_LinksParent()
    {
        var spawn = ToolUse("toolu_spawn", "Agent", "{\"subagent_type\":\"reviewer\"}");
        MainFile("sess1", [Asst("msg_main", tools: spawn)]);
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        File.WriteAllText(Path.Combine(agentDir, "agent-abc.meta.json"), MetaJson("reviewer", "Review the change", "toolu_spawn", false));

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, status.State);
        Assert.Equal(2, status.FilesScanned);
        var runs = AllRuns();
        Assert.Equal(2, runs.Count);
        var main = Assert.Single(runs, r => r.Id == "main:sess1");
        var sub = Assert.Single(runs, r => r.Id == "sess1/abc");
        Assert.Equal("main", main.AgentType);
        Assert.Equal("reviewer", sub.AgentType);
        Assert.Equal("Review the change", sub.Description);
        Assert.Equal("main:sess1", sub.ParentRunId);
        Assert.Null(main.ParentRunId);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM sessions WHERE id = 'sess1' AND project_label = '{Project}'"));
    }

    [Fact]
    public async Task Scan_Twice_IsIdempotent()
    {
        MainFile("sess1", [Asst("msg_1"), Asst("msg_2")]);
        var collector = NewCollector();

        var first = await collector.ScanAsync(CancellationToken.None);
        var calls = Scalar("SELECT COUNT(*) FROM api_calls");
        var tokens = Scalar("SELECT SUM(output_tokens) FROM api_calls");
        var second = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.Equal(calls, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(tokens, Scalar("SELECT SUM(output_tokens) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs"));
        Assert.Equal(1, first.FilesScanned);
        Assert.Equal(1, second.FilesScanned);
        Assert.Equal(ScanState.Completed, second.State);
    }

    [Fact]
    public async Task Scan_PartialTrailingLine_NotConsumedThenReadWhole()
    {
        var path = Path.Combine(ProjectDir(), "sess1.jsonl");
        var first = Asst("msg_1");
        var second = Asst("msg_2");
        File.WriteAllText(path, first + "\n" + second);
        File.SetLastWriteTimeUtc(path, Utc(OldTime).UtcDateTime);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        var state = NewStore().GetFileState(RelativePath(path));
        Assert.NotNull(state);
        Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(first) + 1, state.Offset);

        File.AppendAllText(path, "\n");
        File.SetLastWriteTimeUtc(path, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(new FileInfo(path).Length, NewStore().GetFileState(RelativePath(path))!.Offset);
    }

    [Fact]
    public async Task Scan_FileGrew_ResumesFromOffset()
    {
        var path = MainFile("sess1", [Asst("msg_aaaa"), Asst("msg_bbbb")]);
        var collector = NewCollector();
        await collector.ScanAsync(CancellationToken.None);

        // Change a byte inside the already-consumed part without changing its length: a resumed read never sees it.
        var bytes = File.ReadAllBytes(path);
        var text = System.Text.Encoding.UTF8.GetString(bytes).Replace("msg_aaaa", "msg_zzzz", StringComparison.Ordinal);
        File.WriteAllText(path, text + Asst("msg_cccc") + "\n");
        File.SetLastWriteTimeUtc(path, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_aaaa'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_zzzz'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_cccc'"));
        Assert.Equal(new FileInfo(path).Length, NewStore().GetFileState(RelativePath(path))!.Offset);
    }

    [Fact]
    public async Task Scan_FileTruncated_RereadsFromStart()
    {
        var path = MainFile("sess1", [Asst("msg_1"), Asst("msg_2"), Asst("msg_3")]);
        var collector = NewCollector();
        await collector.ScanAsync(CancellationToken.None);

        WriteFile(path, [Asst("msg_n")], RecentTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_n'"));
        var state = NewStore().GetFileState(RelativePath(path))!;
        Assert.Equal(new FileInfo(path).Length, state.Length);
        Assert.Equal(state.Length, state.Offset);
    }

    [Fact]
    public async Task Scan_SameLengthDifferentMtime_RereadsFromStart()
    {
        var path = MainFile("sess1", [Asst("msg_aaaa")]);
        var collector = NewCollector();
        await collector.ScanAsync(CancellationToken.None);

        var text = File.ReadAllText(path).Replace("msg_aaaa", "msg_bbbb", StringComparison.Ordinal);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bbbb'"));
    }

    [Fact]
    public async Task Scan_OversizedFile_SkippedWithIssue()
    {
        MainFile("big", [Asst("msg_big", tools: "{\"type\":\"text\",\"text\":\"" + new string('x', 2000) + "\"}")]);
        MainFile("small", [Asst("msg_small")]);

        var status = await NewCollector(options: Opts(maxFileBytes: 1024)).ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, status.FilesSkipped);
        Assert.Equal(1, IssueCount("file_too_large"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_big'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_small'"));
    }

    [Fact]
    public async Task Scan_OverlongLine_SkippedRestParsed()
    {
        var longLine = Asst("msg_long", tools: "{\"type\":\"text\",\"text\":\"" + new string('y', 2000) + "\"}");
        MainFile("sess1", [Asst("msg_1"), longLine, Asst("msg_2")]);

        var status = await NewCollector(options: Opts(maxLineBytes: 512)).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, status.State);
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_long'"));
        Assert.Equal(1, IssueCount("line_too_long"));
        Assert.Equal(1, status.LinesUnparsed);
    }

    [Fact]
    public async Task Scan_OverlongLineMeasuredInBytesNotChars()
    {
        // 200 three-byte characters: the line is under the limit in chars but over it in bytes.
        var wide = Asst("msg_wide", tools: "{\"type\":\"text\",\"text\":\"" + new string('\u20AC', 200) + "\"}");
        MainFile("sess1", [wide]);

        await NewCollector(options: Opts(maxLineBytes: wide.Length + 50)).ScanAsync(CancellationToken.None);

        Assert.Equal(1, IssueCount("line_too_long"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
    }

    [Fact]
    public async Task Scan_NonMatchingFolder_Ignored()
    {
        MainFile("sess1", [Asst("msg_other")], project: "C--work-Other-Project");
        MainFile("sess2", [Asst("msg_mine")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_other'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_mine'"));
    }

    [Fact]
    public async Task Scan_FolderFilterIsCaseInsensitive()
    {
        MainFile("sess1", [Asst("msg_1")], project: "c--work-ryzhuk-assistant");

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
    }

    [SkippableFact]
    public async Task Scan_JunctionProjectFolder_Skipped()
    {
        var outside = Path.Combine(_base, "outside");
        WriteFile(Path.Combine(outside, "sess1.jsonl"), [Asst("msg_outside")]);
        var link = Path.Combine(_root, Project);
        Skip.IfNot(TryCreateDirectoryLink(link, outside), "directory links cannot be created in this environment");
        try
        {
            var status = await NewCollector().ScanAsync(CancellationToken.None);

            Assert.Equal(0, status.FilesScanned);
            Assert.True(status.FilesSkipped >= 1);
            Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
            Assert.True(IssueCount("link_skipped") >= 1);
        }
        finally
        {
            DeleteLink(link);
        }
    }

    [SkippableTheory]
    [InlineData("session")]
    [InlineData("subagents")]
    public async Task Scan_JunctionAncestorOfFile_Skipped(string linked)
    {
        var outside = Path.Combine(_base, "outside");
        var projectDir = ProjectDir();
        string link;
        if (linked == "session")
        {
            WriteFile(Path.Combine(outside, "subagents", "agent-zzz.jsonl"), [Asst("msg_outside")]);
            link = Path.Combine(projectDir, "sess1");
        }
        else
        {
            WriteFile(Path.Combine(outside, "agent-zzz.jsonl"), [Asst("msg_outside")]);
            Directory.CreateDirectory(Path.Combine(projectDir, "sess1"));
            link = Path.Combine(projectDir, "sess1", "subagents");
        }

        Skip.IfNot(TryCreateDirectoryLink(link, outside), "directory links cannot be created in this environment");
        try
        {
            var status = await NewCollector().ScanAsync(CancellationToken.None);

            Assert.Equal(0, status.FilesScanned);
            Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
            Assert.True(IssueCount("link_skipped") >= 1);
        }
        finally
        {
            DeleteLink(link);
        }
    }

    [Fact]
    public async Task Scan_MaxFiles_Partial()
    {
        MainFile("sess1", [Asst("msg_1")]);
        MainFile("sess2", [Asst("msg_2")]);
        MainFile("sess3", [Asst("msg_3")]);

        var status = await NewCollector(options: Opts(maxFiles: 2)).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(2, status.FilesScanned);
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM api_calls"));
    }

    [Fact]
    public async Task Scan_MaxFiles_NewestFilesFirst()
    {
        MainFile("old", [Asst("msg_old")], "2026-10-13T08:00:00.000Z");
        MainFile("new", [Asst("msg_new")], "2026-10-13T11:30:00.000Z");
        MainFile("mid", [Asst("msg_mid")], "2026-10-13T10:00:00.000Z");

        await NewCollector(options: Opts(maxFiles: 2)).ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_new'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_mid'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_old'"));
    }

    [Fact]
    public async Task Scan_Timeout_Partial()
    {
        MainFile("sess1", [Asst("msg_1")]);
        MainFile("sess2", [Asst("msg_2")]);
        MainFile("sess3", [Asst("msg_3")]);
        var spy = new SpyStore(NewStore()) { OnGetFileState = () => _clock.Now += TimeSpan.FromSeconds(40) };

        var status = await NewCollector(spy, Opts(timeout: TimeSpan.FromSeconds(30))).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(1, status.FilesScanned);
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
    }

    [Fact]
    public async Task Scan_Cancelled_Partial()
    {
        MainFile("sess1", [Asst("msg_1")]);
        using var cts = new CancellationTokenSource();
        var spy = new SpyStore(NewStore()) { OnGetFileState = cts.Cancel };
        MainFile("sess2", [Asst("msg_2")]);

        var status = await NewCollector(spy).ScanAsync(cts.Token);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(1, status.FilesScanned);
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
    }

    [Fact]
    public async Task Scan_InvalidRoot_Failed()
    {
        MainFile("sess1", [Asst("msg_1")]);
        var store = NewStore();

        var status = await NewCollector(store, Opts(noRoot: true)).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Failed, status.State);
        Assert.Equal("radice transcript non valida o assente", status.Message);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(ScanState.Failed, store.GetLastScanStatus()?.State);
    }

    [Fact]
    public async Task Scan_MissingRootDirectory_Failed()
    {
        TestDirectories.DeleteRecursive(_root);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Failed, status.State);
        Assert.Equal("radice transcript non valida o assente", status.Message);
    }

    [Fact]
    public async Task Scan_RecentFile_Running_OldFile_Completed()
    {
        MainFile("recent", [Asst("msg_r", RecentTime)], RecentTime);
        MainFile("old", [Asst("msg_o", OldTime)], OldTime);

        await NewCollector().ScanAsync(CancellationToken.None);

        var runs = AllRuns();
        Assert.Equal(RunOutcome.Running, Assert.Single(runs, r => r.Id == "main:recent").Outcome);
        Assert.Equal(RunOutcome.Completed, Assert.Single(runs, r => r.Id == "main:old").Outcome);
    }

    [Fact]
    public async Task Scan_StoppedBySubagentMeta_StaysStopped()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub", RecentTime)], RecentTime);
        File.WriteAllText(Path.Combine(agentDir, "agent-abc.meta.json"), MetaJson("reviewer", "d", null, stoppedByUser: true));

        await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(RunOutcome.StoppedByUser, Assert.Single(AllRuns()).Outcome);
    }

    [Fact]
    public async Task Scan_RunningRun_BecomesCompletedAfterThresholdWithoutFileChange()
    {
        MainFile("sess1", [Asst("msg_1", RecentTime)], RecentTime);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);
        Assert.Equal(RunOutcome.Running, Assert.Single(AllRuns()).Outcome);

        _clock.Now = Now.AddMinutes(10);
        var status = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(RunOutcome.Completed, Assert.Single(AllRuns()).Outcome);
    }

    [Fact]
    public async Task Scan_TaskBranch_GroupedInReport()
    {
        MainFile("sess1", [Asst("msg_1", branch: "task/006-x")]);
        MainFile("sess2", [Asst("msg_2", branch: "main")]);

        await NewCollector().ScanAsync(CancellationToken.None);

        var tasks = NewStore().GetTaskActivity(AgentPriceList.Default, null).Tasks;
        Assert.Contains(tasks, t => t.TaskId == "TASK-006" && t.Runs.Any(r => r.Id == "main:sess1"));
        Assert.Contains(tasks, t => t.TaskId is null && t.Runs.Any(r => r.Id == "main:sess2"));
    }

    [Fact]
    public async Task Scan_ProjectLabel_IsSanitizedFolderName()
    {
        MainFile("sess1", [Asst("msg_1")], project: "Ryzhuk-Assistant\u200B-x");

        await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions WHERE project_label = 'Ryzhuk-Assistant-x'"));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("a.b")]
    [InlineData("semi;colon")]
    [InlineData("..x..")]
    public async Task Scan_InvalidSessionFileName_SkippedWithIssue(string stem)
    {
        MainFile(stem, [Asst("msg_bad")]);
        MainFile("good", [Asst("msg_good")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, status.FilesSkipped);
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Equal(0, IssueCount("unparsed_line"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bad'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM sessions WHERE id <> 'good'"));
    }

    [Fact]
    public async Task Scan_OverlongSessionFileName_Skipped()
    {
        MainFile(new string('a', 129), [Asst("msg_bad")]);
        MainFile(new string('b', 128), [Asst("msg_ok")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, status.FilesSkipped);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bad'"));
    }

    [Theory]
    [InlineData("agent-has space.jsonl")]
    [InlineData("agent-a.b.jsonl")]
    [InlineData("agent-.jsonl")]
    public async Task Scan_InvalidAgentFileName_SkippedWithIssue(string fileName)
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, fileName), [Asst("msg_bad")]);
        WriteFile(Path.Combine(agentDir, "agent-ok.jsonl"), [Asst("msg_ok")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, status.FilesSkipped);
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bad'"));
    }

    [Fact]
    public async Task Scan_InvalidSessionFolderName_SubagentsSkippedWithIssue()
    {
        var agentDir = Path.Combine(ProjectDir(), "bad session", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-ok.jsonl"), [Asst("msg_bad")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(0, status.FilesScanned);
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
    }

    [Fact]
    public async Task Scan_NoRecursionBeyondSubagents()
    {
        var projectDir = ProjectDir();
        WriteFile(Path.Combine(projectDir, "sess1", "other", "x.jsonl"), [Asst("msg_deep")]);
        WriteFile(Path.Combine(projectDir, "sess1", "subagents", "nested", "agent-deep.jsonl"), [Asst("msg_deeper")]);
        WriteFile(Path.Combine(projectDir, "sess1", "agent-notinsubagents.jsonl"), [Asst("msg_misplaced")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id IN ('msg_deep', 'msg_deeper')"));
        Assert.Equal(0, status.FilesScanned);
    }

    [Fact]
    public async Task Scan_MalformedMeta_RunStillIngestedWithUnknownType()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        File.WriteAllText(Path.Combine(agentDir, "agent-abc.meta.json"), "{ not json");

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal("unknown", Assert.Single(AllRuns()).AgentType);
    }

    [Fact]
    public async Task Scan_OversizedMeta_IgnoredWithIssue()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        File.WriteAllText(
            Path.Combine(agentDir, "agent-abc.meta.json"),
            MetaJson("reviewer", new string('d', 70 * 1024), null, false));

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal("unknown", Assert.Single(AllRuns()).AgentType);
        Assert.Equal(1, IssueCount("file_too_large"));
    }

    [Fact]
    public async Task Scan_FileOpenForWriting_IsReadWithoutBlocking()
    {
        var path = MainFile("sess1", [Asst("msg_1")]);
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
    }

    [Fact]
    public async Task Scan_ParserIssues_AreRecordedOncePerScanWithOwnIssues()
    {
        MainFile("sess1", [Asst("msg_1"), "{ not json", "[1,2]"]);
        MainFile("sess2", [Asst("msg_2"), "also bad"]);
        var spy = new SpyStore(NewStore());

        var status = await NewCollector(spy).ScanAsync(CancellationToken.None);

        Assert.Equal(1, spy.RecordIssuesCalls);
        Assert.Equal(3, IssueCount("unparsed_line"));
        Assert.Equal(3, status.LinesUnparsed);
    }

    [Fact]
    public async Task Scan_ApplyBatchThrowsTransient_SkipsFileRecordsIssueAndContinues()
    {
        MainFile("badfile", [AssistantLineAt(OldTime, "9.9.9", "msg_bad", Sonnet, Usage, Cwd, TaskBranch)]);
        MainFile("goodfile", [Asst("msg_good")]);
        var spy = new SpyStore(NewStore())
        {
            ApplyFailure = (state, _) => state.RelativePath.Contains("badfile", StringComparison.Ordinal) ? new IOException("simulated transient store failure") : null,
        };

        var status = await NewCollector(spy).ScanAsync(CancellationToken.None);

        Assert.Equal(1, spy.RecordIssuesCalls);
        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, status.FilesSkipped);
        Assert.Equal(ScanState.Completed, status.State);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_good'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bad'"));
        // The failed batch's own issues (unknown version) are dropped; only the collector's issue is kept.
        Assert.Equal(0, IssueCount("unknown_version"));
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.NotNull(NewStore().GetFileState(Project + "/goodfile.jsonl"));
        // A transient failure is retried by the next scan, so no state is saved for the file.
        Assert.Null(NewStore().GetFileState(Project + "/badfile.jsonl"));
    }

    [Fact]
    public async Task Scan_PoisonFile_SkippedAndMarkedConsumedSoLaterScansMovePast()
    {
        var badPath = MainFile("badfile", [Asst("msg_bad")]);
        MainFile("goodfile", [Asst("msg_good")]);
        var spy = new SpyStore(NewStore())
        {
            ApplyFailure = (state, batch) =>
                state.RelativePath.Contains("badfile", StringComparison.Ordinal) && batch.Run is not null ? new ArgumentException("simulated poison") : null,
        };
        var collector = NewCollector(spy);

        var first = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, first.State);
        Assert.Equal(1, first.FilesScanned);
        Assert.Equal(1, first.FilesSkipped);
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_good'"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_bad'"));
        var state = NewStore().GetFileState(RelativePath(badPath));
        Assert.NotNull(state);
        Assert.Equal(new FileInfo(badPath).Length, state.Length);
        Assert.Equal(state.Length, state.Offset);

        var attempts = spy.ApplyCalls;
        var second = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, second.State);
        Assert.Equal(attempts, spy.ApplyCalls);
        Assert.Equal(1, IssueCount("skipped_file"));
    }

    [Fact]
    public async Task Scan_PoisonFileThatGrows_ReadsOnlyTheNewBytes()
    {
        var path = MainFile("badfile", [Asst("msg_old")]);
        var poison = true;
        var spy = new SpyStore(NewStore())
        {
            ApplyFailure = (state, batch) => poison && batch.Run is not null && state.RelativePath.Contains("badfile", StringComparison.Ordinal) ? new ArgumentException("simulated poison") : null,
        };
        var collector = NewCollector(spy);
        await collector.ScanAsync(CancellationToken.None);

        poison = false;
        File.AppendAllText(path, Asst("msg_new") + "\n");
        File.SetLastWriteTimeUtc(path, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_old'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_new'"));
    }

    [Fact]
    public async Task Scan_FileLockedExclusively_SkippedWithoutPoisoningAndReadLater()
    {
        var path = MainFile("sess1", [Asst("msg_1")]);
        MainFile("sess2", [Asst("msg_2")]);
        var collector = NewCollector();
        ScanStatus locked;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            locked = await collector.ScanAsync(CancellationToken.None);
        }

        Assert.Equal(ScanState.Completed, locked.State);
        Assert.Equal(1, locked.FilesScanned);
        Assert.Equal(1, locked.FilesSkipped);
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Null(NewStore().GetFileState(RelativePath(path)));

        var later = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(2, later.FilesScanned);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_1'"));
    }

    // ---------------------------------------------------------------- fix round 1

    [Fact]
    public async Task Scan_FarMoreFilesThanMaxFiles_KeepsTheNewestAndIsPartial()
    {
        for (var i = 0; i < 12; i++)
        {
            MainFile($"s{i:00}", [Asst($"msg_s{i:00}")], Stamp(Now.AddHours(-20 + i)));
        }

        var agentDir = Path.Combine(ProjectDir(), "s00", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-newest.jsonl"), [Asst("msg_agent")], Stamp(Now.AddHours(-1)));

        var status = await NewCollector(options: Opts(maxFiles: 5)).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(5, status.FilesScanned);
        Assert.Equal(5, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_agent'"));
        foreach (var i in new[] { 8, 9, 10, 11 })
        {
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_s{i:00}'"));
        }
    }

    [Fact]
    public async Task Scan_MaxFilesZero_ReadsNothingAndIsPartial()
    {
        MainFile("sess1", [Asst("msg_1")]);

        var status = await NewCollector(options: Opts(maxFiles: 0)).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(0, status.FilesScanned);
    }

    [Fact]
    public async Task Scan_DeadlineReachedWhileDiscovering_IsPartialWithoutReadingFiles()
    {
        var projectDir = ProjectDir();
        for (var i = 0; i < 600; i++)
        {
            File.WriteAllBytes(Path.Combine(projectDir, $"s{i:000}.jsonl"), []);
        }

        // Every clock read moves time forward 10 s against a 30 s budget: the third read after the start (the 512th entry) is past the deadline.
        var clock = new FakeClock(Now) { Step = TimeSpan.FromSeconds(10) };

        var status = await NewCollector(options: Opts(timeout: TimeSpan.FromSeconds(30)), time: clock).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Equal(0, status.FilesScanned);
        Assert.Contains("tempo massimo", status.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Scan_UnreadableSessionFolder_SkippedAndLaterSessionsStillScanned()
    {
        var projectDir = ProjectDir();
        var denied = Path.Combine(projectDir, "a-sess", "subagents");
        WriteFile(Path.Combine(denied, "agent-x.jsonl"), [Asst("msg_denied")]);
        WriteFile(Path.Combine(projectDir, "b-sess", "subagents", "agent-y.jsonl"), [Asst("msg_ok")]);
        MainFile("main1", [Asst("msg_main")]);
        Skip.IfNot(TryDenyListing(denied, out var restore), "directory listing cannot be denied in this environment");
        try
        {
            var status = await NewCollector().ScanAsync(CancellationToken.None);

            Assert.Equal(2, status.FilesScanned);
            Assert.True(status.FilesSkipped >= 1);
            Assert.True(IssueCount("skipped_file") >= 1);
            Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_ok'"));
            Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_main'"));
        }
        finally
        {
            restore();
        }
    }

    [SkippableFact]
    public async Task Scan_RootIsJunction_FailedAndNothingRead()
    {
        var real = Path.Combine(_base, "projects-real");
        WriteFile(Path.Combine(real, Project, "sess1.jsonl"), [Asst("msg_outside")]);
        TestDirectories.DeleteRecursive(_root);
        Skip.IfNot(TryCreateDirectoryLink(_root, real), "directory links cannot be created in this environment");
        try
        {
            var status = await NewCollector().ScanAsync(CancellationToken.None);

            Assert.Equal(ScanState.Failed, status.State);
            Assert.Equal(0, status.FilesScanned);
            Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
        }
        finally
        {
            DeleteLink(_root);
        }
    }

    [SkippableFact]
    public async Task Scan_RootSwappedForJunctionMidScan_RemainingFilesNotRead()
    {
        MainFile("sess1", [Asst("msg_1")], "2026-10-13T10:00:00.000Z");
        MainFile("sess2", [Asst("msg_2")], "2026-10-13T09:00:00.000Z");
        var real = Path.Combine(_base, "projects-real");
        var probe = Path.Combine(_base, "probe-link");
        Skip.IfNot(TryCreateDirectoryLink(probe, Path.Combine(_base, "probe-target")), "directory links cannot be created in this environment");
        DeleteLink(probe);

        // Clock reads: 1 scan start, 2 project folder, 3 before the newest file, 4 before the second file (the swap happens here).
        var swapped = false;
        var clock = new FakeClock(Now)
        {
            OnRead = read =>
            {
                if (read == 4)
                {
                    Directory.Move(_root, real);
                    swapped = TryCreateDirectoryLink(_root, real);
                }
            },
        };
        try
        {
            var status = await NewCollector(time: clock).ScanAsync(CancellationToken.None);

            Assert.True(swapped);
            Assert.Equal(1, status.FilesScanned);
            Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_1'"));
            Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_2'"));
            Assert.True(IssueCount("link_skipped") >= 1);
        }
        finally
        {
            DeleteLink(_root);
        }
    }

    [Theory]
    [InlineData("sess1", true)]
    [InlineData("A_b-C9", true)]
    [InlineData("COM10", true)]
    [InlineData("CONSOLE", true)]
    [InlineData("AUX1", true)]
    [InlineData("com", true)]
    [InlineData("CON", false)]
    [InlineData("con", false)]
    [InlineData("Prn", false)]
    [InlineData("AUX", false)]
    [InlineData("nUl", false)]
    [InlineData("COM0", false)]
    [InlineData("com1", false)]
    [InlineData("COM9", false)]
    [InlineData("LPT0", false)]
    [InlineData("lpt5", false)]
    [InlineData("LPT9", false)]
    [InlineData("COM¹", false)]
    [InlineData("LPT²", false)]
    [InlineData("", false)]
    [InlineData("a b", false)]
    public void IdPolicy_IsSafeId_RejectsReservedDeviceNamesAndUnsafeCharacters(string value, bool expected)
    {
        Assert.Equal(expected, TranscriptIdPolicy.IsSafeId(value));
    }

    [Fact]
    public void IdPolicy_IsSafeId_BoundsLengthAndRejectsNull()
    {
        Assert.True(TranscriptIdPolicy.IsSafeId(new string('a', 128)));
        Assert.False(TranscriptIdPolicy.IsSafeId(new string('a', 129)));
        Assert.False(TranscriptIdPolicy.IsSafeId(null));
    }

    [Fact]
    public async Task Scan_FutureDatedTranscript_IsClampedToScanStartAndDoesNotStayRunning()
    {
        const string Future = "2026-12-01T00:00:00.000Z";
        MainFile("sess1", [Asst("msg_future", Future)], RecentTime);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(RunOutcome.Running, Assert.Single(AllRuns()).Outcome);
        const string Limit = "2026-10-13T12:00:00.0000000Z";
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM api_calls WHERE at > '{Limit}'"));
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM agent_runs WHERE started_at > '{Limit}' OR ended_at > '{Limit}'"));
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM sessions WHERE started_at > '{Limit}' OR ended_at > '{Limit}'"));

        _clock.Now = Now.AddMinutes(10);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(RunOutcome.Completed, Assert.Single(AllRuns()).Outcome);
    }

    [Fact]
    public async Task Scan_SameAgentIdInTwoSessions_TwoRuns()
    {
        foreach (var session in new[] { "sess1", "sess2" })
        {
            var agentDir = Path.Combine(ProjectDir(), session, "subagents");
            WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_" + session)]);
        }

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(2, status.FilesScanned);
        var ids = AllRuns().Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["sess1/abc", "sess2/abc"], ids);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'sess1/abc' AND session_id = 'sess1'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'sess2/abc' AND session_id = 'sess2'"));
    }

    [Fact]
    public async Task Scan_MetaChangedAfterJsonlStopped_RereadsAndRunBecomesStopped()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        var metaPath = Path.Combine(agentDir, "agent-abc.meta.json");
        File.WriteAllText(metaPath, MetaJson("reviewer", "d", null, stoppedByUser: false));
        File.SetLastWriteTimeUtc(metaPath, Utc(OldTime).UtcDateTime);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);
        Assert.Equal(RunOutcome.Completed, Assert.Single(AllRuns()).Outcome);

        File.WriteAllText(metaPath, MetaJson("reviewer", "d", null, stoppedByUser: true));
        File.SetLastWriteTimeUtc(metaPath, Utc(RecentTime).UtcDateTime);
        var status = await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(RunOutcome.StoppedByUser, Assert.Single(AllRuns()).Outcome);
        Assert.Equal(1, status.FilesScanned);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
    }

    [Fact]
    public async Task Scan_MetaUnchanged_JsonlIsNotRereadAndMetaStateIsTracked()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        var metaPath = Path.Combine(agentDir, "agent-abc.meta.json");
        File.WriteAllText(metaPath, MetaJson("reviewer", "d", null, stoppedByUser: false));
        var spy = new SpyStore(NewStore());
        var collector = NewCollector(spy);

        await collector.ScanAsync(CancellationToken.None);
        var applied = spy.ApplyCalls;
        var second = await collector.ScanAsync(CancellationToken.None);

        var state = NewStore().GetFileState(RelativePath(metaPath));
        Assert.NotNull(state);
        Assert.Equal(new FileInfo(metaPath).Length, state.Length);
        Assert.Equal(0, state.Offset);
        Assert.Equal(applied, spy.ApplyCalls);
        Assert.Equal(1, second.FilesScanned);
    }

    [Fact]
    public async Task Scan_OversizedMeta_IsNotRereadOnEveryScan()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        File.WriteAllText(Path.Combine(agentDir, "agent-abc.meta.json"), MetaJson("reviewer", new string('d', 70 * 1024), null, false));
        var spy = new SpyStore(NewStore());
        var collector = NewCollector(spy);

        await collector.ScanAsync(CancellationToken.None);
        var applied = spy.ApplyCalls;
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(applied, spy.ApplyCalls);
        Assert.Equal(1, IssueCount("file_too_large"));
    }

    [Fact]
    public async Task Scan_MetaIssuesAreDroppedWhenTheBatchIsNotStored()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        var jsonl = WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub")]);
        var metaPath = Path.Combine(agentDir, "agent-abc.meta.json");
        File.WriteAllText(metaPath, MetaJson("reviewer", new string('d', 70 * 1024), null, false));
        var spy = new SpyStore(NewStore()) { ApplyFailure = (_, _) => new IOException("simulated transient store failure") };

        await NewCollector(spy).ScanAsync(CancellationToken.None);

        Assert.Equal(0, IssueCount("file_too_large"));
        Assert.Equal(1, IssueCount("skipped_file"));
        Assert.Null(NewStore().GetFileState(RelativePath(jsonl)));
        Assert.Null(NewStore().GetFileState(RelativePath(metaPath)));
    }

    // ---------------------------------------------------------------- fix round 2

    [Fact]
    public async Task Scan_MetaUnreadable_TranscriptIsNotRereadAndIssuesDoNotGrow()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        var jsonl = WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [Asst("msg_sub"), "this is not json"]);
        var metaPath = Path.Combine(agentDir, "agent-abc.meta.json");
        File.WriteAllText(metaPath, MetaJson("reviewer", "d", null, stoppedByUser: false));
        var spy = new SpyStore(NewStore());
        var collector = NewCollector(spy);

        int applied;
        using (new FileStream(metaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await collector.ScanAsync(CancellationToken.None);
            applied = spy.ApplyCalls;
            var unparsed = IssueCount("unparsed_line");
            Assert.Equal(1, unparsed);
            Assert.Null(NewStore().GetFileState(RelativePath(metaPath)));

            var second = await collector.ScanAsync(CancellationToken.None);
            await collector.ScanAsync(CancellationToken.None);

            Assert.Equal(applied, spy.ApplyCalls);
            Assert.Equal(1, second.FilesScanned);
            Assert.Equal(unparsed, IssueCount("unparsed_line"));
            Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        }

        // Readable now: the sidecar is settled, which is the one case where the transcript is read again from the start.
        await collector.ScanAsync(CancellationToken.None);
        Assert.NotNull(NewStore().GetFileState(RelativePath(metaPath)));
        Assert.True(spy.ApplyCalls > applied);
        var settled = spy.ApplyCalls;

        await collector.ScanAsync(CancellationToken.None);
        Assert.Equal(settled, spy.ApplyCalls);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.NotNull(NewStore().GetFileState(RelativePath(jsonl)));
    }

    [Fact]
    public async Task Scan_MetaUnreadable_GrownTranscriptResumesAtItsOffset()
    {
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        var jsonl = WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), ["this first line is not json"]);
        var metaPath = Path.Combine(agentDir, "agent-abc.meta.json");
        File.WriteAllText(metaPath, MetaJson("reviewer", "d", null, stoppedByUser: false));
        var collector = NewCollector();

        using var locked = new FileStream(metaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await collector.ScanAsync(CancellationToken.None);
        Assert.Equal(1, IssueCount("unparsed_line"));
        File.AppendAllText(jsonl, Asst("msg_new") + "\n");
        File.SetLastWriteTimeUtc(jsonl, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        // Only the appended line was read: a restart from the first byte would have counted the unparsable line a second time.
        Assert.Equal(1, IssueCount("unparsed_line"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'msg_new'"));
    }

    [Fact]
    public async Task Scan_RepeatedNonTransientFailures_TripTheBreakerAndLeaveTheRestUntouched()
    {
        var paths = Enumerable.Range(0, 5)
            .Select(i => MainFile($"s{i}", [Asst($"msg_{i}")], Stamp(Now.AddHours(-5 + i))))
            .ToList();
        var spy = new SpyStore(NewStore())
        {
            ApplyFailure = (_, batch) => batch.Run is not null ? new ArgumentException("simulated poison") : null,
        };

        var status = await NewCollector(spy).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Contains("troppi errori", status.Message, StringComparison.Ordinal);
        Assert.Equal(0, status.FilesScanned);
        Assert.Equal(4, status.FilesSkipped);
        var consumed = paths.Where(p => NewStore().GetFileState(RelativePath(p)) is not null).ToList();
        Assert.Equal(3, consumed.Count);
        // Newest first: the three newest were written off, the fourth failure tripped the breaker and the fifth was never looked at.
        Assert.Equal(paths.Skip(2).Order(StringComparer.Ordinal), consumed.Order(StringComparer.Ordinal));
        Assert.Null(NewStore().GetFileState(RelativePath(paths[1])));
        Assert.Null(NewStore().GetFileState(RelativePath(paths[0])));
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(9, false)]
    [InlineData(15, false)]
    [InlineData(1, true)]
    public async Task Scan_StoreFailureCode_IsTransientOnlyForRetryableCodes(int sqliteCode, bool markedConsumed)
    {
        var path = MainFile("sess1", [Asst("msg_1")]);
        var spy = new SpyStore(NewStore())
        {
            ApplyFailure = (_, batch) => batch.Run is not null ? new SqliteException("simulated store failure", sqliteCode) : null,
        };

        await NewCollector(spy).ScanAsync(CancellationToken.None);

        Assert.Equal(markedConsumed, NewStore().GetFileState(RelativePath(path)) is not null);
    }

    [Fact]
    public async Task Scan_ManyUnrelatedFoldersAtTheRoot_HitTheDeadline()
    {
        MainFile("sess1", [Asst("msg_1")]);
        for (var i = 0; i < 600; i++)
        {
            Directory.CreateDirectory(Path.Combine(_root, $"unrelated-{i:000}"));
        }

        var clock = new FakeClock(Now) { Step = TimeSpan.FromSeconds(10) };

        var status = await NewCollector(options: Opts(timeout: TimeSpan.FromSeconds(30)), time: clock).ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Partial, status.State);
        Assert.Contains("tempo massimo", status.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- R17: each run follows its own branch

    private string AgentFile(string session, string agent, IEnumerable<string> lines, string mtime = OldTime) =>
        WriteFile(Path.Combine(ProjectDir(), session, "subagents", $"agent-{agent}.jsonl"), lines, mtime);

    private Dictionary<string, string?> TaskByRun() =>
        NewStore().GetTaskActivity(AgentPriceList.Default, null).Tasks
            .SelectMany(t => t.Runs.Select(r => (r.Id, t.TaskId)))
            .ToDictionary(x => x.Id, x => x.TaskId, StringComparer.Ordinal);

    [Fact]
    public async Task Scan_SessionSpanningTwoTasks_EachRunFollowsItsOwnLastBranch()
    {
        MainFile("sess1", [Asst("msg_m1", OldTime, "task/003b-x"), Asst("msg_m2", RecentTime, "task/006-y")]);
        AgentFile("sess1", "a", [Asst("msg_a1", OldTime, "task/003b-x"), Asst("msg_a2", OldTime, "task/003b-x")]);
        AgentFile("sess1", "b", [Asst("msg_b1", OldTime, "task/006-y")]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(3, status.FilesScanned);
        var byRun = TaskByRun();
        Assert.Equal("TASK-006", byRun["main:sess1"]);
        Assert.Equal("TASK-003b", byRun["sess1/a"]);
        Assert.Equal("TASK-006", byRun["sess1/b"]);
    }

    [Fact]
    public async Task Scan_IncrementalReadWithNewBranch_TaskFollowsTheNewestObservation()
    {
        var main = MainFile("sess1", [Asst("msg_m1", OldTime, "task/003b-x")]);
        var agent = AgentFile("sess1", "a", [Asst("msg_a1", OldTime, "task/003b-x")]);
        var collector = NewCollector();
        await collector.ScanAsync(CancellationToken.None);
        Assert.All(TaskByRun().Values, task => Assert.Equal("TASK-003b", task));

        File.AppendAllText(main, Asst("msg_m2", RecentTime, "task/006-y") + "\n");
        File.SetLastWriteTimeUtc(main, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        var byRun = TaskByRun();
        Assert.Equal("TASK-006", byRun["main:sess1"]);
        Assert.Equal("TASK-003b", byRun["sess1/a"]);

        File.AppendAllText(agent, Asst("msg_a2", RecentTime, "task/006-y") + "\n");
        File.SetLastWriteTimeUtc(agent, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal("TASK-006", TaskByRun()["sess1/a"]);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'sess1/a'"));
    }

    [Fact]
    public async Task Scan_SubagentWithoutBranch_InheritsTheSessionsBranch()
    {
        var main = MainFile("sess1", [Asst("msg_m1", OldTime, "task/006-y")]);
        AgentFile("sess1", "a", [Asst("msg_a1", OldTime, branch: null)]);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);

        var byRun = TaskByRun();
        Assert.Equal("TASK-006", byRun["main:sess1"]);
        Assert.Equal("TASK-006", byRun["sess1/a"]);

        File.AppendAllText(main, Asst("msg_m2", RecentTime, "task/003b-x") + "\n");
        File.SetLastWriteTimeUtc(main, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal("TASK-003b", TaskByRun()["sess1/a"]);
    }

    [Fact]
    public async Task Scan_Report_ListsASubagentUnderItsOwnTaskWithItsParentInAnotherGroup()
    {
        var spawn = ToolUse("toolu_spawn", "Agent", "{\"subagent_type\":\"reviewer\"}");
        MainFile("sess1", [Asst("msg_m1", OldTime, "task/003b-x", tools: spawn)]);
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        AgentFile("sess1", "a", [Asst("msg_a1", OldTime, "task/006-y")]);
        File.WriteAllText(Path.Combine(agentDir, "agent-a.meta.json"), MetaJson("reviewer", "d", "toolu_spawn", false));

        await NewCollector().ScanAsync(CancellationToken.None);

        var tasks = NewStore().GetTaskActivity(AgentPriceList.Default, null).Tasks;
        var sub = Assert.Single(tasks.Single(t => t.TaskId == "TASK-006").Runs);
        Assert.Equal("sess1/a", sub.Id);
        Assert.Equal("main:sess1", sub.ParentRunId);
        Assert.DoesNotContain(tasks.Single(t => t.TaskId == "TASK-006").Runs, r => r.Id == sub.ParentRunId);
    }

    // ---------------------------------------------------------------- R18: a stale-completed run that grows is running again

    [Fact]
    public async Task Scan_StaleRunThatGrows_GoesFromCompletedBackToRunning()
    {
        var path = MainFile("sess1", [Asst("msg_1", OldTime)], OldTime);
        var collector = NewCollector();

        await collector.ScanAsync(CancellationToken.None);
        Assert.Equal(RunOutcome.Completed, Assert.Single(AllRuns()).Outcome);

        File.AppendAllText(path, Asst("msg_2", RecentTime) + "\n");
        File.SetLastWriteTimeUtc(path, Utc(RecentTime).UtcDateTime);
        await collector.ScanAsync(CancellationToken.None);

        Assert.Equal(RunOutcome.Running, Assert.Single(AllRuns()).Outcome);
    }

    // ---------------------------------------------------------------- absurd token counts are malformed lines

    [Fact]
    public async Task Scan_AbsurdTokenCounts_AreUnparsedLinesAndNothingIsStored()
    {
        const string huge = "{\"input_tokens\":5000000000000000000,\"output_tokens\":5}";
        MainFile("sess1", [
            AssistantLineAt(OldTime, KnownVersion, "msg_h1", Sonnet, huge, Cwd, TaskBranch),
            AssistantLineAt(OldTime, KnownVersion, "msg_h2", Sonnet, huge, Cwd, TaskBranch),
        ]);

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, status.State);
        Assert.Equal(2, IssueCount("unparsed_line"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM api_calls"));
        var report = NewStore().GetTaskActivity(AgentPriceList.Default, null);
        Assert.All(report.Tasks, task => Assert.True((task.Tokens.Input ?? 0) < 1_000_000));
    }

    [Fact]
    public async Task Scan_PersistsFinalStatus()
    {
        MainFile("sess1", [Asst("msg_1")]);
        var store = NewStore();

        var status = await NewCollector(store).ScanAsync(CancellationToken.None);

        var saved = store.GetLastScanStatus();
        Assert.NotNull(saved);
        Assert.Equal(status.State, saved.State);
        Assert.Equal(Now, saved.StartedAt);
        Assert.NotNull(saved.FinishedAt);
    }

    [Fact]
    public async Task Scan_RetentionRemovesOldSessions()
    {
        MainFile("ancient", [Asst("msg_old", "2025-01-01T00:00:00.000Z")], "2025-01-01T00:00:00.000Z");
        MainFile("fresh", [Asst("msg_new")]);

        await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM sessions WHERE id = 'ancient'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions WHERE id = 'fresh'"));
    }

    [Fact]
    public async Task Db_ContainsNoFixtureSecrets()
    {
        string[] sentinels =
        [
            "SENTINEL_PROMPT_91c2", "SENTINEL_REPLY_5d0e", "SENTINEL_CMD_7f3a",
            "SENTINEL_DESC_22aa", "SENTINEL_CONTENT_e44b", "SENTINEL_STDOUT_0b9d",
        ];
        var prompt = "{\"type\":\"user\",\"timestamp\":\"" + OldTime + "\",\"version\":\"" + KnownVersion + "\",\"gitBranch\":\"" + TaskBranch
            + "\",\"message\":{\"role\":\"user\",\"content\":\"SENTINEL_PROMPT_91c2\"}}";
        var output = "{\"type\":\"user\",\"timestamp\":\"" + OldTime + "\",\"version\":\"" + KnownVersion + "\",\"gitBranch\":\"" + TaskBranch
            + "\",\"message\":{\"role\":\"user\",\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"toolu_bash\",\"content\":\"SENTINEL_STDOUT_0b9d\"}]},"
            + "\"toolUseResult\":{\"stdout\":\"SENTINEL_STDOUT_0b9d\"}}";
        var assistant = Asst(
            "msg_1",
            tools:
            [
                "{\"type\":\"text\",\"text\":\"SENTINEL_REPLY_5d0e\"}",
                ToolUse("toolu_bash", "Bash", "{\"command\":\"SENTINEL_CMD_7f3a\",\"description\":\"SENTINEL_DESC_22aa\"}"),
                ToolUse("toolu_write", "Write", "{\"file_path\":\"C:\\\\r\\\\src\\\\a.cs\",\"content\":\"SENTINEL_CONTENT_e44b\"}"),
            ]);
        MainFile("sess1", [prompt, assistant, output]);
        var agentDir = Path.Combine(ProjectDir(), "sess1", "subagents");
        WriteFile(Path.Combine(agentDir, "agent-abc.jsonl"), [prompt, Asst("msg_2", tools: ToolUse("toolu_b2", "Bash", "{\"command\":\"SENTINEL_CMD_7f3a\"}"))]);
        File.WriteAllText(Path.Combine(agentDir, "agent-abc.meta.json"), MetaJson("reviewer", "Review it", null, false));

        var status = await NewCollector().ScanAsync(CancellationToken.None);

        Assert.Equal(2, status.FilesScanned);
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString()))
        using (var checkpoint = connection.CreateCommand())
        {
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpoint.ExecuteNonQuery();
        }

        var raw = ReadAllBytesShared(_dbPath);
        var wal = File.Exists(_dbPath + "-wal") ? ReadAllBytesShared(_dbPath + "-wal") : [];
        var text = System.Text.Encoding.Latin1.GetString(raw) + System.Text.Encoding.Latin1.GetString(wal);
        Assert.Contains("src/a.cs", text, StringComparison.Ordinal);
        Assert.Contains("Review it", text, StringComparison.Ordinal);
        foreach (var sentinel in sentinels)
        {
            Assert.DoesNotContain(sentinel, text, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------- coordinator

    [Fact]
    public async Task Coordinator_SecondStartWhileRunning_ReturnsRunning()
    {
        MainFile("sess1", [Asst("msg_1")]);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var spy = new SpyStore(NewStore())
        {
            OnLinkParentRuns = () =>
            {
                entered.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
            },
        };
        var coordinator = new AgentActivityScanCoordinator(NewCollector(spy), spy, _clock);

        Assert.Equal(ScanState.Idle, coordinator.Current.State);
        var first = coordinator.StartOrGetRunning();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30)));
        var second = coordinator.StartOrGetRunning();
        var current = coordinator.Current;
        var joined = coordinator.RunNowAsync(CancellationToken.None);
        release.Set();
        var result = await joined;

        Assert.Equal(ScanState.Running, first.State);
        Assert.Equal(ScanState.Running, second.State);
        Assert.Equal(ScanState.Running, current.State);
        Assert.Equal(ScanState.Completed, result.State);
        Assert.Equal(1, spy.LinkParentRunsCalls);
        Assert.Equal(ScanState.Completed, coordinator.Current.State);
    }

    [Fact]
    public async Task Coordinator_RunNowAsync_WithoutScanInFlight_RunsOne()
    {
        MainFile("sess1", [Asst("msg_1")]);
        var store = NewStore();
        var coordinator = new AgentActivityScanCoordinator(NewCollector(store), store, _clock);

        var status = await coordinator.RunNowAsync(CancellationToken.None);

        Assert.Equal(ScanState.Completed, status.State);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(ScanState.Completed, coordinator.Current.State);
    }

    [Fact]
    public async Task Coordinator_CollectorThrows_ReportsFailedAndAllowsNextScan()
    {
        MainFile("sess1", [Asst("msg_1")]);
        var fail = true;
        var spy = new SpyStore(NewStore()) { OnLinkParentRuns = () => { if (fail) { throw new InvalidOperationException("boom"); } } };
        var coordinator = new AgentActivityScanCoordinator(NewCollector(spy), spy, _clock);

        var failed = await coordinator.RunNowAsync(CancellationToken.None);
        fail = false;
        var next = await coordinator.RunNowAsync(CancellationToken.None);

        Assert.Equal(ScanState.Failed, failed.State);
        Assert.DoesNotContain("boom", failed.Message, StringComparison.Ordinal);
        Assert.Equal(ScanState.Completed, next.State);
    }

    [Fact]
    public async Task Coordinator_RunNowAsync_CallerCancellation_DoesNotStopTheSharedScan()
    {
        MainFile("sess1", [Asst("msg_1")]);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var spy = new SpyStore(NewStore()) { OnLinkParentRuns = () => { entered.Set(); release.Wait(TimeSpan.FromSeconds(30)); } };
        var coordinator = new AgentActivityScanCoordinator(NewCollector(spy), spy, _clock);
        using var cts = new CancellationTokenSource();

        var waiting = coordinator.RunNowAsync(cts.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30)));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var joined = coordinator.RunNowAsync(CancellationToken.None);
        release.Set();
        var finished = await joined;

        Assert.Equal(ScanState.Completed, finished.State);
        Assert.Equal(1, spy.LinkParentRunsCalls);
    }

    // ---------------------------------------------------------------- options

    private AssistantDataPaths Paths() => new(Path.Combine(_base, "data"), Path.Combine(_base, "missions"));

    private AgentActivityOptions FromEnv(params (string Name, string? Value)[] variables)
    {
        var map = variables.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);
        return AgentActivityOptions.FromEnvironment(Paths(), name => map.GetValueOrDefault(name));
    }

    [Fact]
    public void Options_Defaults_UseDataRootAndUserProfile()
    {
        var options = FromEnv();

        Assert.Equal(Path.Combine(_base, "data", "agent-activity.db"), options.DatabasePath);
        Assert.Equal(Path.Combine(_base, "data", "agent-pricing.json"), options.PriceListPath);
        // Only the computed string is asserted: the default location is never scanned by a test.
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects"), options.ProjectsRoot);
        Assert.Equal("Ryzhuk-Assistant", options.ProjectFilter);
        Assert.Equal(180, options.RetentionDays);
        Assert.Equal(64L * 1024 * 1024, options.MaxFileBytes);
        Assert.Equal(1024 * 1024, options.MaxLineBytes);
        Assert.Equal(5000, options.MaxFiles);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ScanTimeout);
        Assert.Equal(TimeSpan.FromMinutes(5), options.RunningThreshold);
    }

    [Fact]
    public void Options_ProcessEnvironmentOverload_ReadsTheRealVariable()
    {
        var previous = Environment.GetEnvironmentVariable(AgentActivityOptions.ProjectsDirEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(AgentActivityOptions.ProjectsDirEnvVar, _root);

            var options = AgentActivityOptions.FromEnvironment(Paths());

            Assert.Equal(Path.GetFullPath(_root), options.ProjectsRoot);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentActivityOptions.ProjectsDirEnvVar, previous);
        }
    }

    [Fact]
    public void Options_AbsoluteLocalProjectsDir_IsUsed()
    {
        var options = FromEnv((AgentActivityOptions.ProjectsDirEnvVar, _root));

        Assert.Equal(Path.GetFullPath(_root), options.ProjectsRoot);
    }

    [SkippableTheory]
    [InlineData(@"\\server\share\projects")]
    [InlineData("//server/share/projects")]
    [InlineData(@"\\?\C:\projects")]
    public void Options_UncProjectsDir_NullRoot(string value)
    {
        // "//host/share" is a UNC path only on Windows; on POSIX it is an ordinary absolute local path (leading slashes collapse).
        Skip.If(!OperatingSystem.IsWindows() && value.StartsWith("//", StringComparison.Ordinal), "a leading // is a UNC path only on Windows");
        Assert.Null(FromEnv((AgentActivityOptions.ProjectsDirEnvVar, value)).ProjectsRoot);
    }

    [Theory]
    [InlineData("projects")]
    [InlineData(@".claude\projects")]
    [InlineData("../projects")]
    [InlineData("   ")]
    public void Options_RelativeProjectsDir_NullRoot(string value)
    {
        Assert.Null(FromEnv((AgentActivityOptions.ProjectsDirEnvVar, value)).ProjectsRoot);
    }

    [Fact]
    public void Options_DotDotProjectsDir_NullRoot()
    {
        var withDotDot = _root + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "projects";
        Assert.True(Path.IsPathFullyQualified(withDotDot));

        Assert.Null(FromEnv((AgentActivityOptions.ProjectsDirEnvVar, withDotDot)).ProjectsRoot);
        Assert.Null(FromEnv((AgentActivityOptions.ProjectsDirEnvVar, _root + "/../projects")).ProjectsRoot);
        Assert.NotNull(FromEnv((AgentActivityOptions.ProjectsDirEnvVar, _root + Path.DirectorySeparatorChar + "..x")).ProjectsRoot);
    }

    [Theory]
    [InlineData(null, 180)]
    [InlineData("", 180)]
    [InlineData("0", 180)]
    [InlineData("-5", 180)]
    [InlineData("3651", 180)]
    [InlineData("abc", 180)]
    [InlineData("1", 1)]
    [InlineData("90", 90)]
    [InlineData("3650", 3650)]
    public void Options_RetentionOutOfRange_Default(string? value, int expected)
    {
        Assert.Equal(expected, FromEnv(("RYZHUK_ASSISTANT_ACTIVITY_RETENTION_DAYS", value)).RetentionDays);
    }

    [Theory]
    [InlineData(null, "Ryzhuk-Assistant")]
    [InlineData("", "Ryzhuk-Assistant")]
    [InlineData("   ", "Ryzhuk-Assistant")]
    [InlineData("Other", "Other")]
    public void Options_ProjectFilter_BlankFallsBackToDefault(string? value, string expected)
    {
        Assert.Equal(expected, FromEnv(("RYZHUK_ASSISTANT_ACTIVITY_PROJECT_FILTER", value)).ProjectFilter);
    }

    // ---------------------------------------------------------------- test doubles

    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void DeleteLink(string link)
    {
        try { Directory.Delete(link, recursive: false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Makes listing <paramref name="directory"/> fail with an access error (a deny ACE on Windows, mode 000 elsewhere) and checks that it does.
    /// False, with the change already undone, when the environment ignores it (for example a root user).
    /// </summary>
    private static bool TryDenyListing(string directory, out Action restore)
    {
        restore = () => { };
        try
        {
            if (OperatingSystem.IsWindows())
            {
                SetWindowsListingDenied(directory, denied: true);
                restore = () =>
                {
                    if (OperatingSystem.IsWindows())
                    {
                        SetWindowsListingDenied(directory, denied: false);
                    }
                };
            }
            else
            {
                var original = File.GetUnixFileMode(directory);
                File.SetUnixFileMode(directory, UnixFileMode.None);
                restore = () =>
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        File.SetUnixFileMode(directory, original);
                    }
                };
            }

            try
            {
                _ = Directory.EnumerateFiles(directory).FirstOrDefault();
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }

            restore();
            return false;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void SetWindowsListingDenied(string directory, bool denied)
    {
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("current user has no SID");
        var rule = new System.Security.AccessControl.FileSystemAccessRule(
            user,
            System.Security.AccessControl.FileSystemRights.ListDirectory,
            System.Security.AccessControl.AccessControlType.Deny);
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        if (denied)
        {
            security.AddAccessRule(rule);
        }
        else
        {
            security.RemoveAccessRule(rule);
        }

        info.SetAccessControl(security);
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Directory.CreateDirectory(target);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
                {
                    psi.ArgumentList.Add(argument);
                }

                using var process = System.Diagnostics.Process.Start(psi);
                if (process is null)
                {
                    return false;
                }

                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 && Directory.Exists(link);
            }

            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Settable clock. <see cref="Step"/> moves it forward after every read; <see cref="OnRead"/> sees the 1-based read number before the value is returned.</summary>
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private int _reads;

        public DateTimeOffset Now { get; set; } = start;

        public TimeSpan Step { get; set; }

        public Action<int>? OnRead { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke(++_reads);
            var value = Now;
            Now += Step;
            return value;
        }
    }

    /// <summary>Delegates to a real store; hooks and counters let tests observe or break the collector's calls.</summary>
    private sealed class SpyStore(IAgentActivityStore inner) : IAgentActivityStore
    {
        /// <summary>Returns the exception to throw for an <see cref="ApplyBatch"/> call, or null to let it through.</summary>
        public Func<ScannedFileState, TranscriptBatch, Exception?>? ApplyFailure { get; set; }

        public int ApplyCalls { get; private set; }

        public Action? OnGetFileState { get; set; }

        public Action? OnLinkParentRuns { get; set; }

        public int RecordIssuesCalls { get; private set; }

        public int LinkParentRunsCalls { get; private set; }

        public ScannedFileState? GetFileState(string relativePath)
        {
            OnGetFileState?.Invoke();
            return inner.GetFileState(relativePath);
        }

        public void ApplyBatch(TranscriptBatch batch, ScannedFileState newState, AgentPriceList prices)
        {
            ApplyCalls++;
            if (ApplyFailure?.Invoke(newState, batch) is { } failure)
            {
                throw failure;
            }

            inner.ApplyBatch(batch, newState, prices);
        }

        public void RecordIssues(IReadOnlyList<IngestIssue> issues, DateTimeOffset at)
        {
            RecordIssuesCalls++;
            inner.RecordIssues(issues, at);
        }

        public void LinkParentRuns()
        {
            LinkParentRunsCalls++;
            OnLinkParentRuns?.Invoke();
            inner.LinkParentRuns();
        }

        public int ApplyRetention(DateTimeOffset cutoff) => inner.ApplyRetention(cutoff);

        public int RecalculateCosts(AgentPriceList prices) => inner.RecalculateCosts(prices);

        public int CompleteStaleRuns(DateTimeOffset cutoff) => inner.CompleteStaleRuns(cutoff);

        public void SaveScanStatus(ScanStatus status) => inner.SaveScanStatus(status);

        public ScanStatus? GetLastScanStatus() => inner.GetLastScanStatus();

        public TaskActivityReport GetTaskActivity(AgentPriceList prices, string? priceListError) => inner.GetTaskActivity(prices, priceListError);

        public ModelActivityReport GetModelActivity(DateTimeOffset? from, DateTimeOffset? to) => inner.GetModelActivity(from, to);
    }
}
