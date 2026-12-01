using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Tray;

/// <summary>Text shown in the tray (tooltip, balloons, menu) must be single-line, free of control characters and bounded.</summary>
public static class TraySanitizer
{
    /// <summary>Win32 NOTIFYICONDATA tooltips hold 127 characters plus the terminator.</summary>
    public const int MaxTooltipLength = 127;

    public const int MaxNotificationLength = 200;

    /// <summary>
    /// Drops control, format (bidi overrides, zero-width) and line/paragraph separator characters, collapses whitespace runs
    /// and truncates to <paramref name="maxLength"/> (ending with an ellipsis when truncated).
    /// </summary>
    public static string Clean(string? value, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength + 1));
        var pendingSpace = false;
        foreach (var ch in value)
        {
            var category = char.GetUnicodeCategory(ch);
            if (char.IsWhiteSpace(ch) || category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (char.IsControl(ch) || category is UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned)
            {
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        var text = builder.ToString();
        if (text.Length <= maxLength)
        {
            return text;
        }

        var cut = maxLength == 1 ? 1 : maxLength - 1;
        // Never split a surrogate pair.
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return maxLength == 1 ? text[..cut] : text[..cut] + "…";
    }
}
