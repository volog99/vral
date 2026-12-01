using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.CodingAgents.Tasks;

/// <summary>
/// The paths a coding task may touch (TASK-008): the task's <c>allowed_paths</c> / <c>forbidden_paths</c> judged against the file
/// list of its patch. Pure string work: a glob is never expanded on the file system, and nothing here reads the clone.
/// <para>
/// Grammar (the shared <see cref="DevelopmentContractValidator.IsSafeRelativePath"/> grammar, not a second one): both '/' and
/// '\' separate segments; <c>*</c> is any run of characters inside ONE segment, <c>?</c> exactly one character, a whole
/// segment <c>**</c> zero or more segments. Patterns are anchored at the repository root. A pattern matches a path when it
/// matches the path or any of its parent directories (gitignore-like containment), so <c>src</c> covers <c>src/a/b.cs</c>.
/// Exception for ALLOWED patterns only: a last segment with <c>*</c> or <c>?</c> must match the whole path, so <c>src/*.cs</c>
/// does not allow <c>src/a.cs/x.ps1</c>; forbidden patterns keep containment (matching more is the safe direction).
/// </para>
/// <para>
/// Both sides are compared on NORMALIZED segments (<see cref="CloneTreeScanner.NormalizeName"/>: case-insensitive, trailing dots
/// and spaces and stream suffixes dropped, ignorable Unicode removed), because the file system resolves those aliases to the same
/// file. Rules: a forbidden match is a violation and wins over allowed; when allowed paths are set (even empty, which allows
/// nothing) a path matching none of them is a violation; no lists at all means no check. A path that is rooted, has a '..' or
/// '.' segment, a backslash, a drive/stream colon, a control character, an 8.3 alias segment (<c>NAME~1</c>) or a segment that normalizes to nothing is a violation
/// whatever the lists say (defense in depth: git never reports such a path for a well-formed clone).
/// </para>
/// </summary>
public sealed class CodingTaskPathScope
{
    public const string PathNotAllowed = "path_not_allowed";
    public const string PathForbidden = "path_forbidden";
    public const string ViolationsTruncated = "path_violations_truncated";

    /// <summary>At most this many violation findings are recorded; the rest is only counted.</summary>
    public const int MaxRecordedViolations = 50;

    private const string Separator = ":";

    private static readonly char[] PatternSeparators = ['/', '\\'];

    private readonly string[][]? _allowed;
    private readonly string[][] _forbidden;

    private CodingTaskPathScope(string[][]? allowed, string[][] forbidden)
    {
        _allowed = allowed;
        _forbidden = forbidden;
    }

    /// <summary>One path of the patch that the scope refuses, with the rule it broke.</summary>
    public readonly record struct Violation(string Path, string Kind);

    /// <summary>True when the lists are acceptable for a task: each entry passes the shared path grammar and is well-formed UTF-16.</summary>
    public static bool AreValid(IReadOnlyList<string>? allowedPaths, IReadOnlyList<string>? forbiddenPaths)
    {
        var errors = new List<string>();
        if (allowedPaths is not null)
        {
            DevelopmentContractValidator.CheckPathList(allowedPaths, "allowed_paths", errors);
        }

        if (forbiddenPaths is not null)
        {
            DevelopmentContractValidator.CheckPathList(forbiddenPaths, "forbidden_paths", errors);
        }

        return errors.Count == 0
            && (allowedPaths ?? []).All(IsWellFormedText)
            && (forbiddenPaths ?? []).All(IsWellFormedText);
    }

    /// <summary>
    /// The scope of a task; null when it has no lists at all (nothing to enforce, the behavior before TASK-008).
    /// </summary>
    /// <exception cref="ArgumentException">A list fails <see cref="AreValid"/>: callers check it first and fail closed, never run unchecked.</exception>
    public static CodingTaskPathScope? Create(IReadOnlyList<string>? allowedPaths, IReadOnlyList<string>? forbiddenPaths)
    {
        if (allowedPaths is null && forbiddenPaths is null)
        {
            return null;
        }

        if (!AreValid(allowedPaths, forbiddenPaths))
        {
            throw new ArgumentException("The path lists are not valid.", nameof(allowedPaths));
        }

        return new CodingTaskPathScope(
            allowedPaths?.Select(ParsePattern).ToArray(),
            (forbiddenPaths ?? []).Select(ParsePattern).ToArray());
    }

    /// <summary>The violations among <paramref name="patchFiles"/> (repo-relative, '/'-separated, as git reports them), in input order, one per path.</summary>
    public IReadOnlyList<Violation> Check(IEnumerable<string> patchFiles)
    {
        ArgumentNullException.ThrowIfNull(patchFiles);
        var violations = new List<Violation>();
        foreach (var file in patchFiles)
        {
            if (!TryNormalize(file, out var segments))
            {
                violations.Add(new Violation(file, PathNotAllowed));
            }
            else if (_forbidden.Any(pattern => Matches(pattern, segments, wholePathForWildcardTail: false)))
            {
                violations.Add(new Violation(file, PathForbidden));
            }
            else if (_allowed is not null && !_allowed.Any(pattern => Matches(pattern, segments, wholePathForWildcardTail: true)))
            {
                violations.Add(new Violation(file, PathNotAllowed));
            }
        }

        return violations;
    }

