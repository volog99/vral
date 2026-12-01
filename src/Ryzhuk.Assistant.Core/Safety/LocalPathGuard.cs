namespace Ryzhuk.Assistant.Core.Safety;

/// <summary>
/// Shared, fail-closed path checks for paths taken from untrusted text and for filesystem walks that must never
/// follow links. Pure decisions are public because other assemblies use them (<c>InternalsVisibleTo</c> exists only for <c>Ryzhuk.Assistant.Tests</c>).
/// </summary>
public static class LocalPathGuard
{
    /// <summary>
    /// The one gate for every path taken from untrusted text (env root, <c>gitdir:</c>, <c>commondir</c>):
    /// normalizes with <see cref="Path.GetFullPath(string)"/> (pure string work, no I/O) and only then accepts a
    /// plain local absolute path. Windows: root must be exactly <c>X:\</c> (rejects <c>\\server\share</c>, the mixed-separator
    /// forms <c>/\server</c> and <c>\/server</c> that normalize to UNC, and <c>\\?\</c>/<c>\\.\</c> device paths).
    /// Other OSes: must start with a single <c>/</c>. Returns null when rejected; callers must not touch the path before this.
    /// Note: rooted-but-relative input (for example <c>\foo</c> or <c>C:foo</c>) and plain relative input are resolved
    /// against the process current directory and accepted. Callers taking user or environment input must check
    /// <see cref="Path.IsPathFullyQualified(string)"/> and reject <c>..</c> segments themselves.
    /// </summary>
    public static string? TryGetLocalFullPath(string? candidate)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(candidate) || candidate.Contains('\0'))
            {
                return null;
            }

            var full = Path.GetFullPath(candidate);
            if (OperatingSystem.IsWindows())
            {
                var root = Path.GetPathRoot(full);
                return root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && root[2] == '\\'
                    && !full.StartsWith(@"\\", StringComparison.Ordinal)
                    ? full
                    : null;
            }

            return full.StartsWith('/') && !full.StartsWith("//", StringComparison.Ordinal) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="path"/> is a reparse point (symlink/junction) or cannot be inspected (fail closed).</summary>
    public static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true; // fail closed
        }
    }

    /// <summary>
    /// Defence in depth against a directory swapped for a link after the scan: true when any directory strictly between
    /// <paramref name="baseDirectory"/> and <paramref name="fullPath"/> is a reparse point (or cannot be inspected),
    /// or when the path is not under the base at all. The base itself and the file are checked by the callers.
    /// </summary>
    public static bool HasLinkedAncestor(string baseDirectory, string fullPath)
    {
        if (RelativeUnderRoot(baseDirectory, fullPath) is not { } relative)
        {
            return true;
        }

        var segments = relative.Split('/');
        var current = baseDirectory;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            current = Path.Combine(current, segments[i]);
            if (IsReparsePoint(current))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Path relative to <paramref name="root"/> with forward slashes, or null when <paramref name="fullPath"/> is not strictly under it.</summary>
    public static string? RelativeUnderRoot(string root, string fullPath)
    {
        string relative;
        try
        {
            relative = Path.GetRelativePath(root, fullPath);
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (relative is "." or ".." || Path.IsPathRooted(relative)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith("../", StringComparison.Ordinal))
        {
            return null;
        }

        return relative.Replace('\\', '/');
    }
}
