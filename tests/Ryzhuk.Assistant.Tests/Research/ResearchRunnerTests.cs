using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Research;

public sealed class ResearchRunnerTests : IDisposable
{
    private const string Actor = "research-test";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-runner-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _stopping = new();
    private readonly AssistantDataPaths _paths;
    private readonly ResearchStore _store;
    private readonly AssistantEventBus _events = new();
    private readonly CapabilityEmergencyStop _emergencyStop = new();
    private readonly List<Task> _loops = [];

    public ResearchRunnerTests()
    {
        _paths = new AssistantDataPaths(_root);
        _store = new ResearchStore(_paths);
    }

    public void Dispose()
    {
        _stopping.Cancel();
        try
        {
            Task.WaitAll(_loops.ToArray(), Timeout);
        }
        catch (AggregateException)
        {
            // The worker loops end with a cancellation; nothing else to observe here.
        }

        _stopping.Dispose();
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

    private sealed class FakeFetcher(Func<Uri, CancellationToken, Task<WebFetchResult>> handler) : IWebFetcher
    {
        public bool Allowed { get; set; } = true;

        public List<Uri> Calls { get; } = [];

        public bool IsResearchAllowed(string actor) => Allowed;

        public Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
        {
            Calls.Add(url);
            return handler(url, cancellationToken);
        }
    }

    private WebFetchResult Page(Uri url, string body, string contentType = "text/html")
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Directory.CreateDirectory(Path.Combine(_root, "fake-quarantine"));
        var path = Path.Combine(_root, "fake-quarantine", sha + ".bin");
        File.WriteAllBytes(path, bytes);
        return new WebFetchResult(new Uri(url.GetLeftPart(UriPartial.Path)), 200, contentType, bytes.Length, sha, path);
    }

    private ResearchRunner NewRunner(IWebFetcher fetcher, ISearchProvider? provider = null, ResearchOptions? options = null, TimeProvider? time = null)
    {
        var runner = new ResearchRunner(
            _store,
            fetcher,
            new HtmlTextExtractor(),
            provider ?? new NoSearchProvider(),
            _events,
            new AuditLedger(_paths),
            _emergencyStop,
            options ?? new ResearchOptions(),
            time: time);
        _loops.Add(Task.Run(() => runner.RunQueueAsync(_stopping.Token)));
        return runner;
    }

    private FakeFetcher NewFetcher(Func<Uri, CancellationToken, Task<WebFetchResult>> handler) => new(handler);

    private static async Task<List<EventEnvelope>> WaitForCompletedAsync(System.Threading.Channels.ChannelReader<EventEnvelope> reader)
    {
        var seen = new List<EventEnvelope>();
        using var deadline = new CancellationTokenSource(Timeout);
        while (true)
        {
            var envelope = await reader.ReadAsync(deadline.Token);
            seen.Add(envelope);
            if (envelope.Type == "research.completed")
                return seen;
        }
    }

    private static JsonElement DataOf(EventEnvelope envelope) => JsonSerializer.SerializeToElement(envelope.Data, RyzhukJson.Options);

    private static string[] Phases(IEnumerable<EventEnvelope> events) =>
        events.Where(e => e.Type == "research.phase_changed").Select(e => DataOf(e).GetProperty("phase").GetString()!).ToArray();