    /// <summary>
    /// The tripwire-style findings for <paramref name="violations"/>: <c>kind:path</c> for the first
    /// <see cref="MaxRecordedViolations"/>, then <c>path_violations_truncated:N</c> for the N left out. The path is encoded so the
    /// finding survives the comma-joined storage (see <see cref="EncodeForFinding"/>).
    /// </summary>
    public static IReadOnlyList<string> ToFindings(IReadOnlyList<Violation> violations)
    {
        var findings = violations
            .Take(MaxRecordedViolations)
            .Select(v => v.Kind + Separator + EncodeForFinding(v.Path))
            .ToList();
        if (violations.Count > MaxRecordedViolations)
        {
            findings.Add(ViolationsTruncated + Separator + (violations.Count - MaxRecordedViolations).ToString(CultureInfo.InvariantCulture));
        }

        return findings;
    }

    /// <summary>True for a finding produced by <see cref="ToFindings"/> (owner-review tier, see <see cref="CodingTaskTripwirePolicy"/>).</summary>
    public static bool IsFinding(string finding) =>
        finding.StartsWith(PathNotAllowed + Separator, StringComparison.Ordinal)
        || finding.StartsWith(PathForbidden + Separator, StringComparison.Ordinal)
        || finding.StartsWith(ViolationsTruncated + Separator, StringComparison.Ordinal);

    /// <summary>Percent-encodes '%', ',' and control characters: findings are stored comma-joined and shown in single-line audit text.</summary>
    internal static string EncodeForFinding(string path)
    {
        var builder = new StringBuilder(path.Length);
        foreach (var c in path)
        {
            // Format characters (bidi overrides U+202E, zero-width U+200B...) are invisible or reorder text in a log or panel.
            if (c is '%' or ',' || char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
            {
                builder.Append('%').Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static bool IsWellFormedText(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] ParsePattern(string pattern) => pattern
        .Split(PatternSeparators, StringSplitOptions.RemoveEmptyEntries)
        .Select(CloneTreeScanner.NormalizeName)
        .ToArray();

    /// <summary>The normalized segments of a patch path, or false for a path that must be refused outright.</summary>
    private static bool TryNormalize(string? path, out string[] segments)
    {
        segments = [];
        if (string.IsNullOrEmpty(path) || path[0] == '/' || path.Any(c => c is '\\' or ':' || char.IsControl(c)))
        {
            return false;
        }

        var raw = path.Split('/');
        var normalized = new string[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            // An 8.3 alias ("PROGRA~1") names a file under a spelling no pattern can be matched against: refused, not guessed at.
            if (raw[i].Length == 0 || raw[i] is "." or ".." || SensitivePathClassifier.HasShortNameShape(raw[i]))
            {
                return false;
            }

            normalized[i] = CloneTreeScanner.NormalizeName(raw[i]);
            if (normalized[i].Length == 0 || normalized[i] is "." or "..")
            {
                return false;
            }
        }

        segments = normalized;
        return true;
    }

    /// <summary>
    /// True when <paramref name="pattern"/> matches <paramref name="path"/> or one of its parent directories. The set holds the
    /// path positions reachable after consuming the pattern segments so far (position n = n path segments consumed).
    /// <para>
    /// <paramref name="wholePathForWildcardTail"/> (used for ALLOWED patterns): when the last pattern segment holds <c>*</c> or
    /// <c>?</c> it must consume the whole path, so <c>src/*.cs</c> allows <c>src/a.cs</c> but not <c>src/a.cs/x.ps1</c> (a
    /// directory named like a file). Forbidden patterns keep the wider containment: matching more is the safe direction.
    /// </para>
    /// </summary>
    private static bool Matches(string[] pattern, string[] path, bool wholePathForWildcardTail)
    {
        var positions = new HashSet<int> { 0 };
        foreach (var segment in pattern)
        {
            var next = new HashSet<int>();
            foreach (var position in positions)
            {
                if (segment == "**")
                {
                    for (var skip = position; skip <= path.Length; skip++)
                    {
                        next.Add(skip);
                    }
                }
                else if (position < path.Length && SegmentMatches(segment, path[position]))
                {
                    next.Add(position + 1);
                }
            }

            if (next.Count == 0)
            {
                return false;
            }

            positions = next;
        }

        if (wholePathForWildcardTail && pattern.Length > 0 && pattern[^1] != "**" && pattern[^1].AsSpan().IndexOfAny('*', '?') >= 0)
        {
            return positions.Contains(path.Length);
        }

        // Position 0 would be an empty pattern, which the grammar never yields; it must not match everything.
        return positions.Any(position => position > 0);
    }

    /// <summary>Glob match of one segment: '*' any run (possibly empty), '?' exactly one character, everything else literal.</summary>
    private static bool SegmentMatches(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, resume = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || (pattern[p] != '*' && pattern[p] == text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                resume = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++resume;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
