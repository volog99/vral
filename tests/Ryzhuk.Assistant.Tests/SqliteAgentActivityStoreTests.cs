using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-006 Task 7: the reduced agent-activity SQLite store. One temp database per test, never the real data dir.</summary>
public sealed class SqliteAgentActivityStoreTests : IDisposable
{
    private const string Sonnet = "claude-sonnet-5-5";

    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string _base = Path.Combine(Path.GetTempPath(), "rz-activity-" + Guid.NewGuid().ToString("n"));
    private readonly string _dbPath;
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero));

    public SqliteAgentActivityStoreTests()
    {
        Directory.CreateDirectory(_base);
        _dbPath = Path.Combine(_base, "agent-activity.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private SqliteAgentActivityStore NewStore() => new(_dbPath, _clock);

    private static AgentPriceList Prices => AgentPriceList.Default;

    private static TokenUsage Usage(long? input = null, long? output = null, long? cw5m = null, long? cw1h = null, long? cr = null, long? thinking = null) =>
        new(input, output, cw5m, cw1h, cr, thinking);

    private static ApiCallRecord Call(string messageId, string runId, string? model, TokenUsage usage, DateTimeOffset? at = null) =>
        new(messageId, runId, model, at ?? T0, usage);

    private static ActionRecord Action(string id, string runId, ActionKind kind, string? target) =>
        new(id, runId, T0, kind, "tool", target, null, null, null);

    private static TranscriptBatch Batch(
        string sessionId = "s1",
        string runId = "main:s1",
        string? branch = "task/006-agent-activity",
        string agentType = "main",
        string? parentToolUseId = null,
        RunOutcome outcome = RunOutcome.Completed,
        DateTimeOffset? first = null,
        DateTimeOffset? last = null,
        string? description = null,
        string? clientVersion = "2.1.0",
        IReadOnlyList<ApiCallRecord>? calls = null,
        IReadOnlyList<ActionRecord>? actions = null,
        string? runBranch = null) =>
        new(
            calls ?? [],
            actions ?? [],
            [],
            new SessionObservation(sessionId, "Ryzhuk-Assistant", branch, clientVersion, first ?? T0, last ?? T0.AddMinutes(5)),
            new RunObservation(runId, sessionId, agentType, description, parentToolUseId, Sonnet, first ?? T0, last ?? T0.AddMinutes(5), outcome, runBranch),
            []);

    private static ScannedFileState State(string path = "a.jsonl", long offset = 100) => new(path, offset, T0, offset);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    private long Scalar(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Schema_FreshDb_SetsUserVersion2()
    {
        var store = NewStore();

        Assert.Null(store.GetFileState("none.jsonl"));

        Assert.Equal(2, Scalar("PRAGMA user_version"));
    }

    [Fact]
    public void Schema_NewerVersion_Throws()
    {
        Exec("PRAGMA user_version = 3");
        var store = NewStore();

        var ex = Assert.Throws<InvalidOperationException>(() => store.GetFileState("a.jsonl"));

        Assert.Contains("schema newer than this build", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyBatch_Twice_SameCounts()
    {
        var store = NewStore();
        var batch = Batch(
            calls: [Call("m1", "main:s1", Sonnet, Usage(input: 10, output: 5))],
            actions:
            [
                Action("toolu_1", "main:s1", ActionKind.FileEdit, "src/a.cs"),
                Action("toolu_2", "main:s1", ActionKind.AgentSpawn, "reviewer"),
            ]);

        store.ApplyBatch(batch, State(), Prices);
        store.ApplyBatch(batch, State(), Prices);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM run_files"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM spawn_links"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM scanned_files"));
        var report = store.GetTaskActivity(Prices, null);
        Assert.Equal(1, Assert.Single(report.Tasks).RunCount);
    }

    [Fact]
    public void ApplyBatch_StoresFileState()
    {
        var store = NewStore();
        var state = new ScannedFileState("proj/s1.jsonl", 4096, T0.AddSeconds(3), 2048);

        store.ApplyBatch(Batch(), state, Prices);

        Assert.Equal(state, store.GetFileState("proj/s1.jsonl"));
        store.ApplyBatch(Batch(), state with { Offset = 4096 }, Prices);
        Assert.Equal(4096, store.GetFileState("proj/s1.jsonl")!.Offset);
    }

    [Fact]
    public void SameMessageAcrossBatches_TakesMaxTokens()
    {
        var store = NewStore();

        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(input: 1000, output: 10, thinking: 4))]), State(), Prices);
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(input: 1000, output: 25, thinking: 9))]), State(), Prices);
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(input: 1000, output: 7, thinking: 2))]), State(), Prices);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(25, Scalar("SELECT output_tokens FROM api_calls"));
        Assert.Equal(9, Scalar("SELECT thinking_tokens FROM api_calls"));
        // 1000 input x 2 + 25 output x 10 = 2250 micro-USD; thinking tokens are inside output and never priced again.
        Assert.Equal(2250, Scalar("SELECT cost_micro_usd FROM api_calls"));
        var task = Assert.Single(store.GetTaskActivity(Prices, null).Tasks);
        Assert.Equal(25, task.Tokens.Output);
        Assert.Equal(0.00225m, task.Cost.EstimatedUsd);
    }

    [Fact]
    public void SameMessage_NullThenKnownTokens_KeepsKnown()
    {
        var store = NewStore();

        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(input: 5))]), State(), Prices);
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(output: 8))]), State(), Prices);

        Assert.Equal(5, Scalar("SELECT input_tokens FROM api_calls"));
        Assert.Equal(8, Scalar("SELECT output_tokens FROM api_calls"));
    }

    [Fact]
    public void UnpricedModel_CostNull_CountedWithoutPrice()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(calls:
            [
                Call("m1", "main:s1", "mystery-model", Usage(input: 10, output: 10)),
                Call("m2", "main:s1", null, Usage(input: 10, output: 10)),
            ]),
            State(),
            Prices);

        var report = store.GetTaskActivity(Prices, null);

        Assert.Null(report.Cost.EstimatedUsd);
        Assert.Equal(2, report.Cost.CallsWithoutPrice);
        Assert.Equal(Prices.Version, report.Cost.PriceListVersion);
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM api_calls WHERE cost_micro_usd IS NULL AND cost_source = 'unknown'"));
    }

    [Fact]
    public void PricedAndUnpricedCalls_SumKnownCostOnly()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(calls:
            [
                Call("m1", "main:s1", Sonnet, Usage(output: 100)),
                Call("m2", "main:s1", "mystery-model", Usage(output: 100)),
            ]),
            State(),
            Prices);

        var cost = store.GetTaskActivity(Prices, null).Cost;

        Assert.Equal(0.001m, cost.EstimatedUsd);
        Assert.Equal(1, cost.CallsWithoutPrice);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE cost_source = 'estimated-price-list'"));
    }

    [Fact]
    public void RecalculateCosts_UpdatesVersionAndCost()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(output: 100))]), State(), Prices);
        var newer = new AgentPriceList
        {
            Version = "2027-01-01",
            ValidFrom = new DateOnly(2027, 1, 1),
            Models = new Dictionary<string, ModelPrice> { [Sonnet] = new(2m, 20m, 2.5m, 4m, 0.1m) },
        };

        Assert.Equal(0, store.RecalculateCosts(Prices));
        var updated = store.RecalculateCosts(newer);

        Assert.Equal(1, updated);
        Assert.Equal(2000, Scalar("SELECT cost_micro_usd FROM api_calls"));
        Assert.Equal(0, store.RecalculateCosts(newer));
        var cost = store.GetTaskActivity(newer, null).Cost;
        Assert.Equal("2027-01-01", cost.PriceListVersion);
        Assert.Equal(0.002m, cost.EstimatedUsd);
    }

    [Fact]
    public void RecalculateCosts_NewListPricesPreviouslyUnknownModel()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", "mystery-model", Usage(output: 100))]), State(), Prices);
        var newer = new AgentPriceList
        {
            Version = "2027-01-01",
            ValidFrom = new DateOnly(2027, 1, 1),
            Models = new Dictionary<string, ModelPrice> { ["mystery-model"] = new(1m, 3m, 1m, 1m, 1m) },
        };

        Assert.Equal(1, store.RecalculateCosts(newer));

        Assert.Equal(300, Scalar("SELECT cost_micro_usd FROM api_calls"));
    }

    [Fact]
    public void LinkParentRuns_MatchesSpawn()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(actions: [Action("toolu_9", "main:s1", ActionKind.AgentSpawn, "reviewer")]),
            State("main.jsonl"),
            Prices);
        store.ApplyBatch(
            Batch(runId: "sub:a1", agentType: "reviewer", parentToolUseId: "toolu_9", first: T0.AddMinutes(1)),
            State("sub.jsonl"),
            Prices);

        store.LinkParentRuns();

        var runs = Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs;
        Assert.Equal("main:s1", runs.Single(r => r.Id == "sub:a1").ParentRunId);
        Assert.Null(runs.Single(r => r.Id == "main:s1").ParentRunId);
    }

    [Fact]
    public void LinkParentRuns_NoMatch_LeavesNull()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(runId: "sub:a1", agentType: "reviewer", parentToolUseId: "toolu_missing"), State(), Prices);

        store.LinkParentRuns();

        var run = Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs);
        Assert.Null(run.ParentRunId);
    }

    [Fact]
    public void LinkParentRuns_SpawnFromSameRun_IsNotItsOwnParent()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(runId: "sub:a1", agentType: "reviewer", parentToolUseId: "toolu_self", actions: [Action("toolu_self", "sub:a1", ActionKind.AgentSpawn, "x")]),
            State(),
            Prices);

        store.LinkParentRuns();

        Assert.Null(Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).ParentRunId);
    }

    [Fact]
    public void TaskActivity_GroupsByBranchTaskId()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", "task/006-a", first: T0, last: T0.AddHours(1)), State("1"), Prices);
        store.ApplyBatch(Batch("s2", "main:s2", "task/003b-b", first: T0.AddHours(2), last: T0.AddHours(3)), State("2"), Prices);
        store.ApplyBatch(Batch("s3", "main:s3", "main", first: T0.AddHours(4), last: T0.AddHours(5)), State("3"), Prices);

        var tasks = store.GetTaskActivity(Prices, null).Tasks;

        // Ordered by LastAt descending: the unlinked group (main) is newest.
        Assert.Equal(3, tasks.Count);
        Assert.Null(tasks[0].TaskId);
        Assert.Equal("TASK-003b", tasks[1].TaskId);
        Assert.Equal("TASK-006", tasks[2].TaskId);
        Assert.All(tasks, t => Assert.Equal(1, t.RunCount));
        var task006 = tasks.Single(t => t.TaskId == "TASK-006");
        Assert.Equal(T0, task006.FirstAt);
        Assert.Equal(T0.AddHours(1), task006.LastAt);
    }

    [Fact]
    public void TaskActivity_BranchChange_LastNonNullBranchWins()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", "task/006-a"), State(), Prices);
        store.ApplyBatch(Batch("s1", "main:s1", null), State(), Prices);

        Assert.Equal("TASK-006", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);

        store.ApplyBatch(Batch("s1", "main:s1", "task/003b-b"), State(), Prices);

        Assert.Equal("TASK-003b", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);
    }

    [Fact]
    public void TaskActivity_RunsFollowTheirOwnBranch_SubagentOfAnotherTaskIsListedUnderIt()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", "task/006-y", runBranch: "task/006-y"), State("1"), Prices);
        store.ApplyBatch(Batch("s1", "s1/a", "task/006-y", agentType: "reviewer", runBranch: "task/003b-x"), State("2"), Prices);
        store.ApplyBatch(Batch("s1", "s1/b", "task/003b-x", agentType: "reviewer", runBranch: "task/006-y"), State("3"), Prices);

        var tasks = store.GetTaskActivity(Prices, null).Tasks;

        Assert.Equal(["main:s1", "s1/b"], tasks.Single(t => t.TaskId == "TASK-006").Runs.Select(r => r.Id).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["s1/a"], tasks.Single(t => t.TaskId == "TASK-003b").Runs.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void TaskActivity_RunBranchChange_NewestObservationWins_AndNullKeepsIt()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(runBranch: "task/003b-x"), State(), Prices);
        store.ApplyBatch(Batch(runBranch: "task/006-y"), State(), Prices);

        Assert.Equal("TASK-006", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);

        // A later batch with no branch of its own leaves the run where it is, whatever the session says.
        store.ApplyBatch(Batch(branch: "task/003b-x", runBranch: null), State(), Prices);

        Assert.Equal("TASK-006", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);
    }

    [Fact]
    public void TaskActivity_RunWithoutBranch_InheritsAndFollowsTheSessionsLatestBranch()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", "task/006-y", runBranch: "task/006-y"), State("1"), Prices);
        store.ApplyBatch(Batch("s1", "s1/a", null, agentType: "reviewer"), State("2"), Prices);

        Assert.Equal("TASK-006", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);

        store.ApplyBatch(Batch("s1", "main:s1", "task/003b-x", runBranch: "task/003b-x", first: T0.AddHours(1), last: T0.AddHours(2)), State("1"), Prices);

        var task = Assert.Single(store.GetTaskActivity(Prices, null).Tasks, t => t.Runs.Any(r => r.Id == "s1/a"));
        Assert.Equal("TASK-003b", task.TaskId);
    }

    [Fact]
    public void TaskActivity_RunOnNonTaskBranch_DoesNotInheritTheSessionTask()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", "task/006-y", runBranch: "task/006-y"), State("1"), Prices);
        store.ApplyBatch(Batch("s1", "s1/a", "main", agentType: "reviewer", runBranch: "main"), State("2"), Prices);

        var tasks = store.GetTaskActivity(Prices, null).Tasks;

        Assert.Equal(["s1/a"], tasks.Single(t => t.TaskId is null).Runs.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void TaskActivity_SessionBranch_OlderTranscriptReadLaterDoesNotMoveItBack()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "s1/new", "task/006-y", agentType: "reviewer", first: T0.AddHours(2), last: T0.AddHours(3)), State("1"), Prices);
        store.ApplyBatch(Batch("s1", "s1/old", "task/003b-x", agentType: "reviewer", first: T0, last: T0.AddHours(1)), State("2"), Prices);
        store.ApplyBatch(Batch("s1", "s1/none", null, agentType: "reviewer"), State("3"), Prices);

        var tasks = store.GetTaskActivity(Prices, null).Tasks;

        Assert.Contains("s1/none", tasks.Single(t => t.TaskId == "TASK-006").Runs.Select(r => r.Id));
    }

    [Fact]
    public void ApplyBatch_SameMessageIdInTwoSessions_KeepsFirstAttribution()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", calls: [Call("m1", "main:s1", Sonnet, Usage(input: 10, output: 5))]), State("1"), Prices);
        store.ApplyBatch(Batch("s2", "main:s2", calls: [Call("m1", "main:s2", Sonnet, Usage(input: 10, output: 8))]), State("2"), Prices);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE message_id = 'm1' AND run_id = 'main:s1'"));
        // The merged (largest) usage is still recorded, only the owner of the cost stays with the first run.
        Assert.Equal(8, Scalar("SELECT output_tokens FROM api_calls WHERE message_id = 'm1'"));
    }

    [Fact]
    public void Schema_V1Database_IsMigratedAndRescanned()
    {
        Exec("CREATE TABLE sessions (id TEXT PRIMARY KEY, project_label TEXT NOT NULL, git_branch TEXT, task_id TEXT, client_version TEXT, started_at TEXT, ended_at TEXT);");
        Exec("CREATE TABLE agent_runs (id TEXT PRIMARY KEY, session_id TEXT NOT NULL, parent_run_id TEXT, parent_tool_use_id TEXT, agent_type TEXT NOT NULL, description TEXT, model TEXT, started_at TEXT, ended_at TEXT, outcome TEXT NOT NULL);");
        Exec("CREATE TABLE scanned_files (relative_path TEXT PRIMARY KEY, length INTEGER NOT NULL, last_write_utc TEXT NOT NULL, \"offset\" INTEGER NOT NULL);");
        Exec("INSERT INTO scanned_files VALUES ('a.jsonl', 10, '2026-10-13T10:00:00.0000000Z', 10);");
        Exec("INSERT INTO sessions (id, project_label, git_branch, task_id, started_at, ended_at) VALUES ('s1', 'Ryzhuk-Assistant', 'task/006-agent-activity', 'TASK-006', '2026-10-13T10:00:00.0000000Z', '2026-10-13T10:05:00.0000000Z');");
        Exec("INSERT INTO agent_runs (id, session_id, agent_type, started_at, ended_at, outcome) VALUES ('main:s1', 's1', 'main', '2026-10-13T10:00:00.0000000Z', '2026-10-13T10:05:00.0000000Z', 'completed');");
        Exec("PRAGMA user_version = 1");
        var store = NewStore();

        Assert.Null(store.GetFileState("a.jsonl"));
        // Before any rescan the v1 run has no branch of its own: it falls back to its session's task.
        var before = Assert.Single(store.GetTaskActivity(Prices, null).Tasks);
        Assert.Equal("TASK-006", before.TaskId);
        Assert.Equal("main:s1", Assert.Single(before.Runs).Id);
        store.ApplyBatch(Batch(runBranch: "task/006-y"), State(), Prices);

        Assert.Equal(2, Scalar("PRAGMA user_version"));
        Assert.Equal("TASK-006", Assert.Single(store.GetTaskActivity(Prices, null).Tasks).TaskId);
    }

    [Fact]
    public void TaskActivity_AggregatesTokensCostAndDuration()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(
                description: "review",
                first: T0,
                last: T0.AddSeconds(90),
                calls:
                [
                    Call("m1", "main:s1", Sonnet, Usage(input: 100, output: 50, cw5m: 10, cw1h: 5, cr: 20, thinking: 30)),
                    Call("m2", "main:s1", Sonnet, Usage(input: 200, output: 70, cr: 40)),
                ]),
            State(),
            Prices);

        var task = Assert.Single(store.GetTaskActivity(Prices, null).Tasks);
        var run = Assert.Single(task.Runs);

        Assert.Equal(new TokenTotals(300, 120, 15, 60), task.Tokens);
        Assert.Equal(task.Tokens, run.Tokens);
        Assert.Equal(task.Tokens, store.GetTaskActivity(Prices, null).Tokens);
        Assert.Equal(90_000, run.DurationMs);
        Assert.Equal("review", run.Description);
        Assert.Equal(Sonnet, run.Model);
        Assert.Equal(RunOutcome.Completed, run.Outcome);
        Assert.Equal(0, run.FilesChanged);
        // Input 300x2 + output 120x10 + cw5m 10x2.5 + cw1h 5x4 + read 60x0.1 = 600 + 1200 + 25 + 20 + 6 micro-USD.
        Assert.Equal(0.001851m, task.Cost.EstimatedUsd);
    }

    [Fact]
    public void TaskActivity_UnknownTokenFields_StayNull()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(calls: [Call("m1", "main:s1", Sonnet, Usage(input: 10))]), State(), Prices);

        var tokens = Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Tokens;

        Assert.Equal(new TokenTotals(10, null, null, null), tokens);
    }

    [Fact]
    public void TaskActivity_RunWithoutEnd_HasNullDuration()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(), State(), Prices);
        Exec("UPDATE agent_runs SET ended_at = NULL");

        var run = Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs);

        Assert.Null(run.DurationMs);
        Assert.Null(run.EndedAt);
    }

    [Fact]
    public void TaskActivity_FilesChanged_ExcludesOutsideRepo()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(actions:
            [
                Action("t1", "main:s1", ActionKind.FileEdit, "src/a.cs"),
                Action("t2", "main:s1", ActionKind.FileCreate, "src/b.cs"),
                Action("t3", "main:s1", ActionKind.FileEdit, "src/a.cs"),
                Action("t4", "main:s1", ActionKind.FileEdit, ActivityPaths.OutsideRepo),
                Action("t5", "main:s1", ActionKind.FileEdit, null),
                Action("t6", "main:s1", ActionKind.Command, "src/c.cs"),
            ]),
            State(),
            Prices);

        var run = Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs);

        Assert.Equal(2, run.FilesChanged);
    }

    [Fact]
    public void TaskActivity_CapsRunsPerGroupAt50_RunCountIsFull()
    {
        var store = NewStore();
        for (var i = 0; i < 60; i++)
        {
            var start = T0.AddMinutes(i);
            store.ApplyBatch(Batch("s1", $"sub:{i:D2}", agentType: "reviewer", first: start, last: start.AddSeconds(30)), State($"f{i}"), Prices);
        }

        var task = Assert.Single(store.GetTaskActivity(Prices, null).Tasks);

        Assert.Equal(60, task.RunCount);
        Assert.Equal(50, task.Runs.Count);
        Assert.Equal("sub:59", task.Runs[0].Id);
        Assert.Equal("sub:10", task.Runs[^1].Id);
    }

    [Fact]
    public void TaskActivity_CapsGroupsAt100()
    {
        var store = NewStore();
        for (var i = 0; i < 105; i++)
        {
            store.ApplyBatch(Batch($"s{i}", $"main:s{i}", $"task/{i:D3}-x", first: T0.AddMinutes(i), last: T0.AddMinutes(i).AddSeconds(5)), State($"f{i}"), Prices);
        }

        var tasks = store.GetTaskActivity(Prices, null).Tasks;

        Assert.Equal(100, tasks.Count);
        Assert.Equal("TASK-104", tasks[0].TaskId);
    }

    [Fact]
    public void TaskActivity_HonoursTheConfiguredCapsAndFollowsAChange()
    {
        var provider = new MutableRetention(RetentionSettings.Defaults with { AgentActivity = new AgentActivityRetention(3, 2) });
        var store = new SqliteAgentActivityStore(_dbPath, _clock, provider);
        for (var i = 0; i < 5; i++)
        {
            var start = T0.AddMinutes(i);
            store.ApplyBatch(Batch($"s{i}", $"main:s{i}", $"task/{i:D3}-x", first: start, last: start.AddSeconds(5)), State($"g{i}"), Prices);
        }

        for (var i = 0; i < 4; i++)
        {
            var start = T0.AddMinutes(10 + i);
            store.ApplyBatch(Batch("s4", $"sub:{i}", "task/004-x", agentType: "reviewer", first: start, last: start.AddSeconds(5)), State($"r{i}"), Prices);
        }

        var tasks = store.GetTaskActivity(Prices, null).Tasks;
        Assert.Equal(3, tasks.Count);
        Assert.Equal(2, tasks.Max(t => t.Runs.Count));
        Assert.Equal(5, Assert.Single(tasks, t => t.TaskId == "TASK-004").RunCount);

        provider.Current = RetentionSettings.Defaults;

        Assert.Equal(5, store.GetTaskActivity(Prices, null).Tasks.Count);
    }

    [Fact]
    public void CountEndedBefore_CountsExactlyWhatApplyRetentionDeletes()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("old", "main:old", first: T0.AddDays(-100), last: T0.AddDays(-100).AddMinutes(1)), State("a"), Prices);
        store.ApplyBatch(Batch("new", "main:new", first: T0, last: T0.AddMinutes(1)), State("b"), Prices);
        var cutoff = T0.AddDays(-30);

        Assert.Equal(1, store.CountEndedBefore(cutoff));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM sessions"));

        Assert.Equal(1, store.ApplyRetention(cutoff));

        Assert.Equal(0, store.CountEndedBefore(cutoff));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions"));
    }

    private sealed class MutableRetention(RetentionSettings initial) : IRetentionSettingsProvider
    {
        public RetentionSettings Current { get; set; } = initial;
    }

    [Fact]
    public void TaskActivity_ByAgentType_AggregatesAllRuns()
    {
        var store = NewStore();
        store.ApplyBatch(Batch("s1", "main:s1", agentType: "main", first: T0, last: T0.AddSeconds(10)), State("1"), Prices);
        store.ApplyBatch(Batch("s1", "sub:1", agentType: "reviewer", first: T0, last: T0.AddSeconds(20), calls: [Call("m1", "sub:1", Sonnet, Usage(output: 10))]), State("2"), Prices);
        store.ApplyBatch(Batch("s1", "sub:2", agentType: "reviewer", first: T0, last: T0.AddSeconds(40), outcome: RunOutcome.StoppedByUser), State("3"), Prices);

        var byType = store.GetTaskActivity(Prices, null).ByAgentType;

        var reviewer = Assert.Single(byType, t => t.AgentType == "reviewer");
        Assert.Equal(2, reviewer.Runs);
        Assert.Equal(30_000, reviewer.AvgDurationMs);
        Assert.Equal(1, reviewer.StoppedByUser);
        Assert.Equal(10, reviewer.Tokens.Output);
        Assert.Equal(1, Assert.Single(byType, t => t.AgentType == "main").Runs);
    }

    [Fact]
    public void OutcomeStoppedByUser_IsSticky()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(outcome: RunOutcome.StoppedByUser), State(), Prices);
        store.ApplyBatch(Batch(outcome: RunOutcome.Completed), State(), Prices);

        Assert.Equal(RunOutcome.StoppedByUser, Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).Outcome);

        store.ApplyBatch(Batch("s2", "main:s2", outcome: RunOutcome.Running), State("b"), Prices);
        store.ApplyBatch(Batch("s2", "main:s2", outcome: RunOutcome.Completed), State("b"), Prices);

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:s2' AND outcome = 'completed'"));
    }

    [Theory]
    // R18: completed is inferred from staleness only, so a newer running observation replaces it; error stays sticky.
    [InlineData(RunOutcome.Completed, RunOutcome.Running, RunOutcome.Running)]
    [InlineData(RunOutcome.Completed, RunOutcome.Unknown, RunOutcome.Completed)]
    [InlineData(RunOutcome.Error, RunOutcome.Running, RunOutcome.Error)]
    [InlineData(RunOutcome.Error, RunOutcome.Unknown, RunOutcome.Error)]
    [InlineData(RunOutcome.Completed, RunOutcome.Error, RunOutcome.Error)]
    [InlineData(RunOutcome.Error, RunOutcome.Completed, RunOutcome.Completed)]
    [InlineData(RunOutcome.Running, RunOutcome.Completed, RunOutcome.Completed)]
    [InlineData(RunOutcome.Running, RunOutcome.Unknown, RunOutcome.Running)]
    [InlineData(RunOutcome.Unknown, RunOutcome.Running, RunOutcome.Running)]
    [InlineData(RunOutcome.Unknown, RunOutcome.Completed, RunOutcome.Completed)]
    [InlineData(RunOutcome.Completed, RunOutcome.StoppedByUser, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.Error, RunOutcome.StoppedByUser, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.Running, RunOutcome.StoppedByUser, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.StoppedByUser, RunOutcome.Error, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.StoppedByUser, RunOutcome.Completed, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.StoppedByUser, RunOutcome.Running, RunOutcome.StoppedByUser)]
    [InlineData(RunOutcome.StoppedByUser, RunOutcome.Unknown, RunOutcome.StoppedByUser)]
    public void OutcomeMerge_FollowsRuling(RunOutcome stored, RunOutcome incoming, RunOutcome expected)
    {
        var store = NewStore();
        store.ApplyBatch(Batch(outcome: stored), State(), Prices);
        store.ApplyBatch(Batch(outcome: incoming), State(), Prices);

        Assert.Equal(expected, Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).Outcome);
    }

    [Fact]
    public void CompleteStaleRuns_CompletesOnlyRunningRunsEndedBeforeCutoff()
    {
        var store = NewStore();
        var cutoff = T0.AddMinutes(10);
        store.ApplyBatch(Batch("old", "main:old", outcome: RunOutcome.Running, last: T0.AddMinutes(9)), State("a"), Prices);
        store.ApplyBatch(Batch("fresh", "main:fresh", outcome: RunOutcome.Running, last: T0.AddMinutes(11)), State("b"), Prices);
        store.ApplyBatch(Batch("unk", "main:unk", outcome: RunOutcome.Unknown, last: T0.AddMinutes(1)), State("c"), Prices);
        store.ApplyBatch(Batch("stop", "main:stop", outcome: RunOutcome.StoppedByUser, last: T0.AddMinutes(1)), State("d"), Prices);
        Exec("INSERT INTO agent_runs (id, session_id, agent_type, outcome) VALUES ('main:noend', 'noend', 'main', 'running')");

        var completed = store.CompleteStaleRuns(cutoff);

        Assert.Equal(2, completed);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:old' AND outcome = 'completed'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:noend' AND outcome = 'completed'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:fresh' AND outcome = 'running'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:unk' AND outcome = 'unknown'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM agent_runs WHERE id = 'main:stop' AND outcome = 'stopped_by_user'"));
        Assert.Equal(0, store.CompleteStaleRuns(cutoff));
    }

    [Theory]
    [InlineData("Explore", "unknown", "Explore")]
    [InlineData("unknown", "Explore", "Explore")]
    [InlineData("Explore", "reviewer", "reviewer")]
    [InlineData("unknown", "unknown", "unknown")]
    public void AgentType_UnknownNeverErasesRealType(string stored, string incoming, string expected)
    {
        var store = NewStore();
        store.ApplyBatch(Batch(agentType: stored), State(), Prices);
        store.ApplyBatch(Batch(agentType: incoming), State(), Prices);

        Assert.Equal(expected, Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).AgentType);
    }

    [Fact]
    public void Retention_DeletesOrphanedChildRows()
    {
        var store = NewStore();
        store.ApplyBatch(
            Batch(
                calls: [Call("m-live", "main:s1", Sonnet, Usage(output: 1))],
                actions: [Action("t-live", "main:s1", ActionKind.FileEdit, "a.cs"), Action("sp-live", "main:s1", ActionKind.AgentSpawn, "x")]),
            State(),
            Prices);
        Exec("INSERT INTO api_calls (message_id, run_id, at, cost_source, price_list_version) VALUES ('m-ghost', 'ghost', '2026-10-01T00:00:00.0000000Z', 'unknown', 'v')");
        Exec("INSERT INTO run_files (run_id, target) VALUES ('ghost', 'g.cs')");
        Exec("INSERT INTO spawn_links (tool_use_id, run_id) VALUES ('sp-ghost', 'ghost')");

        store.ApplyRetention(T0.AddYears(-1));

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM run_files"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM spawn_links"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls WHERE run_id = 'main:s1'"));
    }

    [Fact]
    public void RunTimes_MinStartMaxEnd_AcrossBatches()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(first: T0.AddMinutes(10), last: T0.AddMinutes(20)), State(), Prices);
        store.ApplyBatch(Batch(first: T0, last: T0.AddMinutes(15)), State(), Prices);

        var task = Assert.Single(store.GetTaskActivity(Prices, null).Tasks);
        var run = Assert.Single(task.Runs);

        Assert.Equal(T0, run.StartedAt);
        Assert.Equal(T0.AddMinutes(20), run.EndedAt);
        Assert.Equal(T0, task.FirstAt);
        Assert.Equal(T0.AddMinutes(20), task.LastAt);
    }

    [Fact]
    public void Retention_DeletesOldSessionsKeepsFileState()
    {
        var store = NewStore();
        var oldStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        store.ApplyBatch(
            Batch("old", "main:old", first: oldStart, last: oldStart.AddHours(1),
                calls: [Call("m-old", "main:old", Sonnet, Usage(output: 1), oldStart)],
                actions: [Action("t-old", "main:old", ActionKind.FileEdit, "a.cs"), Action("sp-old", "main:old", ActionKind.AgentSpawn, "x")]),
            State("old.jsonl"),
            Prices);
        store.ApplyBatch(
            Batch("new", "main:new", first: T0, last: T0.AddHours(1),
                calls: [Call("m-new", "main:new", Sonnet, Usage(output: 1))],
                actions: [Action("t-new", "main:new", ActionKind.FileEdit, "a.cs")]),
            State("new.jsonl"),
            Prices);
        store.RecordIssues([new IngestIssue("old.jsonl", null, IngestIssueKind.UnparsedLine, 3)], oldStart);

        var deleted = store.ApplyRetention(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(1, deleted);
        Assert.Equal("main:new", Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).Id);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM run_files"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM spawn_links"));
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM ingest_issues"));
        Assert.NotNull(store.GetFileState("old.jsonl"));
        Assert.NotNull(store.GetFileState("new.jsonl"));
    }

    [Fact]
    public void Retention_ClearsDanglingParentOfSurvivingRun()
    {
        var store = NewStore();
        var oldStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        store.ApplyBatch(
            Batch("old", "main:old", first: oldStart, last: oldStart.AddHours(1),
                actions: [Action("toolu_p", "main:old", ActionKind.AgentSpawn, "x")]),
            State("old.jsonl"),
            Prices);
        store.ApplyBatch(Batch("new", "sub:new", agentType: "reviewer", parentToolUseId: "toolu_p"), State("new.jsonl"), Prices);
        store.LinkParentRuns();

        store.ApplyRetention(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Null(Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).ParentRunId);
    }

    [Fact]
    public void UnknownOutcomeText_ReadsAsUnknown()
    {
        var store = NewStore();
        store.ApplyBatch(Batch(), State(), Prices);
        Exec("UPDATE agent_runs SET outcome = 'weird'");

        var run = Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs);

        Assert.Equal(RunOutcome.Unknown, run.Outcome);
    }

    [Fact]
    public void OpaqueIds_AreParameterized()
    {
        var store = NewStore();
        const string hostile = "x'); DROP TABLE api_calls; --";

        store.ApplyBatch(
            Batch(hostile, hostile, hostile, calls: [Call(hostile, hostile, Sonnet, Usage(output: 1))], actions: [Action(hostile, hostile, ActionKind.FileEdit, hostile)]),
            State(hostile),
            Prices);
        store.LinkParentRuns();
        store.ApplyRetention(T0.AddYears(-1));

        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM api_calls"));
        Assert.NotNull(store.GetFileState(hostile));
        Assert.Equal(hostile, Assert.Single(Assert.Single(store.GetTaskActivity(Prices, null).Tasks).Runs).Id);
    }

    [Fact]
    public void ScanStatus_RoundTrips_AndReplaces()
    {
        var store = NewStore();
        Assert.Null(store.GetLastScanStatus());
        var first = new ScanStatus(ScanState.Running, T0, null, 1, 0, 0, null);
        var second = new ScanStatus(ScanState.Completed, T0, T0.AddSeconds(3), 7, 1, 2, "ok");

        store.SaveScanStatus(first);
        store.SaveScanStatus(second);

        Assert.Equal(second, store.GetLastScanStatus());
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM scan_status"));
        Assert.Equal(second, store.GetTaskActivity(Prices, "bad list").Sources.LastScan);
    }

    [Fact]
    public void ScanStatus_UnreadableJson_ReadsAsNull()
    {
        var store = NewStore();
        store.SaveScanStatus(new ScanStatus(ScanState.Idle, null, null, 0, 0, 0, null));
        Exec("UPDATE scan_status SET json = '{\"state\":\"weird\"}'");

        Assert.Null(store.GetLastScanStatus());
    }

    [Fact]
    public void Sources_ReportPriceListAndRecentIssuesOnly()
    {
        var store = NewStore();
        var now = _clock.GetUtcNow();
        store.RecordIssues([new IngestIssue("a.jsonl", "2.1.0", IngestIssueKind.UnparsedLine, 2)], now.AddDays(-1));
        store.RecordIssues([new IngestIssue("b.jsonl", "2.1.0", IngestIssueKind.UnparsedLine, 3), new IngestIssue("b.jsonl", null, IngestIssueKind.LineTooLong, 1)], now);
        store.RecordIssues([new IngestIssue("b.jsonl", null, IngestIssueKind.LineTooLong, 1)], now);
        store.RecordIssues([new IngestIssue("c.jsonl", "2.1.0", IngestIssueKind.UnparsedLine, 50)], now.AddDays(-30));

        var sources = store.GetTaskActivity(Prices, "price list file is invalid").Sources;

        Assert.Equal(Prices.Version, sources.PriceListVersion);
        Assert.Equal(Prices.ValidFrom, sources.PriceListValidFrom);
        Assert.Equal("price list file is invalid", sources.PriceListError);
        Assert.Null(sources.LastScan);
        Assert.Equal(2, sources.RecentIssues.Count);
        var unparsed = Assert.Single(sources.RecentIssues, i => i.Kind == IngestIssueKind.UnparsedLine);
        Assert.Equal("2.1.0", unparsed.ClientVersion);
        Assert.Equal(5, unparsed.Count);
        var tooLong = Assert.Single(sources.RecentIssues, i => i.Kind == IngestIssueKind.LineTooLong);
        Assert.Null(tooLong.ClientVersion);
        Assert.Equal(2, tooLong.Count);
    }

    [Fact]
    public void RecordIssues_EveryIssueKind_RoundTripsThroughTheReport()
    {
        var store = NewStore();
        var now = _clock.GetUtcNow();
        var kinds = Enum.GetValues<IngestIssueKind>();
        store.RecordIssues(kinds.Select(kind => new IngestIssue("transcript", null, kind, 1)).ToList(), now);

        var reported = store.GetTaskActivity(Prices, null).Sources.RecentIssues.Select(i => i.Kind).ToHashSet();

        Assert.Contains(IngestIssueKind.SkippedFile, reported);
        Assert.Equal(kinds.ToHashSet(), reported);
    }

    [Fact]
    public void EmptyStore_ReportsEmpty()
    {
        var report = NewStore().GetTaskActivity(Prices, null);

        Assert.Empty(report.Tasks);
        Assert.Empty(report.ByAgentType);
        Assert.Equal(new TokenTotals(null, null, null, null), report.Tokens);
        Assert.Null(report.Cost.EstimatedUsd);
        Assert.Equal(0, report.Cost.CallsWithoutPrice);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
