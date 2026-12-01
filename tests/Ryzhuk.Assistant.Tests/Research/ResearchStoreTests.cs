using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class ResearchStoreTests : IDisposable
{
    private const string Now = "2026-10-16T10:00:00.000Z";
    private const string Later = "2026-10-16T10:05:00.000Z";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-store-" + Guid.NewGuid().ToString("N"));
    private readonly ResearchStore _store;

    public ResearchStoreTests()
    {
        _store = new ResearchStore(new AssistantDataPaths(_root));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                TestDirectories.DeleteRecursive(_root);
        }
        catch (IOException)
        {
            // Best effort: a lingering handle on a temp folder must not fail the test.
        }
    }

    private static ResearchRun NewRun(string id, string status = ResearchStatus.Queued, string phase = ResearchPhase.Plan) => new()
    {
        Id = id,
        Kind = "research",
        Question = "Che cos'e' SQLite?",
        Status = status,
        Phase = phase,
        Provider = "owner_urls",
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static ResearchSource NewSource(string runId, int ordinal) => new()
    {
        Id = "src_" + ordinal,
        RunId = runId,
        Ordinal = ordinal,
        Url = $"https://example.test/{ordinal}?a=b",
        Domain = "example.test",
        Status = ResearchSourceStatus.Pending,
    };

    private static ResearchOpportunity NewOpportunity(string runId, string completedAt, int read = 1, int failed = 0) =>
        new(runId, completedAt, read, failed, ["example.test"]);

    private void CreateWithOpportunity(string runId, string completedAt, int read = 1, int failed = 0)
    {
        _store.Create(NewRun(runId, ResearchStatus.Completed, ResearchPhase.Done));
        _store.RecordOpportunity(NewOpportunity(runId, completedAt, read, failed));
    }

    private (IReadOnlyList<ResearchOpportunity> Items, int Total) Window(string since, string until, int limit = 10) =>
        _store.ListOpportunities(DateTimeOffset.Parse(since, System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.Parse(until, System.Globalization.CultureInfo.InvariantCulture), limit);

    [Fact]
    public void OpportunityRoundTripsAndRecordingTwiceChangesNothing()
    {
        _store.Create(NewRun("res_1", ResearchStatus.Completed, ResearchPhase.Done));
        var first = new ResearchOpportunity("res_1", Now, 2, 1, ["example.com", "sub.test.org"]);

        _store.RecordOpportunity(first);
        _store.RecordOpportunity(first with { SourcesRead = 9, Domains = ["other.test"] });

        var (items, total) = Window("2026-10-16T09:00:00Z", "2026-10-16T11:00:00Z");
        Assert.Equal(1, total);
        Assert.Equal(first, Assert.Single(items), new OpportunityComparer());
    }

    [Fact]
    public void OpportunityWindowExcludesSinceIncludesUntilAndListsNewestFirst()
    {
        CreateWithOpportunity("res_a", "2026-10-16T10:00:00.000Z");
        CreateWithOpportunity("res_b", "2026-10-16T10:30:00.000Z");
        CreateWithOpportunity("res_c", "2026-10-16T11:00:00.000Z");
        CreateWithOpportunity("res_d", "2026-10-16T11:00:00.001Z");

        var (items, total) = Window("2026-10-16T10:00:00Z", "2026-10-16T11:00:00Z");

        Assert.Equal(["res_c", "res_b"], items.Select(o => o.RunId));
        Assert.Equal(2, total);
    }

    [Fact]
    public void OpportunityLimitCapsTheItemsButNotTheTotal()
    {
        for (var i = 0; i < 4; i++)
            CreateWithOpportunity("res_" + i, $"2026-10-16T10:0{i}:00.000Z");

        var (items, total) = Window("2026-10-16T09:00:00Z", "2026-10-16T12:00:00Z", limit: 3);

        Assert.Equal(["res_3", "res_2", "res_1"], items.Select(o => o.RunId));
        Assert.Equal(4, total);
    }

    [Fact]
    public void OpportunityFollowsItsRunWhenTheRunIsDeleted()
    {
        CreateWithOpportunity("res_a", Now);
        using (var connection = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, ResearchStore.DatabaseFileName) }.ToString()))
        using (var delete = connection.CreateCommand())
        {
            delete.CommandText = "DELETE FROM research_runs WHERE id = 'res_a';";
            delete.ExecuteNonQuery();
        }

        Assert.Equal(0, Window("2026-10-16T09:00:00Z", "2026-10-16T11:00:00Z").Total);
    }

    [Fact]
    public void OpportunityTableIsAddedToAnExistingDatabase()
    {
        var path = Path.Combine(_root + "-upgrade", ResearchStore.DatabaseFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var connection = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path }.ToString()))
            using (var legacy = connection.CreateCommand())
            {
                // The 045b schema: no research_opportunities table.
                legacy.CommandText = "CREATE TABLE research_runs (id TEXT PRIMARY KEY, kind TEXT NOT NULL, question TEXT NOT NULL, status TEXT NOT NULL, phase TEXT NOT NULL, provider TEXT NOT NULL, error TEXT, report_json TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, completed_at TEXT); INSERT INTO research_runs (id, kind, question, status, phase, provider, created_at, updated_at) VALUES ('res_old', 'research', 'q', 'completed', 'done', 'owner_urls', '2026-10-16T10:00:00.000Z', '2026-10-16T10:00:00.000Z');";
                legacy.ExecuteNonQuery();
            }

            var upgraded = new ResearchStore(new AssistantDataPaths(_root + "-upgrade"));
            upgraded.RecordOpportunity(NewOpportunity("res_old", Now));

            Assert.Equal("res_old", Assert.Single(upgraded.ListOpportunities(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue, 5).Items).RunId);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_root + "-upgrade", recursive: true);
        }
    }

    /// <summary>Records compare their domain list by reference; the content is what matters here.</summary>
    private sealed class OpportunityComparer : IEqualityComparer<ResearchOpportunity>
    {
        public bool Equals(ResearchOpportunity? x, ResearchOpportunity? y) =>
            x is not null && y is not null && (x.RunId, x.CompletedAt, x.SourcesRead, x.SourcesFailed) == (y.RunId, y.CompletedAt, y.SourcesRead, y.SourcesFailed) && x.Domains.SequenceEqual(y.Domains);

        public int GetHashCode(ResearchOpportunity obj) => obj.RunId.GetHashCode(StringComparison.Ordinal);
    }

    [Fact]
    public void RunRoundTripsEveryField()
    {
        var run = NewRun("res_1") with { Error = "boom", CompletedAt = Later };
        _store.Create(run);

        Assert.Equal(run, _store.Get("res_1"));
        Assert.Null(_store.Get("res_missing"));
        Assert.True(File.Exists(Path.Combine(_root, "research.db")));
    }

    [Fact]
    public void SourcesRoundTripInOrdinalOrder()
    {
        _store.Create(NewRun("res_1"));
        var second = NewSource("res_1", 1);
        var first = NewSource("res_1", 0);
        _store.AddSource(second);
        _store.AddSource(first);

        var updated = first with
        {
            FinalUrl = "https://example.test/0",
            ContentType = "text/html",
            Bytes = 1234,
            Sha256 = new string('a', 64),
            Status = ResearchSourceStatus.Extracted,
            RejectReason = null,
            Title = "Titolo",
            Excerpt = "Estratto",
            TextChars = 8,
            Truncated = true,
        };
        _store.UpdateSource(updated);

        var listed = _store.ListSources("res_1");
        // AUDITFIX2: the query string of the added address is never stored.
        Assert.Equal([updated with { Url = "https://example.test/0" }, second with { Url = "https://example.test/1" }], listed);
        Assert.Empty(_store.ListSources("res_other"));
    }

    [Fact]
    public void UpdateStateMovesRunAndTerminalStateIsFinal()
    {
        _store.Create(NewRun("res_1"));

        Assert.True(_store.UpdateState("res_1", ResearchStatus.Running, ResearchPhase.Fetch, null, Later));
        var running = _store.Get("res_1");
        Assert.Equal((ResearchStatus.Running, ResearchPhase.Fetch, Later, null), (running?.Status, running?.Phase, running?.UpdatedAt, running?.CompletedAt));

        Assert.True(_store.UpdateState("res_1", ResearchStatus.Cancelled, ResearchPhase.Fetch, null, Later));
        Assert.Equal(Later, _store.Get("res_1")?.CompletedAt);

        Assert.False(_store.UpdateState("res_1", ResearchStatus.Completed, ResearchPhase.Done, null, "2026-10-16T11:00:00.000Z"));
        Assert.Equal(ResearchStatus.Cancelled, _store.Get("res_1")?.Status);
        Assert.False(_store.UpdateState("res_missing", ResearchStatus.Running, ResearchPhase.Fetch, null, Later));
    }

    [Fact]
    public void ReportJsonRoundTrips()
    {
        _store.Create(NewRun("res_1"));
        Assert.Null(_store.GetReportJson("res_1"));

        _store.SetReport("res_1", "{\"schema\":\"rz.data.research_report\"}");

        Assert.Equal("{\"schema\":\"rz.data.research_report\"}", _store.GetReportJson("res_1"));
    }

    [Fact]
    public void MarkInterruptedOnStartupFailsEveryNonTerminalRun()
    {
        _store.Create(NewRun("res_queued"));
        _store.Create(NewRun("res_running", ResearchStatus.Running, ResearchPhase.Fetch));
        _store.Create(NewRun("res_done", ResearchStatus.Completed, ResearchPhase.Done));

        Assert.Equal(2, _store.MarkInterruptedOnStartup(Later));

        foreach (var id in new[] { "res_queued", "res_running" })
        {
            var run = _store.Get(id);
            Assert.Equal(ResearchStatus.Failed, run?.Status);
            Assert.Equal("interrupted", run?.Error);
            Assert.Equal(Later, run?.CompletedAt);
        }

        Assert.Equal(ResearchStatus.Completed, _store.Get("res_done")?.Status);
        Assert.Equal(0, _store.MarkInterruptedOnStartup(Later));
    }

    [Fact]
    public void NewStoreOnTheSameFileSeesPersistedRuns()
    {
        _store.Create(NewRun("res_1"));

        var reopened = new ResearchStore(new AssistantDataPaths(_root));

        Assert.NotNull(reopened.Get("res_1"));
    }
}
