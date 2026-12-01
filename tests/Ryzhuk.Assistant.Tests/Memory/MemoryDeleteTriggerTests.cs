using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMARCH1T: schema v3, the D6 delete triggers and <c>recursive_triggers</c> on every <see cref="MemoryStore"/> connection.</summary>
[Trait("Category", "Slow")]
public sealed class MemoryDeleteTriggerTests : IDisposable
{
    private const string At = "2026-01-01T00:00:00.0000000+00:00";
    private const string IdA = "mem-00000000000a";
    private const string IdB = "mem-00000000000b";
    private static readonly string[] TriggerNames = ["memory_items_no_delete", "memory_item_history_no_delete", "memory_snapshots_no_delete", "memory_embeddings_no_delete", "memory_usage_no_delete", "memory_conflict_verdicts_no_delete"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mem-v3-" + Guid.NewGuid().ToString("n"));

    public MemoryDeleteTriggerTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private AssistantDataPaths Paths() => new(_root);

    private static string ConnectionString(AssistantDataPaths paths) => new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString();

    private static SqliteConnection Raw(AssistantDataPaths paths)
    {
        var connection = SqliteConnectionFactory.Open(ConnectionString(paths));
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static MemoryItem Item(string id, string text) => new(id, MemoryKinds.Decision, text, null, null, null, "owner", At, At);

    /// <summary>A store with at least one row in each of the four memory tables: A has an embedding and a history row, B is archived (snapshot).</summary>
    private (MemoryStore Store, AssistantDataPaths Paths) Populated()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item(IdA, "alfa"));
        store.SaveEmbedding(IdA, "emb", "hash", [0.1f, 0.2f]);
        Assert.NotNull(store.Update(IdA, "alfa due", null, false, null, "2026-02-01T00:00:00.0000000+00:00", "corr", "snap-00000000000a"));
        store.Insert(Item(IdB, "beta"));
        Assert.True(store.Archive(IdB, "snap-00000000000b", "2026-03-01T00:00:00.0000000+00:00", "corr"));
        return (store, paths);
    }

    [Theory]
    [InlineData("memory_items")]
    [InlineData("memory_item_history")]
    [InlineData("memory_snapshots")]
    [InlineData("memory_embeddings")]
    public void RawDelete_OnEveryMemoryTable_AbortsWithD6(string table)
    {
        var (_, paths) = Populated();
        using var raw = Raw(paths);
        var before = Scalar(raw, "SELECT COUNT(*) FROM " + table);
        Assert.True(before >= 1, table + " must hold a row for the test to mean something");

        var ex = Assert.Throws<SqliteException>(() => Run(raw, "DELETE FROM " + table));

        Assert.Contains("D6", ex.Message, StringComparison.Ordinal);
        Assert.Equal(before, Scalar(raw, "SELECT COUNT(*) FROM " + table));
    }

    [Fact]
    public void RawDelete_OnConflictVerdicts_AbortsWithD6()
    {
        var (store, paths) = Populated();
        store.InsertConflictVerdict(new MemoryConflictRecord("key", IdA, IdB, "stesso", "m", At));
        using var raw = Raw(paths);

        var ex = Assert.Throws<SqliteException>(() => Run(raw, "DELETE FROM memory_conflict_verdicts"));

        Assert.Contains("D6", ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_conflict_verdicts"));
    }

    [Theory]
    [InlineData("INSERT OR REPLACE INTO memory_items (id, kind, text, created_at, updated_at) VALUES ('mem-00000000000a', 'decision', 'sostituito', '2026-01-01', '2026-01-01')")]
    [InlineData("REPLACE INTO memory_embeddings (item_id, embedder, text_hash, dims, vector) VALUES ('mem-00000000000a', 'x', 'y', 1, x'00')")]
    [InlineData("UPDATE OR REPLACE memory_items SET id = 'mem-00000000000b' WHERE id = 'mem-00000000000a'")]
    public void RawReplace_OnMemoryTables_AbortsWithD6(string sql)
    {
        var (_, paths) = Populated();
        using var connection = SqliteConnectionFactory.Open(ConnectionString(paths), recursiveTriggers: true);
        var items = Scalar(connection, "SELECT COUNT(*) FROM memory_items");
        var embeddings = Scalar(connection, "SELECT COUNT(*) FROM memory_embeddings");

        var ex = Assert.Throws<SqliteException>(() => Run(connection, sql));

        Assert.Contains("D6", ex.Message, StringComparison.Ordinal);
        Assert.Equal(items, Scalar(connection, "SELECT COUNT(*) FROM memory_items"));
        Assert.Equal(embeddings, Scalar(connection, "SELECT COUNT(*) FROM memory_embeddings"));
        Assert.Equal(1, Scalar(connection, "SELECT COUNT(*) FROM memory_items WHERE id = '" + IdA + "' AND text = 'alfa due'"));
        Assert.Equal(1, Scalar(connection, "SELECT COUNT(*) FROM memory_items WHERE id = '" + IdB + "' AND text = 'beta'"));
    }

    [Fact]
    public void MemoryStore_Connection_HasRecursiveTriggersOn()
    {
        var (store, paths) = Populated();

        using (var connection = store.Open())
        {
            Assert.Equal(1, Scalar(connection, "PRAGMA recursive_triggers"));
        }

        using var plain = SqliteConnectionFactory.Open(ConnectionString(paths));
        Assert.Equal(0, Scalar(plain, "PRAGMA recursive_triggers"));
    }

    [Fact]
    public void Store_UpsertsStillWork_WithTriggers()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item(IdA, "alfa"));
        store.Insert(Item(IdB, "beta"));

