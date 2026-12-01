using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;
using Ryzhuk.Assistant.Tests.Policy;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMARCH1D fix round 2 (spec D6, never delete): the compensating undo of an archive or restore whose audit could not be written is a
/// compare-and-swap on the exact post-state that call wrote, never a blind state flip: two racing owner requests with an unwritable
/// ledger cannot end archived (or a forgotten item back in the prompt) with nothing audited, and a 0-row undo is not reported as undone.
/// An undone change leaves a best-effort ids-only audit entry (the ledger can have kept the record and thrown on the checkpoint).
/// Real store and temp data dir, production default <see cref="MemorySettings"/>, scripted audit ledger, no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MemoryUndoCasTests : IDisposable
{
    private const string Correlation = "corr-undo-cas";
    private const string Marker = "SENTINEL-UNDO-CAS-5b27d1";
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

    private readonly ChatRig _rig = new();
    private readonly ScriptedAudit _audit;
    private readonly MemoryService _memory;
    private int _seq;

    public MemoryUndoCasTests()
    {
        _audit = new ScriptedAudit(_rig.Paths);
        _memory = new MemoryService(_rig.MemoryStore, _rig.Store, new ChatModelInvoker(_rig.Client, _rig.Settings), _audit, new MemorySettings(), HashingMemoryEmbedder.Instance, TestPermissionChecks.Allow);
    }

    public void Dispose() => _rig.Dispose();

    // ------------------------------------------------------------------ the interleavings of the review (R1)

    [Fact]
    public async Task ArchiveThenRestoreCommitBeforeAnyUndo_AuditDown_EndsInTheOriginalState_RepliesAreTruthful()
    {
        var id = Seed("voce attiva " + Marker);
        var before = ReadRow(id);
        using var archiveCommitted = new ManualResetEventSlim();
        using var restoreCommitted = new ManualResetEventSlim();
        using var archiveUndone = new ManualResetEventSlim();
        _audit.Fails = _ => true;
        _audit.BeforeWrite = action =>
        {
            if (action == "memory.archived")
            {
                archiveCommitted.Set();
                // The archive is committed and its audit is about to fail. A second owner request that can commit its restore now does so.
                restoreCommitted.Wait(TimeSpan.FromSeconds(1));
            }
            else if (action == "memory.restored")
            {
                restoreCommitted.Set();
                Assert.True(archiveUndone.Wait(Generous), "the archive undo must run before the restore undo");
            }
        };

        var archive = Task.Run(() => _memory.Archive(id, ChatRig.Owner, "corr-a"));
        Assert.True(archiveCommitted.Wait(Generous));
        var restore = Task.Run(() => _memory.RestoreArchived(id, ChatRig.Owner, "corr-b"));
        var archiveResult = await archive;
        archiveUndone.Set();
        var restoreResult = await restore;

        // Whatever the order, the owner is told the truth and the item is where it started: not archived, not forgotten unaudited.
        Assert.Equal(before, ReadRow(id));
        Assert.Equal(MemoryOutcome.AuditUnavailable, archiveResult.Outcome);
        Assert.Contains("annullata", archiveResult.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("non è stata annullata", archiveResult.Message, StringComparison.Ordinal);
        Assert.NotEqual(MemoryOutcome.Ok, restoreResult.Outcome);
        Assert.Empty(_rig.MemoryStore.ListSnapshots());
        Assert.Empty(MemoryAudits());
    }

    [Fact]
    public async Task RestoreThenArchiveCommitBeforeAnyUndo_AuditDown_EndsInTheOriginalState_RepliesAreTruthful()
    {
        var id = Seed("voce da ripristinare " + Marker);
        _audit.Fails = _ => false;
        Assert.Equal(MemoryOutcome.Ok, _memory.Archive(id, ChatRig.Owner, "corr-setup").Outcome);
        var before = ReadRow(id);
        Assert.Equal(MemoryStates.Archived, before.State);
        var auditedBefore = MemoryAudits().Count;
        using var restoreCommitted = new ManualResetEventSlim();
        using var archiveCommitted = new ManualResetEventSlim();
        using var restoreUndone = new ManualResetEventSlim();
        _audit.Fails = _ => true;
        _audit.BeforeWrite = action =>
        {
            if (action == "memory.restored")
            {
                restoreCommitted.Set();
                archiveCommitted.Wait(TimeSpan.FromSeconds(1));
            }
            else if (action == "memory.archived")
            {
                archiveCommitted.Set();
                Assert.True(restoreUndone.Wait(Generous), "the restore undo must run before the archive undo");
            }
        };

        var restore = Task.Run(() => _memory.RestoreArchived(id, ChatRig.Owner, "corr-a"));
        Assert.True(restoreCommitted.Wait(Generous));
        var archive = Task.Run(() => _memory.Archive(id, ChatRig.Owner, "corr-b"));
        var restoreResult = await restore;
        restoreUndone.Set();
        var archiveResult = await archive;

        Assert.Equal(before, ReadRow(id)); // a forgotten item must not be back in the prompt
        Assert.Equal(MemoryOutcome.AuditUnavailable, restoreResult.Outcome);
        Assert.Contains("annullata", restoreResult.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("non è stata annullata", restoreResult.Message, StringComparison.Ordinal);
        Assert.NotEqual(MemoryOutcome.Ok, archiveResult.Outcome);
        Assert.Equal(auditedBefore, MemoryAudits().Count);
    }

    // ------------------------------------------------------------------ the store undo is a compare-and-swap (R1)

    [Fact]
    public void UndoArchive_AfterTheRowWasWrittenAgain_ChangesNothing_ReturnsFalse()
    {
        var id = Seed("voce " + Marker);
        var store = _rig.MemoryStore;
        var archived = store.TryArchive(id, "snap-aaaaaaaaaaaa", Stamp(1), Correlation);
        Assert.NotNull(archived);
        Assert.NotNull(store.RestoreArchived(id, Stamp(2), Correlation, out _));
        var afterRestore = ReadRow(id);

        var undone = store.UndoArchive(id, "snap-aaaaaaaaaaaa", archived, Stamp(3));

        Assert.False(undone);
        Assert.Equal(afterRestore, ReadRow(id));
        Assert.Contains(store.ListSnapshots(), s => s.Id == "snap-aaaaaaaaaaaa"); // not consumed: the archive was not undone
    }

    [Fact]
    public void UndoArchive_ArchivedAgainByAnotherCall_ChangesNothing_ReturnsFalse()
    {
        var id = Seed("voce " + Marker);
        var store = _rig.MemoryStore;
        var first = store.TryArchive(id, "snap-bbbbbbbbbbbb", Stamp(1), Correlation);
        Assert.NotNull(first);
        Assert.NotNull(store.RestoreArchived(id, Stamp(2), Correlation, out _));
        Assert.NotNull(store.TryArchive(id, "snap-cccccccccccc", Stamp(3), Correlation));
        var afterSecond = ReadRow(id);

        Assert.False(store.UndoArchive(id, "snap-bbbbbbbbbbbb", first, Stamp(4))); // the row is archived, but not by this call
        Assert.Equal(afterSecond, ReadRow(id));
    }

    [Fact]
    public void UndoRestoreArchived_ArchivedAgainOrEditedSince_ChangesNothing_ReturnsFalse()
    {
        var id = Seed("voce " + Marker);
        var store = _rig.MemoryStore;
        Assert.NotNull(store.TryArchive(id, null, Stamp(1), Correlation));
        Assert.NotNull(store.RestoreArchived(id, Stamp(2), Correlation, out var restore));
        Assert.NotNull(restore);
        Assert.NotNull(store.TryArchive(id, null, Stamp(3), Correlation)); // someone archived it again after the restore
        var afterSecondArchive = ReadRow(id);

        Assert.False(store.UndoRestoreArchived(id, restore));
        Assert.Equal(afterSecondArchive, ReadRow(id));

        // Restored by another call at another instant: same state, other stamp, still not this call's write.
        Assert.NotNull(store.RestoreArchived(id, Stamp(4), Correlation, out _));
        var afterThirdWrite = ReadRow(id);
        Assert.False(store.UndoRestoreArchived(id, restore));
        Assert.Equal(afterThirdWrite, ReadRow(id));
    }

    [Fact]
    public void Receipts_TakeTheOriginalUpdatedAtInsideTheTransaction_NotFromAnEarlierRead()
    {
        var id = Seed("voce " + Marker);
        var store = _rig.MemoryStore;
        var seededAt = ReadRow(id).UpdatedAt;
        Assert.True(store.Update(id, "testo modificato " + Marker, null, false, null, Stamp(1)) is not null);
        var editedAt = ReadRow(id).UpdatedAt;
        Assert.NotEqual(seededAt, editedAt);

        var receipt = store.TryArchive(id, null, Stamp(2), Correlation);

        Assert.NotNull(receipt);
        Assert.Equal(editedAt, receipt.OriginalUpdatedAt);
        Assert.True(store.UndoArchive(id, "snap-none", receipt, Stamp(3)));
        Assert.Equal(editedAt, ReadRow(id).UpdatedAt);
    }

    // ------------------------------------------------------------------ the exact prior row, a real dormant row included (R3)

    [Theory]
    [InlineData("active")]
    [InlineData("dormant")]
    public void ArchiveAuditDown_UndoRestoresTheFullRow_PriorStateIncluded(string startState)
    {
        var id = Seed("voce " + Marker);
        if (startState == "dormant")
        {
            Assert.Equal(1, MakeDormant(id));
        }

        var before = ReadRow(id);
        Assert.Equal(startState, before.State);
        _audit.Fails = _ => true;

        var result = _memory.Archive(id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        Assert.Equal(before, ReadRow(id));
        Assert.Empty(_rig.MemoryStore.ListSnapshots());
    }

    [Theory]
    [InlineData("active")]
    [InlineData("dormant")]
    public void RestoreAuditDown_UndoRestoresTheFullArchivedRow(string startState)
    {
        var id = Seed("voce " + Marker);
        if (startState == "dormant")
        {
            MakeDormant(id);
        }

        _audit.Fails = _ => false;
        Assert.Equal(MemoryOutcome.Ok, _memory.Archive(id, ChatRig.Owner, "corr-setup").Outcome);
        var before = ReadRow(id);
        Assert.Equal(startState, before.PriorState);
        _audit.Fails = _ => true;

        var result = _memory.RestoreArchived(id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        Assert.Equal(before, ReadRow(id));
    }

    // ------------------------------------------------------------------ the undo leaves a trace (R2)

    [Fact]
    public void ArchiveAuditFailsOnce_TheUndoWritesAnIdsOnlyUndoneEntry()
    {
        var id = Seed("voce segreta " + Marker);
        _audit.Fails = action => action == "memory.archived";

        var result = _memory.Archive(id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        var undone = Assert.Single(MemoryAudits(), r => r.Action == "memory.archive_undone");
        Assert.Equal("ok", undone.Outcome);
        Assert.Contains("id=" + id, undone.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, undone.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(MemoryAudits(), r => r.Action == "memory.archived");
    }

    [Fact]
    public void RestoreAuditFailsOnce_TheUndoWritesAnIdsOnlyUndoneEntry()
    {
        var id = Seed("voce segreta " + Marker);
        Assert.Equal(MemoryOutcome.Ok, _memory.Archive(id, ChatRig.Owner, "corr-setup").Outcome);
        _audit.Fails = action => action == "memory.restored";

        var result = _memory.RestoreArchived(id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        var undone = Assert.Single(MemoryAudits(), r => r.Action == "memory.restore_undone");
        Assert.Contains("id=" + id, undone.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, undone.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void LedgerStaysDown_TheUndoneEntryIsAttemptedAndItsFailureNeverEscapes()
    {
        var id = Seed("voce " + Marker);
        _audit.Fails = _ => true;

        var result = _memory.Archive(id, ChatRig.Owner, Correlation); // must not throw

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        Assert.Equal(["memory.archived", "memory.archive_undone"], _audit.Attempts);
    }

    [Fact]
    public async Task SupersededUndo_WritesNoUndoneEntry()
    {
        var id = Seed("voce " + Marker);
        _audit.Fails = action => action == "memory.archived";
        // The row is written again between the archive commit and its undo (a store-level writer that is not serialised by the service).
        _audit.BeforeWrite = action =>
        {
            if (action == "memory.archived")
            {
                Assert.NotNull(_rig.MemoryStore.RestoreArchived(id, Stamp(9), "corr-other", out _));
            }
        };

        var result = await Task.Run(() => _memory.Archive(id, ChatRig.Owner, Correlation));

        Assert.Equal(MemoryOutcome.AuditUnavailable, result.Outcome);
        Assert.Contains("non è stata annullata", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(MemoryAudits(), r => r.Action == "memory.archive_undone");
        Assert.Equal(MemoryStates.Active, ReadRow(id).State);
    }

    // ------------------------------------------------------------------ helpers

    private IReadOnlyList<AuditRecord> MemoryAudits() => [.. _audit.ReadAll().Where(r => r.Action.StartsWith("memory.", StringComparison.Ordinal))];

    private static string Stamp(int second) => new DateTimeOffset(2026, 11, 1, 10, 0, second, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture);

    private string Seed(string text)
    {
        var id = "mem-" + (++_seq).ToString("x12", CultureInfo.InvariantCulture);
        const string Old = "2026-05-01T10:00:00.0000000+00:00";
        _rig.MemoryStore.Insert(new MemoryItem(id, MemoryKinds.Decision, text, null, null, null, "owner", Old, Old));
        return id;
    }

    private int MakeDormant(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE memory_items SET state = 'dormant', prior_state = 'active' WHERE id = $id"; // what MEMARCH1B writes
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery();
    }

    private sealed record Row(string State, string? PriorState, string UpdatedAt, string Full);

    // The full row: every column, so a failure path that changed anything (text, trust, validity) shows.
    private Row ReadRow(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM memory_items WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read(), "row " + id + " must exist");
        var columns = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? "<null>" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!);
        var full = string.Join("|", columns.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value));
        return new Row(columns["state"], columns["prior_state"] == "<null>" ? null : columns["prior_state"], columns["updated_at"], full);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>Real ledger whose writes can be made to fail per action and observed: the ok record is attempted, then the scripted fault is raised.</summary>
    private sealed class ScriptedAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        private readonly List<string> _attempts = [];

        public Func<string, bool> Fails { get; set; } = _ => false;

        public Action<string>? BeforeWrite { get; set; }

        public IReadOnlyList<string> Attempts
        {
            get
            {
                lock (_attempts)
                {
                    return [.. _attempts];
                }
            }
        }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            lock (_attempts)
            {
                _attempts.Add(action);
            }

            BeforeWrite?.Invoke(action);
            if (Fails(action))
            {
                throw new IOException("scripted audit failure");
            }

            return base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
        }
    }
}
