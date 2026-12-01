using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Safety;

namespace Ryzhuk.Assistant.Core.CodingAgents;

/// <summary>Inputs and bounds of <see cref="RepositorySelfInspectionService"/>; injectable so tests never depend on the real environment.</summary>
public sealed record RepositorySelfInspectionOptions
{
    public const string SourceRootEnvVar = "RYZHUK_ASSISTANT_SOURCE_ROOT";

    /// <summary>Explicit source root (value of <see cref="SourceRootEnvVar"/>); null/blank = auto-discover from <see cref="StartDirectory"/>.</summary>
    public string? ConfiguredSourceRoot { get; init; }

    /// <summary>Where the walk-up discovery starts (the running binaries' directory).</summary>
    public string StartDirectory { get; init; } = AppContext.BaseDirectory;

    public int MaxDiscoveryLevels { get; init; } = 8;
    public int MaxEntries { get; init; } = 20_000;
    public long MaxFileBytes { get; init; } = 1024 * 1024;
    public int MaxProjects { get; init; } = 200;
    public int MaxEvidence { get; init; } = 100;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    public static RepositorySelfInspectionOptions FromEnvironment() =>
        new() { ConfiguredSourceRoot = Environment.GetEnvironmentVariable(SourceRootEnvVar) };
}

/// <summary>
/// Deterministic, read-only inspection of the Assistant's own source tree (NEXT.md TASK-003 step 8).
/// It never starts a process (git is read by parsing <c>.git</c> files), never calls a CLI or model,
/// never follows symlinks/junctions, never reads secret-named files or files matching a
/// <see cref="SecretRedactor"/> pattern, and reports only repository-relative paths. Bounded by entry
/// count, per-file size and an internal time budget; on timeout nothing partial is returned.
/// Caller cancellation surfaces as <see cref="OperationCanceledException"/>.
/// </summary>
public sealed partial class RepositorySelfInspectionService
{
    private static readonly string[] InstructionFileNames =
    [
        "AGENTS.md", "CLAUDE.md", "README.md", "NEXT.md", "CONTRIBUTING.md", "CHANGELOG-DECISIONS.md",
        "docs/AI-HANDOFF.md", "docs/DEVELOPMENT-PROTOCOL.md",
    ];

