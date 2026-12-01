using System.Globalization;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>Bounds applied to every list and text of the development-cycle contracts (TASK-007).</summary>
public static class DevelopmentContractLimits
{
    public const int MaxListEntries = 256;
    public const int MaxEntryLength = 512;
    public const int MaxIdLength = 128;
    public const int MaxMessageLength = 1024;
    public const int MaxTextLength = 4096;
    public const int MaxDetailsEntries = 16;
    public const int MaxDetailValueLength = 512;
    public const int MaxReproductionSteps = 32;
    public const int MaxEvidenceEntries = 64;
}

/// <summary>
/// Shared validation of the development-cycle contracts. Every check appends an error naming the field only
/// (never the offending value), so an error list is safe to log or return even if a value carried a secret.
/// Pure and side-effect free: paths are judged syntactically, never resolved against the filesystem.
/// </summary>
public static partial class DevelopmentContractValidator
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex RepositoryIdPattern();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{0,63}\z")]
    private static partial Regex CheckIdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z")]
    private static partial Regex WorkOrderIdPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_.]{0,63}\z")]
    private static partial Regex FailureCodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_.-]{0,63}\z")]
    private static partial Regex DetailKeyPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Sha256Pattern();

    public static bool IsSha256Hex(string value) => Sha256Pattern().IsMatch(value);

    /// <summary>
    /// A WorkOrder id a caller links a task to (TASK-012): a plain token of at most <see cref="DevelopmentContractLimits.MaxIdLength"/>
    /// characters, so it is safe to hash, store and echo. Stricter than the free text <see cref="DevelopmentResult"/> accepts, so every
    /// id accepted here also passes <c>DevelopmentResult.Validate</c>.
    /// </summary>
    public static bool IsWorkOrderId(string? value) => value is not null && WorkOrderIdPattern().IsMatch(value);

    public static bool IsFailureCode(string? value) => value is not null && FailureCodePattern().IsMatch(value);

    // Names Windows resolves to devices whatever the extension ("nul.txt", "COM1.log"); CONIN$/CONOUT$ included.
    private static readonly HashSet<string> ReservedDeviceStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// A repository-relative path or glob (TASK-008 matches it against normalized concrete repo-relative paths,
    /// never by expanding the glob on the filesystem; forbidden paths win over allowed paths, and an empty allowed list
    /// allows nothing). Non-empty, bounded, no control or Unicode format (bidi, zero-width) characters, not rooted
    /// (leading '/' or '\', which also rules out UNC), no drive letter or alternate data stream (':' anywhere).
    /// Only '*' and '?' are glob characters: '{', '}', '[', ']' and '!' are rejected because brace/class/negation
    /// expansion could produce ".." or an unforeseen path. Both '/' and '\' count as separators; every segment must be
    /// non-empty (a single trailing separator is allowed), must not be "." or "..", must not end with '.' or ' '
    /// (Win32 strips those, aliasing another path) and its stem must not be a reserved Windows device name.
    /// </summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > DevelopmentContractLimits.MaxEntryLength)
        {
            return false;
        }

        if (path[0] is '/' or '\\')
        {
            return false;
        }

        foreach (var c in path)
        {
            if (c is ':' or '{' or '}' or '[' or ']' or '!'
                || char.IsControl(c)
                || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
            {
                return false;
            }
        }

        var segments = path.Split('/', '\\');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.Length == 0)
            {
                // Only the empty tail produced by one trailing separator is tolerated ("docs/").
                if (i == segments.Length - 1)
                {
                    continue;
                }

                return false;
            }

            var trimmed = segment.Trim();
            if (trimmed is "." or ".." || segment[^1] is '.' or ' ')
            {
                return false;
            }

            var dot = segment.IndexOf('.');
            var stem = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
            if (ReservedDeviceStems.Contains(stem))
            {
                return false;
            }
        }

        return true;
    }

    public static void CheckRepositoryId(string? value, string field, List<string> errors)
    {
        if (value is null || !RepositoryIdPattern().IsMatch(value))
        {
            errors.Add($"{field}: must match [A-Za-z0-9][A-Za-z0-9._-]{{0,63}}");
        }
    }

    public static void CheckPathList(IReadOnlyList<string>? paths, string field, List<string> errors)
    {
        if (paths is null)
        {
            errors.Add($"{field}: missing");
            return;
        }

        if (paths.Count > DevelopmentContractLimits.MaxListEntries)
        {
            errors.Add($"{field}: too many entries");
            return;
        }

        for (var i = 0; i < paths.Count; i++)
        {
            if (!IsSafeRelativePath(paths[i]))
            {
                errors.Add($"{field}[{i}]: must be a relative path without '..', drive letter or root, up to {DevelopmentContractLimits.MaxEntryLength} characters");
            }
        }
    }

    /// <summary>Check ids are short lowercase tokens, so a shell string (spaces, ';', '&amp;', quotes) cannot pass as one.</summary>
    public static void CheckCheckIds(IReadOnlyList<string>? ids, string field, List<string> errors)
    {
        if (ids is null)
        {
            errors.Add($"{field}: missing");
            return;
        }

        if (ids.Count > DevelopmentContractLimits.MaxListEntries)
        {
            errors.Add($"{field}: too many entries");
            return;
        }

        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] is null || !CheckIdPattern().IsMatch(ids[i]))
            {
                errors.Add($"{field}[{i}]: must be a check id matching [a-z0-9][a-z0-9._-]{{0,63}}, not a command line");
            }
        }
    }

    public static void CheckText(string? value, string field, int maxLength, bool required, List<string> errors)
    {
        if (value is null)
        {
            if (required)
            {
                errors.Add($"{field}: required");
            }

            return;
        }

        if (required && string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field}: required");
        }
        else if (value.Length > maxLength)
        {
            errors.Add($"{field}: longer than {maxLength} characters");
        }
    }

    public static void CheckTextList(IReadOnlyList<string>? values, string field, int maxEntries, List<string> errors)
    {
        if (values is null)
        {
            errors.Add($"{field}: missing");
            return;
        }

        if (values.Count > maxEntries)
        {
            errors.Add($"{field}: too many entries");
            return;
        }

        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is null || values[i].Length > DevelopmentContractLimits.MaxEntryLength)
            {
                errors.Add($"{field}[{i}]: missing or longer than {DevelopmentContractLimits.MaxEntryLength} characters");
            }
        }
    }

    public static void CheckDetails(IReadOnlyDictionary<string, string>? details, string field, List<string> errors)
    {
        if (details is null)
        {
            return;
        }

        if (details.Count > DevelopmentContractLimits.MaxDetailsEntries)
        {
            errors.Add($"{field}: too many entries");
            return;
        }

        foreach (var (key, value) in details)
        {
            if (!DetailKeyPattern().IsMatch(key))
            {
                errors.Add($"{field}: invalid key");
            }
            else if (value is null || value.Length > DevelopmentContractLimits.MaxDetailValueLength)
            {
                errors.Add($"{field}.{key}: missing or longer than {DevelopmentContractLimits.MaxDetailValueLength} characters");
            }
        }
    }
}
