using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Security.Trust;

// Connection handling, schema, row readers and input validation of TrustStore.
public sealed partial class TrustStore
{
    private const long SchemaVersion = 1;
    private const int MaxCodeLength = 128;
    private const int MaxSignatureLength = 512;
    private const int MaxSummaryRunes = 500;
    private const int MaxPayloadRunes = 16 * 1024;
    private const int MaxBodyRunes = 64 * 1024;
    private const int MaxSettingBytes = 16 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const string SchemaSql =
        "CREATE TABLE IF NOT EXISTS meta(schema_version INTEGER NOT NULL);" +
        "CREATE TABLE IF NOT EXISTS factor_state(factor TEXT NOT NULL PRIMARY KEY, consecutive_failures INTEGER NOT NULL, locked_until INTEGER, " +
        "last_accepted_step INTEGER NOT NULL, device_id TEXT, revoked_at INTEGER);" +
        "CREATE TABLE IF NOT EXISTS proof_failures(at INTEGER NOT NULL, factor TEXT);" +
        "CREATE INDEX IF NOT EXISTS ix_proof_failures_at ON proof_failures(at);" +
        "CREATE TABLE IF NOT EXISTS alarm(id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1), kind TEXT NOT NULL, reason_code TEXT, since INTEGER);" +
        "CREATE TABLE IF NOT EXISTS rule_versions(seq INTEGER NOT NULL PRIMARY KEY, prev_body_sha256 TEXT NOT NULL, body_json TEXT NOT NULL, " +
        "body_sha256 TEXT NOT NULL, signature TEXT NOT NULL, key_id TEXT NOT NULL, created_at INTEGER NOT NULL, proof_ref TEXT);" +
        "CREATE TABLE IF NOT EXISTS pending_changes(id TEXT NOT NULL PRIMARY KEY, kind TEXT NOT NULL, summary TEXT NOT NULL, payload_json TEXT NOT NULL, " +
        "payload_sha256 TEXT NOT NULL, requested_at INTEGER NOT NULL, activates_at INTEGER NOT NULL, state TEXT NOT NULL, halfway_notified INTEGER NOT NULL);" +
        "CREATE TABLE IF NOT EXISTS settings(key TEXT NOT NULL PRIMARY KEY, value BLOB NOT NULL);";

    // The exact schema rows (type, name, tbl_name, sql) a clean database has, derived once from a fresh in-memory database
    // built by SchemaSql itself, so the expectation can never drift from the schema code.
    private static readonly Lazy<string[]> ExpectedSchemaRows = new(BuildExpectedSchemaRows, LazyThreadSafetyMode.ExecutionAndPublication);

    private static string[] BuildExpectedSchemaRows()
    {
        using var memory = new SqliteConnection("Data Source=:memory:");
        memory.Open();
        Execute(memory, SchemaSql);
        return ReadSchemaRows(memory);
    }

    // Every row of sqlite_schema, nothing filtered by name: a trigger or a rewritten table named like an autoindex is still a row.
    private static string[] ReadSchemaRows(SqliteConnection c)
    {
        var rows = new List<string>();
        using (var schema = Command(c, "SELECT type, name, tbl_name, sql FROM sqlite_schema"))
        using (var reader = schema.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add(string.Join('\u001f', Str(reader, 0), Str(reader, 1), Str(reader, 2), OptStr(reader, 3) ?? "\u0000null"));
            }
        }

