using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Backup;

namespace Ryzhuk.Assistant.Tests;

/// <summary>A throw-away data directory, backup target and restore area under the temp folder; the cheap Argon2/chunk settings keep the tests fast.</summary>
internal sealed class BackupWorkspace : IDisposable
{
    public const string Passphrase = "correct horse battery staple";
    public const string TokenSentinel = "OWNER-TOKEN-SENTINEL-4f81c2";
    // Test sentinel used to prove secrets stay out of backups; not a real secret.
    public const string SecretSentinel = "PROTECTED-SECRET-SENTINEL-77b0d9"; // gitleaks:allow

    public static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _base = Path.Combine(Path.GetTempPath(), "ryzhuk-backup-test-" + Guid.NewGuid().ToString("N"));

    public BackupWorkspace()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(Area);
    }

    public string Data => Path.Combine(_base, "data");

    public string Target => Path.Combine(_base, "backups");

    /// <summary>Parent of the restore folders; must stay free of leftovers after a failed restore.</summary>
    public string Area => Path.Combine(_base, "area");

    public string Restored => Path.Combine(Area, "restored");

    public TestClock Clock { get; } = new(Now);

    public BackupService Service(long? maxBytes = null) => new(Options(maxBytes));

    public BackupOptions Options(long? maxBytes = null) => new()
    {
        Kdf = new BackupKdfParameters(1024, 1),
        ChunkSize = 1024,
        Clock = Clock,
        MaxUncompressedBytes = maxBytes ?? BackupOptions.DefaultMaxUncompressedBytes,
    };

    /// <summary>Typical data directory: a database, event/audit logs, JSON settings, a big incompressible blob, plus everything that must stay out.</summary>
    public void Populate()
    {
        Write("audit/audit.jsonl", "{\"event\":\"a\"}\n{\"event\":\"b\"}\n");
        Write("events/events-20261014.jsonl", "{\"type\":\"x\"}\n");
        Write("model_proposals/pending/p1.json", "{\"model\":\"m\"}");
        Write("retention.json", "{\"events_days\":30}");
        Write("hardware_profile.json", "{\"cpu\":\"test\"}");
        File.WriteAllBytes(Path.Combine(Data, "blob.bin"), RandomNumberGenerator.GetBytes(20_000));

        Write("owner.token", TokenSentinel);
        Write("audit.key", SecretSentinel);
        Write("infrastructure-credentials.json", SecretSentinel);
        Write("peer_identity.json", SecretSentinel);
        Write("keys/deploy.pem", SecretSentinel);
        Write("local_model_profiles_cache.json", "{}");
        Write("missions/clone-1/readme.txt", "work area");
        Write("cache/page.html", "cached");
        Write("retention.json.tmp-0123", "half written");

        CreateDatabase(rows: 100);
    }

    public void Write(string relative, string content)
    {
        var path = Path.Combine(Data, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    public string DatabasePath => Path.Combine(Data, "assistant.db");

    public void CreateDatabase(int rows, bool wal = false)
    {
        using var connection = Open(DatabasePath);
        if (wal)
        {
            Execute(connection, "PRAGMA journal_mode=WAL;");
        }

        Execute(connection, "CREATE TABLE IF NOT EXISTS t(id INTEGER PRIMARY KEY, v TEXT NOT NULL);");
        using var transaction = connection.BeginTransaction();
        for (var i = 0; i < rows; i++)
        {
            Execute(connection, "INSERT INTO t(v) VALUES ('row-" + i + "');", transaction);
        }

        transaction.Commit();
    }

    public static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    public static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]

    public static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Relative path (with '/') to SHA-256 of every file below <paramref name="directory"/>.</summary>
    public static SortedDictionary<string, string> Hashes(string directory)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, file).Replace(Path.DirectorySeparatorChar, '/');
            result[relative] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return result;
    }

    /// <summary>Decrypts a backup with the internal format API and returns the zip entries (name to content).</summary>
    public static Dictionary<string, byte[]> DecryptEntries(string backupFile, string passphrase = Passphrase)
    {
        using var plain = new MemoryStream();
        using (var input = File.OpenRead(backupFile))
        {
            BackupFormat.Open(input, plain, passphrase);
        }

        plain.Position = 0;
        using var archive = new ZipArchive(plain, ZipArchiveMode.Read);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            entries[entry.FullName] = copy.ToArray();
        }

        return entries;
    }

    /// <summary>Builds a hostile or inconsistent backup through the internal format API; the manifest is derived from the entries unless given.</summary>
    public string SealCraftedBackup(string name, IReadOnlyList<(string Name, byte[] Data)> entries, IReadOnlyList<BackupManifestFile>? manifestFiles = null)
    {
        manifestFiles ??= entries.Select(e => new BackupManifestFile(e.Name, e.Data.Length, Convert.ToHexStringLower(SHA256.HashData(e.Data)))).ToList();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entryName, data) in entries)
            {
                using var stream = archive.CreateEntry(entryName, CompressionLevel.Optimal).Open();
                stream.Write(data);
            }

            using var manifestStream = archive.CreateEntry(BackupManifest.EntryName).Open();
            manifestStream.Write(new BackupManifest(BackupManifest.CurrentVersion, Now, manifestFiles, []).ToJsonBytes());
        }

        zip.Position = 0;
        var path = Path.Combine(Target, name + BackupFormat.FileExtension);
        using var output = File.Create(path);
        BackupFormat.Seal(zip, output, Passphrase, new BackupKdfParameters(1024, 1), 1024);
        return path;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            TestDirectories.DeleteRecursive(_base);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public sealed class TestClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
