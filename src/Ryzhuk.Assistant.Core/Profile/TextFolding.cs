using System.Text;

namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// The text fold the safety checks run on. The host runs with invariant globalization, where <c>Normalize(FormKC)</c> leaves the full-width
/// forms, the Mathematical Alphanumeric Symbols and the enclosed letters untouched, so those are folded by hand to lower-case ASCII (so are the ordinal indicators and the long s, which stay valid plain text).
/// Other homoglyph scripts (for example Cyrillic) stay outside any word list.
/// </summary>
internal static class TextFolding
{
    /// <summary>NFKC (when the platform does it and the text is well-formed), then the by-hand fold, then lower case; the length may change.</summary>
    public static string Fold(string text)
    {
        string normalized;
        try
        {
            normalized = text.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            normalized = text; // ill-formed UTF-16: the rune enumeration below turns the bad unit into U+FFFD, which the text gate refuses
        }

        var folded = new StringBuilder(normalized.Length);
        foreach (var rune in normalized.EnumerateRunes())
        {
            folded.Append(Rune.ToLowerInvariant(FoldRune(rune)).ToString());
        }

        return folded.ToString();
    }

    /// <summary>True when <see cref="Fold"/> rewrites this code point by hand (so the text gate may accept it: the word lists see the ASCII form).</summary>
    internal static bool IsFoldedByHand(Rune rune) => FoldRune(rune) != rune;

    private static Rune FoldRune(Rune rune)
    {
        var v = rune.Value;
        return v switch
        {
            0x3000 => new Rune(' '),
            0x00AA => new Rune('a'), // feminine ordinal indicator: NFKC folds it to a, the invariant mode does not
            0x00BA => new Rune('o'), // masculine ordinal indicator
            0x017F => new Rune('s'), // long s
            >= 0xFF01 and <= 0xFF5E => new Rune(v - 0xFEE0),
            >= 0x1D400 and <= 0x1D6A3 => MathLetter((v - 0x1D400) % 52), // 13 styles of 26 capitals then 26 small letters
            0x1D6A4 => new Rune('i'),
            0x1D6A5 => new Rune('j'),
            >= 0x1D7CE and <= 0x1D7FF => new Rune('0' + (v - 0x1D7CE) % 10),
            >= 0x249C and <= 0x24B5 => new Rune('a' + (v - 0x249C)), // parenthesized
            >= 0x24B6 and <= 0x24CF => new Rune('A' + (v - 0x24B6)), // circled capital
            >= 0x24D0 and <= 0x24E9 => new Rune('a' + (v - 0x24D0)), // circled small
            >= 0x1F110 and <= 0x1F129 => new Rune('A' + (v - 0x1F110)), // parenthesized capital
            >= 0x1F130 and <= 0x1F149 => new Rune('A' + (v - 0x1F130)), // squared
            >= 0x1F150 and <= 0x1F169 => new Rune('A' + (v - 0x1F150)), // negative circled
            >= 0x1F170 and <= 0x1F189 => new Rune('A' + (v - 0x1F170)), // negative squared
            _ => rune,
        };
    }

    private static Rune MathLetter(int offset) => new(offset < 26 ? 'A' + offset : 'a' + (offset - 26));
}
