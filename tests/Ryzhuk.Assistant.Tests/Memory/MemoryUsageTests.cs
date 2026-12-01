using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// FEATM3A: which memories really enter the "Memoria" block. A side table <c>memory_usage</c> (ids and times only, never the text)
/// is written by one transactional upsert per <see cref="MemoryService.BuildPromptBlockAsync"/> call, best effort, and read by the owner.
/// Real store and audit ledger in a temp directory; no network.
/// </summary>
[Trait("Category", "Slow")]
public sealed class MemoryUsageTests : IDisposable
{
    private const string Sentinel = "SENTINEL-USAGE-3e8a52";

    private readonly ChatRig _rig = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mem-usage-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        _rig.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private static MemoryItem AddRule(ChatRig rig, string text)
    {
        var result = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Preference, text, null, null, PreferenceClasses.Regola), ChatRig.Owner, "corr-usage");
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    private static SqliteConnection Raw(AssistantDataPaths paths)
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
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static DateTimeOffset Parse(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    // ------------------------------------------------------------------ criterion 1

    [Fact]
    public async Task BuildPromptBlockAsync_RecordsEachIncludedItemOncePerBuild()
    {
        var first = AddRule(_rig, "Rispondi sempre in italiano");
        var second = AddRule(_rig, "Niente emoji nelle risposte");
        Assert.Empty(_rig.MemoryStore.ListUsage(50));

        var beforeFirst = DateTimeOffset.UtcNow;
        var block = await _rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);
        var afterFirst = DateTimeOffset.UtcNow;

        Assert.Contains("Rispondi sempre in italiano", block, StringComparison.Ordinal);
        var afterOne = _rig.MemoryStore.ListUsage(50).ToDictionary(e => e.ItemId);
        Assert.Equal(new[] { first.Id, second.Id }.Order(StringComparer.Ordinal), afterOne.Keys.Order(StringComparer.Ordinal));
        Assert.All(afterOne.Values, e => Assert.Equal(1, e.Uses));
        Assert.All(afterOne.Values, e => Assert.InRange(Parse(e.LastUsedAt), beforeFirst, afterFirst));

        var beforeSecond = DateTimeOffset.UtcNow;
        await _rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);
        var afterSecond = DateTimeOffset.UtcNow;

        var afterTwo = _rig.MemoryStore.ListUsage(50).ToDictionary(e => e.ItemId);
        Assert.All(afterTwo.Values, e => Assert.Equal(2, e.Uses));
        Assert.All(afterTwo.Values, e => Assert.InRange(Parse(e.LastUsedAt), beforeSecond, afterSecond));
    }

    [Fact]
    public async Task BuildPromptBlockAsync_ItemCutByBudget_IsNotRecorded()
    {
        using var rig = new ChatRig(configureMemory: m => m.PromptMaxChars = 300);
        var rules = Enumerable.Range(0, 10).Select(i => AddRule(rig, $"Regola R{i:00} " + new string('r', 60))).ToList();

        var block = await rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);

        var inBlock = rules.Where(r => block.Contains($"R{rules.IndexOf(r):00} ", StringComparison.Ordinal)).Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        Assert.InRange(inBlock.Count, 1, rules.Count - 1);
        var recorded = rig.MemoryStore.ListUsage(50).Select(e => e.ItemId).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(inBlock, recorded);
    }

    [Fact]
    public async Task BuildPromptBlockAsync_CandidateNotInBlock_IsNotRecorded()
    {
        // MinRelevance 1.0: a decision is a candidate but no unrelated query can reach the threshold, so it never enters the block.
        using var rig = new ChatRig(configureMemory: m => m.MinRelevance = 1.0);
        var rule = AddRule(rig, "Rispondi sempre in italiano");
        var decision = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Il database delle fatture resta SQLite", null, null, null), ChatRig.Owner, "corr-usage").Item!;

        var block = await rig.Memory.BuildPromptBlockAsync("zzz qqq xxx", CancellationToken.None);

        Assert.Contains("Rispondi sempre in italiano", block, StringComparison.Ordinal);
        Assert.DoesNotContain("fatture", block, StringComparison.Ordinal);
        var entry = Assert.Single(rig.MemoryStore.ListUsage(50));
        Assert.Equal((rule.Id, 1), (entry.ItemId, entry.Uses));

        // Control: with the threshold lowered the same decision enters the block and is recorded, so the test above can fail.
        rig.MemorySettings.MinRelevance = 0;
        var relaxed = await rig.Memory.BuildPromptBlockAsync("database fatture SQLite", CancellationToken.None);

        Assert.Contains("fatture", relaxed, StringComparison.Ordinal);
        var usage = rig.MemoryStore.ListUsage(50).ToDictionary(e => e.ItemId);
        Assert.Equal(2, usage[rule.Id].Uses);
        Assert.Equal(1, usage[decision.Id].Uses);
    }

    [Fact]
    public async Task BuildPromptBlockAsync_NoRelevantItemsConfigured_DecisionIsNotRecorded()
    {
        using var rig = new ChatRig(configureMemory: m => m.RelevantItems = 0);
        var rule = AddRule(rig, "Rispondi sempre in italiano");
        rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Il database delle fatture resta SQLite", null, null, null), ChatRig.Owner, "corr-usage");

        var block = await rig.Memory.BuildPromptBlockAsync("database fatture SQLite", CancellationToken.None);

        Assert.DoesNotContain("fatture", block, StringComparison.Ordinal);
        var entry = Assert.Single(rig.MemoryStore.ListUsage(50));
        Assert.Equal((rule.Id, 1), (entry.ItemId, entry.Uses));
    }

    [Fact]
    public async Task BuildPromptBlockAsync_RankerThrows_FallbackRecordsOnce()
    {
        using var rig = new ChatRig(createEmbedder: _ => new ThrowingMemoryEmbedder());
        var rule = AddRule(rig, "Rispondi sempre in italiano");
        rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Il database delle fatture resta SQLite", null, null, null), ChatRig.Owner, "corr-usage");
        var fallback = rig.Memory.BuildPromptBlock();

        var block = await rig.Memory.BuildPromptBlockAsync("database fatture SQLite", CancellationToken.None);

        Assert.Equal(fallback, block);
        Assert.Contains("Rispondi sempre in italiano", block, StringComparison.Ordinal);
        var usage = rig.MemoryStore.ListUsage(50);
        Assert.Contains(usage, e => e.ItemId == rule.Id);
        Assert.All(usage, e => Assert.True(e.Uses == 1, $"item {e.ItemId} uses={e.Uses}, expected exactly one record per build"));
        Assert.Equal(0, rig.Memory.UsageWriteFailures);
    }

    // ------------------------------------------------------------------ criterion 2

    [Fact]
    public async Task BuildPromptBlockAsync_TwoConcurrentBuilds_CountBoth()
    {
        var rule = AddRule(_rig, "Rispondi sempre in italiano");

        await Task.WhenAll(
            Task.Run(() => _rig.Memory.BuildPromptBlockAsync("uno", CancellationToken.None)),
            Task.Run(() => _rig.Memory.BuildPromptBlockAsync("due", CancellationToken.None)));

        var entry = Assert.Single(_rig.MemoryStore.ListUsage(50));
        Assert.Equal(rule.Id, entry.ItemId);
        Assert.Equal(2, entry.Uses);
        Assert.Equal(0, _rig.Memory.UsageWriteFailures);
    }

    // ------------------------------------------------------------------ criterion 3

    [Fact]
    public async Task BuildPromptBlockAsync_UsageWriteFails_BlockStillReturnedAndFailureCounted()
    {
        AddRule(_rig, "Rispondi sempre in italiano");
        var expected = _rig.Memory.BuildPromptBlock();
        Assert.NotEmpty(expected);
        using (var raw = Raw(_rig.Paths))
        {
            Run(raw, "CREATE TRIGGER memory_usage_test_fail BEFORE INSERT ON memory_usage BEGIN SELECT RAISE(ABORT, 'x'); END;");
        }

        var block = await _rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);

        Assert.Equal(expected, block);
        Assert.Equal(1, _rig.Memory.UsageWriteFailures);
        Assert.Empty(_rig.MemoryStore.ListUsage(50));
    }

    // ------------------------------------------------------------------ criterion 4

    [Fact]
    public void MigrationV4_FromV3Database_AddsUsageTableIdempotently()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        var store = new MemoryStore(paths);
        store.Insert(new MemoryItem("mem-000000000001", MemoryKinds.Decision, "Usiamo SQLite", null, null, null, "owner", "2026-01-01T00:00:00.0000000+00:00", "2026-01-01T00:00:00.0000000+00:00"));
        using (var raw = Raw(paths))
        {
            Run(raw, "DROP TABLE memory_usage");
            Run(raw, "UPDATE memory_schema SET version = 3");
        }

        var reopened = new MemoryStore(paths);

        Assert.Equal("mem-000000000001", Assert.Single(reopened.List()).Id);
        using (var raw = Raw(paths))
        {
            Assert.Equal(5, Scalar(raw, "SELECT MAX(version) FROM memory_schema"));
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_schema"));
            using var columns = raw.CreateCommand();
            columns.CommandText = "SELECT name FROM pragma_table_info('memory_usage') ORDER BY cid";
            using var reader = columns.ExecuteReader();
            var names = new List<string>();
            while (reader.Read())
            {
                names.Add(reader.GetString(0));
            }

            Assert.Equal(["item_id", "last_used_at", "uses"], names);
            Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'memory_usage_no_delete'"));
        }

        reopened.RecordUsage(["mem-000000000001"], "2026-02-01T00:00:00.0000000+00:00");
        var again = new MemoryStore(paths);

        var entry = Assert.Single(again.ListUsage(10));
        Assert.Equal(("mem-000000000001", 1), (entry.ItemId, entry.Uses));
        using var check = Raw(paths);
        Assert.Equal(5, Scalar(check, "SELECT MAX(version) FROM memory_schema"));
        Assert.Equal(1, Scalar(check, "SELECT COUNT(*) FROM memory_schema"));
    }

    [Fact]
    public void UsageTable_RejectsRowRemoval_Never_Delete()
    {
        var store = _rig.MemoryStore;
        store.RecordUsage(["mem-000000000001"], "2026-02-01T00:00:00.0000000+00:00");
        using var raw = Raw(_rig.Paths);

        var error = Assert.Throws<SqliteException>(() => Run(raw, "DELETE FROM memory_usage"));

        Assert.Contains("D6", error.Message, StringComparison.Ordinal);
        Assert.Single(store.ListUsage(10));
    }

    // ------------------------------------------------------------------ criterion 5

    [Fact]
    public async Task RecordUsage_StoresIdsAndTimesOnly()
    {
        AddRule(_rig, "Regola " + Sentinel);

        var block = await _rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);

        Assert.Contains(Sentinel, block, StringComparison.Ordinal);
        using var raw = Raw(_rig.Paths);
        Assert.Equal(1, Scalar(raw, "SELECT COUNT(*) FROM memory_usage"));
        using var command = raw.CreateCommand();
        command.CommandText = "SELECT * FROM memory_usage";
        using var reader = command.ExecuteReader();
        Assert.Equal(3, reader.FieldCount);
        while (reader.Read())
        {
            for (var i = 0; i < reader.FieldCount; i++)
            {
                Assert.DoesNotContain(Sentinel, Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void RecordUsage_EmptyList_WritesNothing_AndDuplicateIdsCountOnce()
    {
        _rig.MemoryStore.RecordUsage([], "2026-02-01T00:00:00.0000000+00:00");
        Assert.Empty(_rig.MemoryStore.ListUsage(10));

        _rig.MemoryStore.RecordUsage(["mem-aaaaaaaaaaaa", "mem-aaaaaaaaaaaa"], "2026-02-01T00:00:00.0000000+00:00");

        Assert.Equal(1, Assert.Single(_rig.MemoryStore.ListUsage(10)).Uses);
    }

    [Fact]
    public void ListUsage_OrdersByLastUsedDescendingThenId_AndHonoursTheLimit()
    {
        _rig.MemoryStore.RecordUsage(["mem-bbbbbbbbbbbb", "mem-aaaaaaaaaaaa"], "2026-02-01T00:00:00.0000000+00:00");
        _rig.MemoryStore.RecordUsage(["mem-cccccccccccc"], "2026-03-01T00:00:00.0000000+00:00");

        Assert.Equal(["mem-cccccccccccc", "mem-aaaaaaaaaaaa", "mem-bbbbbbbbbbbb"], _rig.MemoryStore.ListUsage(10).Select(e => e.ItemId));
        Assert.Equal(["mem-cccccccccccc", "mem-aaaaaaaaaaaa"], _rig.MemoryStore.ListUsage(2).Select(e => e.ItemId));
    }

    // ------------------------------------------------------------------ criterion 6

    [Fact]
    public void Usage_CountsNeverUsedIn90Days()
    {
        var store = _rig.MemoryStore;
        const string At = "2026-01-01T00:00:00.0000000+00:00";
        var cutoff = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        MemoryItem Make(string id) => new(id, MemoryKinds.Decision, "Decisione " + id, null, null, null, "owner", At, At);
        foreach (var id in new[] { "mem-00000000000a", "mem-00000000000b", "mem-00000000000c", "mem-00000000000d" })
        {
            store.Insert(Make(id));
        }

        store.RecordUsage(["mem-00000000000b"], "2026-10-01T00:00:00.0000000+00:00"); // before the cutoff: stale
        store.RecordUsage(["mem-00000000000c"], "2026-11-15T00:00:00.0000000+00:00"); // after the cutoff: recent
        store.Invalidate("mem-00000000000d", At, "owner"); // never used but invalidated: not counted

        Assert.Equal(2, store.CountNeverUsedSince(cutoff)); // a (never used) and b (used before the cutoff)

        // The owner reading: the same count through the service, over a rig clock-independent scenario (nothing used yet).
        using var rig = new ChatRig();
        AddRule(rig, "Regola uno");
        rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Decisione mai usata", null, null, null), ChatRig.Owner, "corr-usage");
        var invalidated = rig.Memory.Create(new MemoryCreateRequest(MemoryKinds.Decision, "Decisione invalidata", null, null, null), ChatRig.Owner, "corr-usage").Item!;
        rig.MemoryStore.Invalidate(invalidated.Id, At, "owner");

        var result = rig.Memory.Usage(null, ChatRig.Owner, "corr-usage");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal(2, result.NeverUsed90Days);
        Assert.Empty(result.Entries!);
    }

    // ------------------------------------------------------------------ the service reading

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public void Usage_WithALimitOutOfRange_IsInvalid(int limit)
    {
        var result = _rig.Memory.Usage(limit, ChatRig.Owner, "corr-usage");

        Assert.Equal(MemoryOutcome.Invalid, result.Outcome);
        Assert.Null(result.Entries);
    }

    [Fact]
    public void Usage_FromAnUntrustedOrigin_IsDenied_AndAudited()
    {
        _rig.MemoryStore.RecordUsage(["mem-aaaaaaaaaaaa"], "2026-02-01T00:00:00.0000000+00:00");

        var result = _rig.Memory.Usage(null, ChatRig.Untrusted, "corr-usage");

        Assert.Equal(MemoryOutcome.Denied, result.Outcome);
        Assert.Null(result.Entries);
        Assert.NotEmpty(_rig.AuditOf("memory.usage_read"));
    }

    [Fact]
    public async Task Usage_DefaultsTo50Entries()
    {
        _rig.MemoryStore.RecordUsage([.. Enumerable.Range(0, 60).Select(i => $"mem-{i:x12}")], "2026-02-01T00:00:00.0000000+00:00");
        AddRule(_rig, "Regola");
        await _rig.Memory.BuildPromptBlockAsync("ciao", CancellationToken.None);

        var result = _rig.Memory.Usage(null, ChatRig.Owner, "corr-usage");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Equal(50, result.Entries!.Count);
    }
}