    // The runner may still be appending to the ledger: read with shared access and retry the transient sharing violation.
    private string AuditText()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(_paths.AuditLogPath))
                    return string.Empty;
                using var stream = new FileStream(_paths.AuditLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static Task<ResearchRequestException> RefusedAsync(Func<ResearchRun> start) =>
        Task.FromResult(Assert.Throws<ResearchRequestException>(start));

    private IReadOnlyList<ResearchOpportunity> Opportunities() =>
        _store.ListOpportunities(DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow.AddHours(1), 50).Items;

    [Fact]
    public async Task CompletedRunRecordsOneOpportunityWithHostsOnly()
    {
        var fetcher = NewFetcher((url, _) => url.Host == "blocked.test"
            ? throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, "refused")
            : Task.FromResult(Page(url, "<html><title>TITLE-MARKER</title><body><p>PAGE-TEXT-MARKER " + url.Host + "</p></body></html>")));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("SECRET-QUESTION", ["https://Example.com/a?x=1", "https://sub.test.org/deep/page", "https://blocked.test/z"]), Actor);
        await WaitForCompletedAsync(reader);

        var opportunity = Assert.Single(Opportunities());
        Assert.Equal((run.Id, 2, 1), (opportunity.RunId, opportunity.SourcesRead, opportunity.SourcesFailed));
        Assert.Equal(["example.com", "sub.test.org"], opportunity.Domains);
        Assert.Equal(runner.Get(run.Id)!.CompletedAt, opportunity.CompletedAt);
        var stored = opportunity.RunId + opportunity.CompletedAt + string.Join(',', opportunity.Domains);
        foreach (var forbidden in new[] { "SECRET-QUESTION", "PAGE-TEXT-MARKER", "TITLE-MARKER", "/deep", "x=1" })
            Assert.DoesNotContain(forbidden, stored);

        _store.RecordOpportunity(opportunity with { SourcesRead = 99 });
        Assert.Equal(2, Assert.Single(Opportunities()).SourcesRead);
    }

    [Fact]
    public async Task OpportunityKeepsTheFirstThreeDistinctDomainsInSourceOrder()
    {
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, "<html><body><p>" + url.AbsolutePath + "</p></body></html>")));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        runner.Start(new ResearchRequest("q", ["https://d.test/1", "https://a.test/2", "https://d.test/3", "https://c.test/4", "https://b.test/5"]), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal(["d.test", "a.test", "c.test"], Assert.Single(Opportunities()).Domains);
    }

    [Fact]
    public async Task FailureToRecordTheOpportunityNeverChangesTheRun()
    {
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, "<html><body><p>testo</p></body></html>")));
        var runner = NewRunner(fetcher);
        using (var connection = SqliteConnectionFactory.Open(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, ResearchStore.DatabaseFileName) }.ToString()))
        using (var drop = connection.CreateCommand())
        {
            drop.CommandText = "DROP TABLE research_opportunities;";
            drop.ExecuteNonQuery();
        }

        using var subscription = _events.Subscribe(out var reader);
        var run = runner.Start(new ResearchRequest("domanda", ["https://first.test/a"]), Actor);
        var events = await WaitForCompletedAsync(reader);

        Assert.Equal(ResearchStatus.Completed, runner.Get(run.Id)!.Status);
        Assert.Equal("completed", DataOf(events[^1]).GetProperty("status").GetString());
        Assert.Equal(2, Audit("research.run.").Length);
    }

    [Fact]
    public async Task RunsPhasesAndRecordsRejections()
    {
        var fetcher = NewFetcher((url, _) => url.Host switch
        {
            "blocked.test" => throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, "The target address is not public."),
            "twin.test" => Task.FromResult(Page(url, "<html><title>A</title><body><p>Stesso contenuto</p></body></html>")),
            _ => Task.FromResult(Page(url, "<html><title>A</title><body><p>Stesso contenuto</p></body></html>")),
        });
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("Che cosa dice la pagina?", ["https://first.test/a", "https://blocked.test/b", "https://twin.test/c"]), Actor);
        var events = await WaitForCompletedAsync(reader);

        Assert.Equal(["plan", "fetch", "extract", "report", "done"], Phases(events));
        var finished = runner.Get(run.Id)!;
        Assert.Equal(("completed", "done", "owner_urls", null), (finished.Status, finished.Phase, finished.Provider, finished.Error));
        Assert.NotNull(finished.CompletedAt);

        var sources = runner.ListSources(run.Id);
        Assert.Equal([ResearchSourceStatus.Extracted, ResearchSourceStatus.Rejected, ResearchSourceStatus.Rejected], sources.Select(s => s.Status));
        Assert.Equal([null, WebFetchReasons.ForbiddenAddress, ResearchRejectReasons.Duplicate], sources.Select(s => s.RejectReason));
        Assert.Equal("A", sources[0].Title);
        Assert.Equal("Stesso contenuto", sources[0].Excerpt);
        Assert.Equal("first.test", sources[0].Domain);

        var rejected = events.Where(e => e.Type == "research.source_rejected").ToArray();
        Assert.Equal(2, rejected.Length);
        Assert.Equal([WebFetchReasons.ForbiddenAddress, ResearchRejectReasons.Duplicate], rejected.Select(e => DataOf(e).GetProperty("reason").GetString()));
        Assert.Equal(1, events.Count(e => e.Type == "research.completed"));
        var completed = DataOf(events[^1]);
        Assert.Equal("completed", completed.GetProperty("status").GetString());
        Assert.Equal(3, completed.GetProperty("counts").GetProperty("requested").GetInt32());
        Assert.Equal(1, completed.GetProperty("counts").GetProperty("extracted").GetInt32());
        Assert.Equal(2, completed.GetProperty("counts").GetProperty("rejected").GetInt32());

        var report = runner.GetReport(run.Id);
        Assert.NotNull(report);
        Assert.Equal("rz.data.research_report", report.Schema);
        Assert.Equal(3, report.Sources.Count);
        Assert.Equal(run.Id, events[0].Subject);
        Assert.Equal(2, Audit("research.run.").Length);
    }

    private string[] Audit(string prefix) => AuditText().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains(prefix, StringComparison.Ordinal)).ToArray();

    [Fact]
    public async Task StartRefusedWhenCapabilityOffByDefault()
    {
        // Production defaults: the real policy over an approval store that never granted research.web, real emergency stop.
        var real = new SafeWebFetcher(
            new WebFetchOptions(),
            new PersistentCapabilityPolicy(new FileCapabilityApprovalStore(_paths)),
            _emergencyStop,
            new AuditLedger(_paths),
            _paths,
            new SystemWebHostResolver(),
            new NetworkInterfaceLocalAddressProvider());
        var counting = new CountingFetcher(real);
        var runner = NewRunner(counting);

        var ex = await RefusedAsync(() => runner.Start(new ResearchRequest("domanda", ["https://example.test/a"]), Actor));

        Assert.Equal("capability_disabled", ex.Code);
        Assert.Equal(0, _store.CountRuns());
        Assert.Equal(0, counting.FetchCalls);
    }

    private sealed class CountingFetcher(IWebFetcher inner) : IWebFetcher
    {
        public int FetchCalls { get; private set; }

        public bool IsResearchAllowed(string actor) => inner.IsResearchAllowed(actor);

        public Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
        {
            FetchCalls++;
            return inner.FetchAsync(url, actor, cancellationToken);
        }
    }

    [Fact]
    public async Task StartRefusedWhenEmergencyStopIsActive()
    {
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, "x")));
        var runner = NewRunner(fetcher);
        _emergencyStop.Engage();

        // The fake reports "allowed" like an approved capability would; the runner still must not queue anything.
        var ex = await RefusedAsync(() => runner.Start(new ResearchRequest("domanda", ["https://example.test/a"]), Actor));

        Assert.Equal("capability_disabled", ex.Code);
        Assert.Equal(0, _store.CountRuns());
    }

    [Fact]
    public async Task QueryOnlyWithoutProviderRefused()
    {
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, "x")));
        var runner = NewRunner(fetcher);

        var ex = await RefusedAsync(() => runner.Start(new ResearchRequest("domanda", []), Actor));

        Assert.Equal("search_provider_not_configured", ex.Code);
        Assert.Equal("Fornitore di ricerca non configurato: indica gli URL da leggere.", ex.Message);
        Assert.Equal(0, _store.CountRuns());
    }

    [Fact]
    public async Task ConfiguredProviderChoosesTheSources()
    {
        var provider = new ScriptedProvider(["https://found.test/one", "ftp://skipped.test/x", "https://found.test/one", "https://found.test/two"]);
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, $"<p>pagina {url.AbsolutePath}</p>")));
        var runner = NewRunner(fetcher, provider);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", []), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal(10, provider.RequestedMax);
        Assert.Equal("scripted", runner.Get(run.Id)!.Provider);
        Assert.Equal(["https://found.test/one", "https://found.test/two"], runner.ListSources(run.Id).Select(s => s.Url));
        Assert.Equal("completed", runner.Get(run.Id)!.Status);
    }

    [Fact]
    public async Task EveryProviderQueryIsAuditedWithAMetadataOnlySummary()
    {
        var provider = new ScriptedProvider(["https://found.test/one?token=abc", "https://found.test/two"]);
        var runner = NewRunner(NewFetcher((url, _) => Task.FromResult(Page(url, "<p>x</p>"))), provider);
        using var subscription = _events.Subscribe(out var reader);

        runner.Start(new ResearchRequest("segreto-QRY password=hunter2", []), Actor);
        await WaitForCompletedAsync(reader);

        var search = Assert.Single(Audit("research.search"));
        Assert.Contains("provider=scripted", search);
        Assert.Contains("queryChars=28", search);
        Assert.Contains("results=2", search);
        foreach (var leaked in new[] { "segreto-QRY", "hunter2", "token=abc", "found.test" })
            Assert.DoesNotContain(leaked, search);
    }

    [Fact]
    public async Task AFailedProviderQueryIsAuditedToo()
    {
        var runner = NewRunner(NewFetcher((url, _) => Task.FromResult(Page(url, "x"))), new ThrowingProvider(new SearchProviderUnavailableException("down")));
        using var subscription = _events.Subscribe(out var reader);

        runner.Start(new ResearchRequest("domanda-privata", []), Actor);
        await WaitForCompletedAsync(reader);

        var search = Assert.Single(Audit("research.search"));
        Assert.Contains("provider=throwing", search);
        Assert.Contains("error=search_provider_unavailable", search);
        Assert.DoesNotContain("domanda-privata", search);
    }

    private sealed class ScriptedProvider(IReadOnlyList<string> urls) : ISearchProvider
    {
        public int RequestedMax { get; private set; }

        public string Name => "scripted";

        public bool IsConfigured => true;

        public Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken)
        {
            RequestedMax = max;
            return Task.FromResult<IReadOnlyList<Uri>>(urls.Select(u => new Uri(u)).ToArray());
        }
    }

    private sealed class ThrowingProvider(Exception failure) : ISearchProvider
    {
        public string Name => "throwing";

        public bool IsConfigured => true;

        public Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken) => throw failure;
    }

    [Fact]
    public async Task UnavailableProviderFailsTheRunWithAClearCodeAndTheQueueKeepsWorking()
    {
        const string question = "domanda-riservata-xyz";
        var runner = NewRunner(NewFetcher((url, _) => Task.FromResult(Page(url, "<p>testo</p>"))), new ThrowingProvider(new SearchProviderUnavailableException("down")));
        using var subscription = _events.Subscribe(out var reader);

        var failed = runner.Start(new ResearchRequest(question, []), Actor);
        await WaitForCompletedAsync(reader);
        var ok = runner.Start(new ResearchRequest("altra", ["https://first.test/a"]), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal((ResearchStatus.Failed, ResearchErrors.SearchProviderUnavailable), (runner.Get(failed.Id)!.Status, runner.Get(failed.Id)!.Error));
        Assert.Equal(ResearchStatus.Completed, runner.Get(ok.Id)!.Status);
        var finished = Audit("research.run.finished");
        Assert.Contains(finished, l => l.Contains("search_provider_unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain(finished, l => l.Contains(question, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnyOtherProviderFailureStaysSearchFailed()
    {
        var runner = NewRunner(NewFetcher((url, _) => Task.FromResult(Page(url, "x"))), new ThrowingProvider(new InvalidOperationException("boom")));
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", []), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal((ResearchStatus.Failed, ResearchErrors.SearchFailed), (runner.Get(run.Id)!.Status, runner.Get(run.Id)!.Error));
    }

    [Fact]
    public async Task AnyOtherProviderFailureIsAuditedAsSearchFailedWithoutTheQuestion()
    {
        var runner = NewRunner(NewFetcher((url, _) => Task.FromResult(Page(url, "x"))), new ThrowingProvider(new InvalidOperationException("boom")));
        using var subscription = _events.Subscribe(out var reader);

        runner.Start(new ResearchRequest("domanda-privata", []), Actor);
        await WaitForCompletedAsync(reader);

        var search = Assert.Single(Audit("research.search"));
        Assert.Contains("provider=throwing", search);
        Assert.Contains("error=search_failed", search);
        Assert.DoesNotContain("domanda-privata", search);
    }

    [Theory]
    [InlineData("ftp://example.test/a")]
    [InlineData("/relative/path")]
    [InlineData("not a url")]
    [InlineData("https://user:secret@example.test/a")]
    public async Task ValidatesRequest(string url)
    {
        var runner = NewRunner(NewFetcher((u, _) => Task.FromResult(Page(u, "x"))));

        var ex = await RefusedAsync(() => runner.Start(new ResearchRequest("domanda", [url]), Actor));

        Assert.Equal("invalid_url", ex.Code);
        Assert.DoesNotContain("secret", ex.Message);
        Assert.Equal(0, _store.CountRuns());
    }

    [Fact]
    public async Task ValidatesRequestLimits()
    {
        var options = new ResearchOptions();
        var runner = NewRunner(NewFetcher((u, _) => Task.FromResult(Page(u, "x"))));

        Assert.Equal("invalid_url", (await RefusedAsync(() => runner.Start(new ResearchRequest("q", ["https://example.test/" + new string('a', options.MaxUrlChars)]), Actor))).Code);
        Assert.Equal("too_many_sources", (await RefusedAsync(() => runner.Start(new ResearchRequest("q", Enumerable.Range(0, options.MaxSources + 1).Select(i => $"https://example.test/{i}").ToArray()), Actor))).Code);
        Assert.Equal("invalid_question", (await RefusedAsync(() => runner.Start(new ResearchRequest("   ", ["https://example.test/a"]), Actor))).Code);
        Assert.Equal("invalid_question", (await RefusedAsync(() => runner.Start(new ResearchRequest(new string('q', options.MaxQuestionChars + 1), ["https://example.test/a"]), Actor))).Code);
        Assert.Equal(0, _store.CountRuns());
    }

    [Fact]
    public async Task DuplicateUrlsAreRemovedBeforeCounting()
    {
        var runner = NewRunner(NewFetcher((u, _) => Task.FromResult(Page(u, "x"))));
        using var subscription = _events.Subscribe(out var reader);

        var urls = new List<string> { "https://Example.TEST/a?x=1", "https://example.test/a?x=1", "https://example.test/a?x=2" };
        urls.AddRange(Enumerable.Repeat("https://example.test/a?x=1", 20));
        var run = runner.Start(new ResearchRequest("  domanda  ", urls), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal("domanda", runner.Get(run.Id)!.Question);
        Assert.Equal(2, runner.ListSources(run.Id).Count);
    }

    [Fact]
    public async Task CancelStopsRun()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = NewFetcher(async (url, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout, ct);
            return Page(url, "never");
        });
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);
        var run = runner.Start(new ResearchRequest("domanda", ["https://a.test/1", "https://b.test/2", "https://c.test/3"]), Actor);
        await started.Task.WaitAsync(Timeout);

        Assert.True(runner.RequestCancel(run.Id));
        var events = await WaitForCompletedAsync(reader);

        var finished = runner.Get(run.Id)!;
        Assert.Equal("cancelled", finished.Status);
        Assert.Equal("fetch", finished.Phase);
        Assert.All(runner.ListSources(run.Id), s => Assert.Equal((ResearchSourceStatus.Rejected, ResearchRejectReasons.Cancelled), (s.Status, s.RejectReason)));
        Assert.Equal("cancelled", DataOf(events[^1]).GetProperty("status").GetString());
        Assert.Equal(3, events.Count(e => e.Type == "research.source_rejected"));
        Assert.Single(fetcher.Calls);
        Assert.False(runner.RequestCancel(run.Id));
        Assert.False(runner.RequestCancel("res_unknown"));
        Assert.Empty(Opportunities());
    }

    /// <summary>
    /// Cancels one run through the store the first time the WORKER reads the clock while that run is in the report phase. Reads
    /// made by the test thread inside runner.Start of the next run (<see cref="StartingThreadId"/>) are ignored: before that, the
    /// test thread and the worker could both see the report phase, both cancel, and the loser's UpdateState returned false
    /// (CI windows-latest 2026-10-22). The thread id is only compared while that synchronous Start runs, when the test thread is busy.
    /// </summary>
    private sealed class CancelInReportPhaseClock(ResearchStore store) : TimeProvider
    {
        private int _fired;
        public volatile string? RunId;
        public volatile int StartingThreadId = -1;

        public override DateTimeOffset GetUtcNow()
        {
            var id = RunId;
            if (id is not null && Environment.CurrentManagedThreadId != StartingThreadId && Volatile.Read(ref _fired) == 0
                && store.Get(id) is { Status: ResearchStatus.Running, Phase: ResearchPhase.Report }
                && Interlocked.Exchange(ref _fired, 1) == 0)
                Assert.True(store.UpdateState(id, ResearchStatus.Cancelled, ResearchPhase.Report, null, "2026-10-16T10:00:00.000Z"));

            return base.GetUtcNow();
        }
    }

    [Fact]
    public async Task RunCancelledJustBeforeTheCompletedTransitionRecordsNoOpportunity()
    {
        var armed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new CancelInReportPhaseClock(_store);
        var fetcher = NewFetcher(async (url, _) =>
        {
            await armed.Task.WaitAsync(Timeout);
            return Page(url, "<html><body><p>testo</p></body></html>");
        });
        var runner = NewRunner(fetcher, time: clock);
        using var subscription = _events.Subscribe(out var reader);

        var cancelled = runner.Start(new ResearchRequest("prima", ["https://a.test/1"]), Actor);
        clock.RunId = cancelled.Id;
        armed.SetResult();
        // The queue is sequential: once the second run completes, the first one has been fully processed by its worker.
        clock.StartingThreadId = Environment.CurrentManagedThreadId;
        var next = runner.Start(new ResearchRequest("seconda", ["https://b.test/2"]), Actor);
        clock.StartingThreadId = -1;
        await WaitForCompletedAsync(reader);

        Assert.Equal("cancelled", runner.Get(cancelled.Id)!.Status);
        Assert.Equal("completed", runner.Get(next.Id)!.Status);
        Assert.Equal(next.Id, Assert.Single(Opportunities()).RunId);
    }

    [Fact]
    public async Task CancelOfQueuedRunFinishesItWithoutFetching()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = NewFetcher(async (url, ct) =>
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(ct);
            return Page(url, "<p>ok</p>");
        });
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);
        var first = runner.Start(new ResearchRequest("uno", ["https://a.test/1"]), Actor);
        await started.Task.WaitAsync(Timeout);
        var second = runner.Start(new ResearchRequest("due", ["https://b.test/2"]), Actor);

        Assert.True(runner.RequestCancel(second.Id));

        Assert.Equal("cancelled", runner.Get(second.Id)!.Status);
        gate.SetResult();
        var events = await WaitForCompletedAsync(reader);
        // Both runs finish: the cancelled one first (immediately), then the first one when its fetch returns.
        var remaining = await WaitForCompletedAsync(reader);
        Assert.Equal(first.Id, remaining[^1].Subject);
        Assert.Equal("completed", runner.Get(first.Id)!.Status);
        Assert.Equal(second.Id, events[^1].Subject);
        Assert.Single(fetcher.Calls);
    }

    private sealed class CountingProvider : ISearchProvider
    {
        public int SearchCalls { get; private set; }

        public string Name => "counting";

        public bool IsConfigured => true;

        public Task<IReadOnlyList<Uri>> SearchAsync(string question, int max, CancellationToken cancellationToken)
        {
            SearchCalls++;
            return Task.FromResult<IReadOnlyList<Uri>>([new Uri("https://found.test/one")]);
        }
    }

    [Fact]
    public async Task QueuedQuestionRunNeverQueriesTheProviderAfterTheCapabilityIsRevoked()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = NewFetcher(async (url, ct) =>
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(ct);
            return Page(url, "<p>ok</p>");
        });
        var provider = new CountingProvider();
        var runner = NewRunner(fetcher, provider);
        using var subscription = _events.Subscribe(out var reader);
        runner.Start(new ResearchRequest("uno", ["https://a.test/1"]), Actor);
        await started.Task.WaitAsync(Timeout);
        var queued = runner.Start(new ResearchRequest("domanda-riservata", []), Actor);

        // The owner switches research.web off while the question-only run is still queued.
        fetcher.Allowed = false;
        gate.SetResult();
        await WaitForCompletedAsync(reader);
        await WaitForCompletedAsync(reader);

        Assert.Equal(0, provider.SearchCalls);
        var finished = runner.Get(queued.Id)!;
        Assert.Equal((ResearchStatus.Failed, "capability_disabled"), (finished.Status, finished.Error));
    }

    [Fact]
    public async Task EmergencyStopFailsRun()
    {
        var fetcher = NewFetcher((url, _) =>
        {
            _emergencyStop.Engage();
            return Task.FromResult(Page(url, "<p>uno</p>"));
        });
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", ["https://a.test/1", "https://b.test/2"]), Actor);
        var events = await WaitForCompletedAsync(reader);

        var finished = runner.Get(run.Id)!;
        Assert.Equal(("failed", "emergency_stop"), (finished.Status, finished.Error));
        Assert.Single(fetcher.Calls);
        Assert.Equal("failed", DataOf(events[^1]).GetProperty("status").GetString());
        var sources = runner.ListSources(run.Id);
        Assert.Equal(WebFetchReasons.CapabilityDisabled, sources[1].RejectReason);
        Assert.Equal(ResearchSourceStatus.Rejected, sources[1].Status);
        Assert.Empty(Opportunities());
    }

    [Fact]
    public async Task UnexpectedFetchFailureRejectsOnlyThatSource()
    {
        var fetcher = NewFetcher((url, _) => url.Host == "broken.test"
            ? throw new IOException("disk full at C:\\secret\\path")
            : Task.FromResult(Page(url, "<p>ok</p>")));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", ["https://broken.test/1", "https://fine.test/2"]), Actor);
        var events = await WaitForCompletedAsync(reader);

        var sources = runner.ListSources(run.Id);
        Assert.Equal(WebFetchReasons.InternalError, sources[0].RejectReason);
        Assert.Equal(ResearchSourceStatus.Extracted, sources[1].Status);
        Assert.Equal("completed", runner.Get(run.Id)!.Status);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(events.Select(e => e.Data), RyzhukJson.Options));
    }

    [Fact]
    public async Task UnsupportedAndEmptyContentAreRejectedAtExtraction()
    {
        var fetcher = NewFetcher((url, _) => Task.FromResult(url.Host switch
        {
            "pdf.test" => Page(url, "%PDF-1.4 fake", "application/pdf"),
            _ => Page(url, "<html><script>only()</script></html>"),
        }));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", ["https://pdf.test/1", "https://empty.test/2"]), Actor);
        await WaitForCompletedAsync(reader);

        Assert.Equal([ResearchRejectReasons.UnsupportedType, ResearchRejectReasons.EmptyText], runner.ListSources(run.Id).Select(s => s.RejectReason));
    }

    [Fact]
    public async Task EventsAndAuditCarryNoQuestionOrQuery()
    {
        var fetcher = NewFetcher((url, _) => url.Host == "blocked.test"
            ? throw new WebFetchRefusedException(WebFetchReasons.ForbiddenAddress, "refused")
            : Task.FromResult(Page(url, "<html><body><p>PAGETEXT-QQQ</p></body></html>")));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("segreto-XYZ", ["https://example.test/private/page?token=abc", "https://blocked.test/other?token=abc"]), Actor);
        var events = await WaitForCompletedAsync(reader);

        var eventText = string.Join('\n', events.Select(e => e.Subject + e.Type + JsonSerializer.Serialize(e.Data, RyzhukJson.Options)));
        var auditText = AuditText();
        for (var i = 0; i < 100 && !auditText.Contains("research.run.finished", StringComparison.Ordinal); i++)
        {
            await Task.Delay(20); // the finished entry may land just after the completed event
            auditText = AuditText();
        }

        Assert.Contains("research.run.started", auditText);
        Assert.Contains("research.run.finished", auditText);
        foreach (var secret in new[] { "segreto-XYZ", "token=abc", "PAGETEXT-QQQ", "/private", "/other" })
        {
            Assert.DoesNotContain(secret, eventText);
            Assert.DoesNotContain(secret, auditText);
        }

        Assert.Contains("blocked.test", eventText); // the domain of a rejected page is reported, nothing more
        // The owner can still read the sources back; only the telemetry channels stay clean.
        Assert.Equal("segreto-XYZ", runner.Get(run.Id)!.Question);
    }

    private static ResearchRun StoredRun(string id, string status, string phase) => new()
    {
        Id = id,
        Kind = "research",
        Question = "q",
        Status = status,
        Phase = phase,
        Provider = "owner_urls",
        CreatedAt = "2026-10-16T10:00:00Z",
        UpdatedAt = "2026-10-16T10:00:00Z",
    };

    [Fact]
    public async Task RecoveryRunsBeforeTheFirstStartAndNeverTouchesAnAcceptedRun()
    {
        _store.Create(StoredRun("res_left_over", ResearchStatus.Running, ResearchPhase.Fetch));
        var fetcher = NewFetcher((url, _) => Task.FromResult(Page(url, "<html><body><p>testo</p></body></html>")));
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("domanda", ["https://first.test/a"]), Actor);
        // The hosted worker reaches its recovery step only now, after a Start was already accepted.
        runner.RecoverInterruptedRuns();
        await WaitForCompletedAsync(reader);

        Assert.Equal(ResearchStatus.Completed, runner.Get(run.Id)!.Status);
        Assert.Equal((ResearchStatus.Failed, "interrupted"), (runner.Get("res_left_over")!.Status, runner.Get("res_left_over")!.Error));
        // Only the run that really completed is an opportunity; the interrupted one is not.
        Assert.Equal(run.Id, Assert.Single(Opportunities()).RunId);
    }

    [Fact]
    public async Task RunMarkedTerminalExternallyStopsWithoutFurtherFetchesOrEvents()
    {
        FakeFetcher? fetcher = null;
        string? runId = null;
        fetcher = NewFetcher((url, _) =>
        {
            // The first page arrives, and meanwhile something else made the run final.
            _store.UpdateState(runId!, ResearchStatus.Failed, ResearchPhase.Fetch, "interrupted", "2026-10-16T10:00:01Z");
            return Task.FromResult(Page(url, "<html><body><p>testo</p></body></html>"));
        });
        var runner = NewRunner(fetcher);
        using var subscription = _events.Subscribe(out var reader);
        // Hold the queue until the id is known: the fetcher closure needs it.
        var run = runner.Start(new ResearchRequest("domanda", ["https://one.test/a", "https://two.test/b", "https://three.test/c"]), Actor);
        runId = run.Id;

        using var deadline = new CancellationTokenSource(Timeout);
        while (fetcher.Calls.Count == 0)
            await Task.Delay(10, deadline.Token);
        await Task.Delay(500, deadline.Token);

        Assert.Single(fetcher.Calls);
        var final = runner.Get(run.Id)!;
        Assert.Equal((ResearchStatus.Failed, "interrupted"), (final.Status, final.Error));
        var seen = new List<EventEnvelope>();
        while (reader.TryRead(out var envelope))
            seen.Add(envelope);
        Assert.DoesNotContain(seen, e => e.Type == "research.phase_changed" && DataOf(e).GetProperty("phase").GetString() is "extract" or "report" or "done");
        Assert.DoesNotContain(seen, e => e.Type == "research.completed");
    }
}
