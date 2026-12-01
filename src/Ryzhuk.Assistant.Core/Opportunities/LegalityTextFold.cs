using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>
/// Explicit text folding for the legality floor (TASK-045e-fix1). This solution runs with <c>InvariantGlobalization</c>, where
/// <see cref="string.Normalize(NormalizationForm)"/> does nothing for non-ASCII text, so every fold is a table here: mathematical and enclosed
/// letters, fullwidth ASCII, Latin diacritics, combining marks (dropped) and Cyrillic/Greek look-alikes (mapped to Latin). The result is only
/// ever used for matching, never stored. A word that mixes Latin with Cyrillic or Greek letters is reported by <see cref="HasMixedScriptWord"/>
/// so the caller can fail closed on a look-alike that no table knows.
/// </summary>
internal static class LegalityTextFold
{
    private static readonly Dictionary<char, char> Confusables = BuildConfusables();
    private static readonly Dictionary<char, char> Diacritics = BuildDiacritics();

    /// <summary>Lower-case Latin text with compatibility forms, accents and look-alikes folded; whitespace, '_' and '-' become one space; zero-width, format, control and combining characters are dropped.</summary>
    internal static string Fold(string text) => Build(text, mapConfusables: true);

    /// <summary>
    /// True when the text holds a word the tables cannot read as one script (checked before the look-alike map is applied): an ASCII letter next to any
    /// non-ASCII letter, Cyrillic next to Greek, or a letter from a block of phonetic, small-capital, modifier, dotted-Latin or mathematical-Greek forms
    /// (even alone). Words of non-ASCII letters of one script, and the accented letters the diacritics table folds, are not mixed.
    /// </summary>
    internal static bool HasMixedScriptWord(string text)
    {
        var ascii = false;
        var nonAscii = false;
        var cyrillic = false;
        var greek = false;
        foreach (var rune in Build(text, mapConfusables: false).EnumerateRunes())
        {
            if (!Rune.IsLetter(rune))
            {
                if ((ascii && nonAscii) || (cyrillic && greek))
                {
                    return true;
                }

                ascii = nonAscii = cyrillic = greek = false;
                continue;
            }

            if (rune.IsAscii)
            {
                ascii = true;
                continue;
            }

            if (IsUnmappedLookAlikeBlock(rune.Value))
            {
                return true;
            }

            nonAscii = true;
            cyrillic |= rune.Value is >= 0x0400 and <= 0x052F;
            greek |= rune.Value is (>= 0x0370 and <= 0x03FF) or (>= 0x1F00 and <= 0x1FFF);
        }

        return (ascii && nonAscii) || (cyrillic && greek);
    }

    /// <summary>Blocks whose letters read as Latin but are in no table: IPA and phonetic extensions, spacing modifier letters, Latin extended additional/C/D (dotted forms, small capitals), mathematical Greek.</summary>
    private static bool IsUnmappedLookAlikeBlock(int cp) => cp is
        (>= 0x0250 and <= 0x02FF) or (>= 0x1D00 and <= 0x1DBF) or (>= 0x1E00 and <= 0x1EFF) or (>= 0x2C60 and <= 0x2C7F) or (>= 0xA720 and <= 0xA7FF)
        or (>= 0x1D6A8 and <= 0x1D7CB);