        store.SaveEmbedding(IdA, "emb", "h1", [1f, 2f]);
        store.SaveEmbedding(IdA, "emb", "h2", [3f, 4f, 5f]);
        Assert.NotNull(store.Update(IdA, "alfa due", null, false, null, "2026-02-01T00:00:00.0000000+00:00", "corr", "snap-00000000000a"));
        var summary = store.ReplaceSummary(Item("mem-00000000000c", "riassunto") with { Kind = MemoryKinds.SessionSummary });
        Assert.True(store.Archive(IdB, "snap-00000000000b", "2026-03-01T00:00:00.0000000+00:00", "corr"));
        var restored = store.RestoreSnapshot("snap-00000000000b", "snap-00000000000d", "2026-04-01T00:00:00.0000000+00:00", "corr", out _);

        Assert.NotNull(restored);
        Assert.Equal(1, store.CountEmbeddings());
        using var raw = Raw(paths);
        Assert.Equal(1, Scalar(raw, "SELECT dims = 3 FROM memory_embeddings WHERE item_id = '" + IdA + "'"));
        foreach (var id in new[] { IdA, IdB, summary.Id })
        {
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_fts WHERE id = '" + id + "'"));
        }
    }

    [Fact]
    public void MigrationV3_OnV2Database_AddsTriggersOnce()
    {
        var (_, paths) = Populated();
        using (var raw = Raw(paths))
        {
            foreach (var name in TriggerNames)
            {
                Run(raw, "DROP TRIGGER " + name);
            }

            Run(raw, "UPDATE memory_schema SET version = 2");
            Assert.Equal(0, Scalar(raw, "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE '%_no_delete'"));
        }

        _ = new MemoryStore(paths);
        Parallel.For(0, 3, _ => Assert.NotNull(new MemoryStore(paths)));

        using var check = Raw(paths);
        Assert.Equal(6, Scalar(check, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE '%_no_delete'"));
        Assert.Equal(5, Scalar(check, "SELECT MAX(version) FROM memory_schema"));
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM memory_schema"));
    }

    [Fact]
    public void Open_RecreatesADroppedDeleteTrigger()
    {
        var (_, paths) = Populated();
        using (var raw = Raw(paths))
        {
            Run(raw, "DROP TRIGGER memory_items_no_delete");
            Assert.Equal(0, Scalar(raw, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'memory_items_no_delete'"));
        }

        _ = new MemoryStore(paths);

        using var check = Raw(paths);
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'memory_items_no_delete'"));
        var ex = Assert.Throws<SqliteException>(() => Run(check, "DELETE FROM memory_items"));
        Assert.Contains("D6", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Vacuum_WithTriggers_KeepsRowsAndFtsIds()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        string[] words = ["alfa", "beta", "gamma"];
        for (var i = 0; i < words.Length; i++)
        {
            store.Insert(Item("mem-00000000000" + i, "parola " + words[i]));
        }

        using var raw = Raw(paths);
        Run(raw, "VACUUM;");

        Assert.Equal(3, Scalar(raw, "SELECT COUNT(*) FROM memory_items"));
        for (var i = 0; i < words.Length; i++)
        {
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_fts JOIN memory_items m ON m.id = memory_fts.id WHERE memory_fts MATCH '\"" + words[i] + "\"' AND m.id = 'mem-00000000000" + i + "'"));
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_fts JOIN memory_items m ON m.id = memory_fts.id WHERE memory_fts MATCH '\"" + words[i] + "\"'"));
        }

        Assert.Equal(6, Scalar(raw, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE '%_no_delete'"));
    }
}
