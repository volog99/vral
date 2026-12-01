using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Chat;

/// <summary>
/// FEATR3: the closed list of words that open an owner message correcting the previous answer. The decision looks at the start of the
/// text only (a bounded prefix), so a very long message costs the same as a short one.
/// </summary>
public static class CorrectionMarkers
{
    // Normalized form: lower case, no diacritics, single spaces.
    private static readonly string[] Markers = ["no", "sbagliato", "non e cosi", "riprova"];

    // Longer than the longest marker plus the character that must follow it.
    private const int PrefixChars = 32;

    public static bool StartsWithCorrection(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var prefix = NormalizedPrefix(text);
        foreach (var marker in Markers)
        {
            if (prefix.StartsWith(marker, StringComparison.Ordinal)
                && (prefix.Length == marker.Length || !char.IsLetterOrDigit(prefix[marker.Length])))
            {
                return true;
            }
        }

        return false;
    }

    private static char FoldAccent(char ch) => ch switch
    {
        'à' or 'á' or 'â' or 'ä' => 'a',
        'è' or 'é' or 'ê' or 'ë' => 'e',
        'ì' or 'í' or 'î' or 'ï' => 'i',
        'ò' or 'ó' or 'ô' or 'ö' => 'o',
        'ù' or 'ú' or 'û' or 'ü' => 'u',
        _ => ch,
    };

    /// <summary>Skips leading non-letters, folds runs of white space to one space and stops at <see cref="PrefixChars"/> characters.</summary>
    private static string NormalizedPrefix(string text)
    {
        var raw = new StringBuilder(PrefixChars);
        var started = false;
        var lastWasSpace = false;
        foreach (var ch in text)
        {
            if (!started)
            {
                if (!char.IsLetter(ch))
                {
                    continue;
                }

                started = true;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (lastWasSpace)
                {
                    continue;
                }

                lastWasSpace = true;
                raw.Append(' ');
            }
            else
            {
                lastWasSpace = false;
                raw.Append(ch);
            }

            if (raw.Length >= PrefixChars)
            {
                break;
            }
        }

        // The shipped build runs with InvariantGlobalization, where Normalize does not decompose accented letters: FoldAccent covers the
        // letters of the Italian alphabet by table, FormD (real on hosts with ICU/NLS) covers the rest.
        var decomposed = raw.ToString().Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                folded.Append(FoldAccent(char.ToLowerInvariant(ch)));
            }
        }

        return folded.ToString();
    }
}
