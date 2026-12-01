using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Identity;

public enum IdentityAvailability { Available, Unavailable }

public sealed record ActiveIdentity(IdentityVersion Version, IReadOnlyList<IdentityEntry> Entries, bool FellBack);

/// <summary>A version the active walk skipped: its stored id and one <see cref="IdentityDegradationReasons"/> code.</summary>
internal sealed record IdentityDegradation(string VersionId, string Reason);

/// <summary>The closed reason codes of <c>identity.prompt_degraded</c>; never a message, never text of an entry.</summary>
internal static class IdentityDegradationReasons
{
    public const string HashMismatch = "hash_mismatch";
    public const string VersionUnreadable = "version_unreadable";
    public const string CompileFault = "compile_fault";
}

/// <summary>One atomic change of the identity: the new version, optionally the new active pointer, the proposal it decides and the records it stages.</summary>
internal sealed record IdentityCommit(string? ParentId, IReadOnlyList<IdentityEntry> Entries, string Motivation, string Author,
    bool MoveActive, IdentityProposal? Proposal, IReadOnlyList<ProposalRecord> Records, bool RequireOpenProposal = false);

/// <summary>
/// The identity database (<c>identity/identity.db</c>): content-addressed entries, a chain of versions and one active pointer. It never trusts what it
/// reads: <see cref="TryGetActive"/> re-hashes every entry and falls back to the nearest verified ancestor. Any open, schema, integrity or initializer
/// failure makes the store <see cref="IdentityAvailability.Unavailable"/> (audited once) and every write refuses (fail closed).
/// </summary>
public sealed class IdentityStore
{
    private const int SchemaVersion = 1;
    private const int MaxPage = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Action? _initializer;
    private bool _opened;
    private bool _ready;
    private int _initThread = -1;

