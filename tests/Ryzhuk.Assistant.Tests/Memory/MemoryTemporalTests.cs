using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Memory;

/// <summary>
/// MEMTEMP1: bi-temporal working memory. A change of text, reason or class keeps the previous value as a history row, an item can be
/// invalidated without being forgotten (and never reaches the prompt), and Delete forgets the history too. Real store and audit
/// ledger in a temp directory, production default <see cref="MemorySettings"/>, no network.
/// </summary>
public sealed class MemoryTemporalTests : IDisposable
{
    private const string Correlation = "corr-temporal-test";

    private readonly ChatRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private MemoryItem Add(string kind, string text, string? preferenceClass = null, string? reason = null)
    {
        var result = _rig.Memory.Create(new MemoryCreateRequest(kind, text, reason, null, preferenceClass), ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        return result.Item!;
    }

    private void InjectHistoryFault()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER fault_history BEFORE INSERT ON memory_item_history BEGIN SELECT RAISE(ABORT, 'injected'); END;";
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Migration_FromPreviousSchema_IsAdditiveAndIdempotent()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-memtemp-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AssistantDataPaths(root);
            var connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath, Pooling = false }.ToString();
            using (var connection = SqliteConnectionFactory.Open(connectionString))
            {
                using var command = connection.CreateCommand();
                // The schema before MEMTEMP1, verbatim.
                command.CommandText = """
                    CREATE TABLE memory_items (
                        id TEXT PRIMARY KEY, kind TEXT NOT NULL, text TEXT NOT NULL, reason TEXT, alternatives_json TEXT,
                        preference_class TEXT, source TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
                    CREATE INDEX ix_memory_items_kind ON memory_items (kind, updated_at);
                    CREATE TABLE memory_embeddings (item_id TEXT PRIMARY KEY, embedder TEXT NOT NULL, text_hash TEXT NOT NULL, dims INTEGER NOT NULL, vector BLOB NOT NULL);
                    INSERT INTO memory_items VALUES ('mem-000000000001', 'decision', 'Usiamo SQLite', 'Un file', NULL, NULL, 'owner', '2026-01-01T00:00:00.0000000+00:00', '2026-01-02T00:00:00.0000000+00:00');
                    INSERT INTO memory_items VALUES ('mem-000000000002', 'preference', 'Risposte brevi', NULL, NULL, 'regola', 'owner', '2026-02-01T00:00:00.0000000+00:00', '2026-02-01T00:00:00.0000000+00:00');
                    """;
                command.ExecuteNonQuery();
            }

            var first = new MemoryStore(paths).List();
            var second = new MemoryStore(paths).List();

