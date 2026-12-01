using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Memory;

/// <summary>
/// The working memory (TASK-043a) in the shared <c>assistant.db</c>: same pattern as <c>ConversationStore</c> (one connection per
/// call, WAL, <see cref="SqliteConnectionFactory"/>, <c>CREATE TABLE IF NOT EXISTS</c>). Every write is one statement or one
/// transaction, so a crash never leaves half an item. TASK-043b adds <c>memory_embeddings</c>, the cache of the Ollama vectors of the
/// semantic search: the vector of an item stays when the item is rewritten or archived (never deleted, DEC-042). MEMTEMP1 makes items bi-temporal: a
/// change of text, reason or class first copies the previous value into <c>memory_item_history</c> (same transaction), an item can
/// be invalidated (<c>invalidated_at</c>) without being forgotten, and reads skip invalidated items unless asked.
/// </summary>
public sealed class MemoryStore
{
    private const string Select = "SELECT id, kind, text, reason, alternatives_json, preference_class, source, created_at, updated_at, valid_from, invalidated_at, area, form, state FROM memory_items";
    private const string Valid = " invalidated_at IS NULL AND state = 'active'";
    // FEATM1B: Invalidate may also end a row the detector put in conflict; every other reader keeps Valid (the prompt sees only active).
    private const string ValidOrInConflict = " invalidated_at IS NULL AND state IN ('active', 'in_conflict')";
    // MEMLOCAL1A: what the includeInvalidated paths may see: every row that is not archived (active or dormant, invalidated or not).
    private const string NotArchived = " state <> 'archived'";
    private const int SchemaVersion = 5;

    private readonly string _connectionString;

    public MemoryStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public void Insert(MemoryItem item)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        AddInsert(command, item);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// MEMARCH1B (D6, never delete): a new summary of a conversation is a new VERSION of its record, never a replacement row: the
    /// not-archived summary of the slot (the tagged and the untagged source are the same slot) is kept in the history and updated in place
    /// (id stable, a dormant one revives), all in one IMMEDIATE transaction. With none, or only an archived or owner-invalidated one (never
    /// revived by summarization), the summary is inserted as a new row. Returns the stored row: its id is the caller's to audit and return.
    /// </summary>
    public MemoryItem ReplaceSummary(MemoryItem summary)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var baseSource = summary.Source is null ? null : MemoryTrust.Clear(summary.Source);
        MemoryItem? existing;
        using (var find = connection.CreateCommand())
        {
            find.Transaction = transaction;
            // The tag is part of the source, but a conversation still has ONE summary: the tagged and the untagged form are the same slot.
            find.CommandText = Select + " WHERE kind = $kind AND source IN ($source, $tagged) AND state IN ('active', 'dormant') AND invalidated_at IS NULL ORDER BY updated_at DESC, id ASC LIMIT 1";
            find.Parameters.AddWithValue("$kind", MemoryKinds.SessionSummary);
            find.Parameters.AddWithValue("$source", (object?)baseSource ?? DBNull.Value);
            find.Parameters.AddWithValue("$tagged", baseSource is null ? DBNull.Value : MemoryTrust.Tag(baseSource));
            using var reader = find.ExecuteReader();
            existing = reader.Read() ? Read(reader) : null;
        }

