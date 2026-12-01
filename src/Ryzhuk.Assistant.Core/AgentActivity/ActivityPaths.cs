namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>Reduces absolute paths seen in transcripts to repository-relative ones, so no machine path is ever stored or shown.</summary>
public static class ActivityPaths
{
    /// <summary>Marker used instead of a path that does not live under the session's working directory.</summary>
    public const string OutsideRepo = "(fuori dal repo)";

    private const string RootMarker = "/";

    /// <summary>
    /// Null when <paramref name="absolutePath"/> is null or not rooted. Otherwise the path relative to <paramref name="cwd"/> with '/' separators
    /// (a leading ".claude/worktrees/&lt;name&gt;/" is dropped), or <see cref="OutsideRepo"/> when it is not under <paramref name="cwd"/>.
    /// Pure string handling so a Windows transcript parses the same on Linux; comparison is case-insensitive on Windows and for drive-letter paths.
    /// </summary>
    public static string? ToRepoRelative(string? absolutePath, string? cwd)
    {
        if (!TrySplit(absolutePath, out var path, out var pathHasDrive))
        {
            return null;
        }

        if (!TrySplit(cwd, out var root, out var rootHasDrive))
        {
            return OutsideRepo;
        }

        // A bare root ("/" or "C:\") as cwd would make every path look like it belongs to the repository.
        if (root.Count == 1)
        {
            return OutsideRepo;
        }

        var comparison = OperatingSystem.IsWindows() || pathHasDrive || rootHasDrive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (path.Count < root.Count)
        {
            return OutsideRepo;
        }

        for (var i = 0; i < root.Count; i++)
        {
            if (!string.Equals(path[i], root[i], comparison))
            {
                return OutsideRepo;
            }
        }

        var relative = path.Skip(root.Count).ToList();
        if (relative.Count == 0)
        {
            return ".";
        }

        if (relative.Count >= 4
            && string.Equals(relative[0], ".claude", comparison)
            && string.Equals(relative[1], "worktrees", comparison))
        {
            relative.RemoveRange(0, 3);
        }

        return string.Join('/', relative);
    }

    /// <summary>Splits a rooted path into normalized segments (root first; "." and ".." resolved, never above the root).</summary>
    private static bool TrySplit(string? value, out List<string> segments, out bool hasDriveLetter)
    {
        segments = [];
        hasDriveLetter = false;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        hasDriveLetter = value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/';
        if (!hasDriveLetter && value[0] is not ('\\' or '/'))
        {
            return false;
        }

        var parts = value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var start = 0;
        if (hasDriveLetter)
        {
            segments.Add(parts[0]);
            start = 1;
        }
        else
        {
            segments.Add(RootMarker);
        }

        for (var i = start; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (segments.Count > 1)
                {
                    segments.RemoveAt(segments.Count - 1);
                }

                continue;
            }

            segments.Add(part);
        }

        return true;
    }
}
