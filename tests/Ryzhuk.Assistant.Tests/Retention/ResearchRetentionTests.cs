using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Research;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Retention;

/// <summary>AUDITFIX2 (A-C07): research runs, sources, opportunities and quarantine files are a retention category.</summary>
public sealed class ResearchRetentionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly string OldSha = new('a', 64);
    private static readonly string KeptSha = new('b', 64);
    private static readonly string RunningSha = new('c', 64);
    private static readonly string NewSha = new('d', 64);
    private static readonly string OrphanSha = new('e', 64);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-research-retention-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly RetentionSettingsStore _settings;
    private readonly ResearchStore _research;
    private readonly AuditLedger _audit;
    private readonly FixedClock _clock = new(Now);
    private bool _emergency;

    public ResearchRetentionTests()
    {
        _paths = new AssistantDataPaths(_root, Path.Combine(_root, "missions"), _root + "-work");
        _settings = new RetentionSettingsStore(_paths);
        _research = new ResearchStore(_paths, _clock);
        _audit = new AuditLedger(_paths);
    }

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_root);
        TestDirectories.DeleteRecursive(_root + "-work");
    }

    private string QuarantineDirectory => Path.Combine(_root, "quarantine", "research");

    private RetentionCenter NewCenter()
    {
        var activity = new SqliteAgentActivityStore(Path.Combine(_root, "agent-activity.db"), _clock, _settings);
        var options = new AgentActivityOptions { DatabasePath = Path.Combine(_root, "agent-activity.db"), PriceListPath = Path.Combine(_root, "agent-pricing.json") };
        var events = new EventLogStore(_paths.EventsDirectory, CodingTaskRedactor.Default, clock: _clock, retention: _settings);
        var failures = new FailureMemoryStore(_paths, CodingTaskRedactor.Default, null, _clock, _settings);
        return new RetentionCenter(_settings, events, activity, failures, new SqliteCodingTaskStore(_paths, _clock), new MemoryStore(_paths), new CodingTaskPaths(_paths), _audit, new AssistantEventBus(), () => _emergency, options, _clock, research: _research);
    }

    private static string Stamp(int daysAgo) => Now.AddDays(-daysAgo).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private void SeedRun(string id, string status, int createdDaysAgo, string? sha, bool opportunity = false)
    {
        var terminal = ResearchStatus.IsTerminal(status);
        _research.Create(new ResearchRun
        {
            Id = id,
            Kind = "research",
            Question = "q",
            Status = status,
            Phase = terminal ? ResearchPhase.Done : ResearchPhase.Fetch,
            Provider = "owner_urls",
            CreatedAt = Stamp(createdDaysAgo),
            UpdatedAt = Stamp(createdDaysAgo),
            CompletedAt = terminal ? Stamp(createdDaysAgo) : null,
        });
        _research.AddSource(new ResearchSource { Id = "src_" + id, RunId = id, Ordinal = 0, Url = "https://h.example/" + id, Domain = "h.example", Status = ResearchSourceStatus.Fetched, Sha256 = sha });
        if (opportunity)
        {
            _research.RecordOpportunity(new ResearchOpportunity(id, Stamp(createdDaysAgo), 1, 0, ["h.example"]));
        }
    }

    private string WriteQuarantine(string name, int ageDays)
    {
        Directory.CreateDirectory(QuarantineDirectory);
        var path = Path.Combine(QuarantineDirectory, name);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, Now.AddDays(-ageDays).UtcDateTime);
        return path;
    }

    private void SeedAll(out string[] oldFiles, out string[] keptFiles)
    {
        SeedRun("old_completed", ResearchStatus.Completed, 120, OldSha, opportunity: true);
        SeedRun("old_failed", ResearchStatus.Failed, 100, null);
        SeedRun("recent_completed", ResearchStatus.Completed, 10, KeptSha, opportunity: true);
        oldFiles =
        [
            WriteQuarantine(OldSha + ".bin", 120),
            WriteQuarantine(OldSha + ".json", 120),
            WriteQuarantine(OrphanSha + ".bin", 150),
            WriteQuarantine(Guid.NewGuid().ToString("n") + ".part", 150),
        ];
        keptFiles =
        [
            WriteQuarantine(KeptSha + ".bin", 200), // old, but referenced by a remaining source row
            WriteQuarantine(NewSha + ".bin", 5), // not older than the cutoff
        ];
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private int Count(string table)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, ResearchStore.DatabaseFileName) }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Describe_lists_research_as_managed_with_a_default_of_90_days_and_an_italian_explanation()
    {
        var category = NewCenter().Describe().Categories.Single(c => c.Id == "research");

        Assert.True(RetentionCategories.IsManaged(RetentionCategories.Research));
        Assert.Equal("Ricerche web", category.Title);
        Assert.Contains("90 giorni", category.Spiegazione, StringComparison.Ordinal);
        Assert.Contains("quarantena", category.Spiegazione, StringComparison.Ordinal);
        var days = category.Fields.Single();
        Assert.Equal(("research.days", 90, 90, 1, 3650, true), (days.Id, days.Value, days.Default, days.Min, days.Max, days.Nullable));
        Assert.Equal(90, RetentionSettings.Defaults.Research.Days);
    }

    [Fact]
    public void Purge_RemovesOnlyOldFinishedData()
    {
        SeedAll(out var oldFiles, out var keptFiles);
        var center = NewCenter();
        var cutoff = Now.AddDays(-90);

        var dry = center.Purge(RetentionCategories.Research, cutoff, dryRun: true);

        Assert.Null(dry.ErrorCode);
        Assert.Equal(2 + 4, dry.MatchedCount);
        Assert.Equal(3, Count("research_runs"));
        Assert.All(oldFiles.Concat(keptFiles), path => Assert.True(File.Exists(path)));

        var real = center.Purge(RetentionCategories.Research, cutoff, dryRun: false);

        Assert.Null(real.ErrorCode);
        Assert.Equal(6, real.DeletedCount);
        Assert.Equal(["recent_completed"], ReadRunIds());
        Assert.Equal(["src_recent_completed"], ReadSourceIds());
        Assert.Equal(1, Count("research_opportunities"));
        Assert.All(oldFiles, path => Assert.False(File.Exists(path)));
        Assert.All(keptFiles, path => Assert.True(File.Exists(path)));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "retention.purged" && r.Detail.Contains("research", StringComparison.Ordinal));
    }

    [Fact]
    public void Purge_RemovesFinishedRowsButNeverTouchesARunningRun()
    {
        SeedRun("old_completed", ResearchStatus.Completed, 120, OldSha);
        SeedRun("old_running", ResearchStatus.Running, 200, RunningSha);

        var real = NewCenter().Purge(RetentionCategories.Research, Now.AddDays(-90), dryRun: false);

        Assert.Equal(1, real.DeletedCount);
        Assert.Equal(["old_running"], ReadRunIds());
        Assert.Equal(["src_old_running"], ReadSourceIds());
    }

    [Fact]
    public void Purge_WithRunningRun_KeepsItsFiles()
    {
        SeedRun("old_completed", ResearchStatus.Completed, 120, OldSha);
        SeedRun("live", ResearchStatus.Running, 0, null);
        var files = new[]
        {
            WriteQuarantine(Guid.NewGuid().ToString("n") + ".part", 0), // temp file of the fetch in flight
            WriteQuarantine(NewSha + ".bin", 0), // moved into place, its row not linked yet
            WriteQuarantine(OrphanSha + ".json", 0),
            WriteQuarantine(OldSha + ".bin", 150), // old and unreferenced, but a run is in flight: the sweep waits
        };

        // The owner approves a purge with the cutoff at "now" while a run is fetching.
        var dry = NewCenter().Purge(RetentionCategories.Research, Now, dryRun: true);
        var real = NewCenter().Purge(RetentionCategories.Research, Now, dryRun: false);

        Assert.Equal(1, dry.MatchedCount);
        Assert.Equal(1, real.DeletedCount);
        Assert.Equal(["live"], ReadRunIds());
        Assert.All(files, path => Assert.True(File.Exists(path)));

        // Once nothing is in flight the old unreferenced file goes, a young temp file still stays.
        Assert.True(_research.UpdateState("live", ResearchStatus.Completed, ResearchPhase.Done, null, Stamp(0)));
        File.SetLastWriteTimeUtc(files[0], Now.AddMinutes(-10).UtcDateTime); // below the cutoff but younger than one hour
        var later = NewCenter().Purge(RetentionCategories.Research, Now, dryRun: false);

        Assert.True(later.DeletedCount >= 1);
        Assert.False(File.Exists(files[3]));
        Assert.True(File.Exists(files[0]));
    }

    [Fact]
    public void Purge_IsRefusedDuringAnEmergencyAndDeletesNothing()
    {
        SeedAll(out var oldFiles, out _);
        _emergency = true;

        var result = NewCenter().Purge(RetentionCategories.Research, Now.AddDays(-90), dryRun: false);

        Assert.Equal(RetentionErrors.Emergency, result.ErrorCode);
        Assert.Equal(3, Count("research_runs"));
        Assert.All(oldFiles, path => Assert.True(File.Exists(path)));
    }

    [Fact]
    public void Purge_IgnoresNonRegularAndNestedQuarantineEntries()
    {
        SeedAll(out _, out _);
        var nested = Path.Combine(QuarantineDirectory, "nested");
        Directory.CreateDirectory(nested);
        var nestedFile = Path.Combine(nested, OldSha + ".bin");
        File.WriteAllText(nestedFile, "x");
        File.SetLastWriteTimeUtc(nestedFile, Now.AddDays(-300).UtcDateTime);

        NewCenter().Purge(RetentionCategories.Research, Now.AddDays(-90), dryRun: false);

        Assert.True(File.Exists(nestedFile));
    }

    [Fact]
    public void Purge_WithoutAQuarantineFolderStillDeletesRows()
    {
        SeedRun("old_completed", ResearchStatus.Completed, 120, OldSha);

        var result = NewCenter().Purge(RetentionCategories.Research, Now.AddDays(-90), dryRun: false);

        Assert.Equal(1, result.DeletedCount);
        Assert.Empty(ReadRunIds());
    }

    [Fact]
    public void TheAutomaticRun_AppliesTheProductionDefaultOf90DaysAndKeepsEverythingWhenTheLimitIsCleared()
    {
        SeedAll(out var oldFiles, out _);
        var center = NewCenter();

        Assert.Equal(90, _settings.Current.Research.Days);
        var summary = center.RunAutomatic();

        Assert.Equal(6, summary.ResearchDeleted);
        Assert.Equal(["recent_completed"], ReadRunIds());
        Assert.All(oldFiles, path => Assert.False(File.Exists(path)));

        SeedRun("old_again", ResearchStatus.Completed, 300, null);
        _settings.Save(RetentionSettings.Defaults with { Research = new ResearchRetention(null) });

        Assert.Equal(0, center.RunAutomatic().ResearchDeleted);
        Assert.Contains("old_again", ReadRunIds());
    }

    [Fact]
    public void ARetentionFileWrittenBeforeTheResearchSectionLoadsWithTheDefault()
    {
        File.WriteAllText(
            _paths.RetentionSettingsPath,
            """{"events":{"days":45,"max_total_mb":200},"agent_activity":{"max_groups":100,"max_runs_per_group":50},"failure_memory":{"days":180,"max_rows":10000},"coding_tasks":{"terminal_days":null},"memory":{"summary_days":null},"agent_messages":{"days":30}}""");

        var reloaded = new RetentionSettingsStore(_paths);

        Assert.Null(reloaded.LoadError);
        Assert.Equal(90, reloaded.Current.Research.Days);
        Assert.Equal(30, reloaded.Current.AgentMessages.Days);
    }

    private string[] ReadRunIds() => ReadColumn(sources: false);

    private string[] ReadSourceIds() => ReadColumn(sources: true);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private string[] ReadColumn(bool sources)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, ResearchStore.DatabaseFileName) }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sources ? "SELECT id FROM research_sources ORDER BY id;" : "SELECT id FROM research_runs ORDER BY id;";
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return [.. values];
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
