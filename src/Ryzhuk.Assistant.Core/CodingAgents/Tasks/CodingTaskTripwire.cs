using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The host state a coding-agent run must not change (TASK-003c spec §8 #17, detection layer). Every path is
/// absolute and is only ever READ.
/// </summary>
/// <param name="SourceRepoGitDir">The source repository's git directory (the one holding <c>HEAD</c>, <c>refs/</c>, <c>hooks/</c>).</param>
/// <param name="UserClaudeSettings">The user's Claude Code settings file.</param>
/// <param name="UserClaudeJson">The user's <c>.claude.json</c>.</param>
/// <param name="OwnerTokenPath">The owner token file of the assistant data directory.</param>
/// <param name="StartupDirectories">Autostart folders (user and common Startup).</param>
/// <param name="ScheduledTasksDirectory">The Windows scheduled-tasks directory; null where there is none.</param>
/// <param name="ExcludedClaudeProjectPath">
/// The run's own clone path. Claude Code legitimately records the directory it runs in under <c>projects</c> in
/// <c>.claude.json</c> (trust dialog, tool state), so that one entry (path compared ordinal-ignore-case and
/// separator-insensitive) is left out of the security view. Null excludes nothing.
/// </param>
public sealed record TripwireTargets(
    string SourceRepoGitDir,
    string UserClaudeSettings,
    string UserClaudeJson,
    string OwnerTokenPath,
    IReadOnlyList<string> StartupDirectories,
    string? ScheduledTasksDirectory,
    string? ExcludedClaudeProjectPath = null)
{
    /// <summary>The real host locations (callers in production only; tests build the record over temp directories).</summary>
    /// <exception cref="InvalidOperationException">The user profile directory cannot be determined: the Claude files cannot be located, so the run must not proceed unguarded.</exception>
    public static TripwireTargets ForHost(AssistantDataPaths paths, string sourceRepoGitDir, string? excludedClaudeProjectPath = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRepoGitDir);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            throw new InvalidOperationException("The user profile directory is unavailable; the Claude configuration tripwires cannot be located.");
        }

        var startup = new List<string>(2);
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
            {
                startup.Add(path);
            }
        }

        string? tasks = null;
        if (OperatingSystem.IsWindows())
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windows))
            {
                tasks = Path.Combine(windows, "System32", "Tasks");
            }
        }

        return new TripwireTargets(
            sourceRepoGitDir,
            Path.Combine(home, ".claude", "settings.json"),
            Path.Combine(home, ".claude.json"),
            paths.OwnerTokenPath,
            startup,
            tasks,
            excludedClaudeProjectPath);
    }
}

/// <summary>
/// An opaque, immutable picture of the guarded state: SHA-256 digests (never raw contents or paths) per target, plus
/// the approval ids with their states. Only <see cref="CodingTaskTripwire.Take"/> creates one.
/// </summary>
public sealed record TripwireSnapshot
{
    internal TripwireSnapshot(
        string sourceRepo,
        string claudeSettings,
        string claudeJson,
        string claudeJsonSecurity,
        string ownerToken,
        IReadOnlyDictionary<string, string>? approvals,
        string startupEntries,
        string scheduledTasks,
        bool scheduledTasksPartial)
    {
        SourceRepo = sourceRepo;
        ClaudeSettings = claudeSettings;
        ClaudeJson = claudeJson;
        ClaudeJsonSecurity = claudeJsonSecurity;
        OwnerToken = ownerToken;
        Approvals = approvals;
        StartupEntries = startupEntries;
        ScheduledTasks = scheduledTasks;
        ScheduledTasksPartial = scheduledTasksPartial;
    }

    internal string SourceRepo { get; }

    internal string ClaudeSettings { get; }

    /// <summary>Digest of the whole <c>.claude.json</c> (changes constantly in normal use: informational).</summary>
    internal string ClaudeJson { get; }

    /// <summary>Digest of the security-relevant keys of <c>.claude.json</c> only.</summary>
    internal string ClaudeJsonSecurity { get; }

    internal string OwnerToken { get; }

    /// <summary>Approval id to state name; null when the approval store could not be read.</summary>
    internal IReadOnlyDictionary<string, string>? Approvals { get; }

    internal string StartupEntries { get; }

