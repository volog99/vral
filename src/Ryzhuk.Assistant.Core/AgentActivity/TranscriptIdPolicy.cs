namespace Ryzhuk.Assistant.Core.AgentActivity;

/// <summary>
/// Decides whether a session or agent id taken from a transcript file or folder name (untrusted) may be used. Public because the project
/// is consumed by other assemblies and the decision is pure (<c>InternalsVisibleTo</c> exists only for <c>Ryzhuk.Assistant.Tests</c>).
/// </summary>
public static class TranscriptIdPolicy
{
    /// <summary>Longest accepted id.</summary>
    public const int MaxIdChars = 128;

    /// <summary>
    /// ASCII letters, digits, '_' and '-', 1 to <see cref="MaxIdChars"/> characters, and not a reserved Windows device name
    /// (CON, PRN, AUX, NUL, COM0-COM9, LPT0-LPT9, case-insensitive). The superscript-digit variants (COM¹, LPT²) are non-ASCII and already rejected.
    /// </summary>
    public static bool IsSafeId(string? value)
    {
        if (value is null || value.Length is 0 or > MaxIdChars)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
            {
                return false;
            }
        }

        return !IsReservedDeviceName(value);
    }

    private static bool IsReservedDeviceName(string value)
    {
        if (value.Length == 3)
        {
            return value.Equals("CON", StringComparison.OrdinalIgnoreCase)
                || value.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || value.Equals("AUX", StringComparison.OrdinalIgnoreCase)
                || value.Equals("NUL", StringComparison.OrdinalIgnoreCase);
        }

        return value.Length == 4
            && char.IsAsciiDigit(value[3])
            && (value.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || value.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
    }
}
