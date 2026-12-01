using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMARCH1A2 (spec D6, never delete): Forget archives. The record leaves list, get, search, prompt and the latest summary, but its
/// row, history, snapshots and vector stay; every other operation on it is NotFound; only the owner can forget; two racing forgets
/// give exactly one Ok; the interim guards keep an archived summary out of retention and summary replacement.
/// Real store and audit ledger in a temp directory, production default <see cref="MemorySettings"/>, no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MemoryArchiveTests : IDisposable
{
    private const string Correlation = "corr-archive-test";
    private const string Marker = "SENTINEL-ARCHIVE-3c9a41";
    private const string OldStamp = "2026-01-01T00:00:00.0000000+00:00";

    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    public static TheoryData<string> Operations => new() { "update", "promote", "invalidate", "history", "archive" };

    private MemoryItem Add(string kind, string text, string? preferenceClass = null)
    {
        var result = _rig.Memory.Create(new MemoryCreateRequest(kind, text, "Motivo " + Marker, null, preferenceClass), ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private long Scalar(string sql, string? id = null)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id ?? "");
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private (long Items, long History, long Snapshots, long Embeddings) Counts() => (
        Scalar("SELECT COUNT(*) FROM memory_items"),
        Scalar("SELECT COUNT(*) FROM memory_item_history"),
        Scalar("SELECT COUNT(*) FROM memory_snapshots"),
        Scalar("SELECT COUNT(*) FROM memory_embeddings"));

    private static MemoryItem OldSummary(string id, string source) =>
        new(id, MemoryKinds.SessionSummary, "Riassunto " + Marker, "ripresa", null, null, source, OldStamp, OldStamp);

    [Fact]
    public async Task Forget_ArchivesAndHides_FromListGetSearchPromptLatestSummary()
    {
        var rule = Add(MemoryKinds.Preference, "Regola " + Marker, PreferenceClasses.Regola);
        _rig.MemoryStore.Insert(OldSummary("mem-aaaaaaaaaaaa", "chat:c1"));
        Assert.Equal("mem-aaaaaaaaaaaa", _rig.MemoryStore.LatestSummary()!.Id);

        var forgotRule = _rig.Memory.Archive(rule.Id, ChatRig.Owner, Correlation);
        var forgotSummary = _rig.Memory.Archive("mem-aaaaaaaaaaaa", ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.Ok, forgotRule.Outcome);
        Assert.Equal(MemoryOutcome.Ok, forgotSummary.Outcome);
        Assert.Equal(rule.Id, forgotRule.Item!.Id);
        Assert.Equal(MemoryStates.Archived, forgotRule.Item.State);
        Assert.Matches("^snap-[0-9a-f]{12}$", forgotRule.SnapshotId);
        Assert.Null(_rig.MemoryStore.Get(rule.Id));
        Assert.Null(_rig.MemoryStore.Get(rule.Id, includeInvalidated: true));
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(rule.Id)!.State);
        Assert.Empty(_rig.MemoryStore.List());
        Assert.Null(_rig.MemoryStore.LatestSummary());
        Assert.DoesNotContain(Marker, _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, await _rig.Memory.BuildPromptBlockAsync("regola " + Marker, CancellationToken.None), StringComparison.Ordinal);
        var search = await _rig.Memory.SearchAsync("regola " + Marker, null, ChatRig.Owner, Correlation, CancellationToken.None);
        Assert.Empty(search.Hits!);
        var snapshot = Assert.Single(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!, s => s.Id == forgotRule.SnapshotId);
        Assert.Equal(MemorySnapshotOperations.Archive, snapshot.Operation);
    }

    [Fact]
    public void Forget_KeepsItemHistorySnapshotsAndEmbedding_RowCountsNonDecreasing()
    {
        var item = Add(MemoryKinds.Decision, "Prima " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        _rig.MemoryStore.SaveEmbedding(item.Id, "test-embedder", "hash", [0.5f, 0.25f]);
        var before = Counts();
        Assert.True(before.History > 0 && before.Snapshots > 0 && before.Embeddings > 0);

        var result = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        var after = Counts();
        Assert.Equal(before.Items, after.Items);
        Assert.Equal(before.History, after.History);
        Assert.Equal(before.Embeddings, after.Embeddings);
        Assert.Equal(before.Snapshots + 1, after.Snapshots);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_items WHERE id = $id AND state = 'archived' AND prior_state = 'active'", item.Id));
        Assert.Single(_rig.MemoryStore.History(item.Id));
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void ArchivedRecord_EveryServiceOperation_NotFoundAndAudited(string operation)
    {
        var item = Add(MemoryKinds.Preference, "Da dimenticare " + Marker, PreferenceClasses.Ipotesi);
        // History rows exist: a read that trusts them (instead of the item state) would answer Ok for the archived id.
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda " + Marker, null, null), ChatRig.Owner, "corr-h").Outcome);
        Assert.NotEmpty(_rig.MemoryStore.History(item.Id));
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation).Outcome);
        var before = Counts();
        var okBefore = _rig.Audit.ReadAll().Count(r => r.Outcome == "ok");

        // The owner gets NotFound and nothing changes; a refused origin is Denied and the refusal is audited with the id only.
        var (owner, other, action) = operation switch
        {
            "update" => (Outcome(_rig.Memory.Update(item.Id, new MemoryPatchRequest("Nuovo " + Marker, null, null), ChatRig.Owner, "corr-o")), Outcome(_rig.Memory.Update(item.Id, new MemoryPatchRequest("Nuovo", null, null), ChatRig.Untrusted, "corr-x")), "memory.updated"),
            "promote" => (Outcome(_rig.Memory.Promote(item.Id, PreferenceClasses.Regola, ChatRig.Owner, "corr-o")), Outcome(_rig.Memory.Promote(item.Id, PreferenceClasses.Regola, ChatRig.Untrusted, "corr-x")), "memory.promoted"),
            "invalidate" => (Outcome(_rig.Memory.Invalidate(item.Id, ChatRig.Owner, "corr-o")), Outcome(_rig.Memory.Invalidate(item.Id, ChatRig.Untrusted, "corr-x")), "memory.invalidated"),
            "history" => (_rig.Memory.History(item.Id, ChatRig.Owner, "corr-o").Outcome, _rig.Memory.History(item.Id, ChatRig.Untrusted, "corr-x").Outcome, "memory.history_read"),
            _ => (Outcome(_rig.Memory.Archive(item.Id, ChatRig.Owner, "corr-o")), Outcome(_rig.Memory.Archive(item.Id, ChatRig.Untrusted, "corr-x")), "memory.archived"),
        };

        Assert.Equal(MemoryOutcome.NotFound, owner);
        Assert.Equal(MemoryOutcome.Denied, other);
        Assert.Equal(before, Counts());
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(item.Id)!.State);
        Assert.Equal(okBefore, _rig.Audit.ReadAll().Count(r => r.Outcome == "ok"));
        var deny = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == action && r.Outcome == "deny" && r.Detail.Contains("corr-x", StringComparison.Ordinal));
        Assert.Contains("id=" + item.Id, deny.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    private static MemoryOutcome Outcome(MemoryResult result) => result.Outcome;

    [Fact]
    public void Forget_NonOwnerOrigin_403_NothingChanged()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        var before = Counts();

        var denied = _rig.Memory.Archive(item.Id, ChatRig.Untrusted, "corr-deny");

        Assert.Equal(MemoryOutcome.Denied, denied.Outcome);
        Assert.Null(denied.SnapshotId);
        Assert.Equal(before, Counts());
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.Get(item.Id)!.State);
        Assert.Contains(_rig.Audit.ReadAll(), r => r.Action == "memory.archived" && r.Outcome == "deny" && r.Detail.Contains("id=" + item.Id, StringComparison.Ordinal));
        Assert.DoesNotContain(Marker, TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Forget_TwoConcurrentCalls_ExactlyOneOk()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = Enumerable.Range(0, 16)
            .Select(i => Task.Run(async () =>
            {
                await gate.Task;
                return _rig.Memory.Archive(item.Id, ChatRig.Owner, "corr-race-" + i).Outcome;
            }))
            .ToArray();

        gate.SetResult();
        var outcomes = await Task.WhenAll(workers);

        Assert.Equal(1, outcomes.Count(o => o == MemoryOutcome.Ok));
        Assert.Equal(15, outcomes.Count(o => o == MemoryOutcome.NotFound));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE item_id = $id AND operation = 'archive'", item.Id));
        Assert.Equal(1, _rig.Audit.ReadAll().Count(r => r.Action == "memory.archived" && r.Outcome == "ok"));
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(item.Id)!.State);
    }

    [Fact]
    public void InterimGuard_RetentionAndSummaryReplacement_KeepArchivedRows()
    {
        _rig.MemoryStore.Insert(OldSummary("mem-aaaaaaaaaaaa", "chat:c1"));
        _rig.MemoryStore.Insert(OldSummary("mem-bbbbbbbbbbbb", "chat:c2"));
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive("mem-aaaaaaaaaaaa", ChatRig.Owner, Correlation).Outcome);
        var snapshotsBefore = Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE item_id = $id", "mem-aaaaaaaaaaaa");
        Assert.Equal(1, snapshotsBefore);
        var cutoff = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        // Only the active old summary is counted and made dormant; the archived one is neither.
        Assert.Equal(1, _rig.MemoryStore.CountSummariesUpdatedBefore(cutoff));
        Assert.Equal(1, _rig.MemoryStore.MarkSummariesDormantBefore(cutoff));

        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived("mem-aaaaaaaaaaaa")!.State);
        Assert.Equal(snapshotsBefore, Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE item_id = $id", "mem-aaaaaaaaaaaa"));
        Assert.Equal(MemoryStates.Dormant, _rig.MemoryStore.GetIncludingArchived("mem-bbbbbbbbbbbb")!.State);

        // A new summary of the same conversation does not take the archived one with it.
        var fresh = new MemoryItem("mem-cccccccccccc", MemoryKinds.SessionSummary, "Nuovo", "ripresa", null, null, "chat:c1", OldStamp, OldStamp);
        _rig.MemoryStore.ReplaceSummary(fresh);

        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived("mem-aaaaaaaaaaaa")!.State);
        Assert.Equal("mem-cccccccccccc", _rig.MemoryStore.LatestSummary()!.Id);
    }
}