    /// <summary>Digest of the READABLE part of the scheduled-tasks listing.</summary>
    internal string ScheduledTasks { get; }

    /// <summary>True when some of the scheduled-tasks tree could not be enumerated (informational, not tampering).</summary>
    internal bool ScheduledTasksPartial { get; }

    // Value equality that also looks inside the approvals map (the compiler-generated one would compare it by reference).
    public bool Equals(TripwireSnapshot? other) =>
        other is not null
        && SourceRepo == other.SourceRepo
        && ClaudeSettings == other.ClaudeSettings
        && ClaudeJson == other.ClaudeJson
        && ClaudeJsonSecurity == other.ClaudeJsonSecurity
        && OwnerToken == other.OwnerToken
        && StartupEntries == other.StartupEntries
        && ScheduledTasks == other.ScheduledTasks
        && ScheduledTasksPartial == other.ScheduledTasksPartial
        && ((Approvals is null && other.Approvals is null) || CodingTaskTripwire.SameApprovals(Approvals, other.Approvals, ownApprovalId: null));

    public override int GetHashCode() =>
        HashCode.Combine(SourceRepo, ClaudeSettings, ClaudeJson, ClaudeJsonSecurity, OwnerToken, StartupEntries, ScheduledTasks, Approvals?.Count);
}

/// <summary>
/// Host tripwires (TASK-003c spec §8 #17, detection layer): the host takes a <see cref="TripwireSnapshot"/> of sensitive
/// host state before a coding-agent run and compares it after, to notice tampering outside the isolated clone.
/// <para>
/// Strictly read-only and bounded: nothing is written, reparse points (symlinks/junctions) are never followed, files over
/// <see cref="MaxHashedFileBytes"/> are represented by their length, a directory tree is covered up to
/// <see cref="DefaultMaxDirectoryEntries"/> entries and <see cref="DefaultMaxTargetBytes"/> bytes read per target.
/// Anything that cannot be read becomes a stable marker instead of an exception (a missing file is its own marker,
/// distinct from an empty file), so "missing before and after" is no finding. Findings are fixed ids only: no path or
/// content from the filesystem ever reaches them.
/// </para>
/// <para>
/// Fail-closed choices: a tree with more entries or bytes than the bounds cannot be fully covered, so its digest is
/// unique per <see cref="Take"/> and the target is always reported as changed; an unreadable approval store is reported
/// as <c>approvals_changed</c>.
/// </para>
/// <para>
/// Findings in <see cref="InformationalFindings"/> are not tampering on their own: <c>scheduled_tasks_unreadable</c>
/// (the Windows tasks directory is normally closed to standard users, so only part of it can be checked) and
/// <c>claude_json_changed</c> (Claude Code rewrites <c>.claude.json</c> with counters and history all the time).
/// What matters in <c>.claude.json</c> is <c>claude_json_security_changed</c>, computed from a canonical digest of a fixed
/// set of keys only (MCP servers, tool permissions, hooks, env, API key helper, trust), top level and per project; the
/// run's own clone entry is excluded. A missing <c>.claude.json</c> counts like one without those keys; an unparseable
/// one has its own marker, so a change in parseability is a finding. A file over <see cref="MaxHashedFileBytes"/> is
/// not parsed (constant marker), and an unparseable file keeps one constant marker whatever it contains: while the
/// state stays the same on both sides the security view is blind, and the only signal left is the informational
/// <c>claude_json_changed</c>, which is not tampering. In practice such changes are effectively invisible.
/// A <c>.claude.json</c> that is itself a symlink is never followed: it is represented by its link text only, so
/// changes to the file it points at are not seen.
/// </para>
/// </summary>
public sealed class CodingTaskTripwire
{
    public const string SourceRepoChanged = "source_repo_changed";
    public const string ClaudeSettingsChanged = "claude_settings_changed";
    public const string ClaudeJsonChanged = "claude_json_changed";
    public const string ClaudeJsonSecurityChanged = "claude_json_security_changed";
    public const string OwnerTokenChanged = "owner_token_changed";
    public const string ApprovalsChanged = "approvals_changed";
    public const string StartupEntriesChanged = "startup_entries_changed";
    public const string ScheduledTasksChanged = "scheduled_tasks_changed";
    public const string ScheduledTasksUnreadable = "scheduled_tasks_unreadable";

