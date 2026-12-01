using System.Globalization;
using System.Text;
using Ryzhuk.Assistant.Core.Broker;

namespace Ryzhuk.Assistant.Core.Profile;

/// <summary>
/// Validation of a profile. Free text (name, traits) ends up in the chat system prompt, so it is rejected when it holds control
/// characters, line or paragraph separators, invisible format characters, the <c>&lt;&lt;&lt;</c> / <c>&gt;&gt;&gt;</c> markers
/// or anything the secret scan flags (an unreliable scan also rejects: fail closed).
/// </summary>
internal static class ProfileRules
{
    internal static readonly string[] Addresses = ["tu", "lei"];
    internal static readonly string[] Tones = ["cordiale", "formale", "diretto"];
    internal static readonly string[] Styles = ["breve", "equilibrato", "dettagliato"];

    /// <summary>
    /// The code of the first invalid field, or null when the profile is valid. <paramref name="stored"/> is for a slot read back from the file
    /// and carried over unchanged: it skips ONLY the compatibility-form rule (added after profiles were already stored), so an older file stays
    /// readable; every other check still applies. Text that is written, or that goes into the chat prompt, always takes the strict gate.
    /// </summary>
    public static string? FirstInvalid(AssistantProfile profile, SecretRedactor redactor, bool stored = false)
    {
        if (!IsText(profile.Name, ProfileLimits.MaxName, redactor, stored))
        {
            return ProfileCodes.InvalidName;
        }

        if (!Addresses.Contains(profile.Address, StringComparer.Ordinal))
        {
            return ProfileCodes.InvalidAddress;
        }

        if (!Tones.Contains(profile.Tone, StringComparer.Ordinal))
        {
            return ProfileCodes.InvalidTone;
        }

        if (!Styles.Contains(profile.Style, StringComparer.Ordinal))
        {
            return ProfileCodes.InvalidStyle;
        }

        if (profile.Traits is null || profile.Traits.Count > ProfileLimits.MaxTraits || profile.Traits.Any(t => !IsText(t, ProfileLimits.MaxTrait, redactor, stored)))
        {
            return ProfileCodes.InvalidTraits;
        }

        if (profile.Status is not (ProfileStatuses.Proposed or ProfileStatuses.Active) || profile.UpdatedBy is not (ProfileActors.Owner or ProfileActors.Assistant))
        {
            return ProfileCodes.InvalidStatus;
        }

        return null;
    }

    /// <summary>Trims plain spaces around the free text of an input (never line breaks or control characters: those are rejected); null stays null so validation rejects it.</summary>
    public static ProfileInput Normalize(ProfileInput input) =>
        input with { Name = input.Name?.Trim(' '), Traits = input.Traits?.Select(t => t?.Trim(' ')).ToList() };

    private static bool IsText(string? text, int max, SecretRedactor redactor, bool stored)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > max || text != text.Trim())
        {
            return false;
        }

        // By code point, not by UTF-16 char: tag characters (U+E0000..) and variation selectors (U+E0100..) live in the supplementary planes.
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsInvisible(rune) || (!stored && IsCompatibilityOrUnknown(rune)))
            {
                return false;
            }
        }

        if (text.Contains("<<<", StringComparison.Ordinal) || text.Contains(">>>", StringComparison.Ordinal) || ImitatesRulesHeading(text))
        {
            return false;
        }

        try
        {
            var scan = redactor.RedactChunked(text);
            return scan.Complete && string.Equals(scan.Text, text, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    internal static bool IsInvisibleOrUnsafe(Rune rune) => IsInvisible(rune) || IsCompatibilityOrUnknown(rune);

    private static bool IsInvisible(Rune rune)
    {
        // An invalid or lone surrogate is enumerated as U+FFFD; a genuine U+FFFD is refused too.
        if (rune == Rune.ReplacementChar)
        {
            return true;
        }

        var value = rune.Value;
        if (value is >= 0xFE00 and <= 0xFE0F or >= 0x180B and <= 0x180F or >= 0xE0100 and <= 0xE01EF)
        {
            return true; // variation selectors
        }

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate;
    }

    // Fail closed beyond the generator's Unicode version: a code point it did not know (assigned only by a newer runtime) may be an
    // unlisted compatibility form (e.g. the outlined digits U+1CCF0..), so it is refused whatever the runtime says.
    private static bool IsCompatibilityOrUnknown(Rune rune) => NfkcCompatibilityTable.IsUnassigned(rune.Value) || IsCompatibilityForm(rune);

    /// <summary>
    /// Every code point whose NFKC form differs from itself (generated <see cref="NfkcCompatibilityTable"/>: the host's invariant globalization makes
    /// <c>Normalize</c> a no-op, so the runtime cannot be asked) is refused, except the ones <see cref="TextFolding"/> folds by hand to ASCII (full-width,
    /// mathematical and enclosed letters, ordinal indicators, long s: the word lists see their folded form) and the ellipsis, which the table leaves out.
    /// Ordinary Italian text (accents, typographic quotes, the ellipsis, the euro sign) is unchanged by NFKC.
    /// </summary>
    private static bool IsCompatibilityForm(Rune rune) =>
        NfkcCompatibilityTable.Contains(rune.Value) && !TextFolding.IsFoldedByHand(rune);

    /// <summary>True when the text, folded (<see cref="TextFolding"/>, one space), holds a heading the memory block uses for the owner's rules.</summary>
    internal static bool ImitatesRulesHeading(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in TextFolding.Fold(text))
        {
            if (char.IsWhiteSpace(c))
            {
                if (folded.Length > 0 && folded[^1] != ' ')
                {
                    folded.Append(' ');
                }
            }
            else
            {
                folded.Append(c);
            }
        }

        var normalized = folded.ToString();
        return normalized.Contains("regole del titolare", StringComparison.Ordinal) || normalized.Contains("valgono sempre", StringComparison.Ordinal);
    }
}
