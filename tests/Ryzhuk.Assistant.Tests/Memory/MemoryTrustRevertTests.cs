using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMARCH1A1: the compensating trust rollback marks the history row (never deletes it); the embedding cache is upserted, never replaced.</summary>
[Trait("Category", "Slow")]
public sealed class MemoryTrustRevertTests : IDisposable
{
    private const string Untrusted = "chat:conv-a+untrusted";
    private const string Promoted = "owner-promoted";
    private const string By = "corr-promote";
    private const string At = "2026-02-01T00:00:00.0000000+00:00";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mem-revert-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly MemoryStore _store;

    public MemoryTrustRevertTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new MemoryStore(_paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private MemoryItem Insert(string id = "mem-revert-1")
    {
        var item = new MemoryItem(id, MemoryKinds.Preference, "usa il tema scuro", null, null, PreferenceClasses.Ipotesi, Untrusted, At, At, ValidFrom: At);
        _store.Insert(item);
        return item;
    }

    private SqliteConnection Raw()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private long Scalar(string sql, string? id = null)
    {
        using var connection = Raw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (id is not null)
        {
            command.Parameters.AddWithValue("$id", id);
        }

        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private string Text(string sql, string id)
    {
        using var connection = Raw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture)!;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private void Exec(string sql, string id)
    {
        using var connection = Raw();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void FailedPromotion_RevertMarksHistoryRow_NothingDeleted()
    {
        var original = Insert();
        Assert.NotNull(_store.TryChangeTrust(original.Id, Untrusted, Promoted, PreferenceClasses.Regola, "2026-02-02T00:00:00.0000000+00:00", By));

        _store.RevertTrustChange(original, Promoted, By);

        var item = _store.Get(original.Id)!;
        Assert.Equal(Untrusted, item.Source);
        Assert.Equal(PreferenceClasses.Ipotesi, item.PreferenceClass);
        Assert.Empty(_store.History(original.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_item_history WHERE item_id = $id", original.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(reverted_at) FROM memory_item_history WHERE item_id = $id", original.Id));
    }

    [Fact]
    public void Revert_Twice_MarksOnlyOneRow()
    {
        var original = Insert();
        // Two trust changes by the same changedBy: ipotesi -> preferenza -> regola; one revert undoes the newest only.
        var first = _store.TryChangeTrust(original.Id, Untrusted, Promoted, PreferenceClasses.Preferenza, "2026-02-02T00:00:00.0000000+00:00", By)!;
        Assert.NotNull(_store.TryChangeTrust(original.Id, Promoted, "owner-promoted-2", PreferenceClasses.Regola, "2026-02-03T00:00:00.0000000+00:00", By));

        _store.RevertTrustChange(first, "owner-promoted-2", By);

        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM memory_item_history WHERE item_id = $id", original.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(reverted_at) FROM memory_item_history WHERE item_id = $id", original.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM memory_item_history WHERE item_id = $id AND reverted_at IS NOT NULL AND rowid = (SELECT MAX(rowid) FROM memory_item_history WHERE item_id = $id)", original.Id));
        var visible = Assert.Single(_store.History(original.Id));
        Assert.Equal(PreferenceClasses.Ipotesi, visible.PreferenceClass);
    }

    [Fact]
    public void TwoChangesTwoReverts_MarkBothRows_BecauseAlreadyRevertedRowsAreSkipped()
    {
        var original = Insert();
        var first = _store.TryChangeTrust(original.Id, Untrusted, Promoted, PreferenceClasses.Preferenza, "2026-02-02T00:00:00.0000000+00:00", By)!;
        Assert.NotNull(_store.TryChangeTrust(original.Id, Promoted, "owner-promoted-2", PreferenceClasses.Regola, "2026-02-03T00:00:00.0000000+00:00", By));

        // TryChangeTrust returns the changed item, so reverting the second change restores `first`, reverting the first restores `original`.
        _store.RevertTrustChange(first, "owner-promoted-2", By);
        _store.RevertTrustChange(original, Promoted, By);

        // Without "reverted_at IS NULL" in the subquery the second revert re-marks the newest row and the oldest stays visible.
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM memory_item_history WHERE item_id = $id", original.Id));
        Assert.Equal(2, Scalar("SELECT COUNT(reverted_at) FROM memory_item_history WHERE item_id = $id", original.Id));
        Assert.Empty(_store.History(original.Id));
        Assert.Equal(Untrusted, _store.Get(original.Id)!.Source);
    }

    [Fact]
    public void SaveEmbedding_Upsert_ReplacesVectorWithoutDelete()
    {
        var item = Insert();
        _store.SaveEmbedding(item.Id, "fake", "hash-1", [1f, 0f]);
        var rowidBefore = Scalar("SELECT rowid FROM memory_embeddings WHERE item_id = $id", item.Id);

        _store.SaveEmbedding(item.Id, "fake", "hash-2", [0f, 1f, 0f]);

        Assert.Equal(1, _store.CountEmbeddings());
        Assert.Equal("hash-2", Text("SELECT text_hash FROM memory_embeddings WHERE item_id = $id", item.Id));
        Assert.Equal(3, Scalar("SELECT dims FROM memory_embeddings WHERE item_id = $id", item.Id));
        Assert.Equal(rowidBefore, Scalar("SELECT rowid FROM memory_embeddings WHERE item_id = $id", item.Id));
    }

    [Fact]
    public void SaveEmbedding_ForMissingItem_StoresNothing()
    {
        _store.SaveEmbedding("mem-unknown", "fake", "hash-1", [1f]);
        Assert.Equal(0, _store.CountEmbeddings());

        var item = Insert();
        _store.SaveEmbedding(item.Id, "fake", "hash-1", [1f]);
        Exec("UPDATE memory_items SET state = 'archived' WHERE id = $id", item.Id);

        _store.SaveEmbedding(item.Id, "fake", "hash-2", [1f, 2f]);

        Assert.Equal(1, _store.CountEmbeddings());
        Assert.Equal("hash-1", Text("SELECT text_hash FROM memory_embeddings WHERE item_id = $id", item.Id));

        // An archived item with no vector yet gets none either.
        var other = Insert("mem-revert-2");
        Exec("UPDATE memory_items SET state = 'archived' WHERE id = $id", other.Id);
        _store.SaveEmbedding(other.Id, "fake", "hash-3", [1f]);
        Assert.Equal(1, _store.CountEmbeddings());
    }

    [Fact]
    public void Revert_AfterArchiveBetweenPromotionAndFailure_StillRevertsSource()
    {
        var original = Insert();
        Assert.NotNull(_store.TryChangeTrust(original.Id, Untrusted, Promoted, PreferenceClasses.Regola, "2026-02-02T00:00:00.0000000+00:00", By));
        Exec("UPDATE memory_items SET state = 'archived' WHERE id = $id", original.Id);

        _store.RevertTrustChange(original, Promoted, By);

        Assert.Equal(Untrusted, Text("SELECT source FROM memory_items WHERE id = $id", original.Id));
        Assert.Equal("archived", Text("SELECT state FROM memory_items WHERE id = $id", original.Id));
        Assert.Equal(1, Scalar("SELECT COUNT(reverted_at) FROM memory_item_history WHERE item_id = $id", original.Id));
    }
}
