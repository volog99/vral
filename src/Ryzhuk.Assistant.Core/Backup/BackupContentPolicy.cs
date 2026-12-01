namespace Ryzhuk.Assistant.Core.Backup;

/// <summary>
/// What is NOT part of a backup, decided by relative path alone (pure, tested). The owner bearer token and every secret protected with
/// <c>LocalSecretBox</c> (DPAPI on Windows, so they would be useless on another machine anyway) are never copied into an archive that
/// travels to an owner-chosen folder; neither are caches, temporary files, the isolated mission clones (re-creatable work areas) and
/// earlier backups.
/// </summary>
internal static class BackupContentPolicy
{
    public const string OwnerToken = "owner-token";
    public const string ProtectedSecrets = "protected-secrets";
    public const string Caches = "caches";
    public const string Temporary = "temporary";
    public const string MissionWorkspaces = "mission-workspaces";
    public const string BackupArchives = "backup-archives";
    public const string BackupState = "backup-state";
    public const string RunState = "run-state";
    public const string ModelApiKeys = "model-api-keys";
    public const string Links = "links";
    public const string SqliteSidecars = "sqlite-sidecars";

    private static readonly HashSet<string> SecretExtensions = new(StringComparer.OrdinalIgnoreCase) { ".token", ".key", ".pem", ".pfx", ".p12" };

    private static readonly HashSet<string> TopLevelSecretFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "audit.key",
        "infrastructure-credentials.json",
        "peer_identity.json",
    };

    private static readonly HashSet<string> TopLevelCacheDirectories = new(StringComparer.OrdinalIgnoreCase) { "tmp", "temp", "cache", ".cache" };

    /// <summary>The exclusion category of an entry, or null when it belongs in the backup. <paramref name="relativePath"/> uses '/'.</summary>
    public static string? Classify(string relativePath, bool isDirectory)
    {
        var name = relativePath[(relativePath.LastIndexOf('/') + 1)..];
        var topLevel = !relativePath.Contains('/', StringComparison.Ordinal);

        if (name.StartsWith(".ryzhuk-restore-", StringComparison.OrdinalIgnoreCase))
        {
            return Temporary;
        }

        if (topLevel && isDirectory)
        {
            if (string.Equals(name, "missions", StringComparison.OrdinalIgnoreCase))
            {
                return MissionWorkspaces;
            }

            return TopLevelCacheDirectories.Contains(name) ? Caches : null;
        }

        if (isDirectory)
        {
            return null;
        }

        if (name.StartsWith("owner.token", StringComparison.OrdinalIgnoreCase))
        {
            return OwnerToken;
        }

        if (topLevel && TopLevelSecretFiles.Contains(name))
        {
            return ProtectedSecrets;
        }

        if (SecretExtensions.Contains(Path.GetExtension(name)))
        {
            return ProtectedSecrets;
        }

        if (name.Contains(BackupFormat.FileExtension + ".tmp-", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetExtension(name), BackupFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return BackupArchives;
        }

        if (topLevel && string.Equals(name, Storage.AssistantDataPaths.BackupRecordFileName, StringComparison.OrdinalIgnoreCase))
        {
            return BackupState;
        }

        // Describes a process, not data: restoring it would make the next start look like a crash (TASK-032b).
        if (topLevel && (string.Equals(name, Storage.AssistantDataPaths.RunMarkerFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, Storage.AssistantDataPaths.RecoveryStateFileName, StringComparison.OrdinalIgnoreCase)))
        {
            return RunState;
        }

        if (topLevel && string.Equals(name, "local_model_profiles_cache.json", StringComparison.OrdinalIgnoreCase))
        {
            return Caches;
        }

        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.Contains(".tmp-", StringComparison.OrdinalIgnoreCase))
        {
            return Temporary;
        }

        return null;
    }

    /// <summary>True for the files SQLite keeps next to a database; the consistent snapshot already contains what they hold.</summary>
    public static bool IsSqliteSidecarName(string fileName, out string databaseName)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                databaseName = fileName[..^suffix.Length];
                return true;
            }
        }

        databaseName = string.Empty;
        return false;
    }

    public static bool HasSqliteExtension(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".db" or ".sqlite" or ".sqlite3";

    /// <summary>Whether a relative path inside an archive is acceptable on every platform: no rooting, traversal, streams, device names or odd characters.</summary>
    public static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1024 || path[0] == '/' || path[^1] == '/')
        {
            return false;
        }

        foreach (var character in path)
        {
            if (character < ' ' || character is '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*')
            {
                return false;
            }
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || segment[^1] is '.' or ' ' || IsReservedDeviceName(segment))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsReservedDeviceName(string segment)
    {
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return stem.Length == 4
            && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && stem[3] is >= '0' and <= '9';
    }
}
