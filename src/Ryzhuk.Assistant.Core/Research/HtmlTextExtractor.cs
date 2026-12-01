using System.Net;
using System.Text;

namespace Ryzhuk.Assistant.Core.Research;

/// <summary>
/// Plain text from <c>text/html</c>, <c>application/xhtml+xml</c> and <c>text/plain</c> (TASK-045b). A hand-written single-pass scanner:
/// the position only ever moves forward, and every search for a closing token ("&gt;", "--&gt;", "&lt;/script") that fails ends the scan,
/// so hostile input (a megabyte of unclosed tags, quotes or comments) costs linear time. Nothing in the page is executed or fetched.
/// <list type="bullet">
/// <item><c>script</c>, <c>style</c>, <c>noscript</c>, <c>template</c>, <c>svg</c> and comments are dropped with their content.</item>
/// <item>Block tags become line breaks, entities are decoded, runs of white space collapse.</item>
/// <item>The charset comes from the content type (unknown or missing: UTF-8); at most <see cref="MaxInputChars"/> characters are read.</item>
/// </list>
/// </summary>
public sealed class HtmlTextExtractor : IContentExtractor
{
    /// <summary>Hard bound of the decoded input; the runner already caps the bytes it passes in, this protects other callers.</summary>
    internal const int MaxInputChars = 8_000_000;