        rows.Sort(StringComparer.Ordinal);
        return [.. rows];
    }

    private static TrustStoreUnavailableException Corrupt() => new(UnavailableCode);

    private SqliteConnection Open()
    {
        try
        {
            Directory.CreateDirectory(paths.TrustDirectory);
            var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = paths.TrustDatabasePath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
            try
            {
                EnsureSchema(connection);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            throw Corrupt();
        }
    }

    private static void EnsureSchema(SqliteConnection c)
    {
        const string hasMeta = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'meta'";
        if (Scalar(c, hasMeta) == 0)
        {
            Execute(c, "BEGIN IMMEDIATE");
            try
            {
                if (Scalar(c, hasMeta) == 0)
                {
                    Execute(c, SchemaSql);
                    Execute(c, "INSERT INTO meta(schema_version) VALUES ($v)", ("$v", SchemaVersion));
                }

                Execute(c, "COMMIT");
            }
            catch
            {
                TryRollback(c);
                throw;
            }
        }

        // The whole schema equals a clean one, row by row including the stored CREATE text and SQLite's own autoindexes: a planted
        // trigger or view, or an altered column or constraint (UNIQUE ON CONFLICT IGNORE, a default, a CHECK), could rewrite or drop rows.
        if (!ReadSchemaRows(c).SequenceEqual(ExpectedSchemaRows.Value, StringComparer.Ordinal))
        {
            throw Corrupt();
        }

        // Exactly one version row, equal to ours: an unknown or duplicated version is never "upgraded" or guessed.
        using var cmd = Command(c, "SELECT schema_version FROM meta");
        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || reader.GetValue(0) is not long version || version != SchemaVersion || reader.Read())
        {
            throw Corrupt();
        }
    }

    private T Read<T>(Func<SqliteConnection, T> body)
    {
        try
        {
            using var c = Open();
            return body(c);
        }
        catch (SqliteException)
        {
            throw Corrupt();
        }
    }

    private T Write<T>(Func<SqliteConnection, T> body)
    {
        try
        {
            using var c = Open();
            Execute(c, "BEGIN IMMEDIATE");
            try
            {
                var result = body(c);
                Execute(c, "COMMIT");
                return result;
            }
            catch
            {
                TryRollback(c);
                throw;
            }
        }
        catch (SqliteException)
        {
            throw Corrupt();
        }
    }

    private static void TryRollback(SqliteConnection c)
    {
        try
        {
            Execute(c, "ROLLBACK");
        }
        catch (SqliteException)
        {
            // The connection is disposed right after; the original error is the one that matters.
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a literal; values only travel as parameters.")]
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

    private static int Execute(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteScalar() is long n ? n : throw Corrupt();
    }

    private static object? Ms(DateTimeOffset? t) => t?.ToUnixTimeMilliseconds();

    // ---- row readers: every column is type- and shape-checked; a bad row throws, it is never skipped or defaulted ----

    private static FactorState ReadFactor(SqliteConnection c, FactorId f)
    {
        using var cmd = Command(c, "SELECT factor, consecutive_failures, locked_until, last_accepted_step, device_id, revoked_at FROM factor_state WHERE factor = $f", ("$f", f.ToString()));
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new FactorState(f, 0, null, -1, null, null);
        }

        var failures = Int(r, 1);
        var step = Int(r, 3);
        var device = OptStr(r, 4);
        if (Str(r, 0) != f.ToString() || failures is < 0 or > int.MaxValue || step < -1 || (device is not null && !IsCode(device)))
        {
            throw Corrupt();
        }

        return new FactorState(f, (int)failures, OptTime(r, 2), step, device, OptTime(r, 5));
    }

    private static AlarmState ReadAlarm(SqliteConnection c)
    {
        using var cmd = Command(c, "SELECT kind, reason_code, since FROM alarm");
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new AlarmState(LockdownKind.None, null, null);
        }

        var reason = OptStr(r, 1);
        if (reason is not null && !IsCode(reason))
        {
            throw Corrupt();
        }

        return new AlarmState(ParseEnum<LockdownKind>(Str(r, 0)), reason, OptTime(r, 2));
    }

    private static List<SignedRuleSet> ReadRules(SqliteConnection c, int max)
    {
        using var cmd = Command(c, "SELECT seq, prev_body_sha256, body_json, body_sha256, signature, key_id, created_at, proof_ref FROM rule_versions ORDER BY seq DESC LIMIT $m", ("$m", (long)max));
        using var r = cmd.ExecuteReader();
        var rows = new List<SignedRuleSet>();
        while (r.Read())
        {
            var seq = Int(r, 0);
            var prev = Str(r, 1);
            var body = Str(r, 2);
            var signature = Str(r, 4);
            var keyId = Str(r, 5);
            var proofRef = OptStr(r, 7);
            if (seq < 1 || (prev.Length != 0 && !IsHex64(prev)) || !IsText(body, MaxBodyRunes, true) || !IsHex64(Str(r, 3)) || !IsToken(signature, MaxSignatureLength)
                || !IsCode(keyId) || (proofRef is not null && !IsCode(proofRef)))
            {
                throw Corrupt();
            }

            rows.Add(new SignedRuleSet(seq, prev, body, Str(r, 3), signature, keyId, Time(r, 6), proofRef));
        }

        return rows;
    }

    private static List<PendingChange> ReadPending(SqliteConnection c)
    {
        using var cmd = Command(c, "SELECT id, kind, summary, payload_json, payload_sha256, requested_at, activates_at, state, halfway_notified FROM pending_changes ORDER BY requested_at, id");
        using var r = cmd.ExecuteReader();
        var rows = new List<PendingChange>();
        while (r.Read())
        {
            var halfway = Int(r, 8);
            if (!IsCode(Str(r, 0)) || !IsCode(Str(r, 1)) || !IsText(Str(r, 2), MaxSummaryRunes, true) || !IsText(Str(r, 3), MaxPayloadRunes, true)
                || !IsHex64(Str(r, 4)) || halfway is not (0 or 1))
            {
                throw Corrupt();
            }

            rows.Add(new PendingChange(Str(r, 0), Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4), Time(r, 5), Time(r, 6), ParseEnum<PendingState>(Str(r, 7)), halfway == 1));
        }

        return rows;
    }

    private static long Int(SqliteDataReader r, int i) => r.GetValue(i) is long n ? n : throw Corrupt();

    private static string Str(SqliteDataReader r, int i) => r.GetValue(i) is string s ? s : throw Corrupt();

    private static string? OptStr(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Str(r, i);

    private static DateTimeOffset Time(SqliteDataReader r, int i)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(Int(r, i));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Corrupt();
        }
    }

    private static DateTimeOffset? OptTime(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Time(r, i);

    /// <summary>Enums are stored by name; a number, a different case or an unknown name is corruption, never a default.</summary>
    private static T ParseEnum<T>(string s) where T : struct, Enum =>
        Enum.TryParse<T>(s, ignoreCase: false, out var value) && Enum.IsDefined(value) && value.ToString() == s ? value : throw Corrupt();

    // ---- validation ----

    private static bool IsCode(string? s, int max = MaxCodeLength) =>
        s is { Length: > 0 } && s.Length <= max && s.All(ch => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or ':' or '-');

    private static bool IsToken(string? s, int max) => s is { Length: > 0 } && s.Length <= max && s.All(ch => ch is >= '!' and <= '~');

    private static bool IsHex64(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigit);

    private static bool IsText(string? s, int maxRunes, bool allowWhitespaceControls)
    {
        if (string.IsNullOrEmpty(s))
        {
            return false;
        }

        try
        {
            StrictUtf8.GetByteCount(s);
        }
        catch (EncoderFallbackException)
        {
            return false; // a lone surrogate
        }

        var count = 0;
        foreach (var rune in s.EnumerateRunes())
        {
            if (++count > maxRunes)
            {
                return false;
            }

            var category = Rune.GetUnicodeCategory(rune);
            var control = category == UnicodeCategory.Control && !(allowWhitespaceControls && rune.Value is '\t' or '\n' or '\r');
            var hidden = category is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            if (control || hidden || rune.Value is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF))
            {
                return false;
            }
        }

        return true;
    }

    private static string Code(string? s, string name, int max = MaxCodeLength) => IsCode(s, max) ? s! : throw new ArgumentException("invalid code", name);

    private static string? OptionalCode(string? s, string name) => s is null ? null : Code(s, name);

    private static string Text(string? s, int maxRunes, string name, bool allowWhitespaceControls) =>
        IsText(s, maxRunes, allowWhitespaceControls) ? s! : throw new ArgumentException("invalid text", name);

    private static string Sha256Hex(string? s, string name) => IsHex64(s) ? s! : throw new ArgumentException("expected 64 hex characters", name);
}
