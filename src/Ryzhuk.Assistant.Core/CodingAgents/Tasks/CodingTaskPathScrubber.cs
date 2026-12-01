using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// TASK-029: removes the paths of this host from text that leaves it in the dataset. The assistant data directory and the coding
/// work directory become <c>&lt;data&gt;</c>, the user profile becomes <c>&lt;home&gt;</c>. A root is matched
/// case-insensitively, segment by segment, with either separator (<c>/</c> or one to eight backslashes, so also the JSON-escaped
/// and double-escaped forms) at EVERY boundary, so mixed styles match too. A drive root also matches its Git-Bash
/// (<c>/c/Users/...</c>) and WSL (<c>/mnt/c/Users/...</c>) forms, and on Windows the 8.3 short-name form of each root
/// (<c>C:\Users\ALICE~1</c>). The most specific root (most segments) is replaced first, and a root only matches as a whole path
/// prefix (<c>C:\Users\me</c> does not match inside <c>C:\Users\me2</c>, nor behind a word character). Deterministic and
/// bounded: a regex timeout throws, and the caller then omits the field (fail closed).
/// </summary>
internal sealed class CodingTaskPathScrubber
{
    public const string DataPlaceholder = "<data>";
    public const string HomePlaceholder = "<home>";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(5);

    // One forward slash, or 1-8 backslashes: a plain, JSON-escaped or double-escaped boundary.
    private const string Separator = @"(?:\\{1,8}|/)";

    private readonly List<(Regex Regex, string Placeholder)> _rules = [];

    /// <param name="dataRoots">Directories shown as <c>&lt;data&gt;</c>.</param>
    /// <param name="homeRoot">The user profile directory shown as <c>&lt;home&gt;</c>; null or empty = none.</param>
    /// <param name="shortNameOf">
    /// The 8.3 short form of a path, or null when there is none; null (default) = the Windows lookup on Windows, none elsewhere.
    /// </param>
    public CodingTaskPathScrubber(IEnumerable<string> dataRoots, string? homeRoot, Func<string, string?>? shortNameOf = null)
    {
        shortNameOf ??= WindowsShortPath.TryGet;
        var candidates = new List<(string Root, string Placeholder)>();
        foreach (var root in dataRoots)
        {
            AddWithShortName(candidates, root, DataPlaceholder, shortNameOf);
        }

        if (!string.IsNullOrWhiteSpace(homeRoot))
        {
            AddWithShortName(candidates, homeRoot, HomePlaceholder, shortNameOf);
        }

        var parsed = new List<(string Pattern, int Segments, int Length, string Placeholder)>();
        foreach (var (root, placeholder) in candidates)
        {
            if (TryBuildPattern(root, out var pattern, out var segments))
            {
                parsed.Add((pattern, segments, root.Length, placeholder));
            }
        }

        // Most specific first: the data directory usually sits below the profile and must not be reduced to "<home>\...".
        foreach (var rule in parsed
            .DistinctBy(r => (r.Pattern, r.Placeholder))
            .OrderByDescending(r => r.Segments)
            .ThenByDescending(r => r.Length))
        {
            _rules.Add((new Regex(rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout), rule.Placeholder));
        }
    }

    /// <exception cref="RegexMatchTimeoutException">A rule did not finish in time.</exception>
    public string Scrub(string text)
    {
        var result = text;
        foreach (var (regex, placeholder) in _rules)
        {
            result = regex.Replace(result, placeholder);
        }

        return result;
    }

    private static void AddWithShortName(
        List<(string Root, string Placeholder)> candidates, string root, string placeholder, Func<string, string?> shortNameOf)
    {
        candidates.Add((root, placeholder));
        string? shortName = null;
        try
        {
            shortName = shortNameOf(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // No short name is only a missing extra spelling, never a reason to fail.
        }

        if (!string.IsNullOrWhiteSpace(shortName))
        {
            candidates.Add((shortName, placeholder));
        }
    }

    /// <summary>
    /// The pattern of one root: an optional drive prefix (<c>C:</c>, <c>/c</c>, <c>/mnt/c</c>) or UNC/POSIX start, then every
    /// segment behind <see cref="Separator"/>, then "not followed by a word character or ~". False for relative paths and for roots
    /// without a segment (a bare drive or <c>/</c> would scrub every path).
    /// </summary>
    private static bool TryBuildPattern(string root, out string pattern, out int segmentCount)
    {
        pattern = "";
        segmentCount = 0;
        var normalized = root.Trim().Replace('\\', '/');
        string lead;
        string rest;
        var unc = false;
        if (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':')
        {
            var drive = char.ToUpperInvariant(normalized[0]);
            lead = $"(?:{drive}:|/{drive}|/mnt/{drive})";
            rest = normalized[2..];
        }
        else if (normalized.StartsWith("//", StringComparison.Ordinal))
        {
            // UNC: \\server\share\... ; the leading separators and the server name open the root.
            unc = true;
            lead = "";
            rest = normalized.TrimStart('/');
        }
        else if (normalized.StartsWith('/'))
        {
            lead = "";
            rest = normalized;
        }
        else
        {
            return false;
        }

        var segments = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        if (unc)
        {
            lead = @"(?:\\{2,16}|//)" + Regex.Escape(segments[0]);
        }

        var builder = new StringBuilder(@"(?<!\w)").Append(lead);
        foreach (var segment in segments.Skip(unc ? 1 : 0))
        {
            builder.Append(Separator).Append(Regex.Escape(segment));
        }

        builder.Append(@"(?![\w~])");
        pattern = builder.ToString();
        segmentCount = segments.Length;
        return true;
    }

    /// <summary>The Windows 8.3 form of a path (of its nearest existing ancestor plus the rest); nothing on other platforms.</summary>
    private static class WindowsShortPath
    {
        public static string? TryGet(string path)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var suffix = new Stack<string>();
            var current = path.TrimEnd('\\', '/');
            while (current.Length > 0 && !Directory.Exists(current))
            {
                var name = Path.GetFileName(current);
                var parent = Path.GetDirectoryName(current);
                if (name.Length == 0 || string.IsNullOrEmpty(parent))
                {
                    return null;
                }

                suffix.Push(name);
                current = parent;
            }

            if (current.Length == 0)
            {
                return null;
            }

            var shortExisting = ShortPathOf(current);
            if (shortExisting is null)
            {
                return null;
            }

            var result = suffix.Aggregate(shortExisting, Path.Combine);
            return string.Equals(result, path, StringComparison.OrdinalIgnoreCase) ? null : result;
        }

        private static string? ShortPathOf(string path)
        {
            var buffer = new StringBuilder(512);
            var length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
            if (length > buffer.Capacity)
            {
                buffer = new StringBuilder((int)length + 1);
                length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
            }

            return length == 0 || length > buffer.Capacity ? null : buffer.ToString();
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetShortPathNameW")]
        private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);
    }
}
