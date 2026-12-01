using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>Stable error codes of <see cref="ScanResult.ErrorCode"/>.</summary>
internal static class CloneTreeScanErrors
{
    public const string PathEscape = "path_escape";
    public const string NestedRepository = "nested_repository";
    public const string ScanLimitExceeded = "scan_limit_exceeded";

    /// <summary>The tree could not be read to the end (I/O or access error, root missing): never treated as clean.</summary>
    public const string ScanFailed = "scan_failed";
}

/// <summary>Outcome of <see cref="CloneTreeScanner.Scan"/>: <c>ErrorCode</c> is null when the tree is clean.</summary>
internal sealed record ScanResult(string? ErrorCode, int EntriesScanned);

/// <summary>
/// Walks the isolated clone AFTER the agent process tree is gone and before any git command touches it
/// (TASK-003c spec §3.6 step 2, §8 #12). It never follows a link: a reparse point (junction, symlink, ...) is
/// reported and not entered. It rejects, anywhere except the clone's own top-level <c>.git</c> directory (whose
/// contents are never read or used — git runs on <c>trusted.git</c> only):
/// <list type="bullet">
/// <item>reparse points and, on Windows, files with more than one hard link (<c>path_escape</c>);</item>
/// <item>every spelling of <c>.git</c> (case-insensitive, trailing dots/spaces, the 8.3 name <c>git~1</c>,
/// NTFS stream suffix, ignorable Unicode characters), gitfiles and <c>.gitmodules</c> (<c>nested_repository</c>);</item>
/// <item>more than <c>maxEntries</c> entries or more than <c>maxTime</c> elapsed (<c>scan_limit_exceeded</c>).</item>
/// </list>
/// An unreadable tree fails closed with <c>scan_failed</c>.
/// </summary>
/// <remarks>
/// Hard-link detection needs <c>GetFileInformationByHandle</c> and is Windows-only: .NET has no portable link-count API,
/// and this feature runs on Windows (restricted Claude Code with a Job Object). On other platforms only the reparse-point
/// and name rules apply.
/// </remarks>
internal static class CloneTreeScanner
{
    private const string GitDirName = ".git";

