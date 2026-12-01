using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD1: runs, nodes, slots, stable ids and the live-run unique index, on a real SQLite file with production defaults.</summary>
public sealed class CoordinatorStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coord-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly CoordinatorStore _store;

    public CoordinatorStoreTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new CoordinatorStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static CoordinatorNodeInput In(string id) => new(id, NodeKinds.Research, [], id, NodeRisks.Medium);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal chosen by the calling test; no external input reaches it.")]
    private long Count(string table)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = table == "coord_run" ? "SELECT COUNT(*) FROM coord_run" : "SELECT COUNT(*) FROM coord_node";
        return (long)command.ExecuteScalar()!;
    }

    [Fact]
    public void CreateRun_persists_run_and_nodes_in_plan_order_with_node_ids_mapped_from_activity_ids()
    {
        var run = _store.CreateRun("g-1", "internal", [new("a1", NodeKinds.Research, [], "a1", NodeRisks.Medium), new("a2", NodeKinds.Writing, ["a1"], "a2", NodeRisks.Medium)], Now)!;
        Assert.Equal(RunStates.Proposed, run.State);
        Assert.Equal(1, run.PlanVersion);
        Assert.Equal(0, run.SpentCents);
        Assert.Equal(0, run.ReservedCents);
        Assert.True(CoordinatorIds.IsRunId(run.Id), run.Id);
        var nodes = _store.Nodes(run.Id);
        Assert.Equal(["a1", "a2"], nodes.Select(n => n.ActivityId));
        Assert.Equal([CoordinatorIds.NodeId(run.Id, "a1")], nodes[1].DependsOn);
        Assert.All(nodes, n =>
        {
            Assert.Equal(NodeStates.Proposed, n.State);
            Assert.True(CoordinatorIds.IsNodeId(n.Id), n.Id);
            Assert.Equal(run.Id, n.RunId);
        });
        Assert.Equal(run, _store.GetRun(run.Id));
        Assert.Equal(nodes[1].DependsOn, _store.GetNode(nodes[1].Id)!.DependsOn);
        Assert.Equal(nodes[0].Id, _store.GetNode(nodes[0].Id)!.Id);
    }

    [Fact]
    public void NodeId_is_stable_for_the_same_run_and_activity() =>
        Assert.Equal(CoordinatorIds.NodeId("r-0123456789abcdef", "a1"), CoordinatorIds.NodeId("r-0123456789abcdef", "a1"));

    [Fact]
    public void NodeId_matches_the_known_answer() =>
        Assert.Equal("n-eb7cf41653954288", CoordinatorIds.NodeId("r-0123456789abcdef", "a1"));

    [Fact]
    public void NodeId_differs_per_run_and_per_activity_and_matches_the_node_pattern()
    {
        var id = CoordinatorIds.NodeId("r-0123456789abcdef", "a1");
        Assert.True(CoordinatorIds.IsNodeId(id), id);
        Assert.NotEqual(id, CoordinatorIds.NodeId("r-0123456789abcdef", "a2"));
        Assert.NotEqual(id, CoordinatorIds.NodeId("r-fedcba9876543210", "a1"));
    }

    [Fact]
    public void NewRunId_matches_the_run_pattern_and_is_random()
    {
        var first = CoordinatorIds.NewRunId();
        Assert.True(CoordinatorIds.IsRunId(first), first);
        Assert.NotEqual(first, CoordinatorIds.NewRunId());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("r-0123")]
    [InlineData("r-0123456789ABCDEF")]
    [InlineData("r-0123456789abcdef\0")]
    [InlineData("r-0123456789abcdef\n")]
    [InlineData("n-0123456789abcdef")]
    public void IsRunId_rejects_malformed(string? id) => Assert.False(CoordinatorIds.IsRunId(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("n-0123")]
    [InlineData("n-0123456789ABCDEF")]
    [InlineData("n-0123456789abcdef\0")]
    [InlineData("n-0123456789abcdef\n")]
    [InlineData("r-0123456789abcdef")]
    public void IsNodeId_rejects_malformed(string? id) => Assert.False(CoordinatorIds.IsNodeId(id));

    [Fact]
    public void Lookups_of_missing_or_malformed_ids_return_null_or_false()
    {
        Assert.Null(_store.GetRun("r-0123456789abcdef"));
        Assert.Null(_store.GetRun("not an id' OR 1=1 --"));
        Assert.Null(_store.GetNode("n-0123456789abcdef"));
        Assert.False(_store.TrySetRunState("r-0123456789abcdef", RunStates.Proposed, RunStates.Active));
        Assert.False(_store.TrySetNodeState("n-0123456789abcdef", NodeStates.Proposed, NodeStates.Ready));
        Assert.Empty(_store.Nodes("r-0123456789abcdef"));
        var run = _store.CreateRun("g-1", "internal", [In("a1")], Now)!;
        Assert.False(_store.TrySetRunState(run.Id, RunStates.Proposed, "bogus"));
        Assert.False(_store.TrySetNodeState(_store.Nodes(run.Id)[0].Id, NodeStates.Proposed, "bogus"));
        Assert.False(_store.TryClaimSlot("not-a-node", "exec", Now.AddMinutes(1), Now));
        Assert.False(_store.TryClaimSlot(_store.Nodes(run.Id)[0].Id, "", Now.AddMinutes(1), Now));
    }

    [Fact]
    public void State_vocabularies_list_every_state_and_terminal_states_match_the_spec()
    {
        Assert.Equal(7, RunStates.All.Count);
        Assert.Equal(17, NodeStates.All.Count);
        Assert.Equal(new[] { RunStates.Completed, RunStates.Cancelled, RunStates.Failed }.Order(), RunStates.All.Where(RunStates.IsTerminal).Order());
        Assert.Equal(new[] { NodeStates.Closed, NodeStates.Rejected, NodeStates.Failed, NodeStates.Cancelled }.Order(), NodeStates.All.Where(NodeStates.IsTerminal).Order());
        Assert.False(RunStates.IsTerminal("bogus"));
        Assert.False(NodeStates.IsTerminal(null!));
        Assert.Equal(["research", "writing", "code", "verify", "fix", "integrate"], NodeKinds.All);
        Assert.Equal(["low", "medium", "high", "security"], NodeRisks.All);
    }

    [Fact]
    public void TrySetRunState_is_compare_and_set()
    {
        var run = _store.CreateRun("g-1", "internal", [In("a1")], Now)!;
        Assert.True(_store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.False(_store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.Active));
        Assert.Equal(RunStates.AwaitingPlan, _store.GetRun(run.Id)!.State);
    }

    [Fact]
    public void TrySetNodeState_records_idem_key_and_increments_attempt_only_when_asked()
    {
        var node = _store.Nodes(_store.CreateRun("g-1", "internal", [In("a1")], Now)!.Id)[0];
        Assert.Equal(0, node.Attempt);
        Assert.Null(node.IdemKey);

        Assert.True(_store.TrySetNodeState(node.Id, NodeStates.Proposed, NodeStates.Ready));
        var plain = _store.GetNode(node.Id)!;
        Assert.Equal(NodeStates.Ready, plain.State);
        Assert.Equal(0, plain.Attempt);
        Assert.Null(plain.IdemKey);

        Assert.True(_store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, "idem-1", incrementAttempt: true));
        var started = _store.GetNode(node.Id)!;
        Assert.Equal(NodeStates.Running, started.State);
        Assert.Equal(1, started.Attempt);
        Assert.Equal("idem-1", started.IdemKey);

        Assert.False(_store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, "idem-2", incrementAttempt: true));
        Assert.Equal(1, _store.GetNode(node.Id)!.Attempt);
        Assert.Equal("idem-1", _store.GetNode(node.Id)!.IdemKey);
    }

    [Fact]
    public void A_second_slot_claim_on_a_live_lease_fails_and_succeeds_after_expiry_or_release()
    {
        var node = _store.Nodes(_store.CreateRun("g-1", "internal", [In("a1")], Now)!.Id)[0];
        Assert.True(_store.TryClaimSlot(node.Id, "exec-a", Now.AddMinutes(5), Now));
        Assert.False(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(5), Now));
        Assert.True(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(11), Now.AddMinutes(6)));
        Assert.False(_store.TryClaimSlot(node.Id, "exec-c", Now.AddMinutes(20), Now.AddMinutes(7)));
        _store.ReleaseSlot(node.Id);
        Assert.True(_store.TryClaimSlot(node.Id, "exec-c", Now.AddMinutes(20), Now.AddMinutes(7)));
    }

    [Fact]
    public void Slot_expiry_is_compared_in_utc_when_expiry_and_now_use_different_offsets()
    {
        var plusOne = TimeSpan.FromHours(1);
        var plusTwo = TimeSpan.FromHours(2);
        var node = _store.Nodes(_store.CreateRun("g-1", "internal", [In("a1")], Now)!.Id)[0];

        // Lease ends 09:35Z (stored in UTC); now is 09:30Z sent as +01:00 (10:30+01:00): the lease is live.
        Assert.True(_store.TryClaimSlot(node.Id, "exec-a", Now.AddMinutes(35), Now));
        Assert.False(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(60), Now.AddMinutes(30).ToOffset(plusOne)));
        // Same instant is expired once now passes 09:35Z, still sent as +01:00.
        Assert.True(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(60), Now.AddMinutes(36).ToOffset(plusOne)));
        _store.ReleaseSlot(node.Id);

        // Reverse: lease ends 09:35Z sent as +02:00 (11:35+02:00); now in UTC.
        Assert.True(_store.TryClaimSlot(node.Id, "exec-a", Now.AddMinutes(35).ToOffset(plusTwo), Now));
        Assert.False(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(60), Now.AddMinutes(30)));
        // 09:40Z is after the lease: the claim must succeed although "11:35" sorts after "09:40" as text.
        Assert.True(_store.TryClaimSlot(node.Id, "exec-b", Now.AddMinutes(60), Now.AddMinutes(40)));
    }

    [Fact]
    public void Schema_creates_all_spec_columns_of_coord_node()
    {
        var columns = Columns("coord_node");
        foreach (var expected in new[] { "brief_sha256", "author_executor", "author_family", "limits_json", "idem_key", "lease_until", "heartbeat_at", "depends_on_json", "fix_round" })
        {
            Assert.Contains(expected, columns);
        }

        Assert.DoesNotContain(Columns("coord_run"), c => c.Contains("cap", StringComparison.Ordinal));
        Assert.Contains("expires_at", Columns("coord_slot"));
    }

    [Fact]
    public void CreateRun_for_a_goal_with_a_live_run_returns_null_and_writes_nothing()
    {
        Assert.NotNull(_store.CreateRun("g-1", "internal", [In("a1")], Now));
        Assert.Null(_store.CreateRun("g-1", "internal", [In("a1")], Now));
        Assert.Single(_store.ListRuns(null, 10));
        Assert.Equal(1, Count("coord_node"));
    }

    [Fact]
    public void A_terminal_run_frees_the_goal_for_a_new_run()
    {
        var run = _store.CreateRun("g-1", "internal", [In("a1")], Now)!;
        Assert.True(_store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.Cancelled));
        Assert.NotNull(_store.CreateRun("g-1", "internal", [In("a1")], Now));
    }

    [Fact]
    public void The_live_index_literal_list_equals_the_terminal_run_states()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type='index' AND name='coord_run_live_goal'";
        var sql = (string)command.ExecuteScalar()!;
        foreach (var state in RunStates.All)
        {
            Assert.Equal(RunStates.IsTerminal(state), sql.Contains($"'{state}'", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Parallel_CreateRun_for_one_goal_creates_exactly_one_run()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => (i % 2 == 0 ? _store : new CoordinatorStore(_paths)).CreateRun("g-1", "internal", [In("a1")], Now))));
        Assert.Single(results, r => r is not null);
        Assert.Single(_store.ListRuns(null, 10));
        Assert.Equal(1, Count("coord_node"));
    }

    [Fact]
    public void CreateRun_rolls_back_the_run_when_a_node_is_invalid()
    {
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [In("a1"), In("a1")], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [new("a2", NodeKinds.Writing, ["missing"], "a2", NodeRisks.Medium)], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [new("a2", NodeKinds.Writing, ["a2"], "a2", NodeRisks.Medium)], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [new("a2", "bogus", [], "a2", NodeRisks.Medium)], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [new("a2", NodeKinds.Code, [], "a2", "bogus")], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "secret", [In("a1")], Now));
        Assert.Throws<ArgumentException>(() => _store.CreateRun("g-1", "internal", [In("")], Now));
        Assert.Empty(_store.ListRuns(null, 10));
        Assert.Equal(0, Count("coord_node"));
        Assert.NotNull(_store.CreateRun("g-1", "internal", [In("a1")], Now));
    }

    [Fact]
    public void ListRuns_filters_by_state_and_caps_the_limit()
    {
        var one = _store.CreateRun("g-1", "internal", [In("a1")], Now)!;
        var two = _store.CreateRun("g-2", "public", [In("a1")], Now.AddMinutes(1))!;
        Assert.True(_store.TrySetRunState(two.Id, RunStates.Proposed, RunStates.Active));
        Assert.Equal([two.Id], _store.ListRuns(RunStates.Active, 10).Select(r => r.Id));
        Assert.Equal(new[] { one.Id, two.Id }.Order(), _store.ListRuns(null, 10).Select(r => r.Id).Order());
        Assert.Equal([two.Id, one.Id], _store.ListRuns(null, 10).Select(r => r.Id)); // newest first
        Assert.Single(_store.ListRuns(null, 1));
        Assert.Empty(_store.ListRuns(null, 0));
    }

    [Fact]
    public void Round_trips_non_ascii_and_a_hostile_goal_id_as_data_not_sql()
    {
        var goalId = "g-'; DROP TABLE coord_run; -- àèì ✓";
        var run = _store.CreateRun(goalId, "internal", [new("a-é", NodeKinds.Code, [], "src/ù ✓", NodeRisks.High)], Now)!;
        Assert.Equal(goalId, _store.GetRun(run.Id)!.GoalId);
        var node = _store.Nodes(run.Id)[0];
        Assert.Equal("a-é", node.ActivityId);
        Assert.Equal("src/ù ✓", node.Area);
        Assert.Equal(1, Count("coord_run"));
    }

    private List<string> Columns(string table)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table)";
        command.Parameters.AddWithValue("$table", table);
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