    public IdentityStore(AssistantDataPaths paths, AuditLedger audit, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);
        _paths = paths;
        _audit = audit;
        _time = time;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.IdentityDbPath }.ToString();
    }

    public IdentityAvailability Availability => Locked(() => _ready ? IdentityAvailability.Available : IdentityAvailability.Unavailable);

    /// <summary>Runs once, lazily, under the store gate, before the first public read or write; an exception makes the store Unavailable. Set it before first use.</summary>
    internal void SetInitializer(Action initializer) => _initializer = initializer;

    public bool TryGetActive(out ActiveIdentity? active) => TryGetActive(out active, out _);

    /// <summary>
    /// As <see cref="TryGetActive(out ActiveIdentity?)"/>, plus every version the walk had to skip (IDENT1C: the prompt source audits them, once each). The ids are
    /// stored values (never trusted as text), the reasons are the closed <see cref="IdentityDegradationReasons"/> codes.
    /// </summary>
    internal bool TryGetActive(out ActiveIdentity? active, out IReadOnlyList<IdentityDegradation> skipped)
    {
        var seen = new List<IdentityDegradation>();
        active = Read<ActiveIdentity?>(null, c =>
        {
            var id = ScalarString(c, "SELECT version_id FROM active WHERE id = 1");
            for (var depth = 0; id is not null && depth < 100_000; depth++)
            {
                IdentityVersion? version = null;
                var reason = IdentityDegradationReasons.VersionUnreadable;
                try
                {
                    version = LoadVersion(c, id);
                    if (version is not null)
                    {
                        if (LoadEntries(c, version) is var entries && IdentityHashing.Verify(version, entries))
                        {
                            return new ActiveIdentity(version, entries, depth > 0);
                        }

                        reason = IdentityDegradationReasons.HashMismatch;
                    }
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or SqliteException or IOException))
                {
                    // Any non-fatal fault while reading or verifying ONE version (malformed JSON, null members, bad shape) marks it unverified:
                    // fall back to its parent (none when the version row itself is unreadable). Storage faults still end the read (outer catch).
                }

                seen.Add(new IdentityDegradation(id, reason));
                id = version?.ParentId;
            }

            return null;
        });
        skipped = seen;
        return active is not null;
    }

    /// <summary>True when the store holds at least one version row, readable or not. Fails closed: an unreadable store answers true, never "no identity yet".</summary>
    public bool HasVersions() => Read(true, c => ScalarString(c, "SELECT 1 FROM versions LIMIT 1") is not null);

    public IdentityVersion? GetVersion(string versionId) => Read<IdentityVersion?>(null, c => LoadVersion(c, versionId));

    public IReadOnlyList<IdentityEntry> GetEntries(IdentityVersion v) => Read<IReadOnlyList<IdentityEntry>>([], c => LoadEntries(c, v));

    /// <summary>Newest first; <paramref name="limit"/> is clamped to 1..50 and <paramref name="beforeSeq"/> is exclusive (the API cursor).</summary>
    /// <remarks>A row whose JSON cannot be read (or disagrees with its own id/seq columns) is kept as an unverifiable row built from the columns (null <c>EntryHashes</c>, so it never verifies): one bad row never hides the others.</remarks>
    public IReadOnlyList<IdentityVersion> ListVersions(long? beforeSeq, int limit) => Read<IReadOnlyList<IdentityVersion>>([], c =>
    {
        using var cmd = Command(c, "SELECT version_id, parent_id, seq, motivation, author, created_at, proposal_id, json FROM versions WHERE seq < $before ORDER BY seq DESC LIMIT $limit",
            ("$before", beforeSeq ?? long.MaxValue), ("$limit", Math.Clamp(limit, 1, MaxPage)));
        var rows = new List<IdentityVersion>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(VersionOrUnverifiable(reader));
        }

        return rows;
    });

    private static IdentityVersion VersionOrUnverifiable(SqliteDataReader r)
    {
        // version_id is a TEXT primary key, which SQLite lets hold NULL: such a row is shown with an empty id (never verified), not dropped, and never empties the list.
        var id = r.IsDBNull(0) ? string.Empty : r.GetString(0);
        var seq = r.GetInt64(2);
        try
        {
            var parsed = r.IsDBNull(0) ? null : JsonSerializer.Deserialize<IdentityVersion>(r.GetString(7), Json);
            if (parsed is not null && string.Equals(parsed.VersionId, id, StringComparison.Ordinal) && parsed.Seq == seq)
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            // Malformed JSON: fall through to the column-built row.
        }

        var created = DateTimeOffset.TryParse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTimeOffset.UnixEpoch;
        return new IdentityVersion(id, r.IsDBNull(1) ? null : r.GetString(1), seq, null!, r.GetString(3), r.GetString(4), created, r.IsDBNull(6) ? null : r.GetString(6), null);
    }

    /// <summary>Null only when no such row exists. A row that exists but cannot be read is <c>integrity_failed</c>; a storage fault is <c>unavailable</c> (never a "not found").</summary>
    public IdentityProposal? GetProposal(string proposalId) => ReadStrict<IdentityProposal?>(null, c =>
    {
        using var cmd = Command(c, "SELECT json FROM proposals WHERE proposal_id = $id", ("$id", proposalId));
        try
        {
            var stored = ReadJson<IdentityProposal>(cmd).FirstOrDefault();
            // A body that names another proposal is a forged row, never that other proposal's answer.
            return stored is not null && !string.Equals(stored.ProposalId, proposalId, StringComparison.Ordinal)
                ? throw new IdentityException(IdentityCodes.IntegrityFailed, "a stored proposal cannot be read")
                : stored;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "a stored proposal cannot be read");
        }
    });

    /// <summary>Newest first. A row whose JSON cannot be read is kept as a placeholder built from its columns (id, base version, status, time; no ops), also when the JSON disagrees with its own proposal_id column: one bad row never hides the others. A storage fault is <c>unavailable</c>.</summary>
    public IReadOnlyList<IdentityProposal> ListProposals(ProposalStatus? status, int limit) => ReadStrict<IReadOnlyList<IdentityProposal>>([], c =>
    {
        using var cmd = Command(c, "SELECT proposal_id, base_version_id, status, is_import, created_at, json FROM proposals WHERE $status IS NULL OR status = $status ORDER BY created_at DESC, proposal_id LIMIT $limit",
            ("$status", status?.ToString()), ("$limit", Math.Clamp(limit, 1, MaxPage)));
        var rows = new List<IdentityProposal>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(ProposalOrPlaceholder(reader));
        }

        return rows;
    });

    /// <summary>
    /// True when ANY open import proposal row (is_import = 1, no page limit) names <paramref name="bundleHash"/> anywhere in its stored body, or cannot be read as the
    /// proposal its columns describe (bad JSON, another proposal's id, no body): an unreadable open import counts as pending, never as "none". A storage fault is <c>unavailable</c>.
    /// </summary>
    public bool HasOpenImportFor(string bundleHash) => ReadStrict(true, c =>
    {
        using var cmd = Command(c, "SELECT proposal_id, json FROM proposals WHERE status = $status AND is_import = 1", ("$status", nameof(ProposalStatus.Open)));
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            var body = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            if (body.Contains(bundleHash, StringComparison.Ordinal) || !ReadsAs(body, id))
            {
                return true;
            }
        }

        return false;
    });

    private static bool ReadsAs(string body, string proposalId)
    {
        try
        {
            return JsonSerializer.Deserialize<IdentityProposal>(body, Json) is { Ops: not null } parsed && string.Equals(parsed.ProposalId, proposalId, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True when the store holds at least one proposal row, readable or not. Fails closed: an unreadable store answers true, never "no proposal yet".</summary>
    public bool HasProposals() => Read(true, c => ScalarString(c, "SELECT 1 FROM proposals LIMIT 1") is not null);

    private static IdentityProposal ProposalOrPlaceholder(SqliteDataReader r)
    {
        var id = r.IsDBNull(0) ? string.Empty : r.GetString(0);
        try
        {
            if (JsonSerializer.Deserialize<IdentityProposal>(r.GetString(5), Json) is { } parsed && string.Equals(parsed.ProposalId, id, StringComparison.Ordinal))
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            // Malformed JSON: fall through to the column-built placeholder.
        }

        var status = Enum.TryParse<ProposalStatus>(r.GetString(2), out var known) && Enum.IsDefined(known) ? known : ProposalStatus.Stale;
        var created = DateTimeOffset.TryParse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTimeOffset.UnixEpoch;
        return new IdentityProposal(id, r.GetString(1), [], string.Empty, [], string.Empty, status, [], null, created, null, null, r.GetInt64(3) != 0);
    }

    public int ErrorCount() => Read(0, c =>
    {
        using var cmd = Command(c, "SELECT COUNT(*) FROM errors WHERE json_extract(json, '$.counted') = 1");
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    });

    /// <summary>
    /// One transaction: insert entries and version, optionally move the active pointer (only from <see cref="IdentityCommit.ParentId"/>), upsert the proposal,
    /// mark the other open proposals Stale, insert the records, then run <paramref name="auditInTx"/>; any exception rolls everything back.
    /// Committing a version that already exists skips only the row inserts: the active-pointer check and move, the proposal, the records and the audit still run.
    /// </summary>
    internal IdentityVersion Commit(IdentityCommit commit, Action<IdentityVersion> auditInTx)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(auditInTx);
        CheckEntries(commit.Entries);
        return Locked(() => Write(c =>
        {
            if (commit.RequireOpenProposal)
            {
                ClaimOpenProposal(c, commit.Proposal);
            }

            var hashes = commit.Entries.Select(e => e.ContentHash).ToArray();
            var versionId = IdentityHashing.VersionId(commit.ParentId, hashes);
            var existing = LoadVersion(c, versionId);
            var activeId = ScalarString(c, "SELECT version_id FROM active WHERE id = 1");
            if (commit.MoveActive && activeId != commit.ParentId && !(existing is not null && activeId == versionId))
            {
                throw new IdentityException(IdentityCodes.ProposalChanged, "the active version moved");
            }

            var version = existing ?? InsertVersion(c, commit, versionId, hashes);
            // A re-commit of the version that is already active moved nothing: it must not stale the other proposals (IDENT1A2A F3).
            if (commit.MoveActive && activeId != versionId)
            {
                Exec(c, "INSERT INTO active(id, version_id) VALUES(1, $v) ON CONFLICT(id) DO UPDATE SET version_id = excluded.version_id", ("$v", versionId));
                MarkOtherOpenProposalsStale(c, commit.Proposal?.ProposalId);
            }

            if (commit.Proposal is { } proposal)
            {
                UpsertProposal(c, proposal);
            }

            foreach (var record in commit.Records)
            {
                InsertRecord(c, record);
            }

            auditInTx(version);
            return version;
        }));
    }

    /// <summary>
    /// Closes an Open proposal without a version (reject, stale, blocked): the stored proposal must still be Open, else <c>proposal_closed</c>.
    /// </summary>
    internal void CloseProposal(IdentityProposal p, Action<IdentityProposal> auditInTx)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(auditInTx);
        Locked(() => Write(c =>
        {
            ClaimOpenProposal(c, p);
            UpsertProposal(c, p);
            auditInTx(p);
            return true;
        }));
    }

    /// <summary>The single-use claim of a decision, inside the write transaction: only the first decider of an Open proposal gets past it.</summary>
    private static void ClaimOpenProposal(SqliteConnection c, IdentityProposal? proposal)
    {
        using var cmd = Command(c, "SELECT json FROM proposals WHERE proposal_id = $id", ("$id", proposal?.ProposalId ?? string.Empty));
        IdentityProposal? stored;
        try
        {
            stored = ReadJson<IdentityProposal>(cmd).FirstOrDefault();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "a stored proposal cannot be read");
        }

        if (stored is null)
        {
            throw new IdentityException(IdentityCodes.NotFound, "no such proposal");
        }

        if (!string.Equals(stored.ProposalId, proposal?.ProposalId, StringComparison.Ordinal))
        {
            throw new IdentityException(IdentityCodes.IntegrityFailed, "a stored proposal cannot be read");
        }

        if (stored.Status == ProposalStatus.Stale)
        {
            throw new IdentityException(IdentityCodes.ProposalChanged, "the identity changed since the base version");
        }

        if (stored.Status != ProposalStatus.Open)
        {
            throw new IdentityException(IdentityCodes.ProposalClosed, "the proposal is already decided");
        }
    }

    private IdentityVersion InsertVersion(SqliteConnection c, IdentityCommit commit, string versionId, string[] hashes)
    {
        var seq = long.Parse(ScalarString(c, "SELECT COALESCE(MAX(seq), 0) + 1 FROM versions")!, CultureInfo.InvariantCulture);
        var version = new IdentityVersion(versionId, commit.ParentId, seq, hashes, commit.Motivation, commit.Author, _time.GetUtcNow(), commit.Proposal?.ProposalId, null);
        var ordinal = 0;
        foreach (var e in commit.Entries)
        {
            Exec(c, "INSERT OR IGNORE INTO entries(content_hash, entry_id, json) VALUES($h, $id, $json)", ("$h", e.ContentHash), ("$id", e.EntryId), ("$json", Serialize(e)));
            Exec(c, "INSERT INTO version_entries(version_id, content_hash, ordinal) VALUES($v, $h, $o)", ("$v", versionId), ("$h", e.ContentHash), ("$o", ordinal++));
        }

        Exec(c, "INSERT INTO versions(version_id, parent_id, seq, motivation, author, created_at, proposal_id, json) VALUES($v, $p, $seq, $m, $a, $at, $pr, $json)",
            ("$v", versionId), ("$p", commit.ParentId), ("$seq", seq), ("$m", version.Motivation), ("$a", version.Author), ("$at", Iso(version.CreatedAt)), ("$pr", version.ProposalId), ("$json", Serialize(version)));
        return version;
    }

    internal void SaveProposal(IdentityProposal p, Action<IdentityProposal> auditInTx)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(auditInTx);
        Locked(() => Write(c =>
        {
            UpsertProposal(c, p);
            auditInTx(p);
            return true;
        }));
    }

    private static void CheckEntries(IReadOnlyList<IdentityEntry> entries)
    {
        foreach (var e in entries)
        {
            if (e.Text.Length > IdentityLimits.MaxText)
            {
                throw new IdentityException(IdentityCodes.TextTooLong, "entry text too long");
            }

            if (e.Why.Length > IdentityLimits.MaxWhy)
            {
                throw new IdentityException(IdentityCodes.WhyTooLong, "entry reason too long");
            }

            if (!string.Equals(IdentityHashing.ContentHash(e), e.ContentHash, StringComparison.Ordinal))
            {
                throw new IdentityException(IdentityCodes.IntegrityFailed, "entry hash mismatch");
            }
        }
    }

    /// <summary>
    /// Column-driven: no row is parsed, so one malformed Open row can never block an accept or a rollback. A readable body gets its status rewritten in SQL
    /// (<c>json_valid</c> guards <c>json_set</c>); an unreadable one keeps its body and is Stale by its column.
    /// </summary>
    private static void MarkOtherOpenProposalsStale(SqliteConnection c, string? decidedId) =>
        Exec(c, "UPDATE proposals SET status = $stale, json = CASE WHEN json_valid(json) THEN json_set(json, '$.status', $stale) ELSE json END WHERE status = $open AND proposal_id <> $id",
            ("$stale", nameof(ProposalStatus.Stale)), ("$open", nameof(ProposalStatus.Open)), ("$id", decidedId ?? string.Empty));

    private static void UpsertProposal(SqliteConnection c, IdentityProposal p) =>
        Exec(c, "INSERT INTO proposals(proposal_id, base_version_id, status, is_import, created_at, decided_at, json) VALUES($id, $b, $s, $i, $cr, $d, $json) "
            + "ON CONFLICT(proposal_id) DO UPDATE SET status = excluded.status, decided_at = excluded.decided_at, json = excluded.json",
            ("$id", p.ProposalId), ("$b", p.BaseVersionId), ("$s", p.Status.ToString()), ("$i", p.IsImport ? 1 : 0), ("$cr", Iso(p.CreatedAt)), ("$d", p.DecidedAt is { } d ? Iso(d) : null), ("$json", Serialize(p)));

    private static void InsertRecord(SqliteConnection c, ProposalRecord r)
    {
        if (r.Growth is { } growth)
        {
            // Seq and N are assigned here, inside the commit transaction, never taken from the proposal.
            var seq = Convert.ToInt64(ScalarString(c, "SELECT COALESCE(MAX(seq), 0) + 1 FROM growth"), CultureInfo.InvariantCulture);
            Exec(c, "INSERT INTO growth(seq, json) VALUES($seq, $json)", ("$seq", seq), ("$json", Serialize(growth with { Seq = seq })));
        }

        if (r.Error is { } error)
        {
            var n = Convert.ToInt32(ScalarString(c, "SELECT COALESCE(MAX(n), 0) + 1 FROM errors"), CultureInfo.InvariantCulture);
            Exec(c, "INSERT INTO errors(n, json) VALUES($n, $json)", ("$n", n), ("$json", Serialize(error with { N = n })));
        }

        if (r.Budget is { } budget)
        {
            Exec(c, "INSERT INTO error_budget(id, json) VALUES(1, $json) ON CONFLICT(id) DO UPDATE SET json = excluded.json", ("$json", Serialize(budget)));
        }
    }

    private IdentityVersion? LoadVersion(SqliteConnection c, string versionId)
    {
        using var cmd = Command(c, "SELECT json FROM versions WHERE version_id = $id", ("$id", versionId));
        return ReadJson<IdentityVersion>(cmd).FirstOrDefault();
    }

    private static List<IdentityEntry> LoadEntries(SqliteConnection c, IdentityVersion v)
    {
        using var cmd = Command(c, "SELECT e.json FROM version_entries ve JOIN entries e ON e.content_hash = ve.content_hash WHERE ve.version_id = $v ORDER BY ve.ordinal", ("$v", v.VersionId));
        return ReadJson<IdentityEntry>(cmd);
    }

    private static List<T> ReadJson<T>(SqliteCommand cmd)
    {
        var rows = new List<T>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Json) ?? throw new JsonException("null row"));
        }

        return rows;
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>A read: never throws; an unavailable store or any storage fault yields <paramref name="fallback"/>.</summary>
    private T Read<T>(T fallback, Func<SqliteConnection, T> read) => Locked(() =>
    {
        if (!_ready)
        {
            return fallback;
        }

        try
        {
            using var c = Open();
            return read(c);
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or IOException or InvalidOperationException or FormatException or ArgumentException)
        {
            return fallback;
        }
    });

    /// <summary>A read whose callers must tell "nothing there" from "cannot read": a storage fault is <c>unavailable</c>, never the fallback. An <see cref="IdentityException"/> from <paramref name="read"/> passes through.</summary>
    private T ReadStrict<T>(T fallback, Func<SqliteConnection, T> read) => Locked(() =>
    {
        if (!_ready)
        {
            return fallback;
        }

        try
        {
            using var c = Open();
            return read(c);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            throw new IdentityException(IdentityCodes.Unavailable, "the identity store is unavailable");
        }
    });

    private T Write<T>(Func<SqliteConnection, T> body)
    {
        if (!_ready)
        {
            throw new IdentityException(IdentityCodes.Unavailable, "the identity store is unavailable");
        }

        using var c = Open();
        Exec(c, "BEGIN IMMEDIATE");
        try
        {
            var result = body(c);
            Exec(c, "COMMIT");
            return result;
        }
        catch
        {
            Exec(c, "ROLLBACK");
            throw;
        }
    }

    /// <summary>Serialises every operation; the initializer's own thread re-enters without the gate (it runs inside it).</summary>
    private T Locked<T>(Func<T> action)
    {
        if (Environment.CurrentManagedThreadId == Volatile.Read(ref _initThread))
        {
            return action();
        }

        _gate.Wait();
        try
        {
            EnsureOpen();
            return action();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureOpen()
    {
        if (_opened)
        {
            return;
        }

        _opened = true;
        var stage = "open";
        try
        {
            Directory.CreateDirectory(_paths.IdentityDir);
            Directory.CreateDirectory(_paths.IdentityInboxDir);
            Directory.CreateDirectory(_paths.IdentityImportDropDir);
            using (var c = Open())
            {
                stage = "schema";
                CreateSchema(c);
                stage = "integrity";
                if (ScalarString(c, "PRAGMA quick_check") != "ok")
                {
                    throw new InvalidOperationException("integrity check failed");
                }
            }

            stage = "initializer";
            Volatile.Write(ref _initThread, Environment.CurrentManagedThreadId);
            _ready = true;
            _initializer?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ready = false;
            AuditUnavailable(stage);
        }
        finally
        {
            Volatile.Write(ref _initThread, -1);
        }
    }

    private void AuditUnavailable(string stage)
    {
        try
        {
            _audit.Write("assistant", "identity.unavailable", "deny", stage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The audit itself is broken: the store stays unavailable and refuses every write, so nothing is lost silently.
        }
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);

    private static void CreateSchema(SqliteConnection c)
    {
        Exec(c, """
            CREATE TABLE IF NOT EXISTS meta(id INTEGER PRIMARY KEY CHECK(id = 1), schema_version INTEGER NOT NULL);
            INSERT OR IGNORE INTO meta(id, schema_version) VALUES(1, 1);
            """);
        if (!int.TryParse(ScalarString(c, "SELECT schema_version FROM meta WHERE id = 1"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version != SchemaVersion)
        {
            throw new InvalidOperationException("unknown schema version");
        }

        Exec(c, """
            CREATE TABLE IF NOT EXISTS entries(content_hash TEXT PRIMARY KEY, entry_id TEXT NOT NULL, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS versions(version_id TEXT PRIMARY KEY, parent_id TEXT, seq INTEGER NOT NULL UNIQUE, motivation TEXT NOT NULL, author TEXT NOT NULL,
                created_at TEXT NOT NULL, proposal_id TEXT, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS version_entries(version_id TEXT NOT NULL, content_hash TEXT NOT NULL, ordinal INTEGER NOT NULL, PRIMARY KEY(version_id, content_hash));
            CREATE TABLE IF NOT EXISTS active(id INTEGER PRIMARY KEY CHECK(id = 1), version_id TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS proposals(proposal_id TEXT PRIMARY KEY, base_version_id TEXT NOT NULL, status TEXT NOT NULL, is_import INTEGER NOT NULL,
                created_at TEXT NOT NULL, decided_at TEXT, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS growth(seq INTEGER PRIMARY KEY AUTOINCREMENT, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS errors(n INTEGER PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS error_budget(id INTEGER PRIMARY KEY CHECK(id = 1), json TEXT NOT NULL);
            """);
    }

    private static string? ScalarString(SqliteConnection c, string sql)
    {
        using var cmd = Command(c, sql);
        return cmd.ExecuteScalar() is { } value and not DBNull ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a code literal; all values are bound parameters.")]
    private static SqliteCommand Command(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd;
    }

    private static void Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Command(c, sql, args);
        cmd.ExecuteNonQuery();
    }
}