    private const int MaxTitleChars = 300;
    private const int MaxTagNameChars = 32;

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> DroppedElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg",
    }.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> BlockElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "hr", "li", "ul", "ol", "dl", "dt", "dd", "tr", "td", "th", "table", "thead", "tbody", "tfoot", "caption",
        "h1", "h2", "h3", "h4", "h5", "h6", "section", "article", "header", "footer", "nav", "aside", "main", "blockquote",
        "pre", "form", "fieldset", "figure", "figcaption", "address", "details", "summary", "body", "html",
    }.GetAlternateLookup<ReadOnlySpan<char>>();

    public ExtractedText? Extract(Stream body, string contentType, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 1);

        var (mediaType, charset) = ParseContentType(contentType);
        var isHtml = mediaType is "text/html" or "application/xhtml+xml";
        if (!isHtml && mediaType != "text/plain")
            return null;

        var input = ReadInput(body, ResolveEncoding(charset), out var inputTruncated);
        var output = new TextBuilder(maxChars, keepLineBreaks: !isHtml);
        string? title = null;
        if (isHtml)
            title = ScanHtml(input, output);
        else
            output.Append(input);

        return new ExtractedText(title, output.Finish(), output.Truncated || inputTruncated);
    }

    private static (string MediaType, string? Charset) ParseContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return (string.Empty, null);

        var parts = contentType.Split(';');
        var mediaType = parts[0].Trim().ToLowerInvariant();
        string? charset = null;
        for (var i = 1; i < parts.Length; i++)
        {
            var parameter = parts[i].Trim();
            if (parameter.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
                charset = parameter["charset=".Length..].Trim().Trim('"', '\'');
        }

        return (mediaType, charset);
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrEmpty(charset))
            return Encoding.UTF8;
        try
        {
            var encoding = Encoding.GetEncoding(charset);
            // UTF-7 can spell markup and control characters with plain ASCII; it is never a legitimate page charset today.
            return encoding.CodePage == 65000 ? Encoding.UTF8 : encoding;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) // .NET 10 refuses UTF-7 (and its aliases) with NotSupportedException
        {
            return Encoding.UTF8;
        }
    }

    private static string ReadInput(Stream body, Encoding encoding, out bool truncated)
    {
        using var reader = new StreamReader(body, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
        var builder = new StringBuilder();
        var buffer = new char[16 * 1024];
        truncated = false;
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            var room = MaxInputChars - builder.Length;
            if (read > room)
            {
                builder.Append(buffer, 0, room);
                truncated = true;
                break;
            }

            builder.Append(buffer, 0, read);
        }

        return builder.ToString();
    }

    /// <returns>The document title, if any.</returns>
    private static string? ScanHtml(string html, TextBuilder output)
    {
        string? title = null;
        var position = 0;
        while (position < html.Length && !output.Full)
        {
            var open = html.IndexOf('<', position);
            if (open < 0)
            {
                output.Append(WebUtility.HtmlDecode(html[position..]));
                break;
            }

            if (open > position)
                output.Append(WebUtility.HtmlDecode(html[position..open]));

            var result = ReadMarkup(html, open, out var next, out var nameStart, out var nameLength, out var closing, out var selfClosing);
            if (result == MarkupResult.Text)
            {
                // "<" followed by a digit, a space or another "<": the character is plain text.
                output.Append("<");
                position = open + 1;
                continue;
            }

            if (result == MarkupResult.Unterminated)
                break; // Browsers drop markup that never ends, and nothing later in the page can end it either.

            position = next;
            if (nameLength == 0)
                continue; // comment, doctype or processing instruction

            var name = html.AsSpan(nameStart, nameLength);
            if (!closing && !selfClosing && nameLength <= MaxTagNameChars && DroppedElements.Contains(name))
            {
                position = SkipPast(html, position, "</" + name.ToString());
                if (position < 0)
                    break;
                continue;
            }

            if (!closing && !selfClosing && name.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                var end = html.IndexOf("</title", position, StringComparison.OrdinalIgnoreCase);
                if (end < 0)
                    break;
                title ??= CleanTitle(html.AsSpan(position, end - position));
                position = SkipPast(html, end, "</title");
                if (position < 0)
                    break;
                continue;
            }

            if (nameLength <= MaxTagNameChars && BlockElements.Contains(name))
                output.Break();
        }

        return string.IsNullOrEmpty(title) ? null : title;
    }

    private static string CleanTitle(ReadOnlySpan<char> raw)
    {
        // Bounded before decoding so a huge title cannot cost more than a normal page.
        var limited = raw.Length > MaxTitleChars * 8 ? raw[..(MaxTitleChars * 8)] : raw;
        var builder = new TextBuilder(MaxTitleChars, keepLineBreaks: false);
        builder.Append(WebUtility.HtmlDecode(limited.ToString()));
        return builder.Finish();
    }

    private enum MarkupResult
    {
        /// <summary>Not markup: the '&lt;' is a plain character.</summary>
        Text,

        /// <summary>A tag, comment or declaration that has no end in the rest of the input.</summary>
        Unterminated,

        Markup,
    }

    private static bool IsMarkupStart(char c) => c is '/' or '!' or '?' || char.IsAsciiLetter(c);

    /// <summary>
    /// Reads the markup that starts at <paramref name="open"/> (a '&lt;'). <paramref name="nameLength"/> is 0 for comments, doctypes
    /// and processing instructions. Every search runs forward from <paramref name="open"/> and a failed one ends the whole scan.
    /// </summary>
    private static MarkupResult ReadMarkup(string html, int open, out int next, out int nameStart, out int nameLength, out bool closing, out bool selfClosing)
    {
        next = open;
        nameStart = 0;
        nameLength = 0;
        closing = false;
        selfClosing = false;
        var index = open + 1;
        if (index >= html.Length || !IsMarkupStart(html[index]))
            return MarkupResult.Text;

        if (html[index] is '!' or '?')
        {
            var isComment = string.CompareOrdinal(html, index, "!--", 0, 3) == 0;
            var end = isComment ? html.IndexOf("-->", index + 3, StringComparison.Ordinal) : html.IndexOf('>', index);
            if (end < 0)
                return MarkupResult.Unterminated;
            next = end + (isComment ? 3 : 1);
            return MarkupResult.Markup;
        }

        if (html[index] == '/')
        {
            index++;
            if (index >= html.Length || !char.IsAsciiLetter(html[index]))
                return MarkupResult.Text; // "</>" and "</ 3" are not tags
            closing = true;
        }

        nameStart = index;
        while (index < html.Length && (char.IsAsciiLetterOrDigit(html[index]) || html[index] is '-' or ':' or '_'))
            index++;
        nameLength = index - nameStart;

        // The tag ends at the first '>' outside a quoted attribute value; a quote only opens a value right after '='.
        char quote = default;
        char previous = default;
        for (; index < html.Length; index++)
        {
            var c = html[index];
            if (quote != default)
            {
                if (c == quote)
                    quote = default;
            }
            else if (c is '"' or '\'' && previous == '=')
            {
                quote = c;
            }
            else if (c == '>')
            {
                selfClosing = html[index - 1] == '/';
                next = index + 1;
                return MarkupResult.Markup;
            }

            if (!char.IsWhiteSpace(c))
                previous = c;
        }

        return MarkupResult.Unterminated;
    }

    /// <summary>Position just after the first '&gt;' that follows <paramref name="marker"/> (case-insensitive), or -1.</summary>
    private static int SkipPast(string html, int from, string marker)
    {
        var close = html.IndexOf(marker, from, StringComparison.OrdinalIgnoreCase);
        if (close < 0)
            return -1;
        var end = html.IndexOf('>', close + marker.Length);
        return end < 0 ? -1 : end + 1;
    }

    /// <summary>Collapses white space and enforces the character budget while text is appended.</summary>
    private sealed class TextBuilder(int maxChars, bool keepLineBreaks)
    {
        private readonly StringBuilder _text = new();
        private bool _pendingSpace;
        private bool _pendingBreak;

        public bool Truncated { get; private set; }

        public bool Full => Truncated;

        public void Break() => _pendingBreak = true;

        public void Append(string text)
        {
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (keepLineBreaks && c == '\n')
                        _pendingBreak = true;
                    else
                        _pendingSpace = true;
                    continue;
                }

                var separator = _text.Length > 0 && (_pendingBreak || _pendingSpace) ? 1 : 0;
                if (_text.Length + separator + 1 > maxChars)
                {
                    Truncated = true;
                    return;
                }

                if (separator == 1)
                    _text.Append(_pendingBreak ? '\n' : ' ');
                _pendingBreak = false;
                _pendingSpace = false;
                _text.Append(c);
            }
        }

        public string Finish()
        {
            // A cut must not leave half of a surrogate pair.
            if (_text.Length > 0 && char.IsHighSurrogate(_text[^1]))
                _text.Length--;
            return _text.ToString();
        }
    }
}