            Assert.Equal(2, first.Count);
            Assert.All(first, item => Assert.Equal(item.CreatedAt, item.ValidFrom));
            Assert.All(first, item => Assert.Null(item.InvalidatedAt));
            Assert.Equal(first, second, (a, b) => a.Id == b.Id && a.Text == b.Text && a.ValidFrom == b.ValidFrom && a.UpdatedAt == b.UpdatedAt);
            using var check = SqliteConnectionFactory.Open(connectionString);
            using var version = check.CreateCommand();
            version.CommandText = "SELECT COUNT(*), MAX(version) FROM memory_schema";
            using var reader = version.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(5, reader.GetInt32(1));
        }
        finally
        {
            TestDirectories.DeleteRecursive(root);
        }
    }

    [Fact]
    public void Update_KeepsEachPreviousValue_OldestFirst_AndANoOpWritesNoHistory()
    {
        var item = Add(MemoryKinds.Decision, "Prima versione", reason: "Motivo uno");

        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda versione", null, null), ChatRig.Owner, "corr-a").Outcome);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Terza versione", null, null), ChatRig.Owner, "corr-b").Outcome);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest("Terza versione", "Motivo uno", null), ChatRig.Owner, "corr-c").Outcome);

        var history = _rig.MemoryStore.History(item.Id);
        var current = _rig.MemoryStore.Get(item.Id)!;
        Assert.Equal(2, history.Count);
        Assert.Equal(["Prima versione", "Seconda versione"], history.Select(h => h.Text));
        Assert.Equal(["corr-a", "corr-b"], history.Select(h => h.ChangedBy));
        Assert.All(history, h => Assert.Equal(h.ValidTo, h.RecordedAt));
        Assert.All(history, h => Assert.Equal("Motivo uno", h.Reason));
        Assert.Equal(item.CreatedAt, history[0].ValidFrom);
        Assert.Equal(history[0].ValidTo, history[1].ValidFrom);
        Assert.Equal(history[1].ValidTo, current.ValidFrom);
        Assert.Equal("Terza versione", current.Text);
    }

    [Fact]
    public void Update_WhenTheHistoryInsertFails_LeavesTheItemUnchanged()
    {
        var item = Add(MemoryKinds.Decision, "Testo originale");
        InjectHistoryFault();

        Assert.Throws<SqliteException>(() => _rig.MemoryStore.Update(item.Id, "Testo nuovo", null, clearReason: false, null, MemoryStore.Iso(DateTimeOffset.UtcNow), "corr-fault"));

        var stored = _rig.MemoryStore.Get(item.Id)!;
        Assert.Equal("Testo originale", stored.Text);
        Assert.Equal(item.ValidFrom, stored.ValidFrom);
        Assert.Empty(_rig.MemoryStore.History(item.Id));
    }

    [Fact]
    public void Invalidate_HidesTheItem_KeepsItsLastValue_AndIsAuditedWithIdsOnly()
    {
        const string Marker = "SENTINEL-TEMPORAL-71c0";
        var item = Add(MemoryKinds.Decision, "Decisione " + Marker);

        var result = _rig.Memory.Invalidate(item.Id, ChatRig.Owner, "corr-inv");

        Assert.Equal(MemoryOutcome.Ok, result.Outcome);
        Assert.Null(_rig.MemoryStore.Get(item.Id));
        Assert.DoesNotContain(_rig.MemoryStore.List(), i => i.Id == item.Id);
        var invalidated = _rig.MemoryStore.Get(item.Id, includeInvalidated: true)!;
        Assert.NotNull(invalidated.InvalidatedAt);
        var last = Assert.Single(_rig.MemoryStore.History(item.Id));
        Assert.Equal("Decisione " + Marker, last.Text);
        Assert.Equal(invalidated.InvalidatedAt, last.ValidTo);
        Assert.Equal("corr-inv", last.ChangedBy);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.Invalidate(item.Id, ChatRig.Owner, "corr-inv2").Outcome);
        var audit = Assert.Single(_rig.AuditOf("memory.invalidated"));
        Assert.Equal("ok", audit.Outcome);
        Assert.Contains($"id={item.Id}", audit.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, TestDirectories.ReadSharedText(_rig.Paths.AuditLogPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Invalidate_FromAnUntrustedOrigin_IsDenied()
    {
        var item = Add(MemoryKinds.Decision, "Resta valida");

        Assert.Equal(MemoryOutcome.Denied, _rig.Memory.Invalidate(item.Id, ChatRig.Untrusted, Correlation).Outcome);
        Assert.NotNull(_rig.MemoryStore.Get(item.Id));
        Assert.Equal("deny", Assert.Single(_rig.AuditOf("memory.invalidated")).Outcome);
    }

    [Fact]
    public async Task PromptBlock_LeavesOutInvalidatedRulesAndDecisions()
    {
        var rule = Add(MemoryKinds.Preference, "Rispondi sempre in rima baciata", PreferenceClasses.Regola);
        Add(MemoryKinds.Preference, "Firma sempre con il nome del titolare", PreferenceClasses.Regola);
        var decision = Add(MemoryKinds.Decision, "Usiamo SQLite per i backup notturni", reason: "Un solo file");
        const string Query = "dove salviamo i backup notturni con SQLite";
        var before = await _rig.Memory.BuildPromptBlockAsync(Query, CancellationToken.None);
        Assert.Contains("Rispondi sempre in rima baciata", before, StringComparison.Ordinal);
        Assert.Contains("Usiamo SQLite per i backup notturni", before, StringComparison.Ordinal);

        _rig.Memory.Invalidate(rule.Id, ChatRig.Owner, Correlation);
        _rig.Memory.Invalidate(decision.Id, ChatRig.Owner, Correlation);
        var after = await _rig.Memory.BuildPromptBlockAsync(Query, CancellationToken.None);

        Assert.DoesNotContain("Rispondi sempre in rima baciata", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Usiamo SQLite per i backup notturni", after, StringComparison.Ordinal);
        Assert.Contains("Firma sempre con il nome del titolare", after, StringComparison.Ordinal);
        Assert.DoesNotContain("rima baciata", _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
    }

    [Fact]
    public void Promote_OfAnInvalidatedItem_IsNotFound_AndLeavesTheSourceUnchanged()
    {
        var item = new MemoryItem("mem-0000000000aa", MemoryKinds.Preference, "Dato da una pagina", null, null, PreferenceClasses.Ipotesi, MemoryTrust.Tag("chat:c1"), MemoryStore.Iso(DateTimeOffset.UtcNow), MemoryStore.Iso(DateTimeOffset.UtcNow));
        _rig.MemoryStore.Insert(item);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Invalidate(item.Id, ChatRig.Owner, Correlation).Outcome);

        var result = _rig.Memory.Promote(item.Id, PreferenceClasses.Regola, ChatRig.Owner, Correlation);

        Assert.Equal(MemoryOutcome.NotFound, result.Outcome);
        var stored = _rig.MemoryStore.Get(item.Id, includeInvalidated: true)!;
        Assert.Equal(item.Source, stored.Source);
        Assert.Equal(PreferenceClasses.Ipotesi, stored.PreferenceClass);
    }

    [Fact]
    public void Learning_AgainATextWhoseOnlyMatchIsInvalidated_StoresItAgain()
    {
        const string Message = "Ricorda che il venerdì non lavoro";
        var first = _rig.Memory.LearnFromOwnerMessage(Message, ChatRig.Owner, "conv-1", Correlation);
        var learned = Assert.Single(first);
        var item = Assert.Single(_rig.MemoryStore.List(MemoryKinds.Preference));
        Assert.Empty(_rig.Memory.LearnFromOwnerMessage(Message, ChatRig.Owner, "conv-1", Correlation));
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Invalidate(item.Id, ChatRig.Owner, Correlation).Outcome);

        var again = _rig.Memory.LearnFromOwnerMessage(Message, ChatRig.Owner, "conv-2", Correlation);

        Assert.Equal(learned, Assert.Single(again));
        var relearned = Assert.Single(_rig.MemoryStore.List(MemoryKinds.Preference));
        Assert.NotEqual(item.Id, relearned.Id);
    }

    [Fact]
    public void Archive_KeepsTheHistory_AlsoOfAnInvalidatedItem()
    {
        var item = Add(MemoryKinds.Decision, "Uno");
        _rig.Memory.Update(item.Id, new MemoryPatchRequest("Due", null, null), ChatRig.Owner, Correlation);
        var other = Add(MemoryKinds.Decision, "Altro");
        _rig.Memory.Update(other.Id, new MemoryPatchRequest("Altro due", null, null), ChatRig.Owner, Correlation);
        _rig.Memory.Invalidate(other.Id, ChatRig.Owner, Correlation);
        Assert.NotEmpty(_rig.MemoryStore.History(item.Id));

        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive(item.Id, ChatRig.Owner, Correlation).Outcome);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Archive(other.Id, ChatRig.Owner, Correlation).Outcome);

        Assert.NotEmpty(_rig.MemoryStore.History(item.Id));
        Assert.NotEmpty(_rig.MemoryStore.History(other.Id));
        Assert.Null(_rig.MemoryStore.Get(other.Id, includeInvalidated: true));
        Assert.NotNull(_rig.MemoryStore.GetIncludingArchived(other.Id));
    }

    [Fact]
    public async Task AnInvalidatedSummary_StaysOutOfThePromptAndTheSearch()
    {
        var now = MemoryStore.Iso(DateTimeOffset.UtcNow);
        var summary = new MemoryItem("mem-0000000000d1", MemoryKinds.SessionSummary, "Riassunto dei backup notturni", "Riprendi dai backup notturni", null, null, "chat:c1", now, now);
        _rig.MemoryStore.ReplaceSummary(summary);
        Assert.Contains("Riprendi dai backup notturni", _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);

        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Invalidate(summary.Id, ChatRig.Owner, Correlation).Outcome);

        Assert.Null(_rig.MemoryStore.LatestSummary());
        Assert.DoesNotContain("backup notturni", _rig.Memory.BuildPromptBlock(), StringComparison.Ordinal);
        Assert.DoesNotContain("backup notturni", await _rig.Memory.BuildPromptBlockAsync("backup notturni", CancellationToken.None), StringComparison.Ordinal);
        var search = await _rig.Memory.SearchAsync("backup notturni", null, ChatRig.Owner, Correlation, CancellationToken.None);
        Assert.DoesNotContain(search.Hits!, h => h.Item.Id == summary.Id);
    }

    [Fact]
    public void ReplacingOrRetainingASummary_KeepsItsHistory()
    {
        var store = _rig.MemoryStore;
        var old = MemoryStore.Iso(DateTimeOffset.UtcNow.AddDays(-400));
        var first = new MemoryItem("mem-0000000000c1", MemoryKinds.SessionSummary, "Riassunto vecchio", "Ripresa", null, null, "chat:c1", old, old);
        var second = new MemoryItem("mem-0000000000c2", MemoryKinds.SessionSummary, "Riassunto due", "Ripresa", null, null, "chat:c2", old, old);
        store.Insert(first);
        store.Insert(second);
        store.Update(first.Id, "Riassunto corretto", null, clearReason: false, null, old, Correlation);
        store.Update(second.Id, "Riassunto due corretto", null, clearReason: false, null, old, Correlation);
        Assert.NotEmpty(store.History(first.Id));
        Assert.NotEmpty(store.History(second.Id));

        store.ReplaceSummary(first with { Id = "mem-0000000000c3", Text = "Riassunto nuovo" });
        // The correction and the replacement are both versions of the same record; the id stays and the new id is never stored.
        Assert.Equal(2, store.History(first.Id).Count);
        Assert.Null(store.Get("mem-0000000000c3"));
        Assert.Equal("Riassunto nuovo", store.Get(first.Id)!.Text);
        Assert.NotEmpty(store.History(second.Id));
        store.MarkSummariesDormantBefore(DateTimeOffset.UtcNow.AddDays(-1));

        Assert.NotEmpty(store.History(second.Id));
    }

    [Fact]
    public void Hostile_HistoryText_RoundTripsNonAsciiCrlfAndALongValue()
    {
        var store = _rig.MemoryStore;
        var now = MemoryStore.Iso(DateTimeOffset.UtcNow);
        var odd = "Perché € 日本語 ﻿bom\r\nriga due\r\n";
        var longText = new string('x', 4000);
        var item = new MemoryItem("mem-0000000000bb", MemoryKinds.Decision, odd, "motivo\r\nè", null, null, "owner", now, now);
        store.Insert(item);

        store.Update(item.Id, longText, null, clearReason: false, null, now, "corr-1");
        store.Update(item.Id, "fine", null, clearReason: false, null, now, "corr-2");

        var history = store.History(item.Id);
        Assert.Equal(odd, history[0].Text);
        Assert.Equal("motivo\r\nè", history[0].Reason);
        Assert.Equal(longText, history[1].Text);
    }

    [Fact]
    public async Task Hostile_TwoConcurrentUpdates_LeaveTwoHistoryRows_AndNoLostUpdate()
    {
        var item = Add(MemoryKinds.Decision, "Originale");
        using var start = new Barrier(2);
        string[] texts = ["Versione A", "Versione B"];

        await Task.WhenAll(texts.Select(text => Task.Run(() =>
        {
            start.SignalAndWait();
            Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Update(item.Id, new MemoryPatchRequest(text, null, null), ChatRig.Owner, "corr-" + text).Outcome);
        })));

        var history = _rig.MemoryStore.History(item.Id);
        var final = _rig.MemoryStore.Get(item.Id)!.Text;
        Assert.Equal(2, history.Count);
        Assert.Equal("Originale", history[0].Text);
        Assert.Contains(history[1].Text, texts);
        Assert.Equal(texts.Single(t => t != history[1].Text), final);
        Assert.Equal(history[0].ValidTo, history[1].ValidFrom);
        Assert.All(history, h => Assert.True(string.CompareOrdinal(h.ValidFrom, h.ValidTo) <= 0, $"{h.ValidFrom} > {h.ValidTo}"));
    }

    [Theory]
    [InlineData("mem-000000000001' OR '1'='1")]
    [InlineData("'; DROP TABLE memory_items; --")]
    [InlineData("%")]
    public void Hostile_AnIdWithSqlMetacharacters_IsNotFound(string id)
    {
        Add(MemoryKinds.Decision, "Esiste");

        Assert.Null(_rig.MemoryStore.Get(id, includeInvalidated: true));
        Assert.Null(_rig.MemoryStore.Invalidate(id, MemoryStore.Iso(DateTimeOffset.UtcNow), Correlation));
        Assert.Empty(_rig.MemoryStore.History(id));
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.Invalidate(id, ChatRig.Owner, Correlation).Outcome);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.History(id, ChatRig.Owner, Correlation).Outcome);
        Assert.Single(_rig.MemoryStore.List());
    }

    // ------------------------------------------------------------------ MEMTEMP1B: service History and Promote history

    private MemoryItem InsertTagged(string id, string preferenceClass)
    {
        var now = MemoryStore.Iso(DateTimeOffset.UtcNow.AddMinutes(-1));
        var item = new MemoryItem(id, MemoryKinds.Preference, "Dato da una pagina", null, null, preferenceClass, MemoryTrust.Tag("chat:c1"), now, now);
        _rig.MemoryStore.Insert(item);
        return _rig.MemoryStore.Get(id)!;
    }

    [Fact]
    public void History_IsOwnerOnly_StaysReadableAfterInvalidate_AndIsNotFoundForUnknownIds()
    {
        var item = Add(MemoryKinds.Decision, "Prima");
        _rig.Memory.Update(item.Id, new MemoryPatchRequest("Seconda", null, null), ChatRig.Owner, "corr-a");

        var history = _rig.Memory.History(item.Id, ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, history.Outcome);
        Assert.Equal("Prima", Assert.Single(history.Entries!).Text);
        var refused = _rig.Memory.History(item.Id, ChatRig.Untrusted, Correlation);
        Assert.Equal(MemoryOutcome.Denied, refused.Outcome);
        Assert.Null(refused.Entries);
        var deny = Assert.Single(_rig.AuditOf("memory.history_read"));
        Assert.Equal("deny", deny.Outcome);
        Assert.Contains($"id={item.Id}", deny.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Prima", deny.Detail, StringComparison.Ordinal);

        _rig.Memory.Invalidate(item.Id, ChatRig.Owner, "corr-b");
        var after = _rig.Memory.History(item.Id, ChatRig.Owner, Correlation);
        Assert.Equal(MemoryOutcome.Ok, after.Outcome);
        Assert.Equal(["Prima", "Seconda"], after.Entries!.Select(e => e.Text));

        var fresh = Add(MemoryKinds.Decision, "Mai cambiata");
        Assert.Empty(_rig.Memory.History(fresh.Id, ChatRig.Owner, Correlation).Entries!);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.History("mem-0123456789ab", ChatRig.Owner, Correlation).Outcome);
    }

    [Fact]
    public void Promote_WritesAHistoryRow_OnlyWhenTheClassChanges()
    {
        var changed = InsertTagged("mem-0000000000c1", PreferenceClasses.Ipotesi);
        var same = InsertTagged("mem-0000000000c2", PreferenceClasses.Preferenza);

        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Promote(changed.Id, PreferenceClasses.Regola, ChatRig.Owner, "corr-promote").Outcome);
        Assert.Equal(MemoryOutcome.Ok, _rig.Memory.Promote(same.Id, PreferenceClasses.Preferenza, ChatRig.Owner, "corr-same").Outcome);

        var row = Assert.Single(_rig.Memory.History(changed.Id, ChatRig.Owner, Correlation).Entries!);
        Assert.Equal(PreferenceClasses.Ipotesi, row.PreferenceClass);
        Assert.Equal(changed.Source, row.Source);
        Assert.Equal("corr-promote", row.ChangedBy);
        Assert.Equal(row.ValidTo, _rig.MemoryStore.Get(changed.Id)!.ValidFrom);
        Assert.Empty(_rig.MemoryStore.History(same.Id));

        // Failed promotions write no row.
        var denied = InsertTagged("mem-0000000000c3", PreferenceClasses.Ipotesi);
        Assert.Equal(MemoryOutcome.Denied, _rig.Memory.Promote(denied.Id, PreferenceClasses.Regola, ChatRig.Untrusted, "corr-deny").Outcome);
        Assert.Equal(MemoryOutcome.NotFound, _rig.Memory.Promote("mem-0000000000ff", PreferenceClasses.Regola, ChatRig.Owner, "corr-nf").Outcome);
        Assert.Equal(MemoryOutcome.Invalid, _rig.Memory.Promote(changed.Id, PreferenceClasses.Preferenza, ChatRig.Owner, "corr-again").Outcome);
        Assert.Empty(_rig.MemoryStore.History(denied.Id));
        Assert.Empty(_rig.MemoryStore.History("mem-0000000000ff"));
        Assert.Single(_rig.MemoryStore.History(changed.Id));
    }

    [Fact]
    public void Promote_WhenTheHistoryInsertFails_LeavesTheClassAndSourceUnchanged()
    {
        var item = InsertTagged("mem-0000000000c4", PreferenceClasses.Ipotesi);
        InjectHistoryFault();

        Assert.Throws<SqliteException>(() => _rig.Memory.Promote(item.Id, PreferenceClasses.Regola, ChatRig.Owner, "corr-fault"));

        Assert.Equal(item, _rig.MemoryStore.Get(item.Id));
        Assert.Empty(_rig.MemoryStore.History(item.Id));
    }
}
