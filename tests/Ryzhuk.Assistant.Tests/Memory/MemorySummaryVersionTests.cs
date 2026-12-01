using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Retention;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMARCH1B (spec D6, never delete): a new summary of a conversation is a new VERSION of the same record (id stable, the old text in
/// the history), and memory retention makes old summaries dormant instead of deleting them: hidden from the prompt and the latest
/// summary, still found by the text index, snapshots kept, a second run changes nothing. Real store, ledger and retention centre in a
/// temp directory, production default settings, no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MemorySummaryVersionTests : IDisposable
{
    private const string Correlation = "corr-summary-version";
    private const string Marker = "SENTINEL-SUMMARY-77d1e0";
    private const string OldStamp = "2026-01-01T00:00:00.0000000+00:00";
    private const string NewStamp = "2026-03-01T00:00:00.0000000+00:00";
    private static readonly DateTimeOffset Now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly ChatRig _rig = new();
    private readonly FixedClock _clock = new(Now);
    private readonly RetentionSettingsStore _settings;

    public MemorySummaryVersionTests()
    {
        _settings = new RetentionSettingsStore(_rig.Paths);
    }

    public void Dispose() => _rig.Dispose();

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static MemoryItem Summary(string id, string text, string source, string stamp) =>
        new(id, MemoryKinds.SessionSummary, text, "Ripresa", null, null, source, stamp, stamp);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private string? ScalarText(string sql, string id)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private long Count(string table) => long.Parse(ScalarText("SELECT COUNT(*) FROM " + table, string.Empty)!, CultureInfo.InvariantCulture);

    private (long Items, long History, long Snapshots, long Embeddings) Counts() =>
        (Count("memory_items"), Count("memory_item_history"), Count("memory_snapshots"), Count("memory_embeddings"));

    private RetentionCenter NewCenter()
    {
        var root = _rig.Paths.RootDirectory;
        var activityPath = Path.Combine(root, "agent-activity.db");
        var activity = new SqliteAgentActivityStore(activityPath, _clock, _settings);
        var options = new AgentActivityOptions { DatabasePath = activityPath, PriceListPath = Path.Combine(root, "agent-pricing.json") };
        var events = new EventLogStore(_rig.Paths.EventsDirectory, CodingTaskRedactor.Default, clock: _clock, retention: _settings);
        var failures = new FailureMemoryStore(_rig.Paths, CodingTaskRedactor.Default, null, _clock, _settings);
        var tasks = new SqliteCodingTaskStore(_rig.Paths, _clock);
        return new RetentionCenter(_settings, events, activity, failures, tasks, _rig.MemoryStore, new CodingTaskPaths(_rig.Paths), _rig.Audit, new AssistantEventBus(), () => false, options, _clock);
    }

    private MemoryItem SeedOldSummaryAndDecision(out MemoryItem decision)
    {
        var summary = Summary("mem-0000000000a1", "Riassunto perché " + Marker, "chat:c1", OldStamp);
        _rig.MemoryStore.ReplaceSummary(summary);
        decision = new MemoryItem("mem-0000000000a2", MemoryKinds.Decision, "Decisione " + Marker, "Motivo", null, null, "owner", OldStamp, OldStamp);
        _rig.MemoryStore.Insert(decision);
        return summary;
    }

    [Fact]
    public void ReplaceSummary_SameConversation_KeepsIdAndAddsHistoryVersion()
    {
        var first = Summary("mem-0000000000b1", "Riassunto uno", "chat:c1", OldStamp);
        _rig.MemoryStore.ReplaceSummary(first);

        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000b2", "Riassunto due", "chat:c1", NewStamp));

        Assert.Equal(1, Count("memory_items"));
        Assert.Null(_rig.MemoryStore.Get("mem-0000000000b2"));
        var kept = _rig.MemoryStore.Get(first.Id)!;
        Assert.Equal("Riassunto due", kept.Text);
        Assert.Equal(NewStamp, kept.UpdatedAt);
        Assert.Equal(NewStamp, kept.ValidFrom);
        Assert.Equal(OldStamp, kept.CreatedAt);
        var version = Assert.Single(_rig.MemoryStore.History(first.Id));
        Assert.Equal("Riassunto uno", version.Text);
    }

    [Fact]
    public void ReplaceSummary_TaggedAndUntaggedSource_SameSlot()
    {
        // The tag is part of the source, but a conversation still has ONE summary: the tagged and the untagged form are the same slot.
        var tagged = Summary("mem-0000000000b3", "Riassunto taggato", MemoryTrust.Tag("chat:c1"), OldStamp);
        _rig.MemoryStore.ReplaceSummary(tagged);

        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000b4", "Riassunto pulito", "chat:c1", NewStamp));

        Assert.Equal(1, Count("memory_items"));
        var kept = _rig.MemoryStore.Get(tagged.Id)!;
        Assert.Equal("Riassunto pulito", kept.Text);
        Assert.Equal("chat:c1", kept.Source);
        Assert.Single(_rig.MemoryStore.History(tagged.Id));
    }

    [Fact]
    public void ReplaceSummary_DormantSummary_RevivesActiveSameId()
    {
        var first = Summary("mem-0000000000b5", "Riassunto dormiente", "chat:c1", OldStamp);
        _rig.MemoryStore.ReplaceSummary(first);
        Assert.Equal(1, _rig.MemoryStore.MarkSummariesDormantBefore(Now));
        Assert.Equal(MemoryStates.Dormant, _rig.MemoryStore.GetIncludingArchived(first.Id)!.State);

        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000b6", "Riassunto rivissuto", "chat:c1", NewStamp));

        Assert.Equal(1, Count("memory_items"));
        var revived = _rig.MemoryStore.Get(first.Id)!;
        Assert.Equal(MemoryStates.Active, revived.State);
        Assert.Equal("Riassunto rivissuto", revived.Text);
        Assert.Null(ScalarText("SELECT prior_state FROM memory_items WHERE id = $id", first.Id));
        Assert.Equal(first.Id, _rig.MemoryStore.LatestSummary()!.Id);
    }

    [Fact]
    public void ReplaceSummary_OnlyArchivedExists_InsertsNewRow_ArchivedUntouched()
    {
        var archived = Summary("mem-0000000000b7", "Riassunto archiviato " + Marker, "chat:c1", OldStamp);
        _rig.MemoryStore.ReplaceSummary(archived);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive(archived.Id, ChatRig.Owner, Correlation).Outcome);
        var historyBefore = _rig.MemoryStore.History(archived.Id);
        var rowBefore = _rig.MemoryStore.GetIncludingArchived(archived.Id);

        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000b8", "Riassunto nuovo", "chat:c1", NewStamp));

        Assert.Equal(2, Count("memory_items"));
        Assert.Equal(rowBefore!.Text, _rig.MemoryStore.GetIncludingArchived(archived.Id)!.Text);
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(archived.Id)!.State);
        Assert.Equal(historyBefore, _rig.MemoryStore.History(archived.Id));
        Assert.Equal("mem-0000000000b8", _rig.MemoryStore.LatestSummary()!.Id);
    }

    [Fact]
    public void ReplaceSummary_OnlyInvalidatedExists_InsertsNewVisibleRow_InvalidatedUntouched()
    {
        var invalidated = Summary("mem-0000000000bc", "Riassunto invalidato", "chat:c1", OldStamp);
        _rig.MemoryStore.ReplaceSummary(invalidated);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Invalidate(invalidated.Id, ChatRig.Owner, Correlation).Outcome);
        var historyBefore = _rig.MemoryStore.History(invalidated.Id);

        var stored = _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000bd", "Riassunto nuovo", "chat:c1", NewStamp));

        Assert.Equal(2, Count("memory_items"));
        Assert.Equal("mem-0000000000bd", stored.Id);
        Assert.Equal("Riassunto nuovo", _rig.MemoryStore.LatestSummary()!.Text);
        Assert.Equal("Riassunto nuovo", Assert.Single(_rig.MemoryStore.List(MemoryKinds.SessionSummary)).Text);
        Assert.Equal("Riassunto invalidato", _rig.MemoryStore.Get(invalidated.Id, includeInvalidated: true)!.Text);
        Assert.NotNull(ScalarText("SELECT invalidated_at FROM memory_items WHERE id = $id", invalidated.Id));
        Assert.Equal(historyBefore, _rig.MemoryStore.History(invalidated.Id));
    }

    [Fact]
    public void ReplaceSummary_RowCountsNonDecreasing()
    {
        var before = Counts();
        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000b9", "Uno", "chat:c1", OldStamp));
        var afterFirst = Counts();
        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000ba", "Due", "chat:c1", NewStamp));
        var afterSecond = Counts();
        _rig.MemoryStore.ReplaceSummary(Summary("mem-0000000000bb", "Altra", "chat:c2", NewStamp));
        var afterOther = Counts();

        Assert.True(afterFirst.Items >= before.Items && afterFirst.History >= before.History && afterFirst.Snapshots >= before.Snapshots && afterFirst.Embeddings >= before.Embeddings);
        Assert.True(afterSecond.Items >= afterFirst.Items && afterSecond.History >= afterFirst.History && afterSecond.Snapshots >= afterFirst.Snapshots && afterSecond.Embeddings >= afterFirst.Embeddings);
        Assert.True(afterOther.Items >= afterSecond.Items && afterOther.History >= afterSecond.History && afterOther.Snapshots >= afterSecond.Snapshots && afterOther.Embeddings >= afterSecond.Embeddings);
        Assert.Equal(1, afterSecond.History - afterFirst.History);
    }

    [Fact]
    public void Retention_MarksSummariesDormant_NeverDeletes_DecisionsUntouched()
    {
        var summary = SeedOldSummaryAndDecision(out var decision);
        var before = Counts();
        var center = NewCenter();

        var purge = center.Purge(RetentionCategories.Memory, Now.AddDays(-30), dryRun: false);

        Assert.Null(purge.ErrorCode);
        Assert.Equal(1, purge.DeletedCount);
        Assert.Equal(before, Counts());
        var dormant = _rig.MemoryStore.GetIncludingArchived(summary.Id)!;
        Assert.Equal(MemoryStates.Dormant, dormant.State);
        Assert.Equal(summary.Text, dormant.Text);
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.Get(decision.Id)!.State);
        Assert.Equal(MemoryStates.Active, MemoryStatesOf(decision.Id));
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.GetIncludingArchived(decision.Id)!.State);
    }

    private string MemoryStatesOf(string id) => ScalarText("SELECT state FROM memory_items WHERE id = $id", id)!;

    [Fact]
    public async Task Retention_DormantSummary_NotInPromptOrLatestSummary_ButInFts()
    {
        var summary = SeedOldSummaryAndDecision(out _);
        Assert.Contains(Marker, _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        _rig.MemoryStore.MarkSummariesDormantBefore(Now.AddDays(-30));

        Assert.Null(_rig.MemoryStore.LatestSummary());
        Assert.DoesNotContain("Riassunto", _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        Assert.DoesNotContain("Riassunto", await _rig.Memory.BuildPromptBlockAsync("Riassunto", CancellationToken.None), StringComparison.Ordinal);
        // The raw text index still holds it ("perche" finds "perché"): /memories/search arrives with MEMARCH1D.
        Assert.Equal(summary.Id, FtsHit("perche"));
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal and the word is a bound parameter.")]
    private string? FtsHit(string word)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM memory_fts WHERE memory_fts MATCH $match";
        command.Parameters.AddWithValue("$match", "\"" + word + "\"");
        return command.ExecuteScalar() as string;
    }

    [Fact]
    public void Retention_SnapshotsOfOldSummaries_Kept()
    {
        var summary = SeedOldSummaryAndDecision(out _);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(summary.Id, new MemoryPatchRequest("Riassunto corretto " + Marker, null, null), ChatRig.Owner, Correlation).Outcome);
        var snapshots = _rig.MemoryStore.ListSnapshots().Select(s => s.Id).ToList();
        Assert.Single(snapshots);

        // The correction dates from the real clock, so the centre's clock and the cutoff sit after it.
        Assert.Null(NewCenter().Purge(RetentionCategories.Memory, Now.AddDays(-30), dryRun: false).ErrorCode);

        Assert.Equal(snapshots, _rig.MemoryStore.ListSnapshots().Select(s => s.Id).ToList());
        Assert.Equal(MemoryStates.Dormant, _rig.MemoryStore.GetIncludingArchived(summary.Id)!.State);
    }

    [Fact]
    public void Retention_RunTwice_NoFurtherChange()
    {
        var summary = SeedOldSummaryAndDecision(out _);
        var cutoff = Now.AddDays(-30);
        Assert.Equal(1, _rig.MemoryStore.CountSummariesUpdatedBefore(cutoff));
        Assert.Equal(1, _rig.MemoryStore.MarkSummariesDormantBefore(cutoff));
        var counts = Counts();
        var row = _rig.MemoryStore.GetIncludingArchived(summary.Id);
        var prior = ScalarText("SELECT prior_state FROM memory_items WHERE id = $id", summary.Id);

        Assert.Equal(0, _rig.MemoryStore.CountSummariesUpdatedBefore(cutoff));
        Assert.Equal(0, _rig.MemoryStore.MarkSummariesDormantBefore(cutoff));

        Assert.Equal(counts, Counts());
        Assert.Equal(row, _rig.MemoryStore.GetIncludingArchived(summary.Id));
        Assert.Equal(MemoryStates.Active, prior);
        Assert.Equal(prior, ScalarText("SELECT prior_state FROM memory_items WHERE id = $id", summary.Id));
    }

    [Fact]
    public void Retention_AuditRecordHasDormantCountNoText()
    {
        SeedOldSummaryAndDecision(out _);
        _settings.Save(RetentionSettings.Defaults with { Memory = new MemoryRetention(30) });

        var run = NewCenter().RunAutomatic();

        Assert.Equal(1, run.MemorySummariesDormant);
        var record = Assert.Single(_rig.AuditOf("retention.applied"));
        Assert.Contains("\"memory_summaries_dormant\":1", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("memory_summaries_deleted", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Riassunto", record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, string.Join("\n", _rig.Audit.ReadAll().Select(r => r.Detail)), StringComparison.Ordinal);
    }
}
