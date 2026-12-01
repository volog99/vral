using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>MEMLOCAL1A: schema v2 (area, form, state, snapshot consumed_at, FTS5 with diacritics folding).</summary>
[Trait("Category", "Slow")]
public sealed class MemorySchemaV2Tests : IDisposable
{
    private const string At = "2026-01-01T00:00:00.0000000+00:00";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mem-v2-" + Guid.NewGuid().ToString("n"));

    public MemorySchemaV2Tests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private AssistantDataPaths Paths() => new(_root);

    private SqliteConnection Raw(AssistantDataPaths paths)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static List<string> Column(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>The schema as it was before MEMLOCAL1A (EnsureSchema tables plus the v1 migration, verbatim) with the given rows.</summary>
    private AssistantDataPaths CreateV1Database(params (string Id, string Kind, string Text)[] rows)
    {
        var paths = Paths();
        using var connection = Raw(paths);
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE memory_items (
                id TEXT PRIMARY KEY, kind TEXT NOT NULL, text TEXT NOT NULL, reason TEXT, alternatives_json TEXT,
                preference_class TEXT, source TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
            CREATE INDEX ix_memory_items_kind ON memory_items (kind, updated_at);
            CREATE TABLE memory_embeddings (item_id TEXT PRIMARY KEY, embedder TEXT NOT NULL, text_hash TEXT NOT NULL, dims INTEGER NOT NULL, vector BLOB NOT NULL);
            CREATE TABLE memory_schema (version INTEGER NOT NULL);
            CREATE TABLE memory_snapshots (
                id TEXT PRIMARY KEY, item_id TEXT NOT NULL, kind TEXT NOT NULL, item_updated_at TEXT NOT NULL, operation TEXT NOT NULL,
                created_at TEXT NOT NULL, changed_by TEXT, item_json TEXT NOT NULL, history_json TEXT NOT NULL);
            ALTER TABLE memory_items ADD COLUMN valid_from TEXT;
            ALTER TABLE memory_items ADD COLUMN invalidated_at TEXT;
            CREATE TABLE memory_item_history (
                item_id TEXT NOT NULL, text TEXT NOT NULL, reason TEXT, preference_class TEXT, source TEXT, valid_from TEXT NOT NULL,
                valid_to TEXT NOT NULL, recorded_at TEXT NOT NULL, changed_by TEXT);
            CREATE INDEX ix_memory_item_history_item ON memory_item_history (item_id, valid_to);
            INSERT INTO memory_schema (version) VALUES (1);
            """;
        command.ExecuteNonQuery();
        foreach (var (id, kind, text) in rows)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO memory_items (id, kind, text, created_at, updated_at, valid_from) VALUES ($id, $kind, $text, $at, $at, $at)";
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$kind", kind);
            insert.Parameters.AddWithValue("$text", text);
            insert.Parameters.AddWithValue("$at", At);
            insert.ExecuteNonQuery();
        }

        return paths;
    }

    private static MemoryItem Item(string id, string text, string kind = MemoryKinds.Decision, string? reason = null)
        => new(id, kind, text, reason, null, null, "owner", At, At);

    private static List<string> FtsMatch(SqliteConnection connection, string term)
        => Column(connection, "SELECT m.id FROM memory_fts JOIN memory_items m ON m.id = memory_fts.id WHERE memory_fts MATCH '\"" + term + "\"'");

    [Fact]
    public void MigrationV2_FromV1Rows_MapsKindToFormAndDefaultsAreaAndState()
    {
        var paths = CreateV1Database(("mem-000000000001", "decision", "Usiamo SQLite"), ("mem-000000000002", "session_summary", "Riassunto"), ("mem-000000000003", "preference", "Risposte brevi"));

        var store = new MemoryStore(paths);

        var items = store.List().ToDictionary(i => i.Id);
        Assert.Equal(3, items.Count);
        Assert.Equal(["decision", "summary", "preference"], new[] { "mem-000000000001", "mem-000000000002", "mem-000000000003" }.Select(id => items[id].Form));
        Assert.Equal(["projects", "projects", "owner"], new[] { "mem-000000000001", "mem-000000000002", "mem-000000000003" }.Select(id => items[id].Area));
        Assert.All(items.Values, item => Assert.Equal(MemoryStates.Active, item.State));
        Assert.Equal(["session_summary"], items.Values.Where(i => i.Id == "mem-000000000002").Select(i => i.Kind));
        using var raw = Raw(paths);
        Assert.Equal(5, Scalar(raw, "SELECT MAX(version) FROM memory_schema"));
        Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_schema"));
        Assert.Contains("reverted_at", Column(raw, "SELECT name FROM pragma_table_info('memory_item_history')"));
        Assert.Contains("consumed_at", Column(raw, "SELECT name FROM pragma_table_info('memory_snapshots')"));
        Assert.Contains("prior_state", Column(raw, "SELECT name FROM pragma_table_info('memory_items')"));
    }

    [Fact]
    public void MigrationV2_FreshDatabase_RunsBothStepsAndInsertDefaultsFollowTheKind()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);

        store.Insert(Item("mem-000000000001", "Risposte brevi", MemoryKinds.Preference));
        store.Insert(Item("mem-000000000002", "Riassunto", MemoryKinds.SessionSummary));
        store.Insert(Item("mem-000000000003", "Esplicito") with { Area = MemoryAreas.Security, Form = MemoryForms.Lesson });

        Assert.Equal((MemoryAreas.Owner, MemoryForms.Preference, MemoryStates.Active), (store.Get("mem-000000000001")!.Area, store.Get("mem-000000000001")!.Form, store.Get("mem-000000000001")!.State));
        Assert.Equal((MemoryAreas.Projects, MemoryForms.Summary), (store.Get("mem-000000000002")!.Area, store.Get("mem-000000000002")!.Form));
        Assert.Equal((MemoryAreas.Security, MemoryForms.Lesson), (store.Get("mem-000000000003")!.Area, store.Get("mem-000000000003")!.Form));
        using var raw = Raw(paths);
        Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_schema"));
        Assert.Equal(5, Scalar(raw, "SELECT MAX(version) FROM memory_schema"));
    }

    [Fact]
    public void Constants_MapKindsAndListAreas()
    {
        Assert.Equal(MemoryForms.Summary, MemoryForms.FromKind(MemoryKinds.SessionSummary));
        Assert.Equal(MemoryForms.Decision, MemoryForms.FromKind(MemoryKinds.Decision));
        Assert.Equal(MemoryForms.Preference, MemoryForms.FromKind(MemoryKinds.Preference));
        Assert.Equal(MemoryAreas.Owner, MemoryAreas.DefaultFor(MemoryKinds.Preference));
        Assert.Equal(MemoryAreas.Projects, MemoryAreas.DefaultFor(MemoryKinds.Decision));
        Assert.Equal(MemoryAreas.Projects, MemoryAreas.DefaultFor(MemoryKinds.SessionSummary));
        Assert.Equal(["projects", "owner", "experience", "knowledge", "skills", "people", "economy", "security"], MemoryAreas.All);
        Assert.Equal(["active", "dormant", "in_conflict", "archived"], [MemoryStates.Active, MemoryStates.Dormant, MemoryStates.InConflict, MemoryStates.Archived]);
        Assert.Equal(["fact", "event", "lesson", "procedure", "preference", "decision", "summary", "reference", "gap"],
            [MemoryForms.Fact, MemoryForms.Event, MemoryForms.Lesson, MemoryForms.Procedure, MemoryForms.Preference, MemoryForms.Decision, MemoryForms.Summary, MemoryForms.Reference, MemoryForms.Gap]);
    }

    [Fact]
    public void MigrationV2_TwoStoresOpenV1DatabaseAtOnce_MigrateOnceAndBackfillFts()
    {
        var paths = CreateV1Database(("mem-000000000001", "decision", "uno"), ("mem-000000000002", "decision", "due"), ("mem-000000000003", "preference", "tre"));

        Parallel.For(0, 2, _ => Assert.NotNull(new MemoryStore(paths)));

        using var raw = Raw(paths);
        Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_schema"));
        Assert.Equal(5, Scalar(raw, "SELECT MAX(version) FROM memory_schema"));
        Assert.Equal(3, Scalar(raw, "SELECT COUNT(*) FROM memory_fts"));
    }

    [Fact]
    public void Fts_FoldsDiacritics_PercheFindsPerche()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-000000000001", "Scelto SQLite perché è locale"));

        using var raw = Raw(paths);

        Assert.Equal(["mem-000000000001"], Column(raw, "SELECT id FROM memory_fts WHERE memory_fts MATCH '\"perche\"'"));
    }

    [Fact]
    public void Fts_AfterTextUpdate_OldTextNotFound_NewTextFound()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-000000000001", "testo vecchio"));

        Assert.NotNull(store.Update("mem-000000000001", "testo nuovo", null, false, null, "2026-02-01T00:00:00.0000000+00:00"));

        using var raw = Raw(paths);
        Assert.Empty(FtsMatch(raw, "vecchio"));
        Assert.Equal(["mem-000000000001"], FtsMatch(raw, "nuovo"));
    }

    [Fact]
    public void Fts_AfterVacuum_SearchStillMapsToTheRightId()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        var words = new[] { "alfa", "beta", "gamma", "delta", "epsilon" };
        for (var i = 0; i < words.Length; i++)
        {
            store.Insert(Item("mem-00000000000" + i, "parola " + words[i]));
        }

        using (var raw = Raw(paths))
        {
            using var drop = raw.CreateCommand();
            drop.CommandText = "DROP TRIGGER memory_items_no_delete;"; // models a pre-D6 DB; the reopen below re-creates the trigger
            drop.ExecuteNonQuery();
            using var delete = raw.CreateCommand();
            delete.CommandText = "DELETE FROM memory_items WHERE id IN ('mem-000000000000', 'mem-000000000002')";
            delete.ExecuteNonQuery();
            using var vacuum = raw.CreateCommand();
            vacuum.CommandText = "VACUUM;";
            vacuum.ExecuteNonQuery();
        }

        _ = new MemoryStore(paths);

        using var check = Raw(paths);
        foreach (var i in new[] { 1, 3, 4 })
        {
            Assert.Equal(["mem-00000000000" + i], FtsMatch(check, words[i]));
        }

        Assert.Empty(FtsMatch(check, words[0]));
        Assert.Empty(FtsMatch(check, words[2]));
    }

    [Fact]
    public void Fts_ReinsertSameId_NoDuplicateFtsRow()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-0000000000x1", "uno"));
        using (var raw = Raw(paths))
        {
            using var drop = raw.CreateCommand();
            drop.CommandText = "DROP TRIGGER memory_items_no_delete;"; // models a pre-D6 DB
            drop.ExecuteNonQuery();
            using var delete = raw.CreateCommand();
            delete.CommandText = "DELETE FROM memory_items WHERE id = 'mem-0000000000x1'"; // models the pre-D6 restore
            delete.ExecuteNonQuery();
        }

        store.Insert(Item("mem-0000000000x1", "due"));

        using var check = Raw(paths);
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM memory_fts WHERE id = 'mem-0000000000x1'"));
        Assert.Empty(FtsMatch(check, "uno"));
        Assert.Equal(["mem-0000000000x1"], FtsMatch(check, "due"));
    }

    [Fact]
    public void Fts_OpenRepairsMissingRows()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        var words = new[] { "uno", "due", "tre" };
        for (var i = 0; i < words.Length; i++)
        {
            store.Insert(Item("mem-00000000000" + i, words[i]));
        }

        using (var raw = Raw(paths))
        {
            using var recreate = raw.CreateCommand();
            // Test code simulating a copy whose index is incomplete (outside the src scan).
            recreate.CommandText = "DROP TABLE memory_fts; CREATE VIRTUAL TABLE memory_fts USING fts5(id UNINDEXED, text, reason, tokenize='unicode61 remove_diacritics 2');";
            recreate.ExecuteNonQuery();
            Assert.Equal(0, Scalar(raw, "SELECT COUNT(*) FROM memory_fts"));
        }

        _ = new MemoryStore(paths);

        using var check = Raw(paths);
        Assert.Equal(3, Scalar(check, "SELECT COUNT(*) FROM memory_fts"));
        for (var i = 0; i < words.Length; i++)
        {
            Assert.Equal(["mem-00000000000" + i], FtsMatch(check, words[i]));
        }
    }

    [Fact]
    public void Valid_HidesNonActiveStates()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-000000000001", "archiviato"));
        store.Insert(Item("mem-000000000002", "dormiente"));
        store.Insert(Item("mem-000000000003", "riassunto archiviato", MemoryKinds.SessionSummary));
        store.Insert(Item("mem-000000000004", "attivo"));
        using (var raw = Raw(paths))
        {
            using var update = raw.CreateCommand();
            update.CommandText = "UPDATE memory_items SET state = 'archived' WHERE id IN ('mem-000000000001', 'mem-000000000003'); UPDATE memory_items SET state = 'dormant' WHERE id = 'mem-000000000002';";
            update.ExecuteNonQuery();
        }

        Assert.Equal(["mem-000000000004"], store.List().Select(i => i.Id));
        Assert.Null(store.Get("mem-000000000001"));
        Assert.Null(store.Get("mem-000000000002"));
        Assert.Null(store.LatestSummary());
        var dormant = store.Get("mem-000000000002", includeInvalidated: true);
        Assert.NotNull(dormant);
        Assert.Equal(MemoryStates.Dormant, dormant.State);
        Assert.Null(store.Get("mem-000000000001", includeInvalidated: true)); // state is not validity: archived stays hidden
    }

    [Fact]
    public void Get_IncludeInvalidated_ReturnsInvalidatedActiveRowButNotArchived()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-000000000001", "invalidato") with { InvalidatedAt = At });
        store.Insert(Item("mem-000000000002", "archiviato e invalidato") with { InvalidatedAt = At, State = MemoryStates.Archived });

        Assert.Null(store.Get("mem-000000000001"));
        Assert.NotNull(store.Get("mem-000000000001", includeInvalidated: true));
        Assert.Null(store.Get("mem-000000000002", includeInvalidated: true));
    }

    [Fact]
    public void Page_NeverListsAnInvalidatedActiveItem()
    {
        var store = new MemoryStore(Paths());
        store.Insert(Item("mem-000000000001", "valido"));
        store.Insert(Item("mem-000000000002", "invalidato") with { InvalidatedAt = At });

        var (items, hasMore) = store.Page(new MemoryQuery(null, null, MemoryStates.Active, 10, null));

        Assert.Equal(["mem-000000000001"], items.Select(i => i.Id));
        Assert.False(hasMore);
    }

    [Theory]
    [InlineData(MemoryKinds.SessionSummary, "owner+untrusted", MemoryRecordView.External)]
    [InlineData(MemoryKinds.Decision, "learned:abc+untrusted", MemoryRecordView.External)]
    [InlineData(MemoryKinds.SessionSummary, "owner", MemoryRecordView.FromAssistant)]
    [InlineData(MemoryKinds.Decision, "learned:abc", MemoryRecordView.FromAssistant)]
    [InlineData(MemoryKinds.Decision, "owner", MemoryRecordView.FromOwner)]
    public void RecordView_AuthorIsExternalWheneverTheSourceIsUntrusted_BeforeAnyAssistantRule(string kind, string source, string author)
    {
        var item = new MemoryItem("mem-000000000001", kind, "testo", null, null, null, source, At, At);

        Assert.Equal(author, MemoryRecordView.From(item).Author);
    }

    [Fact]
    public void Schema_ReopenIsIdempotent_NoRowsChange()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        store.Insert(Item("mem-000000000001", "uno"));
        store.Update("mem-000000000001", "due", null, false, null, "2026-02-01T00:00:00.0000000+00:00", "corr", "snap-000000000001");
        string[] tables = ["memory_items", "memory_item_history", "memory_snapshots", "memory_fts", "memory_schema"];
        long[] Counts()
        {
            using var raw = Raw(paths);
            return tables.Select(t => Scalar(raw, "SELECT COUNT(*) FROM " + t)).ToArray();
        }

        var before = Counts();
        _ = new MemoryStore(paths);
        _ = new MemoryStore(paths);

        Assert.Equal(before, Counts());
        Assert.True(before.All(c => c >= 1));
    }

    [Fact]
    public void TextColumns_RoundTripNonAsciiCrlfLongValue()
    {
        var paths = Paths();
        var store = new MemoryStore(paths);
        var text = "perché è così\r\nsecondo rigo ✓ " + new string('x', 20000) + " codafinale";
        store.Insert(Item("mem-000000000001", text, reason: "motivo\r\nçà"));

        var read = store.Get("mem-000000000001")!;

        Assert.Equal(text, read.Text);
        Assert.Equal("motivo\r\nçà", read.Reason);
        using var raw = Raw(paths);
        Assert.Equal(["mem-000000000001"], FtsMatch(raw, "codafinale"));
        Assert.Equal(["mem-000000000001"], FtsMatch(raw, "cosi"));
    }
}