    private static string Build(string text, bool mapConfusables)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var folded = FoldRune(rune.Value);
            if (folded >= 0)
            {
                Append(builder, (char)folded, mapConfusables);
            }
            else if (rune.Value < 0x10000)
            {
                Append(builder, (char)rune.Value, mapConfusables);
            }
            else
            {
                // Any other supplementary character (emoji ...) is kept as is.
                builder.Append(rune.ToString());
            }
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, char original, bool mapConfusables)
    {
        var c = original;
        if (c is >= '！' and <= '～')
        {
            c = (char)(c - 0xFEE0);
        }

        c = char.ToLowerInvariant(c);
        if (Diacritics.TryGetValue(c, out var plain))
        {
            c = plain;
        }

        if (c is '·' or '·' or '•' or '․' or '‧' or '∙' or '⋅' or '・' or '･')
        {
            // An interpunct inside a word joins it ("sc·am" reads as "scam").
            return;
        }

        if (char.IsWhiteSpace(c) || c is '_' or '-')
        {
            builder.Append(' ');
            return;
        }

        if (char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Surrogate)
        {
            return;
        }

        builder.Append(mapConfusables && Confusables.TryGetValue(c, out var latin) ? latin : c);
    }

    /// <summary>The code point of the plain Latin letter or digit for a mathematical or enclosed form; -1 when it is not one.</summary>
    private static int FoldRune(int cp)
    {
        if (cp is >= 0x1D400 and <= 0x1D6A3)
        {
            var offset = (cp - 0x1D400) % 52;
            return offset < 26 ? 'a' + offset : 'a' + offset - 26;
        }

        return cp switch
        {
            0x1D6A4 => 'i',
            0x1D6A5 => 'j',
            >= 0x1D7CE and <= 0x1D7FF => '0' + ((cp - 0x1D7CE) % 10),
            >= 0x24B6 and <= 0x24CF => 'a' + (cp - 0x24B6),
            >= 0x24D0 and <= 0x24E9 => 'a' + (cp - 0x24D0),
            >= 0x249C and <= 0x24B5 => 'a' + (cp - 0x249C),
            >= 0x1F110 and <= 0x1F129 => 'a' + (cp - 0x1F110),
            >= 0x1F130 and <= 0x1F149 => 'a' + (cp - 0x1F130),
            >= 0x1F150 and <= 0x1F169 => 'a' + (cp - 0x1F150),
            >= 0x1F170 and <= 0x1F189 => 'a' + (cp - 0x1F170),
            >= 0x1F1E6 and <= 0x1F1FF => 'a' + (cp - 0x1F1E6),
            _ => -1,
        };
    }

    private static Dictionary<char, char> BuildDiacritics()
    {
        var map = new Dictionary<char, char>();
        void Add(char plain, string accented)
        {
            foreach (var c in accented)
            {
                map[c] = plain;
            }
        }

        Add('a', "àáâãäåāăąæ");
        Add('c', "çćĉċč");
        Add('d', "ďđ");
        Add('e', "èéêëēĕėęě");
        Add('g', "ĝğġģ");
        Add('h', "ĥħ");
        Add('i', "ìíîïĩīĭįıɩ");
        Add('j', "ĵ");
        Add('k', "ķ");
        Add('l', "ĺļľŀł");
        Add('n', "ñńņňŉ");
        Add('o', "òóôõöøōŏőœ");
        Add('r', "ŕŗř");
        Add('s', "śŝşšſß");
        Add('t', "ţťŧ");
        Add('u', "ùúûüũūŭůűų");
        Add('w', "ŵ");
        Add('y', "ýÿŷ");
        Add('z', "źżž");
        return map;
    }

    /// <summary>Cyrillic and Greek letters (lower case; the caller lower-cases first) and a few Latin-script look-alikes that read as a plain Latin letter.</summary>
    private static Dictionary<char, char> BuildConfusables()
    {
        var map = new Dictionary<char, char>();
        void Add(char latin, string lookAlikes)
        {
            foreach (var c in lookAlikes)
            {
                map[c] = latin;
            }
        }

        Add('a', "аαɑ");
        Add('b', "вьβ");
        Add('c', "сϲс");
        Add('d', "ԁ");
        Add('e', "еεє");
        Add('g', "ɡ");
        Add('h', "һнη");
        Add('i', "іιї");
        Add('j', "ј");
        Add('k', "кκ");
        Add('l', "ӏ");
        Add('m', "м");
        Add('n', "ո");
        Add('o', "оοσ");
        Add('p', "рρ");
        Add('q', "ԛ");
        Add('s', "ѕς");
        Add('t', "тτ");
        Add('u', "υμ");
        Add('v', "νѵ");
        Add('w', "ԝ");
        Add('x', "хχ");
        Add('y', "уγү");
        return map;
    }
}