    public static ScanResult Scan(string cloneRoot, int maxEntries, TimeSpan maxTime, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cloneRoot);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTime, TimeSpan.Zero);

        var entries = 0;
        time ??= TimeProvider.System;
        var start = time.GetTimestamp();
        try
        {
            var rootInfo = new DirectoryInfo(cloneRoot);
            if (!rootInfo.Exists)
            {
                return new ScanResult(CloneTreeScanErrors.ScanFailed, 0);
            }

            if (IsReparsePoint(rootInfo.Attributes, rootInfo.LinkTarget))
            {
                return new ScanResult(CloneTreeScanErrors.PathEscape, 0);
            }

            var pending = new Stack<(string Path, bool IsRoot)>();
            // Extended-length paths (Windows) are passed to the file system as they are: "foo." and "foo " stay themselves
            // instead of being trimmed to "foo", so a directory named that way is scanned and not mistaken for another one.
            pending.Push((WindowsFileLinks.ToExtendedPath(rootInfo.FullName), true));
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                // The default skips Hidden and System entries: a hostile tree must not hide anything behind attributes.
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
                ReturnSpecialDirectories = false,
                MatchType = MatchType.Simple,
            };

            while (pending.Count > 0)
            {
                var (directory, isRoot) = pending.Pop();
                var enumerable = new FileSystemEnumerable<ScanEntry>(
                    directory,
                    static (ref FileSystemEntry entry) => new ScanEntry(entry.FileName.ToString(), entry.IsDirectory, entry.Attributes, entry.ToFullPath()),
                    options);

                foreach (var entry in enumerable)
                {
                    if (++entries > maxEntries || time.GetElapsedTime(start) > maxTime)
                    {
                        return new ScanResult(CloneTreeScanErrors.ScanLimitExceeded, entries - 1);
                    }

                    if (IsReparsePoint(entry.Attributes, linkTarget: null))
                    {
                        // Junction, symlink, mount point...: reported, never entered.
                        return new ScanResult(CloneTreeScanErrors.PathEscape, entries);
                    }

                    var isClonesOwnGitDir = isRoot && entry.IsDirectory && string.Equals(entry.Name, GitDirName, StringComparison.Ordinal);
                    if (isClonesOwnGitDir)
                    {
                        // Counted as one entry; its contents (git objects may be hard-linked) are never used.
                        continue;
                    }

                    if (IsGitNameVariant(entry.Name) || IsGitModulesNameVariant(entry.Name))
                    {
                        return new ScanResult(CloneTreeScanErrors.NestedRepository, entries);
                    }

                    if (entry.IsDirectory)
                    {
                        pending.Push((entry.FullPath, false));
                    }
                    else if (HasMultipleHardLinks(entry.FullPath, out var failed))
                    {
                        return new ScanResult(CloneTreeScanErrors.PathEscape, entries);
                    }
                    else if (failed)
                    {
                        return new ScanResult(CloneTreeScanErrors.ScanFailed, entries);
                    }
                }
            }

            return new ScanResult(null, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            return new ScanResult(CloneTreeScanErrors.ScanFailed, entries);
        }
    }

    /// <summary>
    /// Scans the clone's own <c>.git</c> directory — which <see cref="Scan"/> never enters — for the same link rules: any reparse
    /// point (the directory itself included) or, on Windows, any file with more than one hard link is <c>path_escape</c>. The check
    /// sandbox mounts this directory, so nothing in it may lead outside the clone. Names are not judged (a git directory is full
    /// of them); an unreadable subtree or one past the limits fails closed (<c>scan_failed</c>/<c>scan_limit_exceeded</c>).
    /// The deadline is measured on the monotonic <paramref name="time"/> (default <see cref="TimeProvider.System"/>).
    /// </summary>
    public static ScanResult ScanGitDirectory(string gitDirectory, int maxEntries, TimeSpan maxTime, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTime, TimeSpan.Zero);

        var entries = 0;
        time ??= TimeProvider.System;
        var start = time.GetTimestamp();
        try
        {
            var rootInfo = new DirectoryInfo(gitDirectory);
            if (!rootInfo.Exists)
            {
                return new ScanResult(CloneTreeScanErrors.ScanFailed, 0);
            }

            if (IsReparsePoint(rootInfo.Attributes, rootInfo.LinkTarget))
            {
                return new ScanResult(CloneTreeScanErrors.PathEscape, 0);
            }

            var pending = new Stack<string>();
            pending.Push(WindowsFileLinks.ToExtendedPath(rootInfo.FullName));
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
                ReturnSpecialDirectories = false,
                MatchType = MatchType.Simple,
            };

            while (pending.Count > 0)
            {
                var enumerable = new FileSystemEnumerable<ScanEntry>(
                    pending.Pop(),
                    static (ref FileSystemEntry entry) => new ScanEntry(entry.FileName.ToString(), entry.IsDirectory, entry.Attributes, entry.ToFullPath()),
                    options);

                foreach (var entry in enumerable)
                {
                    if (++entries > maxEntries || time.GetElapsedTime(start) > maxTime)
                    {
                        return new ScanResult(CloneTreeScanErrors.ScanLimitExceeded, entries - 1);
                    }

                    if (IsReparsePoint(entry.Attributes, linkTarget: null))
                    {
                        return new ScanResult(CloneTreeScanErrors.PathEscape, entries);
                    }

                    if (entry.IsDirectory)
                    {
                        pending.Push(entry.FullPath);
                    }
                    else if (HasMultipleHardLinks(entry.FullPath, out var failed))
                    {
                        return new ScanResult(CloneTreeScanErrors.PathEscape, entries);
                    }
                    else if (failed)
                    {
                        return new ScanResult(CloneTreeScanErrors.ScanFailed, entries);
                    }
                }
            }

            return new ScanResult(null, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            return new ScanResult(CloneTreeScanErrors.ScanFailed, entries);
        }
    }

    private readonly record struct ScanEntry(string Name, bool IsDirectory, FileAttributes Attributes, string FullPath);

    private static bool IsReparsePoint(FileAttributes attributes, string? linkTarget) =>
        linkTarget is not null || attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>
    /// True when <paramref name="name"/> is <c>.git</c> under any spelling git or the file system treats as the same
    /// directory (git's own <c>is_ntfs_dotgit</c>/<c>is_hfs_dotgit</c> rules, applied on every platform).
    /// </summary>
    internal static bool IsGitNameVariant(string name)
    {
        var normalized = NormalizeName(name);
        return normalized is ".git" or "git~1";
    }

    internal static bool IsGitModulesNameVariant(string name)
    {
        var normalized = NormalizeName(name);
        return normalized is ".gitmodules" or "gitmod~1";
    }

    /// <summary>
    /// A file or directory name the way NTFS/HFS+ resolve it: ignorable Unicode dropped, everything from the first ':' cut
    /// (stream suffix), trailing dots and spaces trimmed, lower case. Shared with <see cref="SensitivePathClassifier"/>.
    /// </summary>
    internal static string NormalizeName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            // HFS+ ignorable code points and BOM (git is_hfs_dotgit): ".g\u200cit" names the git directory on macOS.
            if (c is >= '\u200c' and <= '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u206a' and <= '\u206f' or '\ufeff')
            {
                continue;
            }

            builder.Append(c);
        }

        var text = builder.ToString();

        // NTFS alternate data stream suffix (".git::$INDEX_ALLOCATION") names the directory itself.
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            text = text[..colon];
        }

        return text.TrimEnd('.', ' ').ToLowerInvariant();
    }

    private static bool HasMultipleHardLinks(string path, out bool failed)
    {
        failed = false;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var linkCount = WindowsFileLinks.TryGetLinkCount(path);
        if (linkCount is null)
        {
            failed = true;
            return false;
        }

        return linkCount > 1;
    }

    /// <summary>Hard-link count via <c>GetFileInformationByHandle</c> on a handle opened with <c>FILE_FLAG_OPEN_REPARSE_POINT</c> and no data access.</summary>
    private static class WindowsFileLinks
    {
        private const uint FileFlagBackupSemantics = 0x02000000;
        private const uint FileFlagOpenReparsePoint = 0x00200000;
        private const uint FileShareAll = 0x7; // READ | WRITE | DELETE
        private const uint OpenExisting = 3;

        public static uint? TryGetLinkCount(string path)
        {
            using var handle = CreateFile(ToExtendedPath(path), 0, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return null;
            }

            return GetFileInformationByHandle(handle, out var info) ? info.NumberOfLinks : null;
        }

        public static string ToExtendedPath(string fullPath)
        {
            if (!OperatingSystem.IsWindows())
            {
                return fullPath;
            }

            if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                return fullPath;
            }

            return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + fullPath[2..]
                : @"\\?\" + fullPath;
        }

        /// <summary>BY_HANDLE_FILE_INFORMATION; each FILETIME is two DWORDs (4-byte aligned), so no 8-byte field may appear before <c>NumberOfLinks</c>.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);
    }
}