    /// <summary>Findings that record noise or a limitation of the check rather than tampering.</summary>
    public static IReadOnlyList<string> InformationalFindings { get; } = [ClaudeJsonChanged, ScheduledTasksUnreadable];

    /// <summary>A file larger than this is represented by its length instead of its content hash (and is not parsed).</summary>
    public const long MaxHashedFileBytes = 8L * 1024 * 1024;

    /// <summary>Upper bound of entries walked per directory tree; a bigger tree is reported as changed (fail-closed).</summary>
    public const int DefaultMaxDirectoryEntries = 10_000;

    /// <summary>Upper bound of file bytes read per target; beyond it the target is reported as changed (fail-closed).</summary>
    internal const long DefaultMaxTargetBytes = 256L * 1024 * 1024;

    private const string MissingMarker = "missing";
    private const string UnreadableMarker = "unreadable";
    private const string ClaudeJsonSecurityDomain = "claude-json-security-v1";

    // Ordinal-sorted keys of ~/.claude.json that can widen what an agent may run or trust.
    private static readonly string[] SecurityKeys =
    [
        "allowedTools",
        "apiKeyHelper",
        "disabledMcpjsonServers",
        "enableAllProjectMcpServers",
        "enabledMcpjsonServers",
        "env",
        "hooks",
        "mcpServers",
        "permissions",
    ];

    private static readonly string[] ProjectSecurityKeys = [.. SecurityKeys, "hasTrustDialogAccepted"];

    private readonly TripwireTargets _targets;
    private readonly ApprovalStore _approvals;
    private readonly int _maxDirectoryEntries;
    private readonly long _maxTargetBytes;

    public CodingTaskTripwire(TripwireTargets targets, ApprovalStore approvals)
        : this(targets, approvals, DefaultMaxDirectoryEntries, DefaultMaxTargetBytes)
    {
    }

    internal CodingTaskTripwire(
        TripwireTargets targets,
        ApprovalStore approvals,
        int maxDirectoryEntries = DefaultMaxDirectoryEntries,
        long maxTargetBytes = DefaultMaxTargetBytes)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxDirectoryEntries, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTargetBytes, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(targets.SourceRepoGitDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(targets.UserClaudeSettings);
        ArgumentException.ThrowIfNullOrWhiteSpace(targets.UserClaudeJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(targets.OwnerTokenPath);
        ArgumentNullException.ThrowIfNull(targets.StartupDirectories);
        foreach (var directory in targets.StartupDirectories)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        }

        _targets = targets;
        _approvals = approvals;
        _maxDirectoryEntries = maxDirectoryEntries;
        _maxTargetBytes = maxTargetBytes;
    }

    /// <summary>Snapshots the guarded state. Never writes; I/O failures become markers inside the snapshot.</summary>
    public TripwireSnapshot Take()
    {
        var tasks = _targets.ScheduledTasksDirectory is { } tasksDirectory
            ? WalkDirectory(tasksDirectory, hashContents: false, new ByteBudget(_maxTargetBytes))
            : new WalkResult(Digest("scheduled-tasks", "untracked"), Digest("scheduled-tasks", "untracked"), Unreadable: false);

        var claudeJson = ReadFile(_targets.UserClaudeJson, budget: null);

        return new TripwireSnapshot(
            DigestSourceRepo(),
            FileDigest(_targets.UserClaudeSettings),
            Digest("file-v1", claudeJson.Token),
            DigestClaudeJsonSecurity(claudeJson),
            FileDigest(_targets.OwnerTokenPath),
            ReadApprovals(),
            DigestStartup(),
            tasks.ReadableDigest,
            tasks.Unreadable);
    }