    private static readonly HashSet<string> SensitiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".token", ".crt", ".cer", ".jks", ".keystore",
    };

    private const int MaxHeadingChars = 200;
    private const int MaxSolutions = 20;
    internal const int MaxPackedRefsChars = 8 * 1024 * 1024;

    private readonly SecretRedactor _redactor;
    private readonly RepositorySelfInspectionOptions _options;
    private readonly TimeProvider _time;

    /// <summary>Test seam: invoked with the repository-relative path just before <see cref="ReadSafe"/> opens a file.</summary>
    internal Action<string>? FileReadObserver { get; init; }

    public RepositorySelfInspectionService(SecretRedactor redactor, RepositorySelfInspectionOptions? options = null, TimeProvider? timeProvider = null)
    {
        _redactor = redactor;
        _options = options ?? RepositorySelfInspectionOptions.FromEnvironment();
        _time = timeProvider ?? TimeProvider.System;
    }

    public async Task<RepositorySelfInspectionReport> InspectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The budget timer runs on the injected TimeProvider (the system timer in production), so a test fires it on cue.
        using var budgetTimer = _options.Timeout > TimeSpan.Zero ? new CancellationTokenSource(_options.Timeout, _time) : new CancellationTokenSource();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budgetTimer.Token);
        if (_options.Timeout <= TimeSpan.Zero)
        {
            // A zero timer fires on a timer thread, so a fast run could finish first: an already-expired budget cancels synchronously.
            budget.Cancel();
        }

        try
        {
            return await Task.Run(() => Inspect(budget.Token), budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return RepositorySelfInspectionReport.Unavailable(SelfInspectionStatus.Timeout, _time.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never expose raw exception text: it can contain absolute paths and user names.
            return RepositorySelfInspectionReport.Unavailable(SelfInspectionStatus.Error, _time.GetUtcNow());
        }
    }

    private RepositorySelfInspectionReport Inspect(CancellationToken ct)
    {
        var (status, root) = RepositoryRootLocator.Resolve(_options);
        if (status != SelfInspectionStatus.Ok || root is null)
        {
            return RepositorySelfInspectionReport.Unavailable(status, _time.GetUtcNow());
        }

        var scan = Scan(root, ct);
        var notes = new List<string>();
        var evidence = new List<SelfInspectionEvidence>();
        if (scan.Truncated)
        {
            notes.Add("enumeration_truncated");
        }

        var byPath = scan.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);

        var (instructionFiles, activeTask) = ReadInstructionFiles(root, byPath, evidence, ct);
        var solutions = scan.Files
            .Where(f => !f.Path.Contains('/') && (f.Path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)))
            .Select(f => f.Path)
            .Take(MaxSolutions)
            .ToList();
        // Directory.Build.props is shared by many projects: read (and secret-scanned) once per run.
        var propsCache = new Dictionary<string, SafeRead>(StringComparer.OrdinalIgnoreCase);
        var projects = ReadProjects(root, scan.Files, byPath, evidence, notes, propsCache, ct);
        var git = ReadGit(root, ct);

        return new RepositorySelfInspectionReport(
            SelfInspectionStatus.Ok,
            _time.GetUtcNow(),
            RootName: Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            RootPath: ".",
            Git: git,
            Solutions: solutions,
            Projects: projects,
            InstructionFiles: instructionFiles,
            ActiveTask: activeTask,
            HasAndroid: scan.TopLevelDirectories.Contains("android"),
            Evidence: evidence,
            Notes: notes);
    }

    /// <summary>Forwarder kept so existing callers and tests are unchanged; see <see cref="LocalPathGuard.TryGetLocalFullPath(string?)"/>.</summary>
    public static string? TryGetLocalFullPath(string value) => LocalPathGuard.TryGetLocalFullPath(value);

    // ---- bounded, link-free enumeration -----------------------------------------------------

    private sealed record ScannedFile(string Path, long Length);

    private sealed record ScanResult(List<ScannedFile> Files, HashSet<string> TopLevelDirectories, bool Truncated);

    private ScanResult Scan(string root, CancellationToken ct)
    {
        var files = new List<ScannedFile>();
        var topLevel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(root);
        var entries = 0;
        var truncated = false;

        while (stack.Count > 0 && !truncated)
        {
            ct.ThrowIfCancellationRequested();
            var directory = stack.Pop();

            // Never materialize more than the remaining entry budget: a directory with millions of entries
            // must not be loaded just to be rejected. Only the bounded slice is sorted (the slice itself is in
            // filesystem order, so which entries survive a truncation is not guaranteed to be stable).
            var children = new List<FileSystemInfo>();
            var directoryTruncated = false;
            try
            {
                var budget = _options.MaxEntries - entries;
                foreach (var info in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    if (children.Count >= budget)
                    {
                        directoryTruncated = true;
                        break;
                    }

                    children.Add(info);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            truncated = directoryTruncated;
            entries += children.Count;
            children.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

            var subDirectories = new List<string>();
            foreach (var child in children)
            {
                ct.ThrowIfCancellationRequested();
                var relative = RelativeUnderRoot(root, child.FullName);
                if (relative is null || IsLinkOrUnreadable(child))
                {
                    continue; // path escape or symlink/junction: never followed, never reported
                }

                if (child is DirectoryInfo)
                {
                    if (RepositoryMapContextProvider.ExcludedDirNames.Contains(child.Name))
                    {
                        continue;
                    }

                    if (!relative.Contains('/'))
                    {
                        topLevel.Add(relative);
                    }

                    subDirectories.Add(child.FullName);
                }
                else if (!IsSensitiveFileName(child.Name) && child is FileInfo file)
                {
                    files.Add(new ScannedFile(relative, SafeLength(file)));
                }
            }

            // Pushed in reverse so directories pop in ascending ordinal order.
            for (var i = subDirectories.Count - 1; i >= 0; i--)
            {
                stack.Push(subDirectories[i]);
            }
        }

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new ScanResult(files, topLevel, truncated);
    }

    private static long SafeLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    private static bool IsLinkOrUnreadable(FileSystemInfo info)
    {
        try
        {
            return (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsReparsePoint(string path) => LocalPathGuard.IsReparsePoint(path);

    private static bool HasLinkedAncestor(string baseDirectory, string fullPath) => LocalPathGuard.HasLinkedAncestor(baseDirectory, fullPath);

    private static bool IsSensitiveFileName(string name) =>
        RepositoryMapContextProvider.IsSecretFileName(name) || SensitiveExtensions.Contains(Path.GetExtension(name));

    /// <summary>Repository-relative path with forward slashes, or null when <paramref name="fullPath"/> is not strictly under <paramref name="root"/>.</summary>
    private static string? RelativeUnderRoot(string root, string fullPath) => LocalPathGuard.RelativeUnderRoot(root, fullPath);

    // ---- bounded reads ----------------------------------------------------------------------

    private enum ReadOutcome { Ok, TooLarge, Secret, Unreadable }

    private sealed record SafeRead(ReadOutcome Outcome, byte[]? Bytes, string? Text);

    /// <summary>
    /// Buffer for reading a file of the measured <paramref name="length"/>: <c>min(length, max) + 1</c>, so a small file does not
    /// allocate the full cap and the one spare byte detects a file that is larger than the cap (or grew since it was measured).
    /// </summary>
    internal static int ComputeReadBufferSize(long length, int max) => (int)Math.Clamp(length, 0, max) + 1;

    /// <summary>Reads at most <see cref="RepositorySelfInspectionOptions.MaxFileBytes"/>; content matching a secret pattern is withheld entirely.</summary>
    private SafeRead ReadSafe(string root, ScannedFile file)
    {
        try
        {
            if (file.Length > _options.MaxFileBytes)
            {
                return new SafeRead(ReadOutcome.TooLarge, null, null);
            }

            var full = Path.GetFullPath(Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (RelativeUnderRoot(root, full) is null || HasLinkedAncestor(root, full) || IsReparsePoint(full))
            {
                return new SafeRead(ReadOutcome.Unreadable, null, null);
            }

            FileReadObserver?.Invoke(file.Path);
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            var buffer = new byte[ComputeReadBufferSize(file.Length, (int)Math.Min(_options.MaxFileBytes, int.MaxValue - 1))];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            if (total == buffer.Length)
            {
                // The spare byte was filled: the file is larger than the cap, or it grew after the scan measured it.
                return new SafeRead(buffer.Length > _options.MaxFileBytes ? ReadOutcome.TooLarge : ReadOutcome.Unreadable, null, null);
            }

            var bytes = buffer.AsSpan(0, total).ToArray();
            var text = new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF');
            return RepositoryMapContextProvider.ContainsSecret(_redactor, text)
                ? new SafeRead(ReadOutcome.Secret, null, null)
                : new SafeRead(ReadOutcome.Ok, bytes, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new SafeRead(ReadOutcome.Unreadable, null, null);
        }
    }

    // ---- instruction files ------------------------------------------------------------------

    private (List<SelfInspectionInstructionFile> Files, string? ActiveTask) ReadInstructionFiles(
        string root, Dictionary<string, ScannedFile> byPath, List<SelfInspectionEvidence> evidence, CancellationToken ct)
    {
        var result = new List<SelfInspectionInstructionFile>();
        string? activeTask = null;
        foreach (var name in InstructionFileNames)
        {
            ct.ThrowIfCancellationRequested();
            if (!byPath.TryGetValue(name, out var file))
            {
                continue;
            }

            var read = ReadSafe(root, file);
            if (read.Outcome != ReadOutcome.Ok)
            {
                var note = read.Outcome switch
                {
                    ReadOutcome.TooLarge => "too_large",
                    ReadOutcome.Secret => "secret_pattern",
                    _ => "unreadable",
                };
                result.Add(new SelfInspectionInstructionFile(file.Path, file.Length, null, null, note));
                continue;
            }

            var sha = Convert.ToHexString(SHA256.HashData(read.Bytes!)).ToLowerInvariant();
            result.Add(new SelfInspectionInstructionFile(file.Path, file.Length, CountLines(read.Text!), sha, null));

            if (string.Equals(name, "NEXT.md", StringComparison.OrdinalIgnoreCase) && FindFirstHeading(read.Text!) is { } heading && evidence.Count < _options.MaxEvidence)
            {
                activeTask = heading.Text;
                evidence.Add(new SelfInspectionEvidence(file.Path, heading.Line, heading.Line, "active task heading (first level-1 heading)"));
            }
        }

        return (result, activeTask);
    }

    private static int CountLines(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var lines = 0;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                lines++;
            }
        }

        return text[^1] == '\n' ? lines : lines + 1;
    }

    private static (string Text, int Line)? FindFirstHeading(string text)
    {
        var lineNumber = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("# ", StringComparison.Ordinal))
            {
                continue;
            }

            return (UntrustedText.Bound(UntrustedText.StripInvisible(line).Trim(), MaxHeadingChars), lineNumber);
        }

        return null;
    }

    // ---- projects ---------------------------------------------------------------------------

    [GeneratedRegex(@"<TargetFrameworks?>\s*(?<v>[A-Za-z0-9.;_\-]{1,100})\s*</TargetFrameworks?>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TargetFrameworkRegex();

    private List<SelfInspectionProject> ReadProjects(
        string root, List<ScannedFile> files, Dictionary<string, ScannedFile> byPath, List<SelfInspectionEvidence> evidence, List<string> notes,
        Dictionary<string, SafeRead> propsCache, CancellationToken ct)
    {
        var projectFiles = files.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
        if (projectFiles.Count > _options.MaxProjects)
        {
            notes.Add("projects_truncated");
            projectFiles = projectFiles.Take(_options.MaxProjects).ToList();
        }

        var projectDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projectFiles)
        {
            projectDirectories.Add(ParentOf(project.Path));
        }

        var csCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (!file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (var directory = ParentOf(file.Path); ; directory = ParentOf(directory))
            {
                if (projectDirectories.Contains(directory))
                {
                    csCounts[directory] = csCounts.GetValueOrDefault(directory) + 1;
                    break;
                }

                if (directory.Length == 0)
                {
                    break;
                }
            }
        }

        var seenEvidence = new HashSet<(string, int)>();
        var result = new List<SelfInspectionProject>(projectFiles.Count);
        foreach (var project in projectFiles)
        {
            ct.ThrowIfCancellationRequested();
            var tfm = FindTargetFramework(root, project, byPath, propsCache, out var source, out var line);
            if (tfm is not null && source is not null && seenEvidence.Add((source, line)) && evidence.Count < _options.MaxEvidence)
            {
                evidence.Add(new SelfInspectionEvidence(source, line, line, $"TargetFramework {tfm} (first project using it: {project.Path})"));
            }

            var directory = ParentOf(project.Path);
            result.Add(new SelfInspectionProject(project.Path, KindOf(project.Path), tfm, csCounts.GetValueOrDefault(directory)));
        }

        return result;
    }

    private string? FindTargetFramework(
        string root, ScannedFile project, Dictionary<string, ScannedFile> byPath, Dictionary<string, SafeRead> propsCache, out string? sourcePath, out int line)
    {
        // The project file first, then the nearest Directory.Build.props up to the root.
        var candidates = new List<ScannedFile> { project };
        for (var directory = ParentOf(project.Path); ; directory = ParentOf(directory))
        {
            var props = directory.Length == 0 ? "Directory.Build.props" : directory + "/Directory.Build.props";
            if (byPath.TryGetValue(props, out var propsFile))
            {
                candidates.Add(propsFile);
            }

            if (directory.Length == 0)
            {
                break;
            }
        }

        foreach (var candidate in candidates)
        {
            SafeRead read;
            if (ReferenceEquals(candidate, project))
            {
                read = ReadSafe(root, candidate);
            }
            else if (!propsCache.TryGetValue(candidate.Path, out read!))
            {
                read = ReadSafe(root, candidate);
                propsCache[candidate.Path] = read;
            }

            if (read.Outcome != ReadOutcome.Ok)
            {
                continue;
            }

            var lineNumber = 0;
            foreach (var raw in read.Text!.Split('\n'))
            {
                lineNumber++;
                try
                {
                    var match = TargetFrameworkRegex().Match(raw);
                    if (match.Success)
                    {
                        sourcePath = candidate.Path;
                        line = lineNumber;
                        return match.Groups["v"].Value;
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    break;
                }
            }
        }

        sourcePath = null;
        line = 0;
        return null;
    }

    private static string ParentOf(string relativePath)
    {
        var index = relativePath.LastIndexOf('/');
        return index < 0 ? "" : relativePath[..index];
    }

    private static string KindOf(string relativePath)
    {
        var first = relativePath.Split('/')[0];
        if (first.Equals("src", StringComparison.OrdinalIgnoreCase))
        {
            return "src";
        }

        return first.Equals("tests", StringComparison.OrdinalIgnoreCase) || first.Equals("test", StringComparison.OrdinalIgnoreCase) ? "tests" : "other";
    }

    // ---- git (parsed from files, no process) ------------------------------------------------

    private static readonly SelfInspectionGit UnknownGit = new("unknown", null, null, false);

    [GeneratedRegex(@"^refs/[A-Za-z0-9._\-/]{1,200}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RefNameRegex();

    [GeneratedRegex(@"^(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ObjectIdRegex();

    private static SelfInspectionGit ReadGit(string root, CancellationToken ct)
    {
        try
        {
            if (!TryLocateGitDirectory(root, out var gitDirectory))
            {
                return UnknownGit;
            }

            var headText = ReadSmallText(Path.Combine(gitDirectory, "HEAD"), 4096)?.Split('\n')[0].Trim();
            if (string.IsNullOrEmpty(headText))
            {
                return UnknownGit;
            }

            if (ObjectIdRegex().IsMatch(headText))
            {
                return new SelfInspectionGit("ok", null, headText, true);
            }

            const string refPrefix = "ref:";
            if (!headText.StartsWith(refPrefix, StringComparison.Ordinal))
            {
                return UnknownGit;
            }

            var refName = headText[refPrefix.Length..].Trim();
            if (!IsSafeRefName(refName))
            {
                return UnknownGit;
            }

            const string headsPrefix = "refs/heads/";
            var branch = refName.StartsWith(headsPrefix, StringComparison.Ordinal) ? refName[headsPrefix.Length..] : refName;
            var commit = ResolveRef(gitDirectory, refName, ct);
            return commit is null
                ? new SelfInspectionGit("partial", branch, null, false)
                : new SelfInspectionGit("ok", branch, commit, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or RegexMatchTimeoutException)
        {
            return UnknownGit;
        }
    }

    /// <summary><c>.git</c> may be a directory or, in a linked worktree, a file <c>gitdir: &lt;path&gt;</c>. Links and UNC/device paths (any separator mix) are refused.</summary>
    private static bool TryLocateGitDirectory(string root, out string gitDirectory)
    {
        gitDirectory = "";
        var dotGit = Path.Combine(root, ".git");
        if (IsReparsePoint(dotGit))
        {
            return false;
        }

        if (Directory.Exists(dotGit))
        {
            gitDirectory = dotGit;
            return true;
        }

        if (!File.Exists(dotGit))
        {
            return false;
        }

        const string prefix = "gitdir:";
        var line = ReadSmallText(dotGit, 4096)?.Split('\n')[0].Trim();
        if (line is null || !line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var target = line[prefix.Length..].Trim();
        if (target.Length == 0)
        {
            return false;
        }

        // Normalized and validated as a local path BEFORE Directory.Exists: probing UNC/device paths starts outbound SMB.
        var full = TryGetLocalFullPath(Path.IsPathRooted(target) ? target : Path.Combine(root, target));
        if (full is null || IsReparsePoint(full) || !Directory.Exists(full))
        {
            return false;
        }

        gitDirectory = full;
        return true;
    }

    private static bool IsSafeRefName(string refName)
    {
        if (!RefNameRegex().IsMatch(refName) || refName.Contains("//", StringComparison.Ordinal) || refName.EndsWith('/') || refName.EndsWith(".lock", StringComparison.Ordinal))
        {
            return false;
        }

        return refName.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != ".." && !segment.StartsWith('.'));
    }

    /// <summary>Loose ref in the worktree git dir, then in the common dir (linked worktrees), then <c>packed-refs</c> in both.</summary>
    private static string? ResolveRef(string gitDirectory, string refName, CancellationToken ct)
    {
        var directories = new List<string> { gitDirectory };
        var commonDirText = ReadSmallText(Path.Combine(gitDirectory, "commondir"), 1024)?.Split('\n')[0].Trim();
        if (!string.IsNullOrEmpty(commonDirText))
        {
            var common = TryGetLocalFullPath(Path.IsPathRooted(commonDirText) ? commonDirText : Path.Combine(gitDirectory, commonDirText));
            if (common is not null && !IsReparsePoint(common) && Directory.Exists(common) && !directories.Contains(common, StringComparer.OrdinalIgnoreCase))
            {
                directories.Add(common);
            }
        }

        var relativeRefPath = refName.Replace('/', Path.DirectorySeparatorChar);
        foreach (var directory in directories)
        {
            var loosePath = Path.Combine(directory, relativeRefPath);
            if (!HasLinkedAncestor(directory, loosePath) && !IsReparsePoint(loosePath) && ReadSmallText(loosePath, 256)?.Trim() is { } loose && ObjectIdRegex().IsMatch(loose))
            {
                return loose;
            }
        }

        foreach (var directory in directories)
        {
            ct.ThrowIfCancellationRequested();
            var packed = FindInPackedRefs(Path.Combine(directory, "packed-refs"), refName);
            if (packed is not null)
            {
                return packed;
            }
        }

        return null;
    }

    private static string? FindInPackedRefs(string path, string refName)
    {
        // The reparse check comes first: it reports true for a missing path (no probing) and never follows a link.
        if (IsReparsePoint(path) || !File.Exists(path))
        {
            return null;
        }

        // Bounded by characters, not by a length read beforehand: the file may grow after any size check,
        // and a single huge line must never be buffered whole (ReadLine would).
        var text = ReadBounded(path, MaxPackedRefsChars);
        if (text is null)
        {
            return null;
        }

        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (line.Length == 0 || line[0] is '#' or '^')
            {
                continue;
            }

            var space = line.IndexOf(' ');
            if (space > 0 && line[(space + 1)..].Trim().SequenceEqual(refName) && ObjectIdRegex().IsMatch(line[..space]))
            {
                return line[..space].ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a UTF-8 file and returns its text, or null when it has more than <paramref name="capChars"/> characters.
    /// The buffer starts at <c>min(file length, cap) + 1</c> chars (a UTF-8 byte never yields more than one char, so that
    /// normally suffices) and, if the file grew after being measured, doubles up to a hard ceiling of <c>capChars + 1</c>;
    /// reaching that ceiling means over the cap. Memory use is therefore bounded whatever the file does after it is opened.
    /// The caller has already rejected links; I/O errors propagate to the caller's handler.
    /// </summary>
    internal static string? ReadBounded(string path, int capChars)
    {
        var ceiling = capChars + 1;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var buffer = new char[(int)Math.Min(stream.Length, capChars) + 1];
        var total = 0;
        while (true)
        {
            total += reader.ReadBlock(buffer, total, buffer.Length - total);
            if (total < buffer.Length)
            {
                return new string(buffer, 0, total); // end of file reached
            }

            if (buffer.Length >= ceiling)
            {
                return null;
            }

            Array.Resize(ref buffer, (int)Math.Min((long)buffer.Length * 2, ceiling));
        }
    }

    private static string? ReadSmallText(string path, int maxBytes)
    {
        try
        {
            if (IsReparsePoint(path) || !File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[maxBytes];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            return Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
