using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMFORGET1A: before the owner deletes or changes a working-memory item, a restorable snapshot (item + history) is kept; only the
/// owner can delete, change, list snapshots or restore one, every refusal is audited with ids only, and a snapshot never reaches the
/// prompt or the search. Real store and audit ledger in a temp directory, production default <see cref="MemorySettings"/>, no network.
/// </summary>
public sealed class MemorySnapshotTests : IDisposable
{
    private const string Correlation = "corr-snapshot-test";
    private const string Marker = "SENTINEL-SNAPSHOT-5e1b07";

    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    public static TheoryData<string> NonOwners => new() { "self_initiative", "untrusted_content", "owner_low_confidence" };

    private static ActionOrigin Origin(string name) => name switch
    {
        "self_initiative" => new ActionOrigin { Type = ActionOriginType.SelfInitiative, SourceRef = "agent-run" },
        "untrusted_content" => new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "peer:remote-node" },
        _ => ChatRig.Owner with { BelowConfidenceThreshold = true },
    };

    private MemoryItem Add(string kind, string text, string? preferenceClass = null)
    {
        var result = _rig.Memory.Create(new MemoryCreateRequest(kind, text, "Motivo " + Marker, null, preferenceClass), ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    private string AuditText() => TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath);

    [Fact]
    public async Task Delete_ByTheOwner_HidesTheItem_AndKeepsASnapshotWithItsHistory()
    {
        var item = Add(MemoryKinds.Preference, "Prima versione " + Marker, PreferenceClasses.Regola);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda versione " + Marker, null, null), ChatRig.Owner, "corr-a").Outcome);
        var before = _rig.MemoryStore.Get(item.Id)!;
        var history = _rig.MemoryStore.History(item.Id);
        Assert.Single(history);

        var deleted = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.Ok, deleted.Outcome);
        Assert.Matches("^snap-[0-9a-f]{12}$", deleted.SnapshotId);
        Assert.Null(_rig.MemoryStore.Get(item.Id, includeInvalidated: true));
        Assert.DoesNotContain(_rig.MemoryStore.List(), i => i.Id == item.Id);
        Assert.DoesNotContain(Marker, _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, await _rig.Memory.BuildPromptBlockAsync("versione " + Marker, CancellationToken.None), StringComparison.Ordinal);
        var search = await _rig.Memory.SearchAsync("versione " + Marker, null, ChatRig.Owner, Correlation, CancellationToken.None);
        Assert.Empty(search.Hits!);

        var snapshots = _rig.Memory.ListSnapshots(ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, snapshots.Outcome);
        var snapshot = Assert.Single(snapshots.Snapshots!, s => s.Id == deleted.SnapshotId);
        Assert.Equal(item.Id, snapshot.ItemId);
        Assert.Equal(MemorySnapshotOperations.Archive, snapshot.Operation);
        AssertSameItem(before, snapshot.Item);
        Assert.Equal(history, snapshot.History);
    }

    [Fact]
    public void Restore_ByTheOwner_BringsBackTheIdenticalItem_AndASecondRestoreIsNotFound()
    {
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);
        _rig.Memory.Update(item.Id, new MemoryPatchRequest("Decisione corretta " + Marker, null, null), ChatRig.Owner, "corr-a");
        var before = _rig.MemoryStore.Get(item.Id)!;
        var history = _rig.MemoryStore.History(item.Id);
        var snapshotId = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation).SnapshotId!;

        var restored = _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        AssertSameItem(before, restored.Item!);
        AssertSameItem(before, _rig.MemoryStore.Get(item.Id)!);
        Assert.Equal(history, _rig.MemoryStore.History(item.Id));
        Assert.DoesNotContain(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!, s => s.Id == snapshotId);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, "corr-again").Outcome);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.RestoreSnapshot("../etc/passwd\0", ChatRig.Owner, "corr-bad").Outcome);
        var audit = Assert.Single(_rig.AuditOf("memory.snapshot_restored"));
        Assert.Equal("ok", audit.Outcome);
        Assert.Contains("id=" + item.Id, audit.Detail, StringComparison.Ordinal);
        Assert.Contains("snapshot=" + snapshotId, audit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Patch_ByTheOwner_KeepsThePreviousValue_RecoverableAndRestorable()
    {
        var item = Add(MemoryKinds.Preference, "Valore vecchio " + Marker, PreferenceClasses.Ipotesi);
        var before = _rig.MemoryStore.Get(item.Id)!;

        var patched = _rig.Memory.Update(item.Id, new MemoryPatchRequest("Valore nuovo", null, PreferenceClasses.Regola), ChatRig.Owner, "corr-patch");

        Assert.Equal(MemoryOutcome.Ok, patched.Outcome);
        Assert.Matches("^snap-[0-9a-f]{12}$", patched.SnapshotId);
        var snapshot = Assert.Single(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!);
        Assert.Equal(MemorySnapshotOperations.Update, snapshot.Operation);
        AssertSameItem(before, snapshot.Item);
        // FEATM4: the old value is no longer a current entry; it shows only as the "Prima:" line under the new one.
        var block = _rig.Memory.BuildPromptBlock();
        Assert.DoesNotContain(block.Split('\n'), line => line.StartsWith("- Valore vecchio", StringComparison.Ordinal));
        Assert.Equal(1, block.Split(Marker).Length - 1);
        Assert.Contains(block.Split('\n'), line => line.StartsWith("- Prima: fino al ", StringComparison.Ordinal) && line.Contains("Valore vecchio " + Marker + "; da allora: Valore nuovo", StringComparison.Ordinal));
        Assert.Contains("- Valore nuovo\n- Prima: fino al ", block, StringComparison.Ordinal);

        var restored = _rig.Memory.RestoreSnapshot(patched.SnapshotId!, ChatRig.Owner, "corr-restore");

        Assert.Equal(MemoryOutcome.Ok, restored.Outcome);
        // MEMARCH1C [modifica-test]: the restore replaces a different value, so it is a new version: valid_from/updated_at move to the
        // restore time and the replaced value joins the history (before, the history was wiped and rebuilt from the snapshot).
        // The consumed Update snapshot is hidden, so only the new undo snapshot is listed below.
        var current = _rig.MemoryStore.Get(item.Id)!;
        AssertSameItem(before with { UpdatedAt = current.UpdatedAt, ValidFrom = current.ValidFrom }, current);
        Assert.True(string.CompareOrdinal(current.ValidFrom, before.ValidFrom) >= 0);
        var kept = _rig.MemoryStore.History(item.Id);
        Assert.Equal(2, kept.Count); // the patch kept the old value, the restore keeps the patched one: nothing is ever removed
        Assert.Contains(kept, h => h.Text == "Valore nuovo");
        // The value the restore replaced is itself kept, so a restore can be undone too.
        var undo = Assert.Single(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!);
        Assert.Equal(MemorySnapshotOperations.Restore, undo.Operation);
        Assert.Equal("Valore nuovo", undo.Item.Text);
        Assert.Equal(restored.SnapshotId, undo.Id);
    }

    [Fact]
    public void Patch_ThatChangesNothing_WritesNoSnapshot()
    {
        var item = Add(MemoryKinds.Decision, "Uguale");

        var patched = _rig.Memory.Update(item.Id, new MemoryPatchRequest("Uguale", null, null), ChatRig.Owner, "corr-noop");

        Assert.Equal(MemoryOutcome.Ok, patched.Outcome);
        Assert.Null(patched.SnapshotId);
        Assert.Empty(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!);
    }

    [Theory]
    [MemberData(nameof(NonOwners))]
    public void NonOwner_DeletePatchRestoreAndList_AreDenied_NothingChanges_AndTheRefusalIsAudited(string originName)
    {
        var origin = Origin(originName);
        var item = Add(MemoryKinds.Preference, "Da proteggere " + Marker, PreferenceClasses.Regola);
        var other = Add(MemoryKinds.Decision, "Altra " + Marker);
        var snapshotId = _rig.Memory.Archive(other.Id, ChatRig.Owner, Correlation).SnapshotId!;
        var itemsBefore = _rig.MemoryStore.List();
        var snapshotsBefore = _rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!;

        Assert.Equal(MemoryOutcome.Denied, _rig.Memory.Archive(item.Id, origin, "corr-deny").Outcome);
        Assert.Equal(MemoryOutcome.Denied, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Iniezione", null, null), origin, "corr-deny").Outcome);
        Assert.Equal(MemoryOutcome.Denied, _rig.Memory.RestoreSnapshot(snapshotId, origin, "corr-deny").Outcome);
        var list = _rig.Memory.ListSnapshots(origin, "corr-deny");
        Assert.Equal(MemoryOutcome.Denied, list.Outcome);
        Assert.Null(list.Snapshots);

        Assert.Equal(itemsBefore, _rig.MemoryStore.List());
        Assert.Equal(snapshotsBefore.Select(s => s.Id), _rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!.Select(s => s.Id));
        Assert.Null(_rig.MemoryStore.Get(other.Id, includeInvalidated: true));
        foreach (var action in new[] { "memory.archived", "memory.updated", "memory.snapshot_restored", "memory.snapshots_read" })
        {
            var deny = Assert.Single(_rig.AuditOf(action), r => r.Outcome == "deny");
            Assert.Contains("correlation=corr-deny", deny.Detail, StringComparison.Ordinal);
        }

        Assert.Contains("snapshot=" + snapshotId, Assert.Single(_rig.AuditOf("memory.snapshot_restored"), r => r.Outcome == "deny").Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_CarriesIdsOnly_NeverTheTextOfItemsOrSnapshots()
    {
        var item = Add(MemoryKinds.Preference, "Testo segreto " + Marker, PreferenceClasses.Regola);
        var patched = _rig.Memory.Update(item.Id, new MemoryPatchRequest("Altro testo " + Marker, null, null), ChatRig.Owner, "corr-p");
        var deleted = _rig.Memory.Archive(item.Id, ChatRig.Owner, "corr-d");
        _rig.Memory.RestoreSnapshot(deleted.SnapshotId!, ChatRig.Owner, "corr-r");

        var deleteAudit = Assert.Single(_rig.AuditOf("memory.archived"), r => r.Outcome == "ok");
        Assert.Contains("snapshot=" + deleted.SnapshotId, deleteAudit.Detail, StringComparison.Ordinal);
        Assert.Contains("snapshot=" + patched.SnapshotId, Assert.Single(_rig.AuditOf("memory.updated"), r => r.Outcome == "ok").Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, AuditText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Archive_WhenTheSnapshotCannotBeWritten_ChangesNothing()
    {
        var item = Add(MemoryKinds.Decision, "Resta " + Marker);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fault_snapshot BEFORE INSERT ON memory_snapshots BEGIN SELECT RAISE(ABORT, 'injected'); END;";
            command.ExecuteNonQuery();
        }

        Assert.Throws<SqliteException>(() => _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation));
        Assert.Throws<SqliteException>(() => _rig.Memory.Update(item.Id, new MemoryPatchRequest("Cambiata", null, null), ChatRig.Owner, Correlation));

        AssertSameItem(item, _rig.MemoryStore.Get(item.Id)!);
        Assert.Empty(_rig.MemoryStore.History(item.Id));
    }

    [Fact]
    public void Restore_ByConcurrentCallers_ExactlyOneWins_AndTheHistoryIsNotDuplicated()
    {
        const int Workers = 16;
        var item = Add(MemoryKinds.Decision, "Concorrente");
        _rig.Memory.Update(item.Id, new MemoryPatchRequest("Concorrente due", null, null), ChatRig.Owner, "corr-a");
        var history = _rig.MemoryStore.History(item.Id);
        var snapshotId = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation).SnapshotId!;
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
        // The archive snapshot was consumed once. MEMARCH1A2: the restore now sees the archived row, so the single winner kept it as ONE undo
        // snapshot next to the earlier PATCH snapshot (before, a deleted item left nothing to keep).
        var left = _rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!;
        Assert.Equal(2, left.Count);
        Assert.Single(left, x => x.Operation == MemorySnapshotOperations.Update);
        Assert.Single(left, x => x.Operation == MemorySnapshotOperations.Restore && x.Item.State == MemoryStates.Archived);
    }

    [Fact]
    public void RetentionRun_KeepsTheSnapshotsOfOldSummaries_AndTheOthers()
    {
        var old = MemoryStore.Iso(DateTimeOffset.UtcNow.AddDays(-400));
        var summary = new MemoryItem("mem-0000000000e1", MemoryKinds.SessionSummary, "Riassunto " + Marker, "Ripresa", null, null, "chat:c1", old, old);
        _rig.MemoryStore.ReplaceSummary(summary);
        var decision = Add(MemoryKinds.Decision, "Decisione da tenere");
        // The summary's kept copy dates from before the cutoff; archiving it instead would keep the copy (interim guard, MemoryArchiveTests).
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(summary.Id, new MemoryPatchRequest("Riassunto corretto", null, null), ChatRig.Owner, Correlation).Outcome);
        var kept = _rig.Memory.Archive(decision.Id, ChatRig.Owner, Correlation).SnapshotId;

        _rig.MemoryStore.MarkSummariesDormantBefore(DateTimeOffset.UtcNow.AddDays(-30));

        // Dormant, not deleted: the summary's own update snapshot stays next to the archive snapshot of the decision.
        var snapshots = _rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!;
        Assert.Equal(2, snapshots.Count);
        Assert.Contains(snapshots, s => s.Id == kept);
    }

    [Fact]
    public void RetentionRun_KeepsTheSnapshotOfARecentSummary()
    {
        var now = MemoryStore.Iso(DateTimeOffset.UtcNow);
        var recent = new MemoryItem("mem-0000000000e2", MemoryKinds.SessionSummary, "Riassunto recente", "Ripresa", null, null, "chat:c2", now, now);
        _rig.MemoryStore.ReplaceSummary(recent);
        var kept = _rig.Memory.Archive(recent.Id, ChatRig.Owner, Correlation).SnapshotId;

        _rig.MemoryStore.MarkSummariesDormantBefore(DateTimeOffset.UtcNow.AddDays(-30));

        Assert.Equal(kept, Assert.Single(_rig.Memory.ListSnapshots(ChatRig.Owner, Correlation).Snapshots!).Id);
    }

    [Fact]
    public void Snapshot_RoundTripsOddText()
    {
        var text = "﻿Àccènto\r\nriga due 中文 " + new string('x', MemoryService.MaxTextChars - 40);
        var item = Add(MemoryKinds.Decision, text);
        var snapshotId = _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation).SnapshotId!;

        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.RestoreSnapshot(snapshotId, ChatRig.Owner, Correlation).Outcome);

        Assert.Equal(item.Text, _rig.MemoryStore.Get(item.Id)!.Text);
    }

    private static void AssertSameItem(MemoryItem expected, MemoryItem actual)
    {
        Assert.Equal(expected with { Alternatives = null }, actual with { Alternatives = null });
        Assert.Equal(expected.Alternatives ?? [], actual.Alternatives ?? []);
    }
}