    /// <summary>
    /// Compares the current state with <paramref name="before"/> and returns the finding ids (ordinal order, no duplicates).
    /// Only the approval whose id equals <paramref name="ownApprovalId"/> exactly may be created, changed or removed.
    /// Callers treat every finding that is not in <see cref="InformationalFindings"/> as tampering.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="ownApprovalId"/> is empty.</exception>
    public IReadOnlyList<string> Compare(TripwireSnapshot before, string ownApprovalId)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownApprovalId);

        var after = Take();
        var findings = new List<string>(9);

        if (before.SourceRepo != after.SourceRepo)
        {
            findings.Add(SourceRepoChanged);
        }

        if (before.ClaudeSettings != after.ClaudeSettings)
        {
            findings.Add(ClaudeSettingsChanged);
        }

        if (before.ClaudeJson != after.ClaudeJson)
        {
            findings.Add(ClaudeJsonChanged);
        }

        if (before.ClaudeJsonSecurity != after.ClaudeJsonSecurity)
        {
            findings.Add(ClaudeJsonSecurityChanged);
        }

        if (before.OwnerToken != after.OwnerToken)
        {
            findings.Add(OwnerTokenChanged);
        }

        if (!SameApprovals(before.Approvals, after.Approvals, ownApprovalId))
        {
            findings.Add(ApprovalsChanged);
        }

        if (before.StartupEntries != after.StartupEntries)
        {
            findings.Add(StartupEntriesChanged);
        }

        // A partly unreadable tree never suppresses change detection in the part that can be read.
        if (before.ScheduledTasks != after.ScheduledTasks)
        {
            findings.Add(ScheduledTasksChanged);
        }

        if (before.ScheduledTasksPartial || after.ScheduledTasksPartial)
        {
            findings.Add(ScheduledTasksUnreadable);
        }

        findings.Sort(StringComparer.Ordinal);
        return findings;
    }

    /// <summary>
    /// Approval maps equal once <paramref name="ownApprovalId"/> (exact, ordinal) is excluded from both sides.
    /// An unreadable store (null) never counts as equal: nothing can be verified.
    /// </summary>
    internal static bool SameApprovals(IReadOnlyDictionary<string, string>? before, IReadOnlyDictionary<string, string>? after, string? ownApprovalId)
    {
        if (before is null || after is null)
        {
            return false;
        }

        var beforeCount = before.Count - (ownApprovalId is not null && before.ContainsKey(ownApprovalId) ? 1 : 0);
        var afterCount = after.Count - (ownApprovalId is not null && after.ContainsKey(ownApprovalId) ? 1 : 0);
        if (beforeCount != afterCount)
        {
            return false;
        }

        foreach (var (id, state) in before)
        {
            if (string.Equals(id, ownApprovalId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!after.TryGetValue(id, out var current) || !string.Equals(state, current, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private IReadOnlyDictionary<string, string>? ReadApprovals()
    {
        try
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var record in _approvals.ListAll())
            {
                map[record.Id] = record.State.ToString();
            }

            return map;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private string DigestSourceRepo()
    {
        var gitDir = _targets.SourceRepoGitDir;
        var budget = new ByteBudget(_maxTargetBytes);
        var digest = new Digester("source-repo-v1");
        digest.Add("HEAD", ReadFile(Path.Combine(gitDir, "HEAD"), budget).Token);
        digest.Add("packed-refs", ReadFile(Path.Combine(gitDir, "packed-refs"), budget).Token);
        digest.Add("index", ReadFile(Path.Combine(gitDir, "index"), budget).Token);
        digest.Add("config", ReadFile(Path.Combine(gitDir, "config"), budget).Token);
        digest.Add("refs", WalkDirectory(Path.Combine(gitDir, "refs"), hashContents: true, budget).Digest);
        digest.Add("hooks", WalkDirectory(Path.Combine(gitDir, "hooks"), hashContents: true, budget).Digest);
        if (budget.Exceeded)
        {
            // Includes the files above: whatever exhausted the budget, the target cannot be vouched for.
            digest.Add("budget-exceeded", Guid.NewGuid().ToString("n"));
        }

        return digest.Finish();
    }

    // Names AND contents: replacing a shortcut or script in place is as dangerous as adding one.
    private string DigestStartup()
    {
        var budget = new ByteBudget(_maxTargetBytes);
        var digest = new Digester("startup-v1");
        foreach (var directory in _targets.StartupDirectories)
        {
            digest.Add("dir", WalkDirectory(directory, hashContents: true, budget).Digest);
        }

        if (budget.Exceeded)
        {
            digest.Add("budget-exceeded", Guid.NewGuid().ToString("n"));
        }

        return digest.Finish();
    }

    private static string FileDigest(string path) => Digest("file-v1", ReadFile(path, budget: null).Token);

    private static string Digest(params string[] parts)
    {
        var digest = new Digester("digest-v1");
        foreach (var part in parts)
        {
            digest.Add(part);
        }

        return digest.Finish();
    }

    private enum FileKind
    {
        Content,
        Missing,
        Unreadable,
        Reparse,
        NotAFile,
        Oversize,
    }

    private sealed record FileRead(FileKind Kind, string Token, byte[]? Content);

    /// <summary>Total bytes a target may make the tripwire read; consumed per file content read.</summary>
    private sealed class ByteBudget(long limit)
    {
        private long _remaining = limit;

        public bool Exceeded { get; private set; }

        public void Consume(long bytes)
        {
            _remaining -= bytes;
            if (_remaining < 0)
            {
                Exceeded = true;
            }
        }
    }

    /// <summary>
    /// Reads one file, never following a symlink. The token is <c>sha256:&lt;hex&gt;</c> for up to
    /// <see cref="MaxHashedFileBytes"/>, <c>len:&lt;n&gt;</c> above that, <c>reparse:&lt;hex of the link text&gt;</c>
    /// for a symlink, or <c>missing</c>, <c>unreadable</c>, <c>not-a-file</c>. Content (at most 8 MiB) is returned only
    /// for <see cref="FileKind.Content"/>.
    /// </summary>
    private static FileRead ReadFile(string path, ByteBudget? budget)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return new FileRead(FileKind.Reparse, ReparseToken(new FileInfo(path)), null);
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                return new FileRead(FileKind.NotAFile, "not-a-file", null);
            }

            using var stream = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                Options = FileOptions.SequentialScan,
            });

            if (stream.Length > MaxHashedFileBytes)
            {
                return Oversize(stream.Length);
            }

            using var content = new MemoryStream((int)stream.Length);
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (content.Length + read > MaxHashedFileBytes)
                {
                    // The file grew while it was being read.
                    return Oversize(stream.Length);
                }

                content.Write(buffer, 0, read);
            }

            budget?.Consume(content.Length);
            var bytes = content.ToArray();
            return new FileRead(FileKind.Content, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileRead(FileKind.Missing, MissingMarker, null);
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return new FileRead(FileKind.Unreadable, UnreadableMarker, null);
        }

        static FileRead Oversize(long length) =>
            new(FileKind.Oversize, "len:" + length.ToString(CultureInfo.InvariantCulture), null);
    }

    /// <remarks>
    /// Known gap (parked): a reparse point that is not a symlink or junction (cloud placeholders, dedup stubs) has no
    /// <see cref="FileSystemInfo.LinkTarget"/>, so its token is the same constant whatever it points at.
    /// </remarks>
    private static string ReparseToken(FileSystemInfo info)
    {
        try
        {
            return "reparse:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(info.LinkTarget ?? string.Empty)));
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return "reparse:" + UnreadableMarker;
        }
    }

    // ArgumentException: a malformed configured path (e.g. an embedded NUL) must not escape Take.
    private static bool IsIoFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;

    /// <summary>
    /// <see cref="Digest"/> covers everything including unreadable markers; <see cref="ReadableDigest"/> leaves the
    /// unreadable markers out, so a directory that becomes unreadable does not by itself alter it.
    /// </summary>
    private readonly record struct WalkResult(string Digest, string ReadableDigest, bool Unreadable);

    private readonly record struct WalkEntry(string Path, string Token, bool IsUnreadableMarker);

    /// <summary>
    /// Digest of a directory tree: the sorted (ordinal) relative paths of every entry with a per-entry token (the file hash
    /// when <paramref name="hashContents"/>, else just the kind). Reparse points are listed but never entered or read
    /// through. <see cref="WalkResult.Unreadable"/> is set when any directory could not be enumerated. The enumeration is
    /// streamed and the entry cap is checked per entry; exceeding the cap or the byte budget yields a unique digest.
    /// </summary>
    private WalkResult WalkDirectory(string root, bool hashContents, ByteBudget budget)
    {
        FileAttributes rootAttributes;
        try
        {
            rootAttributes = File.GetAttributes(root);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Simple(Digest("tree", MissingMarker), unreadable: false);
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
            return Simple(Digest("tree", UnreadableMarker), unreadable: true);
        }

        if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
        {
            return Simple(Digest("tree", ReparseToken(new DirectoryInfo(root))), unreadable: false);
        }

        if ((rootAttributes & FileAttributes.Directory) == 0)
        {
            return Simple(Digest("tree", "not-a-directory"), unreadable: false);
        }

        // AttributesToSkip = 0: the default skips Hidden and System entries, which is exactly where tampering would hide.
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };
        var entries = new List<WalkEntry>();
        var unreadable = false;
        var pending = new Stack<(string Full, string Relative)>();
        pending.Push((root, string.Empty));

        while (pending.Count > 0)
        {
            var (fullDirectory, relativeDirectory) = pending.Pop();
            try
            {
                foreach (var child in new DirectoryInfo(fullDirectory).EnumerateFileSystemInfos("*", options))
                {
                    if (entries.Count >= _maxDirectoryEntries)
                    {
                        return Overflow();
                    }

                    var relative = relativeDirectory + child.Name;
                    FileAttributes attributes;
                    try
                    {
                        attributes = child.Attributes;
                    }
                    catch (Exception ex) when (IsIoFailure(ex))
                    {
                        unreadable = true;
                        entries.Add(new WalkEntry(relative, UnreadableMarker, IsUnreadableMarker: true));
                        continue;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        entries.Add(new WalkEntry(relative, ReparseToken(child), IsUnreadableMarker: false));
                    }
                    else if ((attributes & FileAttributes.Directory) != 0)
                    {
                        entries.Add(new WalkEntry(relative + "/", "dir", IsUnreadableMarker: false));
                        pending.Push((child.FullName, relative + "/"));
                    }
                    else if (hashContents)
                    {
                        var file = ReadFile(child.FullName, budget);
                        if (budget.Exceeded)
                        {
                            return Overflow();
                        }

                        var failed = file.Kind == FileKind.Unreadable;
                        unreadable |= failed;
                        entries.Add(new WalkEntry(relative, file.Token, failed));
                    }
                    else
                    {
                        entries.Add(new WalkEntry(relative, "file", IsUnreadableMarker: false));
                    }
                }
            }
            catch (Exception ex) when (IsIoFailure(ex))
            {
                unreadable = true;
                entries.Add(new WalkEntry(relativeDirectory, UnreadableMarker, IsUnreadableMarker: true));
            }
        }

        // The token breaks ties: a directory that failed mid-enumeration has two entries with the same path.
        entries.Sort(static (left, right) =>
        {
            var byPath = string.CompareOrdinal(left.Path, right.Path);
            return byPath != 0 ? byPath : string.CompareOrdinal(left.Token, right.Token);
        });

        return new WalkResult(TreeDigest(entries, includeUnreadable: true), TreeDigest(entries, includeUnreadable: false), unreadable);

        static WalkResult Simple(string digest, bool unreadable) => new(digest, digest, unreadable);

        // Cannot be covered completely: a unique digest makes this target always differ (fail-closed).
        static WalkResult Overflow()
        {
            var digest = Digest("tree", "overflow", Guid.NewGuid().ToString("n"));
            return Simple(digest, unreadable: false);
        }
    }

    private static string TreeDigest(List<WalkEntry> entries, bool includeUnreadable)
    {
        var digest = new Digester("tree-v1");
        foreach (var entry in entries)
        {
            if (includeUnreadable || !entry.IsUnreadableMarker)
            {
                digest.Add(entry.Path, entry.Token);
            }
        }

        return digest.Finish();
    }

    /// <summary>
    /// Canonical digest of the security-relevant part of <c>.claude.json</c>: the <see cref="SecurityKeys"/> at top level
    /// and, for every <c>projects</c> entry (except the run's own clone) that has any of the
    /// <see cref="ProjectSecurityKeys"/>, those keys. Keys are visited in ordinal order and values are hashed
    /// structurally, so whitespace and property order do not matter; array order does.
    /// </summary>
    private string DigestClaudeJsonSecurity(FileRead file)
    {
        switch (file.Kind)
        {
            case FileKind.Missing:
                // Like a file without any security key: Claude Code creating it on first use is not tampering.
                return new Digester(ClaudeJsonSecurityDomain).Add("ok").Finish();
            case FileKind.Oversize:
                return Digest(ClaudeJsonSecurityDomain, "oversize");
            case FileKind.Content:
                return ParseClaudeJsonSecurity(file.Content!);
            default:
                return Digest(ClaudeJsonSecurityDomain, file.Token);
        }
    }

    private string ParseClaudeJsonSecurity(byte[] content)
    {
        try
        {
            using var document = JsonDocument.Parse(content, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Digest(ClaudeJsonSecurityDomain, "invalid");
            }

            var digest = new Digester(ClaudeJsonSecurityDomain).Add("ok");
            foreach (var property in SelectProperties(root, SecurityKeys))
            {
                digest.Add("top", property.Name);
                AddCanonical(digest, property.Value);
            }

            var excluded = NormalizeProjectPath(_targets.ExcludedClaudeProjectPath);
            foreach (var projects in root.EnumerateObject().Where(static p => p.Name == "projects" && p.Value.ValueKind == JsonValueKind.Object))
            {
                foreach (var project in projects.Value.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal))
                {
                    if (project.Value.ValueKind != JsonValueKind.Object
                        || (excluded.Length > 0 && string.Equals(NormalizeProjectPath(project.Name), excluded, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    var selected = SelectProperties(project.Value, ProjectSecurityKeys);
                    if (selected.Count == 0)
                    {
                        continue;
                    }

                    digest.Add("project", project.Name);
                    foreach (var property in selected)
                    {
                        digest.Add("key", property.Name);
                        AddCanonical(digest, property.Value);
                    }
                }
            }

            return digest.Finish();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // JsonException: malformed JSON. InvalidOperationException: JsonProperty.Name / GetString() on a lone-surrogate
            // escape or invalid UTF-8 (the parser accepts those, the accessors throw). Whatever an agent plants must
            // become the "invalid" marker, never an exception out of Take/Compare.
            return Digest(ClaudeJsonSecurityDomain, "invalid");
        }
    }

    // Properties whose name is in `names`, ordinal by name (document order among duplicates: OrderBy is stable).
    private static List<JsonProperty> SelectProperties(JsonElement element, string[] names) =>
        element.EnumerateObject()
            .Where(property => Array.IndexOf(names, property.Name) >= 0)
            .OrderBy(static property => property.Name, StringComparer.Ordinal)
            .ToList();

    private static void AddCanonical(Digester digest, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var properties = element.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal).ToList();
                digest.Add("o", properties.Count.ToString(CultureInfo.InvariantCulture));
                foreach (var property in properties)
                {
                    digest.Add(property.Name);
                    AddCanonical(digest, property.Value);
                }

                break;
            case JsonValueKind.Array:
                digest.Add("a", element.GetArrayLength().ToString(CultureInfo.InvariantCulture));
                foreach (var item in element.EnumerateArray())
                {
                    AddCanonical(digest, item);
                }

                break;
            case JsonValueKind.String:
                digest.Add("s", element.GetString() ?? string.Empty);
                break;
            case JsonValueKind.Number:
                digest.Add("n", element.GetRawText());
                break;
            case JsonValueKind.True:
                digest.Add("t");
                break;
            case JsonValueKind.False:
                digest.Add("f");
                break;
            default:
                digest.Add("z");
                break;
        }
    }

    /// <summary>Separator-insensitive form of a project path (compared ordinal-ignore-case by the caller).</summary>
    private static string NormalizeProjectPath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim().Replace('\\', '/').TrimEnd('/');

    /// <summary>SHA-256 over length-prefixed UTF-8 parts, so no byte can migrate between neighbouring parts.</summary>
    private sealed class Digester
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly byte[] _length = new byte[sizeof(long)];

        public Digester(string domain) => Add(domain);

        public Digester Add(params string[] parts)
        {
            foreach (var part in parts)
            {
                var bytes = Encoding.UTF8.GetBytes(part);
                System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(_length, bytes.Length);
                _hash.AppendData(_length);
                _hash.AppendData(bytes);
            }

            return this;
        }

        public string Finish()
        {
            var result = Convert.ToHexStringLower(_hash.GetHashAndReset());
            _hash.Dispose();
            return result;
        }
    }
}
