using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMARCH1C (spec D6, never delete): a snapshot restore marks the snapshot consumed instead of deleting it, removes no row of any
/// memory table, writes a history version only when the value really changes, and re-inserts only what a pre-D6 hard delete took away;
/// restoring from the archive brings back the prior state, owner only. Real store and audit ledger in a temp directory, production
/// default <see cref="MemorySettings"/>, no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MemoryRestoreNoDeleteTests : IDisposable
{
    private const string Correlation = "corr-restore-test";
    private const string Marker = "SENTINEL-RESTORE-8d2f64";

    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private MemoryItem Add(string kind, string text, string? preferenceClass = null)
    {
        var result = _rig.Memory.Create(new MemoryCreateRequest(kind, text, "Motivo " + Marker, null, preferenceClass), ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private long Scalar(string sql, string? id = null, string? snapshot = null)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id ?? "");
        command.Parameters.AddWithValue("$snapshot", snapshot ?? "");
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private (long Items, long History, long Snapshots, long Embeddings) Counts() => (
        Scalar("SELECT COUNT(*) FROM memory_items"),
        Scalar("SELECT COUNT(*) FROM memory_item_history"),
        Scalar("SELECT COUNT(*) FROM memory_snapshots"),
        Scalar("SELECT COUNT(*) FROM memory_embeddings"));

    private string ArchiveItem(MemoryItem item)
    {
        var archived = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, archived.Outcome);
        return archived.SnapshotId!;
    }

    [Fact]
    public void RestoreSnapshot_MarksConsumed_NoRowRemoved_AllTables()
    {
        var item = Add(MemoryKinds.Decision, "Prima " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        _rig.MemoryStore.SaveEmbedding(item.Id, "test-embedder", "hash", [0.5f, 0.25f]);
        var snapshotId = ArchiveItem(item);
        var before = Counts();
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE id = $snapshot AND consumed_at IS NOT NULL", snapshot: snapshotId));

        var restored = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        var after = Counts();
        Assert.Equal(before.Items, after.Items);
        Assert.Equal(before.History, after.History);
        Assert.Equal(before.Embeddings, after.Embeddings);
        Assert.Equal(before.Snapshots + 1, after.Snapshots); // the undo snapshot is new, the consumed one stays
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE id = $snapshot AND consumed_at IS NOT NULL", snapshot: snapshotId));
        Assert.DoesNotContain(_rig.MemoryStore.ListSnapshots(), s => s.Id == snapshotId);
        Assert.False(_rig.MemoryStore.HasSnapshot(snapshotId));
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.Get(item.Id)!.State);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM memory_items WHERE id = $id AND prior_state IS NOT NULL", item.Id));
    }

    [Fact]
    public void RestoreSnapshot_ReplacedValueBecomesHistoryVersion()
    {
        var item = Add(MemoryKinds.Preference, "Valore vecchio " + Marker, PreferenceClasses.Ipotesi);
        var patched = _rig.Memory.Update(item.Id, new MemoryPatchRequest("Valore nuovo " + Marker, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-patch");
        Assert.Equal(MemoryOutcome.Ok, patched.Outcome);
        var historyBefore = _rig.MemoryStore.History(item.Id);

        var restored = _rig.Memory.RestoreSnapshot(patched.SnapshotId!, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Equal("Valore vecchio " + Marker, restored.Item!.Text);
        var history = _rig.MemoryStore.History(item.Id);
        Assert.Equal(historyBefore.Count + 1, history.Count);
        Assert.Contains(history, h => h.Text == "Valore nuovo " + Marker && h.PreferenceClass == PreferenceClasses.Regola);
        Assert.Contains(historyBefore, h => history.Contains(h));
    }

    [Fact]
    public void RestoreSnapshot_SameValue_WritesNoVersion()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Decisione corretta " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        var history = _rig.MemoryStore.History(item.Id);
        var snapshotId = ArchiveItem(item);

        var restored = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Equal(history, _rig.MemoryStore.History(item.Id));
        Assert.Equal(MemoryStates.Active, restored.Item!.State);
    }

    [Fact]
    public void RestoreSnapshot_SecondRestore_NotFound()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        var snapshotId = ArchiveItem(item);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-1").Outcome);
        var before = Counts();

        var again = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-2");

        Assert.Equal(MemoryOutcome.NotFound, again.Outcome);
        Assert.Equal(before, Counts());
    }

    [Fact]
    public void RestoreSnapshot_TwoConcurrent_ExactlyOneWins()
    {
        const int Workers = 16;
        var item = Add(MemoryKinds.Decision, "Concorrente " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Concorrente due " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        var history = _rig.MemoryStore.History(item.Id);
        var snapshotId = ArchiveItem(item);
        using var start = new ManualResetEventSlim(false);
        var outcomes = new MemoryOutcome[Workers];
        var threads = Enumerable.Range(0, Workers).Select(i => new Thread(() =>
        {
            start.Wait();
            outcomes[i] = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-race-" + i).Outcome;
        })).ToList();
        threads.ForEach(t => t.Start());

        start.Set();
        threads.ForEach(t => Assert.True(t.Join(TimeSpan.FromSeconds(60))));

        Assert.Single(outcomes, o => o == MemoryOutcome.Ok);
        Assert.All(outcomes.Where(o => o != MemoryOutcome.Ok), o => Assert.Equal(MemoryOutcome.NotFound, o));
        Assert.Equal(history, _rig.MemoryStore.History(item.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_snapshots WHERE item_id = $id AND operation = 'restore'", item.Id));
        Assert.Equal(1, _rig.Audit.ReadAll().Count(r => r.Action == "memory.snapshot_restored" && r.Outcome == "ok"));
    }

    [Fact]
    public void RestoreSnapshot_OfPreD6HardDelete_ReinsertsWithoutDuplicatingHistory()
    {
        var item = Add(MemoryKinds.Decision, "Prima " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        var before = _rig.MemoryStore.Get(item.Id)!;
        var history = _rig.MemoryStore.History(item.Id);
        var snapshotId = ArchiveItem(item);
        // A pre-D6 database: the row and its history were hard deleted (no v3 triggers exist yet), only the snapshot is left.
        Scalar("DROP TRIGGER memory_items_no_delete");
        Scalar("DROP TRIGGER memory_item_history_no_delete");
        Scalar("DELETE FROM memory_item_history WHERE item_id = $id", item.Id);
        Scalar("DELETE FROM memory_items WHERE id = $id", item.Id);
        Assert.Null(_rig.MemoryStore.GetIncludingArchived(item.Id));

        var restored = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Null(restored.SnapshotId); // nothing existed to keep as an undo snapshot
        Assert.Equal(before, restored.Item);
        Assert.Equal(history, _rig.MemoryStore.History(item.Id));

        // A second pre-D6 loss of only the row: the history that is still there is not duplicated.
        var second = ArchiveItem(item);
        Scalar("DELETE FROM memory_items WHERE id = $id", item.Id);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.RestoreSnapshot(second, ChatRig.Owner, "corr-restore-2").Outcome);
        Assert.Equal(history, _rig.MemoryStore.History(item.Id));
    }

    [Fact]
    public void RestoreSnapshot_OfAnUndoSnapshotOfArchivedRow_ThenRestoreArchived_UsesActiveFallback()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        var archiveSnapshot = ArchiveItem(item);
        var restored = _rig.Memory.RestoreSnapshot(archiveSnapshot, ChatRig.Owner, "corr-1");
        var undoId = restored.SnapshotId!; // keeps the row as it was: archived
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.RestoreSnapshot(undoId, ChatRig.Owner, "corr-2").Outcome);
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(item.Id)!.State);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_items WHERE id = $id AND prior_state IS NULL", item.Id));

        var back = _rig.Memory.RestoreArchived(item.Id, ChatRig.Owner, "corr-3");

        Assert.Equal(MemoryOutcome.Ok, back.Outcome);
        Assert.Equal(MemoryStates.Active, back.Item!.State);
    }

    [Fact]
    public void RestoreArchived_BringsBackPriorState_VisibleInListAndGet()
    {
        var item = Add(MemoryKinds.Preference, "Regola " + Marker, PreferenceClasses.Regola);
        Scalar("UPDATE memory_items SET state = 'dormant' WHERE id = $id", item.Id);
        ArchiveItem(item);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_items WHERE id = $id AND state = 'archived' AND prior_state = 'dormant'", item.Id));
        Assert.Null(_rig.MemoryStore.Get(item.Id, includeInvalidated: true));
        var active = Add(MemoryKinds.Decision, "Decisione " + Marker);
        ArchiveItem(active);
        Assert.DoesNotContain(_rig.MemoryStore.List(), i => i.Id == active.Id);
        var history = _rig.MemoryStore.History(item.Id);

        var back = _rig.Memory.RestoreArchived(active.Id, ChatRig.Owner, "corr-restore-active");
        Assert.Equal(MemoryOutcome.Ok, back.Outcome);
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.Get(active.Id)!.State);
        Assert.Contains(_rig.MemoryStore.List(), i => i.Id == active.Id);

        var restored = _rig.Memory.RestoreArchived(item.Id, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        Assert.Equal(MemoryStates.Dormant, restored.Item!.State);
        Assert.Equal(MemoryStates.Dormant, _rig.MemoryStore.Get(item.Id, includeInvalidated: true)!.State);
        Assert.Null(_rig.MemoryStore.Get(item.Id)); // dormant stays out of the default (valid) reads
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM memory_items WHERE id = $id AND prior_state IS NOT NULL", item.Id));
        Assert.Equal(history, _rig.MemoryStore.History(item.Id)); // a state change, not a new value
        var audit = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "memory.restored" && r.Detail.Contains("id=" + item.Id, StringComparison.Ordinal));
        Assert.Equal("ok", audit.Outcome);
        Assert.Contains("id=" + item.Id, audit.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void RestoreArchived_NotArchived_NotFound()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        var before = Counts();

        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.RestoreArchived(item.Id, ChatRig.Owner, "corr-a").Outcome);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.RestoreArchived("mem-000000000000", ChatRig.Owner, "corr-b").Outcome);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.RestoreArchived("../etc/passwd\0", ChatRig.Owner, "corr-c").Outcome);

        Assert.Equal(before, Counts());
        Assert.Equal(MemoryStates.Active, _rig.MemoryStore.Get(item.Id)!.State);
        Assert.DoesNotContain(_rig.Audit.ReadAll(), r => r.Action == "memory.restored" && r.Outcome == "ok");
    }

    [Fact]
    public void RestoreArchived_NonOwner_403_NothingChanged()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        ArchiveItem(item);
        var before = Counts();

        var denied = _rig.Memory.RestoreArchived(item.Id, ChatRig.Untrusted, "corr-deny");

        Assert.Equal(MemoryOutcome.Denied, denied.Outcome);
        Assert.Equal(before, Counts());
        Assert.Equal(MemoryStates.Archived, _rig.MemoryStore.GetIncludingArchived(item.Id)!.State);
        var deny = Assert.Single(_rig.Audit.ReadAll(), r => r.Action == "memory.restored" && r.Outcome == "deny");
        Assert.Contains("id=" + item.Id, deny.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }
}
