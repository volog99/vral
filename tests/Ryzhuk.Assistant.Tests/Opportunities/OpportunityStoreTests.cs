using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

public sealed class OpportunityStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-opps-store-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly OpportunityStore _store;

    public OpportunityStoreTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new OpportunityStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static Opportunity Row(string id, double score = 40, string status = "candidate") => new(
        id, "service", "Telegram bot per negozi", ["https://a.example/x", "https://b.example/y"],
        50, 900, 0.5, 20, 30, 0, 1, status, score, T0, T0, null);

    private SqliteConnection Raw()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Test helper: callers pass literal SQL.")]
    private void Exec(string sql)
    {
        using var connection = Raw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Insert_is_atomic()
    {
        // Fault between the two writes: the history insert fails after the row insert succeeded.
        Exec("CREATE TRIGGER fault_history BEFORE INSERT ON opportunity_history BEGIN SELECT RAISE(ABORT, 'injected fault'); END;");
        Assert.Throws<SqliteException>(() => _store.Insert(Row("opp-000000000001"), "owner"));
        Assert.Null(_store.Get("opp-000000000001"));
        Assert.Empty(_store.History("opp-000000000001"));
        Exec("DROP TRIGGER fault_history");

        // A fault after both writes (the audit hook) also leaves nothing.
        Assert.Throws<InvalidOperationException>(() => _store.Insert(Row("opp-000000000002"), "owner", _ => throw new InvalidOperationException("audit down")));
        Assert.Null(_store.Get("opp-000000000002"));
        Assert.Empty(_store.History("opp-000000000002"));

        // And the happy path writes both from one call.
        _store.Insert(Row("opp-000000000003"), "owner");
        Assert.NotNull(_store.Get("opp-000000000003"));
        var created = Assert.Single(_store.History("opp-000000000003"));
        Assert.Equal("created", created.Event);
        Assert.Equal(40, created.Score);
        Assert.Equal("owner", created.Actor);
    }

    [Fact]
    public void Insert_with_a_lost_or_already_linked_claim_writes_nothing()
    {
        Assert.True(_store.TryClaimScoutRun("run-1", "stamp-a"));

        // Wrong stamp (the claim was taken over): rolled back, the claim stays unlinked.
        Assert.False(_store.Insert(Row("opp-000000000001"), "scout", scoutRunId: "run-1", scoutClaimAt: "stamp-b"));
        Assert.Null(_store.Get("opp-000000000001"));
        Assert.Empty(_store.History("opp-000000000001"));
        Assert.Null(_store.GetScoutRun("run-1")?.OpportunityId);

        // Unknown run: nothing to link, nothing written.
        Assert.False(_store.Insert(Row("opp-000000000002"), "scout", scoutRunId: "run-none", scoutClaimAt: "stamp-a"));
        Assert.Null(_store.Get("opp-000000000002"));

        // The holder links once; a second insert for the same claim is refused.
        Assert.True(_store.Insert(Row("opp-000000000003"), "scout", scoutRunId: "run-1", scoutClaimAt: "stamp-a"));
        Assert.False(_store.Insert(Row("opp-000000000004"), "scout", scoutRunId: "run-1", scoutClaimAt: "stamp-a"));
        Assert.Null(_store.Get("opp-000000000004"));
        Assert.Equal("opp-000000000003", _store.GetScoutRun("run-1")?.OpportunityId);
    }

    [Fact]
    public void Insert_duplicate_id_fails_and_keeps_the_first()
    {
        _store.Insert(Row("opp-000000000001", score: 10), "owner");
        Assert.Throws<SqliteException>(() => _store.Insert(Row("opp-000000000001", score: 99), "owner"));
        Assert.Equal(10, _store.Get("opp-000000000001")!.Score);
        Assert.Single(_store.History("opp-000000000001"));
    }

    [Fact]
    public void History_is_append_only()
    {
        _store.Insert(Row("opp-000000000001", score: 40), "owner");
        var before = _store.History("opp-000000000001").Single();

        _store.Mutate("opp-000000000001", "rescored", "owner", current => current with { Score = 55.5, CostEur = 1, UpdatedAt = T0.AddHours(1) });

        var history = _store.History("opp-000000000001");
        Assert.Equal(["created", "rescored"], history.Select(h => h.Event));
        Assert.Equal(before, history[0]);
        Assert.Equal(55.5, history[1].Score);
        Assert.Equal(55.5, _store.Get("opp-000000000001")!.Score);

        var update = Assert.Throws<SqliteException>(() => Exec("UPDATE opportunity_history SET score = 0"));
        Assert.Contains("append-only", update.Message, StringComparison.Ordinal);
        var delete = Assert.Throws<SqliteException>(() => Exec("DELETE FROM opportunity_history"));
        Assert.Contains("append-only", delete.Message, StringComparison.Ordinal);
        Assert.Equal(2, _store.History("opp-000000000001").Count);
    }

    [Fact]
    public void Mutate_unknown_id_returns_null_and_a_throwing_change_rolls_back()
    {
        Assert.Null(_store.Mutate("opp-ffffffffffff", "rescored", "owner", c => c));
        _store.Insert(Row("opp-000000000001"), "owner");
        Assert.Throws<InvalidOperationException>(() => _store.Mutate("opp-000000000001", "status_changed", "owner", c => c with { Status = "shortlisted" }, _ => throw new InvalidOperationException("audit down")));
        Assert.Equal("candidate", _store.Get("opp-000000000001")!.Status);
        Assert.Single(_store.History("opp-000000000001"));
    }

    [Fact]
    public async Task Concurrent_status_changes()
    {
        _store.Insert(Row("opp-000000000001"), "owner");
        using var barrier = new Barrier(4);
        var tasks = Enumerable.Range(0, 4).Select(i => Task.Run(() =>
        {
            barrier.SignalAndWait();
            return _store.Mutate("opp-000000000001", "status_changed", "owner", c => c with { Status = i % 2 == 0 ? "shortlisted" : "candidate" });
        })).ToArray();

        Assert.All(await Task.WhenAll(tasks), result => Assert.NotNull(result));
        Assert.Equal(4, _store.History("opp-000000000001").Count(h => h.Event == "status_changed"));
    }

    [Fact]
    public void List_orders_by_score_desc_then_id_and_filters_by_status()
    {
        _store.Insert(Row("opp-bbbbbbbbbbbb", score: 50), "owner");
        _store.Insert(Row("opp-aaaaaaaaaaaa", score: 50), "owner");
        _store.Insert(Row("opp-cccccccccccc", score: 70), "owner");
        _store.Insert(Row("opp-dddddddddddd", score: 90, status: "rejected") with { RejectedReason = "no" }, "owner");

        Assert.Equal(["opp-cccccccccccc", "opp-aaaaaaaaaaaa", "opp-bbbbbbbbbbbb"], _store.List(null, 100).Select(o => o.Id));
        Assert.Equal(["opp-dddddddddddd"], _store.List("rejected", 100).Select(o => o.Id));
        Assert.Equal(["opp-cccccccccccc", "opp-aaaaaaaaaaaa"], _store.List(null, 2).Select(o => o.Id));
        Assert.Empty(_store.List("shortlisted", 100));
        Assert.Equal("no", _store.Get("opp-dddddddddddd")!.RejectedReason);
    }

    [Fact]
    public void Text_round_trips_non_ascii_crlf_and_long_values()
    {
        var title = "\uFEFFCaffè ☕ 東京 🚀\r\nriga2 " + new string('x', 200);
        var link = "https://b\u00fccher.example/" + new string('p', 400);
        _store.Insert(Row("opp-000000000001") with { Title = title, Evidence = [link, "https://c.example/"] }, "owner");
        var read = _store.Get("opp-000000000001")!;
        Assert.Equal(title, read.Title);
        Assert.Equal([link, "https://c.example/"], read.Evidence);
        Assert.Equal(T0, read.CreatedAt);
    }
}
