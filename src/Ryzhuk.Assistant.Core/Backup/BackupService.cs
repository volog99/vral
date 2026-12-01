using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.Backup;

public sealed record BackupCreateResult(string Path, long SizeBytes, int FileCount, DateTimeOffset CreatedUtc);

public sealed record BackupVerifyResult(int FileCount, long TotalBytes, DateTimeOffset CreatedUtc);

public sealed record BackupRestoreResult(string Directory, int FileCount, long TotalBytes, DateTimeOffset CreatedUtc);

/// <summary>
/// Encrypted backup of the assistant data directory to an owner-chosen folder (TASK-032a). <see cref="Create"/> snapshots the data directory
/// (SQLite databases through the online backup API, so a running host is fine) into a zip with a hashed manifest, and seals it with
/// <see cref="BackupFormat"/>. <see cref="Verify"/> and <see cref="Restore"/> decrypt into a scratch file that is deleted on every outcome,
/// check every file against the manifest and, for restore, extract into a staging folder that is moved to the target only when everything
/// verified. Nothing here reads the passphrase from anywhere: the caller passes it.
/// </summary>
public sealed class BackupService
{
    /// <summary>Shortest accepted passphrase (UTF-16 code units).</summary>
    public const int MinPassphraseLength = 12;

    private static readonly byte[] SqliteMagic = "SQLite format 3\0"u8.ToArray();

    private readonly BackupOptions _options;

    public BackupService(BackupOptions? options = null)
    {
        _options = options ?? new BackupOptions();
    }

    public BackupCreateResult Create(string dataRoot, string targetFolder, string passphrase, CancellationToken cancellationToken = default)
    {
        RequirePassphrase(passphrase);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFolder);

        var root = TrimSeparator(Path.GetFullPath(dataRoot));
        var target = TrimSeparator(Path.GetFullPath(targetFolder));
        if (!Directory.Exists(root))
        {
            throw new BackupPreconditionException("The data directory does not exist.");
        }

        if (IsSameOrInside(target, root))
        {
            throw new BackupPreconditionException("The backup folder must be outside the data directory.");
        }

        if (File.Exists(target))
        {
            throw new BackupPreconditionException("The backup target is a file, not a folder.");
        }

        Directory.CreateDirectory(target);

