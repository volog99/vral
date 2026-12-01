using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Research;

/// <summary>AUDITFIX2 (045b-F1): research.db keeps scheme, host and path of a source, never its query string or fragment.</summary>
public sealed class ResearchStoreUrlTests : IDisposable
{
    private const string Full = "https://h.example/p?token=SECRET#f";
    private const string Stripped = "https://h.example/p";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-url-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _stopping = new();
    private readonly AssistantDataPaths _paths;
    private Task? _loop;

    public ResearchStoreUrlTests() => _paths = new AssistantDataPaths(_root);

    public void Dispose()
    {
        _stopping.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(15));
        }
        catch (AggregateException)
        {
            // The worker loop ends with a cancellation.
        }

        _stopping.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private sealed class FakeFetcher : IWebFetcher
    {
        public List<Uri> Calls { get; } = [];

        public bool IsResearchAllowed(string actor) => true;

        public Task<WebFetchResult> FetchAsync(Uri url, string actor, CancellationToken cancellationToken = default)
        {
            Calls.Add(url);
            var path = Path.Combine(Path.GetTempPath(), "rz-research-url-body-" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllText(path, "<html><body><p>testo</p></body></html>", Encoding.UTF8);
            // The final address keeps its query on purpose: the store must still not persist it.
            return Task.FromResult(new WebFetchResult(url, 200, "text/html", 40, new string('1', 64), path));
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static string Dump(string dataRoot)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataRoot, ResearchStore.DatabaseFileName) }.ToString());
        var text = new StringBuilder();
        foreach (var query in new[] { "SELECT * FROM research_runs;", "SELECT * FROM research_sources;", "SELECT * FROM research_opportunities;" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = query;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    text.Append(reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                }
            }
        }

        return text.ToString();
    }

    [Fact]
    public async Task QueryIsNeverPersisted()
    {
        var store = new ResearchStore(_paths);
        var events = new AssistantEventBus();
        var fetcher = new FakeFetcher();
        var runner = new ResearchRunner(store, fetcher, new HtmlTextExtractor(), new NoSearchProvider(), events, new AuditLedger(_paths), new CapabilityEmergencyStop(), new ResearchOptions());
        _loop = Task.Run(() => runner.RunQueueAsync(_stopping.Token));
        using var subscription = events.Subscribe(out var reader);

        var run = runner.Start(new ResearchRequest("q", [Full]), "url-test");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((await reader.ReadAsync(deadline.Token)).Type != "research.completed")
        {
        }

        // The fetch itself still gets the full address the owner asked for.
        Assert.Equal(Full, Assert.Single(fetcher.Calls).AbsoluteUri);
        var source = Assert.Single(store.ListSources(run.Id));
        Assert.Equal(Stripped, source.Url);
        Assert.Equal(Stripped, source.FinalUrl);
        var dump = Dump(_root);
        Assert.DoesNotContain("SECRET", dump, StringComparison.Ordinal);
        Assert.DoesNotContain("?", dump, StringComparison.Ordinal);
        Assert.DoesNotContain("#", dump, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://h.example/p?token=SECRET#f", "https://h.example/p")]
    [InlineData("https://h.example/p#frag", "https://h.example/p")]
    [InlineData("https://h.example/?a=1", "https://h.example/")]
    [InlineData("https://h.example/p%20q?x=è\u0000", "https://h.example/p%20q")]
    [InlineData("https://h.example/plain", "https://h.example/plain")]
    public void AddSource_StripsQueryAndFragmentInTheStore(string url, string expected)
    {
        var store = new ResearchStore(_paths);
        store.Create(new ResearchRun { Id = "r1", Kind = "research", Question = "q", Status = ResearchStatus.Queued, Phase = ResearchPhase.Plan, Provider = "owner_urls", CreatedAt = "2026-10-21T10:00:00.000Z", UpdatedAt = "2026-10-21T10:00:00.000Z" });

        store.AddSource(new ResearchSource { Id = "s1", RunId = "r1", Ordinal = 0, Url = url, FinalUrl = url, Domain = "h.example", Status = ResearchSourceStatus.Pending });

        var source = Assert.Single(store.ListSources("r1"));
        Assert.Equal((expected, expected), (source.Url, source.FinalUrl));
    }

    [Fact]
    public void Migration_StripsExistingQueries()
    {
        var first = new ResearchStore(_paths);
        first.Create(new ResearchRun { Id = "r1", Kind = "research", Question = "q", Status = ResearchStatus.Completed, Phase = ResearchPhase.Done, Provider = "owner_urls", CreatedAt = "2026-10-21T10:00:00.000Z", UpdatedAt = "2026-10-21T10:00:00.000Z" });
        Insert("s_query", "https://h.example/p?token=SECRET#f", "https://h.example/p?x=SECRET");
        Insert("s_plain", "https://h.example/plain", null);
        Insert("s_garbage", "not a url?token=SECRET", null);

        var reopened = new ResearchStore(_paths);

        var sources = reopened.ListSources("r1").ToDictionary(s => s.Id);
        Assert.Equal(("https://h.example/p", "https://h.example/p"), (sources["s_query"].Url, sources["s_query"].FinalUrl));
        Assert.Equal(("https://h.example/plain", null), (sources["s_plain"].Url, sources["s_plain"].FinalUrl));
        Assert.Equal("not a url", sources["s_garbage"].Url);
        Assert.DoesNotContain("SECRET", Dump(_root), StringComparison.Ordinal);

        var before = Dump(_root);
        _ = new ResearchStore(_paths);
        Assert.Equal(before, Dump(_root));
    }

    [Fact]
    public void Migration_LeavesNoSecretInFileBytes()
    {
        var first = new ResearchStore(_paths);
        first.Create(new ResearchRun { Id = "r1", Kind = "research", Question = "q", Status = ResearchStatus.Completed, Phase = ResearchPhase.Done, Provider = "owner_urls", CreatedAt = "2026-10-21T10:00:00.000Z", UpdatedAt = "2026-10-21T10:00:00.000Z" });
        const string Secret = "TOKENVALUE9f3a1c77";
        for (var i = 0; i < 20; i++)
        {
            Insert("s" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), "https://h.example/p?token=" + Secret + "#f", "https://h.example/p?x=" + Secret);
        }

        // A reader that stays open keeps the log from being recycled behind the writer's back, like a backup or a copy in flight.
        _ = new ResearchStore(_paths);

        var database = Path.Combine(_root, ResearchStore.DatabaseFileName);
        foreach (var file in new[] { database, database + "-wal" })
        {
            if (!File.Exists(file))
            {
                continue;
            }

            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var text = Encoding.Latin1.GetString(memory.ToArray());
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        }
    }

    private void Insert(string id, string url, string? finalUrl)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, ResearchStore.DatabaseFileName) }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO research_sources (id, run_id, ordinal, url, final_url, domain, bytes, status, text_chars, truncated)
            VALUES ($id, 'r1', $ordinal, $url, $finalUrl, 'h.example', 0, 'pending', 0, 0);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$ordinal", id.Length);
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$finalUrl", (object?)finalUrl ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
