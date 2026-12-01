using System.Text;
using Ryzhuk.Assistant.Core.Safety;
using Ryzhuk.Assistant.Core.Security.Quarantine;

namespace Ryzhuk.Assistant.Core.Identity;

/// <summary>
/// IDENT1C: the content check for confidential identity texts. Stored text (a chat turn, a memory item, a summary) that holds the text or reason of an eligible
/// non-style identity entry must not reach a cloud model or an executor. A fragment shorter than <see cref="MinFragmentChars"/> is ignored (a short entry such as "no"
/// would match almost any text: the stored confidentiality flag covers what such an entry shaped), and a match must sit on word boundaries, case-insensitively.
/// IDENT1CB: both sides are normalised first (see <see cref="Normalise"/>), so a near-copy (typographic apostrophe, decomposed accents, extra spaces, a trailing period) is still a match.
/// </summary>
public static class ConfidentialText
{
    /// <summary>A fragment shorter than this (raw text without invisible characters, trimmed, before normalising) is not checked by content.</summary>
    public const int MinFragmentChars = 12;

    /// <summary>True when <paramref name="text"/> holds one of the fragments, on word boundaries and ignoring case. Never throws.</summary>
    public static bool Holds(string? text, IReadOnlyList<string> fragments)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        text = Normalise(text);
        foreach (var raw in fragments)
        {
            // The floor counts the owner's own visible characters (invisible ones dropped, then trimmed): "Mai mentire!" is 12 although its comparison form is 11.
            if (raw is null || UntrustedText.StripInvisible(raw).Trim().Length < MinFragmentChars)
            {
                continue;
            }

            var fragment = Normalise(raw);
            if (fragment.Length == 0)
            {
                continue;
            }

            var from = 0;
            while (from <= text.Length - fragment.Length)
            {
                var at = text.IndexOf(fragment, from, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    break;
                }

                if (EdgeIsBoundary(text, at - 1, fragment[0]) && EdgeIsBoundary(text, at + fragment.Length, fragment[^1]))
                {
                    return true;
                }

                from = at + 1;
            }
        }

        return false;
    }

    /// <summary>A neighbour next to a letter or digit edge of the fragment must not be a letter or digit (it would be the same word); a punctuation edge needs no check.</summary>
    private static bool EdgeIsBoundary(string text, int neighbourIndex, char edge) =>
        !char.IsLetterOrDigit(edge) || neighbourIndex < 0 || neighbourIndex >= text.Length || !char.IsLetterOrDigit(text[neighbourIndex]);

    /// <summary>
    /// The comparison form: every whitespace character as a space, invisible characters dropped (<see cref="UntrustedText.StripInvisible"/>: controls, zero-width, soft hyphen,
    /// bidi marks; plus variation selectors), NFC (string.Normalize is a no-op under InvariantGlobalization, so the shared composition table does the common pairs), fullwidth
    /// forms U+FF01 to U+FF5E as their ASCII form, the typographic apostrophes U+2018, U+2019 and U+02BC as ', every whitespace run as one space, then trimmed, to a fixed point, of whitespace and
    /// trailing punctuation (the space a removed "!" exposes goes too). Null gives empty.
    /// </summary>
    internal static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        // Whitespace first (a newline or tab stays a word break), then the invisible characters (a zero-width space inside a word must not split it).
        var spaced = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            spaced.Append(char.IsWhiteSpace(c) ? ' ' : c);
        }

        var composed = CanonicalComposition.Compose(UntrustedText.StripInvisible(spaced.ToString()).Normalize(NormalizationForm.FormC));
        var builder = new StringBuilder(composed.Length);
        var inSpace = false;
        for (var i = 0; i < composed.Length; i++)
        {
            var c = composed[i];
            if (IsVariationSelector(composed, i, out var width))
            {
                i += width - 1;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                inSpace = builder.Length > 0;
                continue;
            }

            if (inSpace)
            {
                builder.Append(' ');
                inSpace = false;
            }

            builder.Append(c switch
            {
                '\u2018' or '\u2019' or '\u02BC' => '\'',
                >= '\uFF01' and <= '\uFF5E' => (char)(c - 0xFEE0),
                _ => c,
            });
        }

        var end = builder.Length;
        while (end > 0 && (char.IsPunctuation(builder[end - 1]) || char.IsWhiteSpace(builder[end - 1])))
        {
            end--;
        }

        return builder.ToString(0, end);
    }

    /// <summary>U+FE00 to U+FE0F, or the supplementary U+E0100 to U+E01EF (a surrogate pair): <paramref name="width"/> is the length in UTF-16 units.</summary>
    private static bool IsVariationSelector(string text, int index, out int width)
    {
        width = 1;
        if (text[index] is >= '\uFE00' and <= '\uFE0F')
        {
            return true;
        }

        if (text[index] == '\uDB40' && index + 1 < text.Length && text[index + 1] is >= '\uDD00' and <= '\uDDEF')
        {
            width = 2;
            return true;
        }

        return false;
    }
}
