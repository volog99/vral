using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

/// <summary>Real runner, store and ledger over a temp data root; only the fetch switch, the search provider, the clock and the analyzer are fakes.</summary>
internal sealed class ScoutFixture : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-scout-orch-" + Guid.NewGuid().ToString("n"));

    public ScoutFixture(int maxActiveRuns = 20)
    {
        Directory.CreateDirectory(_root);
        Paths = new AssistantDataPaths(_root);
        Store = new OpportunityStore(Paths);
        Research = new ResearchStore(Paths);
        Ledger = new FailingLedger(Paths);
        Runner = new ResearchRunner(Research, Fetcher, new HtmlTextExtractor(), Provider, new AssistantEventBus(), Ledger, Stop, new ResearchOptions { MaxActiveRuns = maxActiveRuns }, Clock);
        Service = new OpportunityScoutService(Runner, Fetcher, Stop, Store, Ledger, Clock);
    }

    public AssistantDataPaths Paths { get; }

    public OpportunityStore Store { get; }

    public ResearchStore Research { get; }

    public FailingLedger Ledger { get; }

    public CapabilityEmergencyStop Stop { get; } = new();

    public ScoutClock Clock { get; } = new(T0);

    public FakeFetcher Fetcher { get; } = new();

    public FakeProvider Provider { get; } = new();

    public ResearchRunner Runner { get; }

    public OpportunityScoutService Service { get; }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    /// <summary>Reads through the fixture ledger: a second <see cref="AuditLedger"/> instance would re-run the key, pin and checkpoint file work of its constructor on the live audit folder at every call.</summary>
    public List<AuditRecord> Audit(string prefix) => Ledger.ReadAll().Where(r => r.Action.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    public long Count(string table)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = table.StartsWith("research", StringComparison.Ordinal) ? Path.Combine(_root, ResearchStore.DatabaseFileName) : Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        if (table == "research_runs")
        {
            command.CommandText = "SELECT COUNT(*) FROM research_runs";
        }
        else
        {
            command.CommandText = "SELECT COUNT(*) FROM opportunity_scout_jobs";
        }

        return (long)command.ExecuteScalar()!;
    }

    public string DumpJobs()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM opportunity_scout_jobs";
        using var reader = command.ExecuteReader();
        var text = new System.Text.StringBuilder();
        while (reader.Read())
        {
            for (var i = 0; i < reader.FieldCount; i++)
            {
                text.Append(reader.GetValue(i)).Append('|');
            }
        }

        return text.ToString();
    }

    public void SetRunStatus(string runId, string status) =>
        Assert.True(Research.UpdateState(runId, status, ResearchPhase.Done, status == ResearchStatus.Failed ? "internal_error" : null, Clock.GetUtcNow().ToString("O")));

    public sealed class ScoutClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    public sealed class FakeFetcher : IWebFetcher
    {
        public bool Allowed { get; set; } = true;

        public string? LastActor { get; private set; }

        public bool IsResearchAllowed(string actor)
        {
            LastActor = actor;
            return Allowed && actor == ResearchWebSwitch.OwnerActor;
        }

        public Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    public sealed class FakeProvider : ISearchProvider
    {
        public bool Configured { get; set; } = true;

        public string Name => "fake";

        public bool IsConfigured => Configured;

        public Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    public sealed class FailingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public string? FailAction { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            FailAction is { } f && action == f ? throw new IOException("audit disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}

/// <summary>TASK-045e-b2: one research run per category, from trusted fixed questions only.</summary>
public sealed class OpportunityScoutServiceTests : IDisposable
{
    private static readonly string[] Categories = ["service", "digital_product", "content", "bounty"];

    private readonly ScoutFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void StartBatch_starts_one_run_per_category()
    {
        var batch = _f.Service.StartBatch("manual", CancellationToken.None);

        Assert.Equal(Categories, batch.Started.Select(s => s.Category));
        Assert.Empty(batch.Skipped);
        foreach (var started in batch.Started)
        {
            var run = _f.Research.Get(started.RunId)!;
            Assert.Equal(OpportunityScoutService.Questions[started.Category], run.Question);
            Assert.Empty(_f.Research.ListSources(run.Id));
        }

        Assert.Equal(4, _f.Count("research_runs"));
        Assert.Equal(4, _f.Store.ListPendingScoutJobs().Count);
        Assert.All(_f.Store.ListPendingScoutJobs(), j => Assert.Equal(batch.BatchId, j.BatchId));
        Assert.Equal(ResearchWebSwitch.OwnerActor, _f.Fetcher.LastActor);
        var audit = Assert.Single(_f.Audit("opportunity.scout_batch"));
        Assert.Equal("ok", audit.Outcome);
        Assert.Contains("trigger=manual", audit.Detail, StringComparison.Ordinal);
        Assert.Contains("started=4", audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Questions_are_fixed_and_valid_for_the_research_runner()
    {
        Assert.Equal(Categories.OrderBy(c => c), OpportunityScoutService.Questions.Keys.OrderBy(c => c));
        Assert.All(OpportunityScoutService.Questions.Values, q => Assert.InRange(q.Length, 20, new ResearchOptions().MaxQuestionChars));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartBatch_refused_when_web_off(bool emergencyStop)
    {
        if (emergencyStop)
        {
            _f.Stop.Engage();
        }
        else
        {
            _f.Fetcher.Allowed = false;
        }

        var ex = Assert.Throws<ScoutStartException>(() => _f.Service.StartBatch("manual", CancellationToken.None));

        Assert.Equal("capability_disabled", ex.Code);
        Assert.Equal(0, _f.Count("research_runs"));
        Assert.Empty(_f.Store.ListPendingScoutJobs());
        Assert.Equal(0, _f.Count("opportunity_scout_jobs"));
        var audit = Assert.Single(_f.Audit("opportunity.scout_batch"));
        Assert.Equal("deny", audit.Outcome);
        Assert.Contains("capability_disabled", audit.Reason + audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void StartBatch_refused_while_pending()
    {
        var first = _f.Service.StartBatch("manual", CancellationToken.None);

        var ex = Assert.Throws<ScoutStartException>(() => _f.Service.StartBatch("weekly", CancellationToken.None));

        Assert.Equal("scout_busy", ex.Code);
        Assert.Equal(4, _f.Count("research_runs"));
        Assert.All(_f.Store.ListPendingScoutJobs(), j => Assert.Equal(first.BatchId, j.BatchId));

        // Once the earlier batch is settled a new one may start.
        foreach (var job in _f.Store.ListPendingScoutJobs())
        {
            Assert.True(_f.Store.SetScoutJobState(job.RunId, ScoutJobStates.Abandoned, "run_failed"));
        }

        Assert.Equal(4, _f.Service.StartBatch("manual", CancellationToken.None).Started.Count);
    }

    [Fact]
    public void One_category_failure_is_skipped()
    {
        using var small = new ScoutFixture(maxActiveRuns: 3);

        var batch = small.Service.StartBatch("manual", CancellationToken.None);

        Assert.Equal(["service", "digital_product", "content"], batch.Started.Select(s => s.Category));
        var skipped = Assert.Single(batch.Skipped);
        Assert.Equal(("bounty", "queue_full"), (skipped.Category, skipped.Code));
        Assert.Equal(3, small.Store.ListPendingScoutJobs().Count);
        Assert.Contains("skipped=queue_full", Assert.Single(small.Audit("opportunity.scout_batch")).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_started_throws_the_first_code()
    {
        _f.Provider.Configured = false;

        var ex = Assert.Throws<ScoutStartException>(() => _f.Service.StartBatch("manual", CancellationToken.None));

        Assert.Equal("search_provider_not_configured", ex.Code);
        Assert.Equal(0, _f.Count("opportunity_scout_jobs"));
        Assert.Equal("deny", Assert.Single(_f.Audit("opportunity.scout_batch")).Outcome);
    }

    [Fact]
    public void No_text_in_audit_or_jobs()
    {
        _f.Service.StartBatch("manual", CancellationToken.None);
        _f.Fetcher.Allowed = false;
        Assert.Throws<ScoutStartException>(() => _f.Service.StartBatch("manual", CancellationToken.None));

        var evidence = JsonSerializer.Serialize(_f.Audit("opportunity.")) + _f.DumpJobs();

        Assert.NotEmpty(_f.DumpJobs());
        foreach (var question in OpportunityScoutService.Questions.Values)
        {
            Assert.DoesNotContain(question[..24], evidence, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("http", evidence, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Concurrent_batches_start_only_one()
    {
        var results = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            try
            {
                return _f.Service.StartBatch("manual", CancellationToken.None).Started.Count.ToString();
            }
            catch (ScoutStartException ex)
            {
                return ex.Code;
            }
        })).ToArray();
        var outcomes = await Task.WhenAll(results);

        Assert.Single(outcomes, r => r == "4");
        Assert.Equal(3, outcomes.Count(r => r == "scout_busy"));
        Assert.Equal(4, _f.Count("research_runs"));
    }

    [Fact]
    public void Failing_batch_audit_undoes_the_started_runs()
    {
        _f.Ledger.FailAction = "opportunity.scout_batch";

        Assert.Throws<IOException>(() => _f.Service.StartBatch("manual", CancellationToken.None));

        Assert.Empty(_f.Store.ListPendingScoutJobs());
        Assert.Equal(4, _f.Count("research_runs"));
        Assert.Equal(4, _f.Count("opportunity_scout_jobs"));
        Assert.Null(_f.Store.GetScoutMeta(OpportunityScoutService.LastBatchKey));
        _f.Ledger.FailAction = null;
        Assert.Equal(4, _f.Service.StartBatch("manual", CancellationToken.None).Started.Count);
    }

    [Fact]
    public async Task Meta_claim_is_compare_and_set()
    {
        var first = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _f.Store.TryAdvanceScoutMeta("k", null, "v1"))));
        Assert.Single(first, won => won);
        Assert.Equal("v1", _f.Store.GetScoutMeta("k"));

        var next = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _f.Store.TryAdvanceScoutMeta("k", "v1", "v2"))));
        Assert.Single(next, won => won);
        Assert.False(_f.Store.TryAdvanceScoutMeta("k", "v1", "v3"));
        Assert.False(_f.Store.TryAdvanceScoutMeta("k", null, "v3"));
        Assert.Equal("v2", _f.Store.GetScoutMeta("k"));
    }

    [Fact]
    public void Cancelled_before_start_starts_nothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => _f.Service.StartBatch("manual", cts.Token));

        Assert.Equal(0, _f.Count("research_runs"));
        Assert.Equal(0, _f.Count("opportunity_scout_jobs"));
    }

    [Fact]
    public void Manual_batch_moves_the_weekly_clock_and_status_reports_it()
    {
        Assert.Null(_f.Service.GetStatus().LastBatchAt);
        Assert.Equal(_f.Clock.Now, _f.Service.GetStatus().NextDueAt);

        _f.Service.StartBatch("manual", CancellationToken.None);
        var status = _f.Service.GetStatus();

        Assert.Equal(_f.Clock.Now, status.LastBatchAt);
        Assert.Equal(_f.Clock.Now.AddDays(7), status.NextDueAt);
        Assert.Equal(4, status.Pending.Count);
        Assert.True(status.WebEnabled);

        _f.Fetcher.Allowed = false;
        Assert.Null(_f.Service.GetStatus().NextDueAt);
        Assert.False(_f.Service.GetStatus().WebEnabled);
    }
}
