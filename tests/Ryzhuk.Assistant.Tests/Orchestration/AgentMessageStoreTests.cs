using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046a: the append-only registry of agent messages (table <c>agent_messages</c>).</summary>
public sealed class AgentMessageStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-agentmsg-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AgentMessageStore _store;

    public AgentMessageStoreTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new AgentMessageStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static AgentMessage Message(
        string kind = AgentMessageKinds.Request, string sender = "assistant", string recipient = "claude-code", string? project = "gol-aaaaaaaaaaaa",
        string? activity = "act-aaaaaaaaaaaa", string correlation = "corr-1", DateTimeOffset? at = null, string summary = "riassumi", string? certainty = null) =>
        new(AgentMessageStore.NewId(), at ?? Now, sender, recipient, kind, project, activity, correlation, "run-000000000001", certainty, summary, "obiettivo 8 car.");

    [Fact]
    public void An_appended_message_round_trips_with_non_ascii_crlf_and_the_production_default_limit()
    {
        var message = Message(summary: "perché è già così\r\nsecondo rigo 日本語");
        _store.Append(message);

        var read = Assert.Single(_store.Query(new AgentMessageFilter()));

        Assert.Equal(message.Id, read.Id);
        Assert.StartsWith("amsg-", read.Id, StringComparison.Ordinal);
        Assert.Equal(21, read.Id.Length);
        Assert.Equal(Now, read.CreatedAt);
        Assert.Equal("assistant", read.Sender);
        Assert.Equal("claude-code", read.Recipient);
        Assert.Equal("gol-aaaaaaaaaaaa", read.ProjectId);
        Assert.Equal("act-aaaaaaaaaaaa", read.ActivityId);
        Assert.Contains("perché è già così", read.Summary, StringComparison.Ordinal);
        Assert.Contains("日本語", read.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', read.Summary);
        Assert.DoesNotContain('\n', read.Summary);
    }

    [Fact]
    public void An_update_is_rejected_by_the_trigger_and_the_row_is_unchanged()
    {
        var message = Message();
        _store.Append(message);
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE agent_messages SET summary = 'manomesso' WHERE id = $id";
        update.Parameters.AddWithValue("$id", message.Id);

        var ex = Assert.Throws<SqliteException>(() => update.ExecuteNonQuery());

        Assert.Contains("append-only", ex.Message, StringComparison.Ordinal);
        Assert.Equal(message.Summary, Assert.Single(_store.Query(new AgentMessageFilter())).Summary);
    }

    [Fact]
    public void DeleteBefore_removes_only_rows_older_than_the_cutoff()
    {
        _store.Append(Message(at: Now.AddDays(-100), correlation: "old"));
        _store.Append(Message(at: Now.AddDays(-91), correlation: "older"));
        _store.Append(Message(at: Now.AddDays(-10), correlation: "recent"));
        _store.Append(Message(at: Now.AddDays(-90), correlation: "boundary"));

        Assert.Equal(3, _store.CountBefore(Now.AddDays(-90).AddTicks(1)));
        var deleted = _store.DeleteBefore(Now.AddDays(-90));

        Assert.Equal(2, deleted);
        Assert.Equal(["recent", "boundary"], _store.Query(new AgentMessageFilter()).Select(m => m.CorrelationId));
    }

    [Fact]
    public void Query_filters_by_project_activity_agent_and_correlation_newest_first()
    {
        _store.Append(Message(correlation: "c1", at: Now.AddMinutes(-3)));
        _store.Append(Message(sender: "claude-code", recipient: "assistant", kind: AgentMessageKinds.Result, correlation: "c1", at: Now.AddMinutes(-2)));
        _store.Append(Message(recipient: "anthropic-api", project: "gol-bbbbbbbbbbbb", activity: "act-bbbbbbbbbbbb", correlation: "c2", at: Now.AddMinutes(-1)));
        _store.Append(Message(recipient: "openai-api", project: null, activity: null, correlation: "c3", at: Now));

        Assert.Equal(["c3", "c2", "c1", "c1"], _store.Query(new AgentMessageFilter()).Select(m => m.CorrelationId));
        Assert.Equal(["c2"], _store.Query(new AgentMessageFilter(ProjectId: "gol-bbbbbbbbbbbb")).Select(m => m.CorrelationId));
        Assert.Equal(["c2"], _store.Query(new AgentMessageFilter(ActivityId: "act-bbbbbbbbbbbb")).Select(m => m.CorrelationId));
        Assert.Equal(["c1", "c1"], _store.Query(new AgentMessageFilter(CorrelationId: "c1")).Select(m => m.CorrelationId));
        Assert.Equal(["c1", "c1"], _store.Query(new AgentMessageFilter(Agent: "claude-code")).Select(m => m.CorrelationId));
        Assert.Equal(["c1"], _store.Query(new AgentMessageFilter(Agent: "claude-code", CorrelationId: "c1", Limit: 1)).Select(m => m.CorrelationId));
        Assert.Empty(_store.Query(new AgentMessageFilter(ProjectId: "gol-x'; DROP TABLE agent_messages;--")));
        Assert.Equal(4, _store.Query(new AgentMessageFilter()).Count);
    }

    [Fact]
    public void Query_limit_defaults_to_50_and_is_capped_at_200()
    {
        for (var i = 0; i < 210; i++)
        {
            _store.Append(Message(at: Now.AddSeconds(i), correlation: "c" + i));
        }

        Assert.Equal(50, _store.Query(new AgentMessageFilter()).Count);
        Assert.Equal(200, _store.Query(new AgentMessageFilter(Limit: 200)).Count);
        Assert.Equal(200, _store.Query(new AgentMessageFilter(Limit: 100_000)).Count);
        Assert.Single(_store.Query(new AgentMessageFilter(Limit: 0)));
        Assert.Equal("c209", _store.Query(new AgentMessageFilter(Limit: 1))[0].CorrelationId);
    }

    [Fact]
    public void Oversize_and_control_character_values_are_clipped_not_stored_raw()
    {
        _store.Append(Message(summary: new string('x', 5000) + "\0tail"));
        _store.Append(Message(correlation: "c\0" + new string('y', 500)));

        var rows = _store.Query(new AgentMessageFilter());

        Assert.All(rows, r => Assert.DoesNotContain('\0', r.Summary + r.CorrelationId));
        Assert.Equal(AgentMessageStore.MaxSummaryChars, rows.Max(r => r.Summary.Length));
        Assert.True(rows.All(r => r.CorrelationId.Length <= AgentMessageStore.MaxIdChars));
    }

    [Fact]
    public void Two_writers_appending_at_once_lose_nothing()
    {
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => _store.Append(Message(correlation: "w" + i)));

        Assert.Equal(16, _store.Query(new AgentMessageFilter(Limit: 200)).Select(m => m.CorrelationId).Distinct().Count());
    }

    [Fact]
    public void A_request_can_be_found_again_by_run_id()
    {
        _store.Append(Message(correlation: "c1"));

        Assert.Equal("gol-aaaaaaaaaaaa", _store.FindRequest("run-000000000001")!.ProjectId);
        Assert.Null(_store.FindRequest("run-unknown"));
    }
}
