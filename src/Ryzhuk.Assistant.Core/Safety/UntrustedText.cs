using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Safety;

/// <summary>Sanitizers for text that originates outside the Assistant (repository files, agent transcripts) before it is stored or shown.</summary>
public static class UntrustedText
{
    /// <summary>Drops control, format (bidi overrides, zero-width), private-use, line/paragraph separator characters and unpaired surrogates.</summary>
    public static string StripInvisible(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                if (IsVisibleCategory(CharUnicodeInfo.GetUnicodeCategory(text, i)))
                {
                    sb.Append(c).Append(text[i + 1]);
                }

                i++;
            }
            else if (!char.IsSurrogate(c) && IsVisibleCategory(CharUnicodeInfo.GetUnicodeCategory(c)))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Truncates to <paramref name="maxChars"/> UTF-16 units on a text-element boundary (never splits a surrogate pair or a combining sequence).</summary>
    public static string Bound(string text, int maxChars)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxChars);
        if (text.Length <= maxChars)
        {
            return text;
        }

        var end = 0;
        while (end < text.Length)
        {
            var length = StringInfo.GetNextTextElementLength(text.AsSpan(end));
            if (end + length > maxChars)
            {
                break;
            }

            end += length;
        }

        return text[..end].TrimEnd();
    }

    /// <summary>A fresh per-request nonce: 64 random bits as 16 hex characters, from the cryptographic generator.</summary>
    public static string NewNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>
    /// Spotlighting (a mitigation, not a boundary): wraps <paramref name="text"/> as <c>&lt;&lt;untrusted:label:nonce&gt;&gt;</c> ...
    /// <c>&lt;&lt;/untrusted:label:nonce&gt;&gt;</c>. Invisible characters are stripped first, then every delimiter that carries this
    /// nonce (any label, opening or closing) is removed, so the text cannot close or reopen its own block.
    /// </summary>
    public static string Spotlight(string text, string label, string nonce)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (nonce.Length < 16 || !nonce.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The nonce must be at least 16 hex characters.", nameof(nonce));
        }

        if (label.Length == 0 || !label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException("The label must be letters, digits, '-' or '_'.", nameof(label));
        }

        // Line breaks survive (the wrapped text is multi-line); every other invisible character goes.
        var clean = string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(StripInvisible));
        string previous;
        do
        {
            previous = clean;
            clean = Regex.Replace(clean, "<</?untrusted:[^:>\r\n]*:" + Regex.Escape(nonce) + ">>", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        while (clean != previous);

        // Any other delimiter lookalike (wrong nonce, any label or case) is defanged: only the real opening and closing remain.
        clean = DefangDelimiters(clean);

        return $"<<untrusted:{label}:{nonce}>>\n{clean}\n<</untrusted:{label}:{nonce}>>";
    }

    /// <summary>Rewrites every <c>&lt;&lt;untrusted:</c> / <c>&lt;&lt;/untrusted:</c> lookalike (any case) to two U+2039 guillemets, as <see cref="Spotlight"/> does.</summary>
    public static string DefangDelimiters(string text) =>
        Regex.Replace(text, "<<(/?)(untrusted:)", "\u2039\u2039$1$2", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static bool IsVisibleCategory(UnicodeCategory category) => category is not (
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate
        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
}