        var createdUtc = _options.Clock.GetUtcNow();
        var stamp = createdUtc.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var temporaryPath = Path.Combine(target, BackupFormat.FileNamePrefix + stamp + BackupFormat.FileExtension + ".tmp-" + Guid.NewGuid().ToString("n"));
        var snapshots = Directory.CreateTempSubdirectory("ryzhuk-backup-");
        try
        {
            using var zip = CreateScratchFile();
            var manifest = BuildArchive(root, zip, snapshots.FullName, createdUtc, cancellationToken);
            zip.Position = 0;

            long size;
            using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.SequentialScan))
            {
                BackupFormat.Seal(zip, output, passphrase, _options.Kdf, _options.ChunkSize, cancellationToken);
                output.Flush(flushToDisk: true);
                size = output.Length;
            }

            var finalPath = MoveIntoPlace(temporaryPath, target, stamp);
            BackupRecordStore.Write(root, new BackupRecord(createdUtc, finalPath, size));
            return new BackupCreateResult(finalPath, size, manifest.Files.Count, createdUtc);
        }
        finally
        {
            TryDelete(temporaryPath);
            TryDeleteDirectory(snapshots.FullName);
        }
    }

    public BackupVerifyResult Verify(string backupFile, string passphrase, CancellationToken cancellationToken = default)
    {
        using var zip = DecryptToScratch(backupFile, passphrase, cancellationToken);
        var (manifest, total) = ProcessPayload(zip, extractRoot: null, cancellationToken);
        return new BackupVerifyResult(manifest.Files.Count, total, manifest.CreatedUtc);
    }

    public BackupRestoreResult Restore(string backupFile, string intoDirectory, string passphrase, CancellationToken cancellationToken = default)
    {
        RequirePassphrase(passphrase);
        ArgumentException.ThrowIfNullOrWhiteSpace(intoDirectory);
        var target = TrimSeparator(Path.GetFullPath(intoDirectory));
        if (File.Exists(target))
        {
            throw new BackupPreconditionException("The restore target is a file, not a folder.");
        }

        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new BackupPreconditionException("The restore folder must be empty or not exist.");
        }

        if (IsFilesystemRoot(target))
        {
            throw new BackupPreconditionException("The restore folder cannot be a filesystem root.");
        }

        var parent = Path.GetDirectoryName(target)!;

        using var zip = DecryptToScratch(backupFile, passphrase, cancellationToken);
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, ".ryzhuk-restore-" + Guid.NewGuid().ToString("n"));
        try
        {
            Directory.CreateDirectory(staging);
            var (manifest, total) = ProcessPayload(zip, staging, cancellationToken);
            if (Directory.Exists(target))
            {
                Directory.Delete(target);
            }

            Directory.Move(staging, target);
            return new BackupRestoreResult(target, manifest.Files.Count, total, manifest.CreatedUtc);
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>True when the full, separator-trimmed path has no parent folder (drive root, UNC share root, <c>/</c>). Pure, so tests need no real root.</summary>
    internal static bool IsFilesystemRoot(string target) => string.IsNullOrEmpty(Path.GetDirectoryName(target));

    internal static void RequirePassphrase(string? passphrase)
    {
        if (passphrase is null || passphrase.Length < MinPassphraseLength)
        {
            throw new BackupPreconditionException($"The passphrase must be at least {MinPassphraseLength} characters long.");
        }
    }

    // ---- create ----

    private BackupManifest BuildArchive(string root, FileStream zipStream, string snapshotDirectory, DateTimeOffset createdUtc, CancellationToken cancellationToken)
    {
        var files = new List<BackupManifestFile>();
        var excluded = new SortedDictionary<string, int>(StringComparer.Ordinal);
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var counter = 0;
            foreach (var (fullPath, relativePath, isDatabase) in EnumerateContent(new DirectoryInfo(root), string.Empty, excluded))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!BackupContentPolicy.IsSafeRelativePath(relativePath))
                {
                    throw new IOException($"The file '{relativePath}' cannot be stored in a backup safely (unsupported name).");
                }

                var source = fullPath;
                if (isDatabase)
                {
                    source = Path.Combine(snapshotDirectory, (++counter).ToString(CultureInfo.InvariantCulture) + ".db");
                    if (SnapshotDatabase(fullPath, source) is > 0 and var cleared)
                    {
                        excluded[BackupContentPolicy.ModelApiKeys] = excluded.GetValueOrDefault(BackupContentPolicy.ModelApiKeys) + cleared;
                    }
                }

                files.Add(AddFile(archive, source, relativePath, cancellationToken));
            }

            var manifest = new BackupManifest(
                BackupManifest.CurrentVersion,
                createdUtc,
                files,
                excluded.Select(pair => new BackupManifestExclusion(pair.Key, pair.Value)).ToList());
            var entry = archive.CreateEntry(BackupManifest.EntryName, CompressionLevel.Optimal);
            using (var entryStream = entry.Open())
            {
                entryStream.Write(manifest.ToJsonBytes());
            }

            return manifest;
        }
    }

    private static BackupManifestFile AddFile(ZipArchive archive, string sourcePath, string relativePath, CancellationToken cancellationToken)
    {
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        var entry = archive.CreateEntry(relativePath, CompressionLevel.Fastest);
        using var destination = entry.Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long size = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            destination.Write(buffer, 0, read);
            size += read;
        }

        return new BackupManifestFile(relativePath, size, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    private IEnumerable<(string FullPath, string RelativePath, bool IsDatabase)> EnumerateContent(DirectoryInfo directory, string relativePrefix, SortedDictionary<string, int> excluded)
    {
        var entries = directory.EnumerateFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.Ordinal).ToList();
        var databases = new HashSet<string>(
            entries.Where(entry => entry is FileInfo info && BackupContentPolicy.HasSqliteExtension(info.Name) && IsSqliteDatabase(info.FullName)).Select(entry => entry.Name),
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var relative = relativePrefix + entry.Name;
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                Count(excluded, BackupContentPolicy.Links);
                continue;
            }

            var isDirectory = entry is DirectoryInfo;
            if (BackupContentPolicy.Classify(relative, isDirectory) is { } category)
            {
                Count(excluded, category);
                continue;
            }

            if (entry is DirectoryInfo child)
            {
                foreach (var nested in EnumerateContent(child, relative + "/", excluded))
                {
                    yield return nested;
                }

                continue;
            }

            if (BackupContentPolicy.IsSqliteSidecarName(entry.Name, out var databaseName) && databases.Contains(databaseName))
            {
                Count(excluded, BackupContentPolicy.SqliteSidecars);
                continue;
            }

            yield return (entry.FullName, relative, databases.Contains(entry.Name));
        }
    }

    private static void Count(SortedDictionary<string, int> excluded, string category) =>
        excluded[category] = excluded.GetValueOrDefault(category) + 1;

    private static bool IsSqliteDatabase(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[16];
            return stream.Read(header) == header.Length && header.SequenceEqual(SqliteMagic);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>A transactionally consistent copy through SQLite's online backup API: it works while another connection holds a pending write or the host runs.</summary>
    private static int SnapshotDatabase(string databasePath, string copyPath)
    {
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copyPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
        {
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
            return RemoveModelApiKeys(destination);
        }
    }

    /// <summary>
    /// Model API keys (<c>models.api_key_protected</c>, protected with <c>LocalSecretBox</c>) are secrets and must not travel in a backup:
    /// they are cleared on the SNAPSHOT copy only (the live database is untouched). The copy leaves WAL mode first so it stays one
    /// self-contained file, and secure_delete plus VACUUM make sure no trace of the old values is left in free pages.
    /// Returns how many keys were cleared.
    /// </summary>
    private static int RemoveModelApiKeys(SqliteConnection copy)
    {
        using (var check = copy.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('models') WHERE name = 'api_key_protected';";
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
            {
                return 0;
            }
        }

        int cleared;
        using (var update = copy.CreateCommand())
        {
            update.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA secure_delete=ON; UPDATE models SET api_key_protected = NULL WHERE api_key_protected IS NOT NULL;";
            cleared = update.ExecuteNonQuery();
        }

        using (var vacuum = copy.CreateCommand())
        {
            vacuum.CommandText = "VACUUM;";
            vacuum.ExecuteNonQuery();
        }

        return cleared;
    }

    private static string MoveIntoPlace(string temporaryPath, string targetFolder, string stamp)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var suffix = attempt == 0 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture);
            var candidate = Path.Combine(targetFolder, BackupFormat.FileNamePrefix + stamp + suffix + BackupFormat.FileExtension);
            if (File.Exists(candidate))
            {
                continue;
            }

            try
            {
                File.Move(temporaryPath, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // Lost a race for the same name: try the next suffix.
            }
        }

        throw new IOException("Could not choose a free backup file name.");
    }

    // ---- verify / restore ----

    private FileStream DecryptToScratch(string backupFile, string passphrase, CancellationToken cancellationToken)
    {
        RequirePassphrase(passphrase);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupFile);
        if (!File.Exists(backupFile))
        {
            throw new BackupPreconditionException("The backup file does not exist.");
        }

        using var input = new FileStream(backupFile, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        var scratch = CreateScratchFile();
        try
        {
            BackupFormat.Open(input, scratch, passphrase, cancellationToken);
            scratch.Position = 0;
            return scratch;
        }
        catch
        {
            scratch.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the decrypted zip: parses the manifest, requires the archive to hold exactly the manifest's files, checks size and SHA-256 of each,
    /// and, when <paramref name="extractRoot"/> is given, writes them below it. The manifest numbers are untrusted until proven by the bytes read.
    /// </summary>
    private (BackupManifest Manifest, long TotalBytes) ProcessPayload(FileStream zipStream, string? extractRoot, CancellationToken cancellationToken)
    {
        try
        {
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > _options.MaxEntries + 1)
            {
                throw Corrupt("The archive holds too many files.");
            }

            var manifest = ReadManifest(archive);
            var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName != BackupManifest.EntryName && !byName.TryAdd(entry.FullName, entry))
                {
                    throw Corrupt("The archive holds a duplicate file.");
                }
            }

            if (byName.Count != manifest.Files.Count)
            {
                throw Corrupt("The archive does not match its manifest.");
            }

            var rootWithSeparator = extractRoot is null ? null : TrimSeparator(Path.GetFullPath(extractRoot)) + Path.DirectorySeparatorChar;
            long total = 0;
            foreach (var file in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!byName.TryGetValue(file.Path, out var entry) || entry.Length != file.Size)
                {
                    throw Corrupt("The archive does not match its manifest.");
                }

                total += ExtractVerified(entry, file, rootWithSeparator, _options.MaxUncompressedBytes - total, cancellationToken);
            }

            return (manifest, total);
        }
        catch (InvalidDataException ex)
        {
            throw new BackupIntegrityException("The backup archive is damaged.", ex);
        }
    }

    private BackupManifest ReadManifest(ZipArchive archive)
    {
        var entry = archive.GetEntry(BackupManifest.EntryName) ?? throw Corrupt("The backup has no manifest.");
        if (entry.Length is < 0 or > BackupManifest.MaxBytes)
        {
            throw Corrupt("The backup manifest is too large.");
        }

        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > BackupManifest.MaxBytes)
            {
                throw Corrupt("The backup manifest is too large.");
            }

            buffer.Write(chunk, 0, read);
        }

        var manifest = BackupManifest.TryParse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        if (manifest is not { Version: BackupManifest.CurrentVersion, Files: not null } || manifest.Files.Count > _options.MaxEntries)
        {
            throw Corrupt("The backup manifest is not valid.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long declared = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null
                || !BackupContentPolicy.IsSafeRelativePath(file.Path)
                || file.Path == BackupManifest.EntryName
                || file.Size < 0
                || file.Sha256 is not { Length: 64 } || !file.Sha256.All(Uri.IsHexDigit)
                || !seen.Add(file.Path))
            {
                throw Corrupt("The backup manifest is not valid.");
            }

            declared += file.Size;
            if (declared > _options.MaxUncompressedBytes || declared < 0)
            {
                throw Corrupt("The backup exceeds the allowed uncompressed size.");
            }
        }

        return manifest;
    }

    private static long ExtractVerified(ZipArchiveEntry entry, BackupManifestFile file, string? rootWithSeparator, long budget, CancellationToken cancellationToken)
    {
        string? destinationPath = null;
        if (rootWithSeparator is not null)
        {
            destinationPath = Path.GetFullPath(Path.Combine(rootWithSeparator, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!destinationPath.StartsWith(rootWithSeparator, PathComparison))
            {
                throw Corrupt("The archive contains a path outside the restore folder.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        }

        using var source = entry.Open();
        using var destination = destinationPath is null
            ? null
            : new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long written = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            written += read;
            if (written > file.Size || written > budget)
            {
                throw Corrupt(written > budget ? "The backup exceeds the allowed uncompressed size." : "The archive does not match its manifest.");
            }

            hash.AppendData(buffer, 0, read);
            destination?.Write(buffer, 0, read);
        }

        if (written != file.Size
            || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(file.Sha256.AsSpan()).AsSpan()))
        {
            throw Corrupt("A file in the archive does not match its recorded checksum.");
        }

        return written;
    }

    // ---- helpers ----

    private static BackupIntegrityException Corrupt(string message) => new(message);

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string TrimSeparator(string path) => Path.TrimEndingDirectorySeparator(path);

    private static bool IsSameOrInside(string candidate, string container) =>
        string.Equals(candidate, container, PathComparison)
        || candidate.StartsWith(container + Path.DirectorySeparatorChar, PathComparison);

    private static FileStream CreateScratchFile() =>
        new(Path.Combine(Path.GetTempPath(), "ryzhuk-backup-" + Guid.NewGuid().ToString("n") + ".tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.DeleteOnClose);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup of a temporary file.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup of a temporary folder.
        }
    }
}