        if (existing is null)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            AddInsert(insert, summary);
            insert.ExecuteNonQuery();
            transaction.Commit();
            return summary;
        }

        var at = NotBefore(summary.UpdatedAt, existing);
        InsertHistory(connection, transaction, existing, at, changedBy: null);
        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE memory_items SET
                    text = $text,
                    reason = $reason,
                    alternatives_json = $alternatives,
                    source = $source,
                    updated_at = $at,
                    valid_from = $at,
                    state = 'active',
                    prior_state = NULL
                WHERE id = $id
                """;
            update.Parameters.AddWithValue("$id", existing.Id);
            update.Parameters.AddWithValue("$text", summary.Text);
            update.Parameters.AddWithValue("$reason", (object?)summary.Reason ?? DBNull.Value);
            update.Parameters.AddWithValue("$alternatives", summary.Alternatives is null ? DBNull.Value : JsonSerializer.Serialize(summary.Alternatives));
            update.Parameters.AddWithValue("$source", (object?)summary.Source ?? DBNull.Value);
            update.Parameters.AddWithValue("$at", at);
            update.ExecuteNonQuery();
        }

        var stored = ReadItemAnyState(connection, transaction, existing.Id) ?? throw new InvalidOperationException("The updated summary row is missing.");
        transaction.Commit();
        return stored;
    }

    /// <summary>One item, or null when missing; an invalidated item counts as missing unless <paramref name="includeInvalidated"/>.</summary>
    public MemoryItem? Get(string id, bool includeInvalidated = false)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + " WHERE id = $id" + (includeInvalidated ? " AND" + NotArchived : " AND" + Valid);
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>Items of one kind (null = all) that are still valid, most recently changed first.</summary>
    public IReadOnlyList<MemoryItem> List(string? kind = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + " WHERE ($kind IS NULL OR kind = $kind) AND" + Valid + " ORDER BY updated_at DESC, id ASC";
        command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var items = new List<MemoryItem>();
        while (reader.Read())
        {
            items.Add(Read(reader));
        }

        return items;
    }

    // MEMLOCAL1B1: the two constant fragments of Page; nothing from the caller is ever concatenated into SQL, only bound as parameters.
    private const string PageBase = " WHERE state = $state AND invalidated_at IS NULL AND ($area IS NULL OR area = $area) AND ($form IS NULL OR form = $form)";
    private const string PageCursor = " AND (updated_at < $u OR (updated_at = $u AND id < $i))";

    /// <summary>
    /// MEMLOCAL1B1: one keyset page of the still-valid items in <c>q.State</c>, newest first (<c>updated_at DESC, id DESC</c>, so rows with
    /// the same time keep a total order and none is skipped or repeated across pages). Reads <c>Limit + 1</c> rows to know if more follow.
    /// A cursor that does not decode is an <see cref="ArgumentException"/>: the callers validate it first.
    /// </summary>
    public (IReadOnlyList<MemoryItem> Items, bool HasMore) Page(MemoryQuery q)
    {
        string updatedAt = "";
        string cursorId = "";
        if (q.Cursor is not null && !MemoryCursor.TryDecode(q.Cursor, out updatedAt, out cursorId))
        {
            throw new ArgumentException("The cursor is not valid.", nameof(q));
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + PageBase + (q.Cursor is null ? "" : PageCursor) + " ORDER BY updated_at DESC, id DESC LIMIT $take";
        command.Parameters.AddWithValue("$state", q.State);
        command.Parameters.AddWithValue("$area", (object?)q.Area ?? DBNull.Value);
        command.Parameters.AddWithValue("$form", (object?)q.Form ?? DBNull.Value);
        command.Parameters.AddWithValue("$take", q.Limit + 1);
        if (q.Cursor is not null)
        {
            command.Parameters.AddWithValue("$u", updatedAt);
            command.Parameters.AddWithValue("$i", cursorId);
        }

        using var reader = command.ExecuteReader();
        var items = new List<MemoryItem>();
        while (reader.Read())
        {
            items.Add(Read(reader));
        }

        var hasMore = items.Count > q.Limit;
        return (hasMore ? items.GetRange(0, q.Limit) : items, hasMore);
    }

    // MEMARCH1D: the constant WHERE of PageArchived. Every archived row, invalidated or not: the archive view is where a forgotten
    // memory is restored from, so none may be left out of it.
    private const string ArchivedBase = " WHERE state = 'archived'";

    /// <summary>
    /// MEMARCH1D: one keyset page of the archived items, newest first, with the same order, cursor and <c>Limit + 1</c> look-ahead as
    /// <see cref="Page"/> but no area or form filter. A cursor that does not decode is an <see cref="ArgumentException"/>.
    /// </summary>
    public (IReadOnlyList<MemoryItem> Items, bool HasMore) PageArchived(MemoryArchiveQuery q)
    {
        string updatedAt = "";
        string cursorId = "";
        if (q.Cursor is not null && !MemoryCursor.TryDecode(q.Cursor, out updatedAt, out cursorId))
        {
            throw new ArgumentException("The cursor is not valid.", nameof(q));
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + ArchivedBase + (q.Cursor is null ? "" : PageCursor) + " ORDER BY updated_at DESC, id DESC LIMIT $take";
        command.Parameters.AddWithValue("$take", q.Limit + 1);
        if (q.Cursor is not null)
        {
            command.Parameters.AddWithValue("$u", updatedAt);
            command.Parameters.AddWithValue("$i", cursorId);
        }

        using var reader = command.ExecuteReader();
        var items = new List<MemoryItem>();
        while (reader.Read())
        {
            items.Add(Read(reader));
        }

        var hasMore = items.Count > q.Limit;
        return (hasMore ? items.GetRange(0, q.Limit) : items, hasMore);
    }

    /// <summary>
    /// MEMLOCAL1C2: the active, not invalidated items for the galaxy, newest first (<c>updated_at DESC, id DESC</c>), at most
    /// <paramref name="max"/>; <c>Truncated</c> says more existed. One query on <c>memory_items</c>: it never reads embeddings.
    /// </summary>
    public (IReadOnlyList<MemoryItem> Items, bool Truncated) ListForGalaxy(int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + " WHERE" + Valid + " ORDER BY updated_at DESC, id DESC LIMIT $take";
        command.Parameters.AddWithValue("$take", max + 1);
        using var reader = command.ExecuteReader();
        var items = new List<MemoryItem>();
        while (reader.Read())
        {
            items.Add(Read(reader));
        }

        var truncated = items.Count > max;
        return (truncated ? items.GetRange(0, max) : items, truncated);
    }

    // MEMLOCAL1C1: the Select columns with the m. prefix, for the join below; a constant, nothing from the caller is concatenated.
    private const string SelectJoined = "SELECT m.id, m.kind, m.text, m.reason, m.alternatives_json, m.preference_class, m.source, m.created_at, m.updated_at, m.valid_from, m.invalidated_at, m.area, m.form, m.state, bm25(memory_fts) AS rank FROM memory_fts"
        + " JOIN memory_items m ON m.id = memory_fts.id"
        + " WHERE memory_fts MATCH $match AND m.invalidated_at IS NULL AND m.state IN ('active', $dormant)"
        + " ORDER BY rank LIMIT $limit";

    /// <summary>
    /// MEMLOCAL1C1: the valid items whose text or reason match the FTS5 string <paramref name="match"/> (built by
    /// <see cref="MemoryFtsQuery.Build"/>), best bm25 first (the rank is smaller for a better match). The index is joined to the item on
    /// the id column, never the rowid, and only to an item that is still valid: an archived or invalidated item, or an index row whose item
    /// is gone, never comes back. Dormant items are searchable on request, archived ones never. A string FTS5 refuses is an
    /// <see cref="ArgumentException"/>: the callers build it with <see cref="MemoryFtsQuery"/>, so this is defence in depth.
    /// </summary>
    public IReadOnlyList<(MemoryItem Item, double Rank)> SearchText(string match, bool includeDormant, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectJoined;
        command.Parameters.AddWithValue("$match", match);
        command.Parameters.AddWithValue("$dormant", includeDormant ? MemoryStates.Dormant : MemoryStates.Active);
        command.Parameters.AddWithValue("$limit", limit);
        var hits = new List<(MemoryItem, double)>();
        try
        {
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                hits.Add((Read(reader), reader.GetDouble(14)));
            }
        }
        catch (SqliteException ex)
        {
            throw new ArgumentException("The search string is not valid.", nameof(match), ex);
        }

        return hits;
    }

    /// <summary>
    /// MEMLOCAL1B1: how many items sit in each state; a state with none counts 0. An invalidated item is history, not a live memory, so
    /// it counts only once archived (the archive keeps everything the owner forgot).
    /// </summary>
    public IReadOnlyDictionary<string, int> CountByState()
    {
        var counts = new Dictionary<string, int>
        {
            [MemoryStates.Active] = 0,
            [MemoryStates.Dormant] = 0,
            [MemoryStates.InConflict] = 0,
            [MemoryStates.Archived] = 0,
        };
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state, COUNT(*) FROM memory_items WHERE invalidated_at IS NULL OR state = 'archived' GROUP BY state";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            counts[reader.GetString(0)] = reader.GetInt32(1);
        }

        return counts;
    }

    /// <summary>The most recently written session summary that is still valid, or null.</summary>
    public MemoryItem? LatestSummary()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Select + " WHERE kind = $kind AND" + Valid + " ORDER BY updated_at DESC, id ASC LIMIT 1";
        command.Parameters.AddWithValue("$kind", MemoryKinds.SessionSummary);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>
    /// Changes the given fields of one valid item in a single transaction and returns it, or null when it does not exist or is
    /// invalidated. A null argument keeps the stored value; <paramref name="clearReason"/> clears the reason. When text, reason or
    /// class actually change, the previous value is first copied into the history (valid until <paramref name="updatedAt"/>, changed
    /// by <paramref name="changedBy"/>) and the item is valid from <paramref name="updatedAt"/>; a no-op writes no history.
    /// </summary>
    /// <remarks>MEMFORGET1A: with <paramref name="snapshotId"/>, an actual change first keeps the whole item and its history as a restorable snapshot, in the same transaction.</remarks>
    public MemoryItem? Update(string id, string? text, string? reason, bool clearReason, string? preferenceClass, string updatedAt, string? changedBy = null, string? snapshotId = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var current = ReadItem(connection, transaction, id, includeInvalidated: false);
        if (current is null)
        {
            return null;
        }

        updatedAt = NotBefore(updatedAt, current);
        var newText = text ?? current.Text;
        var newReason = clearReason ? null : reason ?? current.Reason;
        var newClass = preferenceClass ?? current.PreferenceClass;
        var changed = newText != current.Text || newReason != current.Reason || newClass != current.PreferenceClass;
        if (changed)
        {
            if (snapshotId is not null)
            {
                InsertSnapshot(connection, transaction, current, snapshotId, MemorySnapshotOperations.Update, updatedAt, changedBy);
            }

            InsertHistory(connection, transaction, current, updatedAt, changedBy);
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE memory_items SET
                    text = $text,
                    reason = $reason,
                    preference_class = $class,
                    updated_at = $updated,
                    valid_from = CASE WHEN $changed = 1 THEN $updated ELSE valid_from END
                WHERE id = $id
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$text", newText);
            command.Parameters.AddWithValue("$reason", (object?)newReason ?? DBNull.Value);
            command.Parameters.AddWithValue("$class", (object?)newClass ?? DBNull.Value);
            command.Parameters.AddWithValue("$updated", updatedAt);
            command.Parameters.AddWithValue("$changed", changed ? 1 : 0);
            command.ExecuteNonQuery();
        }

        var updated = ReadItem(connection, transaction, id, includeInvalidated: false);
        transaction.Commit();
        return updated;
    }

    /// <summary>
    /// MEMTEMP1: marks one valid item as no longer true at <paramref name="at"/> without forgetting it: its last value goes into the
    /// history and <c>invalidated_at</c> is set, in one transaction. Returns the invalidated item, or null when it is missing or
    /// already invalid.
    /// </summary>
    public MemoryItem? Invalidate(string id, string at, string? changedBy)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var current = ReadItem(connection, transaction, id, includeInvalidated: false, includeInConflict: true);
        if (current is null)
        {
            return null;
        }

        at = NotBefore(at, current);
        InsertHistory(connection, transaction, current, at, changedBy);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE memory_items SET invalidated_at = $at WHERE id = $id";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$at", at);
            command.ExecuteNonQuery();
        }

        var invalidated = ReadItem(connection, transaction, id, includeInvalidated: true);
        transaction.Commit();
        return invalidated;
    }

    /// <summary>MEMTEMP1: the previous values of one item, oldest first (empty when none or when the item was deleted).</summary>
    public IReadOnlyList<MemoryHistoryEntry> History(string id)
    {
        using var connection = Open();
        return ReadHistory(connection, transaction: null, id);
    }

    private static List<MemoryHistoryEntry> ReadHistory(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT item_id, text, reason, preference_class, source, valid_from, valid_to, recorded_at, changed_by
            FROM memory_item_history WHERE item_id = $id AND reverted_at IS NULL ORDER BY rowid ASC
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var entries = new List<MemoryHistoryEntry>();
        while (reader.Read())
        {
            entries.Add(new MemoryHistoryEntry(
                reader.GetString(0),
                reader.GetString(1),
                NullableString(reader, 2),
                NullableString(reader, 3),
                NullableString(reader, 4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                NullableString(reader, 8)));
        }

        return entries;
    }

    /// <summary>
    /// SEC1-S5: compare-and-set of the provenance and class of one item: applies only while the stored source still equals
    /// <paramref name="expectedSource"/>, so of two concurrent promotions exactly one wins. Returns the item, or null when it is gone or
    /// its source changed. MEMTEMP1B: when the class actually changes, the previous value is first copied into the history (changed by
    /// <paramref name="changedBy"/>) and the item is valid from <paramref name="updatedAt"/>, in the same transaction.
    /// </summary>
    public MemoryItem? TryChangeTrust(string id, string expectedSource, string newSource, string? preferenceClass, string updatedAt, string? changedBy = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var current = ReadItem(connection, transaction, id, includeInvalidated: false);
        if (current is null || current.Source != expectedSource)
        {
            return null;
        }

        updatedAt = NotBefore(updatedAt, current);
        var classChanged = preferenceClass != current.PreferenceClass;
        if (classChanged)
        {
            InsertHistory(connection, transaction, current, updatedAt, changedBy);
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE memory_items SET source = $new, preference_class = $class, updated_at = $updated,
                    valid_from = CASE WHEN $changed = 1 THEN $updated ELSE valid_from END
                WHERE id = $id AND source = $expected AND
                """ + Valid;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$expected", expectedSource);
            command.Parameters.AddWithValue("$new", newSource);
            command.Parameters.AddWithValue("$class", (object?)preferenceClass ?? DBNull.Value);
            command.Parameters.AddWithValue("$updated", updatedAt);
            command.Parameters.AddWithValue("$changed", classChanged ? 1 : 0);
            if (command.ExecuteNonQuery() == 0)
            {
                return null;
            }
        }

        MemoryItem? updated;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = Select + " WHERE id = $id";
            read.Parameters.AddWithValue("$id", id);
            using var reader = read.ExecuteReader();
            updated = reader.Read() ? Read(reader) : null;
        }

        transaction.Commit();
        return updated;
    }

    /// <summary>
    /// MEMTEMP1B: undoes a <see cref="TryChangeTrust"/> whose audit could not be written: while the source is still
    /// <paramref name="changedSource"/>, the item gets back source, class and times of <paramref name="original"/> and the history row
    /// that change wrote (by <paramref name="changedBy"/>) is marked reverted (<c>reverted_at</c>, hidden from <see cref="History"/>, kept
    /// in the table: nothing is deleted), in one transaction. The item is read in any state: one archived between the promotion and
    /// the failed audit is still reverted.
    /// </summary>
    public void RevertTrustChange(MemoryItem original, string changedSource, string changedBy)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var current = ReadItemAnyState(connection, transaction, original.Id);
        if (current is null || current.Source != changedSource)
        {
            return;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE memory_items SET source = $source, preference_class = $class, updated_at = $updated, valid_from = $from
                WHERE id = $id AND source = $changed
                """;
            command.Parameters.AddWithValue("$id", original.Id);
            command.Parameters.AddWithValue("$changed", changedSource);
            command.Parameters.AddWithValue("$source", (object?)original.Source ?? DBNull.Value);
            command.Parameters.AddWithValue("$class", (object?)original.PreferenceClass ?? DBNull.Value);
            command.Parameters.AddWithValue("$updated", original.UpdatedAt);
            command.Parameters.AddWithValue("$from", (object?)original.ValidFrom ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        // Only a class change wrote a history row.
        if (current.PreferenceClass != original.PreferenceClass)
        {
            using var history = connection.CreateCommand();
            history.Transaction = transaction;
            history.CommandText = """
                UPDATE memory_item_history SET reverted_at = $at
                WHERE rowid = (SELECT MAX(rowid) FROM memory_item_history
                               WHERE item_id = $id AND changed_by = $by AND reverted_at IS NULL)
                """;
            history.Parameters.AddWithValue("$id", original.Id);
            history.Parameters.AddWithValue("$by", changedBy);
            history.Parameters.AddWithValue("$at", Iso(DateTimeOffset.UtcNow));
            history.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// MEMARCH1A2 (D6, never delete): forgets one item (valid, invalidated or dormant) by archiving it: <c>prior_state</c> keeps the state it
    /// had, <c>state</c> becomes archived, and the row, its history and its vector stay. With <paramref name="snapshotId"/> the item and its
    /// history are first kept as a restorable snapshot in the same IMMEDIATE transaction (a failed snapshot archives nothing). False when
    /// the item is unknown or already archived.
    /// </summary>
    public bool Archive(string id, string? snapshotId = null, string? at = null, string? changedBy = null) =>
        TryArchive(id, snapshotId, at ?? Iso(DateTimeOffset.UtcNow), changedBy) is not null;

    /// <summary>
    /// <see cref="Archive"/> that also returns what the undo of this very call needs: the row as it was (state, prior state, updated_at,
    /// read inside the write transaction, never in an earlier read) and the stamp this call wrote. Null when the item is unknown or already archived.
    /// </summary>
    public StateChangeReceipt? TryArchive(string id, string? snapshotId, string at, string? changedBy)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        var current = ReadItem(connection, transaction, id, includeInvalidated: true);
        if (current is null)
        {
            return null;
        }

        var receipt = new StateChangeReceipt(current.State ?? MemoryStates.Active, ReadPriorState(connection, transaction, id), current.UpdatedAt, at);
        if (snapshotId is not null)
        {
            InsertSnapshot(connection, transaction, current, snapshotId, MemorySnapshotOperations.Archive, at, changedBy);
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE memory_items SET prior_state = state, state = 'archived', updated_at = $at WHERE id = $id AND state <> 'archived'";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$at", at);
        var archived = command.ExecuteNonQuery() > 0;
        transaction.Commit();
        return archived ? receipt : null;
    }

    private static string? ReadPriorState(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT prior_state FROM memory_items WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    /// <summary>The item in any state, archived included (restore from the archive, tests); null when unknown.</summary>
    public MemoryItem? GetIncludingArchived(string id)
    {
        using var connection = Open();
        return ReadItemAnyState(connection, transaction: null, id);
    }

    /// <summary>MEMFORGET1A: the restorable snapshots (not yet consumed), newest first. They are never read by lists, the prompt or the search.</summary>
    public IReadOnlyList<MemorySnapshot> ListSnapshots()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, item_id, operation, created_at, item_json, history_json FROM memory_snapshots WHERE consumed_at IS NULL ORDER BY created_at DESC, rowid DESC";
        using var reader = command.ExecuteReader();
        var snapshots = new List<MemorySnapshot>();
        while (reader.Read())
        {
            if (ReadSnapshot(reader) is { } snapshot)
            {
                snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    /// <summary>MEMFORGET1A: true when a restorable (not yet consumed) snapshot with this id exists.</summary>
    public bool HasSnapshot(string snapshotId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM memory_snapshots WHERE id = $id AND consumed_at IS NULL";
        command.Parameters.AddWithValue("$id", snapshotId);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// MEMARCH1C (D6): puts one snapshot back and marks it consumed (<c>consumed_at</c>), in one IMMEDIATE transaction (so of two racing
    /// restores exactly one wins). No row of any memory table is removed. When the item exists now (any state, archived included) its current
    /// value and history are first kept as snapshot <paramref name="undoSnapshotId"/>; the row takes the snapshot values and the snapshot's
    /// state (active when unknown), and the replaced value becomes a history version only when it really differs. When the row is gone
    /// (removed by a pre-D6 hard delete) it is inserted again with the snapshot history entries that are not already there. Returns the restored
    /// item, or null when the snapshot does not exist, is consumed or is unreadable; <paramref name="undoSnapshotWritten"/> says whether the undo snapshot was kept.
    /// </summary>
    public MemoryItem? RestoreSnapshot(string snapshotId, string undoSnapshotId, string at, string? changedBy, out bool undoSnapshotWritten)
    {
        undoSnapshotWritten = false;
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: read-then-write
        MemorySnapshot? snapshot;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT id, item_id, operation, created_at, item_json, history_json FROM memory_snapshots WHERE id = $id AND consumed_at IS NULL";
            read.Parameters.AddWithValue("$id", snapshotId);
            using var reader = read.ExecuteReader();
            snapshot = reader.Read() ? ReadSnapshot(reader) : null;
        }

        if (snapshot is null || snapshot.Item.Id != snapshot.ItemId)
        {
            return null;
        }

        var id = snapshot.ItemId;
        var wanted = snapshot.Item;
        if (ReadItemAnyState(connection, transaction, id) is { } current)
        {
            InsertSnapshot(connection, transaction, current, undoSnapshotId, MemorySnapshotOperations.Restore, at, changedBy);
            undoSnapshotWritten = true;
            var sameValue = current.Text == wanted.Text && current.Reason == wanted.Reason && current.PreferenceClass == wanted.PreferenceClass
                && current.Source == wanted.Source && (current.Alternatives ?? []).SequenceEqual(wanted.Alternatives ?? []);
            if (!sameValue)
            {
                InsertHistory(connection, transaction, current, NotBefore(at, current), changedBy);
            }

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE memory_items SET
                    text = $text, reason = $reason, alternatives_json = $alternatives, preference_class = $class, source = $source,
                    invalidated_at = $invalidated, state = COALESCE($state, 'active'), prior_state = NULL,
                    valid_from = CASE WHEN $same = 1 THEN valid_from ELSE $at END,
                    updated_at = CASE WHEN $same = 1 THEN $wantedUpdated ELSE $at END
                WHERE id = $id
                """;
            update.Parameters.AddWithValue("$id", id);
            update.Parameters.AddWithValue("$text", wanted.Text);
            update.Parameters.AddWithValue("$reason", (object?)wanted.Reason ?? DBNull.Value);
            update.Parameters.AddWithValue("$alternatives", wanted.Alternatives is null ? DBNull.Value : JsonSerializer.Serialize(wanted.Alternatives));
            update.Parameters.AddWithValue("$class", (object?)wanted.PreferenceClass ?? DBNull.Value);
            update.Parameters.AddWithValue("$source", (object?)wanted.Source ?? DBNull.Value);
            update.Parameters.AddWithValue("$invalidated", (object?)wanted.InvalidatedAt ?? DBNull.Value);
            update.Parameters.AddWithValue("$state", (object?)wanted.State ?? DBNull.Value);
            update.Parameters.AddWithValue("$same", sameValue ? 1 : 0);
            update.Parameters.AddWithValue("$wantedUpdated", wanted.UpdatedAt);
            update.Parameters.AddWithValue("$at", NotBefore(at, current));
            update.ExecuteNonQuery();
        }
        else
        {
            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                AddInsert(insert, wanted);
                insert.ExecuteNonQuery();
            }

            var present = ReadHistory(connection, transaction, id);
            foreach (var entry in snapshot.History.Where(e => !present.Any(p => p.ValidFrom == e.ValidFrom && p.ValidTo == e.ValidTo && p.Text == e.Text)))
            {
                using var history = connection.CreateCommand();
                history.Transaction = transaction;
                history.CommandText = """
                    INSERT INTO memory_item_history (item_id, text, reason, preference_class, source, valid_from, valid_to, recorded_at, changed_by)
                    VALUES ($id, $text, $reason, $class, $source, $from, $to, $recorded, $by)
                    """;
                history.Parameters.AddWithValue("$id", id);
                history.Parameters.AddWithValue("$text", entry.Text);
                history.Parameters.AddWithValue("$reason", (object?)entry.Reason ?? DBNull.Value);
                history.Parameters.AddWithValue("$class", (object?)entry.PreferenceClass ?? DBNull.Value);
                history.Parameters.AddWithValue("$source", (object?)entry.Source ?? DBNull.Value);
                history.Parameters.AddWithValue("$from", entry.ValidFrom);
                history.Parameters.AddWithValue("$to", entry.ValidTo);
                history.Parameters.AddWithValue("$recorded", entry.RecordedAt);
                history.Parameters.AddWithValue("$by", (object?)entry.ChangedBy ?? DBNull.Value);
                history.ExecuteNonQuery();
            }
        }

        using (var consume = connection.CreateCommand())
        {
            consume.Transaction = transaction;
            consume.CommandText = "UPDATE memory_snapshots SET consumed_at = $at WHERE id = $id";
            consume.Parameters.AddWithValue("$id", snapshotId);
            consume.Parameters.AddWithValue("$at", at);
            consume.ExecuteNonQuery();
        }

        var restored = ReadItemAnyState(connection, transaction, id);
        transaction.Commit();
        return restored;
    }

    /// <summary>
    /// MEMARCH1C (D6): brings an archived item back to the state it had before (<c>prior_state</c>; active when that is unknown, e.g. after
    /// a snapshot restore of an archived row). A state change only: no history version, the row, history and vector stay. Null when the
    /// item is unknown or not archived.
    /// </summary>
    public MemoryItem? RestoreArchived(string id, string at, string? changedBy) => RestoreArchived(id, at, changedBy, out _);

    /// <summary>
    /// <see cref="RestoreArchived(string, string, string?)"/> that also returns the receipt of this call (the archived row as it was, read
    /// inside the write transaction, and the stamp written) for <see cref="UndoRestoreArchived"/>. The receipt is null when nothing was restored.
    /// </summary>
    public MemoryItem? RestoreArchived(string id, string at, string? changedBy, out StateChangeReceipt? receipt)
    {
        _ = changedBy; // the audit ledger carries who; the row keeps no actor column
        receipt = null;
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: of two racing restores one wins
        string? priorState;
        string originalUpdatedAt;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT prior_state, updated_at FROM memory_items WHERE id = $id AND state = 'archived'";
            read.Parameters.AddWithValue("$id", id);
            using var reader = read.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            priorState = reader.IsDBNull(0) ? null : reader.GetString(0);
            originalUpdatedAt = reader.GetString(1);
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE memory_items SET state = COALESCE(prior_state, 'active'), prior_state = NULL, updated_at = $at WHERE id = $id AND state = 'archived'";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$at", at);
        if (command.ExecuteNonQuery() == 0)
        {
            return null;
        }

        var restored = ReadItemAnyState(connection, transaction, id);
        transaction.Commit();
        receipt = new StateChangeReceipt(MemoryStates.Archived, priorState, originalUpdatedAt, at);
        return restored;
    }

    /// <summary>
    /// MEMARCH1D: undoes an <see cref="TryArchive"/> whose audit could not be written, as a compare-and-swap in one IMMEDIATE transaction:
    /// only the row that call left (archived, prior state = the state it had, updated_at = the stamp it wrote) goes back to
    /// <paramref name="receipt"/> exactly (state, prior state, updated_at), and the snapshot it kept (<paramref name="snapshotId"/>) is
    /// marked consumed (kept in the table: nothing is deleted, but it is no longer restorable). False, and nothing changed, when the row was
    /// written again since (someone else's change is never overwritten).
    /// </summary>
    public bool UndoArchive(string id, string snapshotId, StateChangeReceipt receipt, string at)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE memory_items SET state = $state, prior_state = $prior, updated_at = $updated "
                + "WHERE id = $id AND state = 'archived' AND prior_state IS $state AND updated_at = $stamp";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$state", receipt.OriginalState);
            command.Parameters.AddWithValue("$prior", (object?)receipt.OriginalPriorState ?? DBNull.Value);
            command.Parameters.AddWithValue("$updated", receipt.OriginalUpdatedAt);
            command.Parameters.AddWithValue("$stamp", receipt.Stamp);
            if (command.ExecuteNonQuery() != 1)
            {
                return false;
            }
        }

        using var consume = connection.CreateCommand();
        consume.Transaction = transaction;
        consume.CommandText = "UPDATE memory_snapshots SET consumed_at = $at WHERE id = $snapshot AND consumed_at IS NULL";
        consume.Parameters.AddWithValue("$snapshot", snapshotId);
        consume.Parameters.AddWithValue("$at", at);
        consume.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    /// <summary>
    /// MEMARCH1D: undoes a <see cref="RestoreArchived(string, string, string?, out StateChangeReceipt?)"/> whose audit could not be written, as a
    /// compare-and-swap: only the row that call left (the restored state, no prior state, updated_at = the stamp it wrote) goes back to the
    /// archived row <paramref name="receipt"/> exactly. A restore writes no history row and no snapshot, so there is nothing else to undo.
    /// False, and nothing changed, when the row was written again since.
    /// </summary>
    public bool UndoRestoreArchived(string id, StateChangeReceipt receipt)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE memory_items SET state = 'archived', prior_state = $prior, updated_at = $updated "
            + "WHERE id = $id AND state = $restored AND prior_state IS NULL AND updated_at = $stamp";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$restored", receipt.OriginalPriorState ?? MemoryStates.Active);
        command.Parameters.AddWithValue("$prior", (object?)receipt.OriginalPriorState ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", receipt.OriginalUpdatedAt);
        command.Parameters.AddWithValue("$stamp", receipt.Stamp);
        var undone = command.ExecuteNonQuery() == 1;
        transaction.Commit();
        return undone;
    }

    /// <summary>Active session summaries last written before <paramref name="cutoff"/> (retention preview). Decisions and preferences are never counted.</summary>
    public int CountSummariesUpdatedBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM memory_items WHERE kind = $kind AND updated_at < $cutoff AND state = 'active'";
        command.Parameters.AddWithValue("$kind", MemoryKinds.SessionSummary);
        command.Parameters.AddWithValue("$cutoff", Iso(cutoff));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// MEMARCH1B (D6, never delete): makes the active session summaries last written before <paramref name="cutoff"/> dormant (<c>prior_state</c>
    /// keeps the state it left). A dormant summary leaves the prompt and the latest summary but stays listed, found by search and
    /// restorable. Nothing is deleted: snapshots, history and vectors are untouched; a second run finds nothing to change.
    /// Decisions and preferences are never touched.
    /// </summary>
    public int MarkSummariesDormantBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE memory_items SET prior_state = state, state = 'dormant' WHERE kind = $kind AND state = 'active' AND updated_at < $cutoff";
        command.Parameters.AddWithValue("$kind", MemoryKinds.SessionSummary);
        command.Parameters.AddWithValue("$cutoff", Iso(cutoff));
        return command.ExecuteNonQuery();
    }

    /// <summary>The cached vectors of one embedder by item id (TASK-043b). Rows with a malformed blob are left out.</summary>
    public IReadOnlyDictionary<string, StoredEmbedding> GetEmbeddings(string embedder)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT item_id, text_hash, dims, vector FROM memory_embeddings WHERE embedder = $embedder";
        command.Parameters.AddWithValue("$embedder", embedder);
        using var reader = command.ExecuteReader();
        var result = new Dictionary<string, StoredEmbedding>(StringComparer.Ordinal);
        while (reader.Read())
        {
            var dims = reader.GetInt32(2);
            var blob = (byte[])reader.GetValue(3);
            if (dims <= 0 || blob.Length != dims * sizeof(float))
            {
                continue;
            }

            var vector = new float[dims];
            Buffer.BlockCopy(blob, 0, vector, 0, blob.Length);
            result[reader.GetString(0)] = new StoredEmbedding(reader.GetString(1), vector);
        }

        return result;
    }

    /// <summary>Caches the vector of an item (an upsert, never a delete + insert); ignored when the item does not exist or is archived.</summary>
    public void SaveEmbedding(string itemId, string embedder, string textHash, float[] vector)
    {
        var blob = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, blob, 0, blob.Length);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO memory_embeddings (item_id, embedder, text_hash, dims, vector)
            SELECT $id, $embedder, $hash, $dims, $vector
            WHERE EXISTS (SELECT 1 FROM memory_items WHERE id = $id AND state <> 'archived')
            ON CONFLICT(item_id) DO UPDATE SET embedder = excluded.embedder, text_hash = excluded.text_hash,
                dims = excluded.dims, vector = excluded.vector
            """;
        command.Parameters.AddWithValue("$id", itemId);
        command.Parameters.AddWithValue("$embedder", embedder);
        command.Parameters.AddWithValue("$hash", textHash);
        command.Parameters.AddWithValue("$dims", vector.Length);
        command.Parameters.AddWithValue("$vector", blob);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// FEATM3A: records that these items entered a prompt block, in ONE transaction: one upsert per distinct id (first use inserts
    /// <c>uses = 1</c>, later ones add 1 and move <c>last_used_at</c>). Ids and a time only, never a text. An empty list writes nothing.
    /// A failure rolls the whole batch back and is thrown: the caller treats the usage as best effort.
    /// </summary>
    public void RecordUsage(IReadOnlyCollection<string> itemIds, string at)
    {
        var ids = itemIds.Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var id in ids)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO memory_usage (item_id, last_used_at, uses) VALUES ($id, $at, 1)
                ON CONFLICT(item_id) DO UPDATE SET uses = uses + 1, last_used_at = excluded.last_used_at
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$at", at);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// FEATM1A: records a conflict verdict (ids, closed verdict, model name and the replay key; never a memory text). The replay key is the
    /// primary key: the same inputs recorded twice leave one row.
    /// </summary>
    internal void InsertConflictVerdict(MemoryConflictRecord record)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO memory_conflict_verdicts (replay_key, new_id, other_id, verdict, model, created_at) VALUES ($key, $new, $other, $verdict, $model, $at)";
        command.Parameters.AddWithValue("$key", record.ReplayKey);
        command.Parameters.AddWithValue("$new", record.NewId);
        command.Parameters.AddWithValue("$other", record.OtherId);
        command.Parameters.AddWithValue("$verdict", record.Verdict);
        command.Parameters.AddWithValue("$model", record.Model);
        command.Parameters.AddWithValue("$at", record.CreatedAt);
        command.ExecuteNonQuery();
    }

    /// <summary>FEATM1B: which of <paramref name="candidateIds"/> were inserted before <paramref name="newId"/> (smaller <c>rowid</c>: the insert order, never the stamped time).</summary>
    internal IReadOnlyList<string> InsertedBefore(string newId, IReadOnlyCollection<string> candidateIds)
    {
        if (candidateIds.Count == 0)
        {
            return [];
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM memory_items WHERE id = $candidate AND rowid < (SELECT rowid FROM memory_items WHERE id = $new)";
        command.Parameters.AddWithValue("$new", newId);
        var candidate = command.Parameters.Add("$candidate", SqliteType.Text);
        var older = new List<string>();
        foreach (var id in candidateIds)
        {
            candidate.Value = id;
            if (command.ExecuteScalar() is string found)
            {
                older.Add(found);
            }
        }

        return older;
    }

    /// <summary>FEATM1B: both rows go from active to <c>in_conflict</c> (<c>prior_state</c> kept) in one transaction, or none does; false when either is not active and valid.</summary>
    internal bool TryMarkConflict(string idA, string idB, string at)
    {
        if (string.Equals(idA, idB, StringComparison.Ordinal))
        {
            return false;
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: both rows are checked and changed under one write lock
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE memory_items SET prior_state = state, state = 'in_conflict', updated_at = $at WHERE id IN ($a, $b) AND" + Valid;
        command.Parameters.AddWithValue("$a", idA);
        command.Parameters.AddWithValue("$b", idB);
        command.Parameters.AddWithValue("$at", at);
        if (command.ExecuteNonQuery() != 2)
        {
            return false; // the transaction is disposed uncommitted: neither row changed
        }

        transaction.Commit();
        return true;
    }

    /// <summary>FEATM1B: the other ends of every <c>contraddice</c> verdict that names <paramref name="id"/>.</summary>
    internal IReadOnlyList<string> ContradictionPartners(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT other_id FROM memory_conflict_verdicts WHERE new_id = $id AND verdict = 'contraddice' "
            + "UNION SELECT new_id FROM memory_conflict_verdicts WHERE other_id = $id AND verdict = 'contraddice'";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var partners = new List<string>();
        while (reader.Read())
        {
            partners.Add(reader.GetString(0));
        }

        return partners;
    }

    /// <summary>FEATM1C: the ids of every valid <c>in_conflict</c> row, oldest insert first; read only by the reconciliation.</summary>
    internal IReadOnlyList<string> ListOpenConflictIds()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM memory_items WHERE state = 'in_conflict' AND invalidated_at IS NULL ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>FEATM1B: an <c>in_conflict</c> valid row goes back to its prior state (active when unknown); false when it is not in that state.</summary>
    internal bool TryClearConflict(string id, string at)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE memory_items SET state = COALESCE(prior_state, 'active'), prior_state = NULL, updated_at = $at WHERE id = $id AND state = 'in_conflict' AND invalidated_at IS NULL";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$at", at);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>FEATM1A: every recorded conflict verdict, oldest first (then by replay key).</summary>
    internal IReadOnlyList<MemoryConflictRecord> ListConflictVerdicts()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT replay_key, new_id, other_id, verdict, model, created_at FROM memory_conflict_verdicts ORDER BY created_at, replay_key";
        using var reader = command.ExecuteReader();
        var records = new List<MemoryConflictRecord>();
        while (reader.Read())
        {
            records.Add(new MemoryConflictRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }

        return records;
    }

    /// <summary>FEATM3A: the usage rows, most recently used first (then by id), at most <paramref name="limit"/>.</summary>
    public IReadOnlyList<MemoryUsageEntry> ListUsage(int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT item_id, last_used_at, uses FROM memory_usage ORDER BY last_used_at DESC, item_id LIMIT $limit";
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var entries = new List<MemoryUsageEntry>();
        while (reader.Read())
        {
            entries.Add(new MemoryUsageEntry(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
        }

        return entries;
    }

    /// <summary>FEATM3B: the usage rows last used at or after <paramref name="cutoff"/>, by item id.</summary>
    public IReadOnlyDictionary<string, MemoryUsageEntry> UsageSince(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT item_id, last_used_at, uses FROM memory_usage WHERE last_used_at >= $cutoff";
        command.Parameters.AddWithValue("$cutoff", Iso(cutoff));
        using var reader = command.ExecuteReader();
        var entries = new Dictionary<string, MemoryUsageEntry>(StringComparer.Ordinal);
        while (reader.Read())
        {
            entries[reader.GetString(0)] = new MemoryUsageEntry(reader.GetString(0), reader.GetString(1), reader.GetInt32(2));
        }

        return entries;
    }

    /// <summary>
    /// FEATM3B: active, not invalidated, not pinned (a pinned item is the trusted <c>regola</c> preference) items whose last use, or creation
    /// when never used, is before <paramref name="cutoff"/>; oldest first, at most <paramref name="max"/>. Read only.
    /// </summary>
    public IReadOnlyList<(MemoryItem Item, string? LastUsedAt)> ListRestCandidates(DateTimeOffset cutoff, int max)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.id, i.kind, i.text, i.reason, i.alternatives_json, i.preference_class, i.source, i.created_at, i.updated_at, i.valid_from, i.invalidated_at, i.area, i.form, i.state, u.last_used_at
            FROM memory_items i
            LEFT JOIN memory_usage u ON u.item_id = i.id
            WHERE i.state = 'active' AND i.invalidated_at IS NULL AND COALESCE(u.last_used_at, i.created_at) < $cutoff
            ORDER BY COALESCE(u.last_used_at, i.created_at), i.id
            """;
        command.Parameters.AddWithValue("$cutoff", Iso(cutoff));
        using var reader = command.ExecuteReader();
        var candidates = new List<(MemoryItem, string?)>();
        while (reader.Read() && candidates.Count < max)
        {
            var item = Read(reader);
            if (item.Kind == MemoryKinds.Preference && item.PreferenceClass == PreferenceClasses.Regola && !MemoryTrust.IsUntrusted(item.Source))
            {
                continue;
            }

            candidates.Add((item, reader.IsDBNull(14) ? null : reader.GetString(14)));
        }

        return candidates;
    }

    /// <summary>FEATM3A: active, not invalidated items with no usage row or last used before <paramref name="cutoff"/>.</summary>
    public int CountNeverUsedSince(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM memory_items i
            LEFT JOIN memory_usage u ON u.item_id = i.id
            WHERE i.state = 'active' AND i.invalidated_at IS NULL AND (u.item_id IS NULL OR u.last_used_at < $cutoff)
            """;
        command.Parameters.AddWithValue("$cutoff", Iso(cutoff));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Rows of the vector cache (all embedders), for the tests and diagnostics.</summary>
    public int CountEmbeddings()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM memory_embeddings";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>The item in any state (active, dormant, archived, invalidated or not): the trust revert, the snapshot restore and <see cref="GetIncludingArchived"/>.</summary>
    private static MemoryItem? ReadItemAnyState(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = Select + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    private static MemoryItem? ReadItem(SqliteConnection connection, SqliteTransaction transaction, string id, bool includeInvalidated, bool includeInConflict = false)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = Select + " WHERE id = $id" + (includeInvalidated ? " AND" + NotArchived : " AND" + (includeInConflict ? ValidOrInConflict : Valid));
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>
    /// The change time, raised to the current value's start when it is earlier: callers take the time before the write lock, so of
    /// two racing changes the one committed second may carry the earlier clock; an interval must never end before it starts.
    /// The ISO-8601 UTC strings of <see cref="Iso"/> compare in time order.
    /// </summary>
    private static string NotBefore(string at, MemoryItem current)
    {
        var from = current.ValidFrom ?? current.CreatedAt;
        return string.CompareOrdinal(at, from) < 0 ? from : at;
    }

    private static void InsertHistory(SqliteConnection connection, SqliteTransaction transaction, MemoryItem current, string at, string? changedBy)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO memory_item_history (item_id, text, reason, preference_class, source, valid_from, valid_to, recorded_at, changed_by)
            VALUES ($id, $text, $reason, $class, $source, $from, $at, $at, $by)
            """;
        command.Parameters.AddWithValue("$id", current.Id);
        command.Parameters.AddWithValue("$text", current.Text);
        command.Parameters.AddWithValue("$reason", (object?)current.Reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$class", (object?)current.PreferenceClass ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)current.Source ?? DBNull.Value);
        command.Parameters.AddWithValue("$from", current.ValidFrom ?? current.CreatedAt);
        command.Parameters.AddWithValue("$at", at);
        command.Parameters.AddWithValue("$by", (object?)changedBy ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    // MEMFORGET1A: the item and its history as they are now, in the snapshot table (same transaction as the change that follows).
    private static void InsertSnapshot(SqliteConnection connection, SqliteTransaction transaction, MemoryItem current, string snapshotId, string operation, string at, string? changedBy)
    {
        var history = ReadHistory(connection, transaction, current.Id);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO memory_snapshots (id, item_id, kind, item_updated_at, operation, created_at, changed_by, item_json, history_json)
            VALUES ($id, $item, $kind, $itemUpdated, $operation, $at, $by, $itemJson, $historyJson)
            """;
        command.Parameters.AddWithValue("$id", snapshotId);
        command.Parameters.AddWithValue("$item", current.Id);
        command.Parameters.AddWithValue("$kind", current.Kind);
        command.Parameters.AddWithValue("$itemUpdated", current.UpdatedAt);
        command.Parameters.AddWithValue("$operation", operation);
        command.Parameters.AddWithValue("$at", at);
        command.Parameters.AddWithValue("$by", (object?)changedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("$itemJson", JsonSerializer.Serialize(current));
        command.Parameters.AddWithValue("$historyJson", JsonSerializer.Serialize(history));
        command.ExecuteNonQuery();
    }

    // A row whose JSON no longer parses is left out (and cannot be restored) instead of failing every read.
    private static MemorySnapshot? ReadSnapshot(SqliteDataReader reader)
    {
        try
        {
            var item = JsonSerializer.Deserialize<MemoryItem>(reader.GetString(4));
            var history = JsonSerializer.Deserialize<List<MemoryHistoryEntry>>(reader.GetString(5));
            return item is null || history is null
                ? null
                : new MemorySnapshot(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), item, history);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string Iso(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static void AddInsert(SqliteCommand command, MemoryItem item)
    {
        command.CommandText = """
            INSERT INTO memory_items (id, kind, text, reason, alternatives_json, preference_class, source, created_at, updated_at, valid_from, invalidated_at, area, form, state)
            VALUES ($id, $kind, $text, $reason, $alternatives, $class, $source, $created, $updated, $validFrom, $invalidated, $area, $form, $state)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$kind", item.Kind);
        command.Parameters.AddWithValue("$text", item.Text);
        command.Parameters.AddWithValue("$reason", (object?)item.Reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$alternatives", item.Alternatives is null ? DBNull.Value : JsonSerializer.Serialize(item.Alternatives));
        command.Parameters.AddWithValue("$class", (object?)item.PreferenceClass ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)item.Source ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt);
        command.Parameters.AddWithValue("$updated", item.UpdatedAt);
        // Stored as given, so an item reads back equal to what was inserted; null means "valid since created_at".
        command.Parameters.AddWithValue("$validFrom", (object?)item.ValidFrom ?? DBNull.Value);
        command.Parameters.AddWithValue("$invalidated", (object?)item.InvalidatedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$area", item.Area ?? MemoryAreas.DefaultFor(item.Kind));
        command.Parameters.AddWithValue("$form", item.Form ?? MemoryForms.FromKind(item.Kind));
        command.Parameters.AddWithValue("$state", item.State ?? MemoryStates.Active);
    }

    private static MemoryItem Read(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        NullableString(reader, 3),
        NullableString(reader, 4) is { } json ? JsonSerializer.Deserialize<string[]>(json) : null,
        NullableString(reader, 5),
        NullableString(reader, 6),
        reader.GetString(7),
        reader.GetString(8),
        NullableString(reader, 9),
        NullableString(reader, 10),
        NullableString(reader, 11),
        NullableString(reader, 12),
        NullableString(reader, 13));

    private static string? NullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS memory_items (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                text TEXT NOT NULL,
                reason TEXT,
                alternatives_json TEXT,
                preference_class TEXT,
                source TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_memory_items_kind ON memory_items (kind, updated_at);
            CREATE TABLE IF NOT EXISTS memory_embeddings (
                item_id TEXT PRIMARY KEY,
                embedder TEXT NOT NULL,
                text_hash TEXT NOT NULL,
                dims INTEGER NOT NULL,
                vector BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS memory_schema (version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS memory_snapshots (
                id TEXT PRIMARY KEY,
                item_id TEXT NOT NULL,
                kind TEXT NOT NULL,
                item_updated_at TEXT NOT NULL,
                operation TEXT NOT NULL,
                created_at TEXT NOT NULL,
                changed_by TEXT,
                item_json TEXT NOT NULL,
                history_json TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
        Migrate(connection);
        EnsureFtsComplete(connection);
        EnsureDeleteTriggers(connection);
    }

    /// <summary>
    /// MEMTEMP1: additive, versioned migrations. The version lives in its own table <c>memory_schema</c> (one row), not in
    /// <c>PRAGMA user_version</c>, because <c>assistant.db</c> is shared by several stores. Each step runs in one IMMEDIATE
    /// transaction and re-reads the version inside it, so two stores opening at once migrate once; a later open changes nothing.
    /// Version 1: <c>valid_from</c> (existing rows: their <c>created_at</c>) and <c>invalidated_at</c> on <c>memory_items</c>, and the
    /// <c>memory_item_history</c> table. Version 2 (MEMLOCAL1A): <c>area</c>, <c>form</c>, <c>state</c>, <c>prior_state</c>, the snapshot
    /// <c>consumed_at</c>, the history <c>reverted_at</c> and the <c>memory_fts</c> index with its two triggers. The version row is
    /// never deleted: one row, updated in place. Version 3 (MEMARCH1T) adds the no-delete triggers; version 4 (FEATM3A) the
    /// <c>memory_usage</c> side table; version 5 (FEATM1A) the <c>memory_conflict_verdicts</c> table.
    /// </summary>
    private static void Migrate(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction(deferred: false);
        int version;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT COALESCE(MAX(version), 0) FROM memory_schema";
            version = Convert.ToInt32(read.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        if (version >= SchemaVersion)
        {
            transaction.Commit();
            return;
        }

        if (version < 1)
        {
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = """
                ALTER TABLE memory_items ADD COLUMN valid_from TEXT;
                ALTER TABLE memory_items ADD COLUMN invalidated_at TEXT;
                UPDATE memory_items SET valid_from = created_at WHERE valid_from IS NULL;
                CREATE TABLE IF NOT EXISTS memory_item_history (
                    item_id TEXT NOT NULL,
                    text TEXT NOT NULL,
                    reason TEXT,
                    preference_class TEXT,
                    source TEXT,
                    valid_from TEXT NOT NULL,
                    valid_to TEXT NOT NULL,
                    recorded_at TEXT NOT NULL,
                    changed_by TEXT
                );
                CREATE INDEX IF NOT EXISTS ix_memory_item_history_item ON memory_item_history (item_id, valid_to);
                INSERT INTO memory_schema (version) SELECT 0 WHERE NOT EXISTS (SELECT 1 FROM memory_schema);
                UPDATE memory_schema SET version = 1;
                """;
            step.ExecuteNonQuery();
        }

        if (version < 2)
        {
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = """
                ALTER TABLE memory_items ADD COLUMN area TEXT;
                ALTER TABLE memory_items ADD COLUMN form TEXT;
                ALTER TABLE memory_items ADD COLUMN state TEXT NOT NULL DEFAULT 'active';
                ALTER TABLE memory_items ADD COLUMN prior_state TEXT;
                ALTER TABLE memory_snapshots ADD COLUMN consumed_at TEXT;
                ALTER TABLE memory_item_history ADD COLUMN reverted_at TEXT;
                UPDATE memory_items SET form = CASE kind WHEN 'session_summary' THEN 'summary' ELSE kind END WHERE form IS NULL;
                UPDATE memory_items SET area = CASE kind WHEN 'preference' THEN 'owner' ELSE 'projects' END WHERE area IS NULL;
                CREATE INDEX IF NOT EXISTS ix_memory_items_state ON memory_items (state, updated_at);
                CREATE VIRTUAL TABLE IF NOT EXISTS memory_fts USING fts5(id UNINDEXED, text, reason, tokenize='unicode61 remove_diacritics 2');
                CREATE TRIGGER IF NOT EXISTS memory_items_fts_ai AFTER INSERT ON memory_items BEGIN
                    UPDATE memory_fts SET text = new.text, reason = new.reason WHERE id = new.id;
                    INSERT INTO memory_fts(id, text, reason) SELECT new.id, new.text, new.reason WHERE new.id NOT IN (SELECT id FROM memory_fts);
                END;
                CREATE TRIGGER IF NOT EXISTS memory_items_fts_au AFTER UPDATE OF text, reason ON memory_items BEGIN
                    UPDATE memory_fts SET text = new.text, reason = new.reason WHERE id = new.id;
                END;
                INSERT INTO memory_fts(id, text, reason) SELECT id, text, reason FROM memory_items;
                UPDATE memory_schema SET version = 2;
                """;
            step.ExecuteNonQuery();
        }

        if (version < 3)
        {
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = DeleteTriggersV3Sql + "UPDATE memory_schema SET version = 3;";
            step.ExecuteNonQuery();
        }

        if (version < 4)
        {
            // FEATM3A: the side table of the prompt usage (ids and times only; the index serves the "least recently used" reads).
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = """
                CREATE TABLE IF NOT EXISTS memory_usage (item_id TEXT PRIMARY KEY, last_used_at TEXT NOT NULL, uses INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_memory_usage_last_used ON memory_usage (last_used_at);
                UPDATE memory_schema SET version = 4;
                """;
            step.ExecuteNonQuery();
        }

        if (version < 5)
        {
            // FEATM1A: the closed conflict verdicts. Ids, the verdict, the model name and the replay key only: no memory text is stored.
            using var step = connection.CreateCommand();
            step.Transaction = transaction;
            step.CommandText = """
                CREATE TABLE IF NOT EXISTS memory_conflict_verdicts (
                    replay_key TEXT PRIMARY KEY,
                    new_id TEXT NOT NULL,
                    other_id TEXT NOT NULL,
                    verdict TEXT NOT NULL,
                    model TEXT NOT NULL,
                    created_at TEXT NOT NULL
                );
                CREATE TRIGGER IF NOT EXISTS memory_conflict_verdicts_no_delete BEFORE DELETE ON memory_conflict_verdicts BEGIN SELECT RAISE(ABORT, 'D6'); END;
                UPDATE memory_schema SET version = 5;
                """;
            step.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// MEMARCH1T (D6, never delete): the database itself rejects any row removal on the memory tables. The implicit removal done by a
    /// conflict-replace reaches these triggers too, because every <see cref="MemoryStore"/> connection runs with
    /// <c>recursive_triggers</c> on. There is no trigger on <c>memory_fts</c> (SQLite allows none on a virtual table): it holds no original data
    /// and <see cref="EnsureFtsComplete"/> re-adds its missing rows on every open.
    /// </summary>
    private const string DeleteTriggersV3Sql = """
        CREATE TRIGGER IF NOT EXISTS memory_items_no_delete BEFORE DELETE ON memory_items BEGIN SELECT RAISE(ABORT, 'D6'); END;
        CREATE TRIGGER IF NOT EXISTS memory_item_history_no_delete BEFORE DELETE ON memory_item_history BEGIN SELECT RAISE(ABORT, 'D6'); END;
        CREATE TRIGGER IF NOT EXISTS memory_snapshots_no_delete BEFORE DELETE ON memory_snapshots BEGIN SELECT RAISE(ABORT, 'D6'); END;
        CREATE TRIGGER IF NOT EXISTS memory_embeddings_no_delete BEFORE DELETE ON memory_embeddings BEGIN SELECT RAISE(ABORT, 'D6'); END;

        """;

    /// <summary>FEATM3A / FEATM1A: the same rule for the usage and conflict-verdict tables (they exist from schema versions 4 and 5, so the version 3 step cannot create these triggers).</summary>
    private const string DeleteTriggersSql = DeleteTriggersV3Sql + """
        CREATE TRIGGER IF NOT EXISTS memory_usage_no_delete BEFORE DELETE ON memory_usage BEGIN SELECT RAISE(ABORT, 'D6'); END;
        CREATE TRIGGER IF NOT EXISTS memory_conflict_verdicts_no_delete BEFORE DELETE ON memory_conflict_verdicts BEGIN SELECT RAISE(ABORT, 'D6'); END;

        """;

    /// <summary>MEMARCH1T: runs on every open after the migration, so a trigger dropped by hand (or lost by a restored older backup) comes back on the next open.</summary>
    private static void EnsureDeleteTriggers(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = DeleteTriggersSql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// MEMLOCAL1A: re-adds to the FTS table every item it misses (a no-op on a healthy database; it repairs one restored from an older
    /// backup). Runs on every open, after the migration; it only inserts, never deletes.
    /// </summary>
    private static void EnsureFtsComplete(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO memory_fts(id, text, reason) SELECT id, text, reason FROM memory_items WHERE id NOT IN (SELECT id FROM memory_fts)";
        command.ExecuteNonQuery();
    }

    internal SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString, recursiveTriggers: true);
}
