using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>
/// QUALFIX1 S6 (R12): keyset position of a newest-first list, <c>(created_at, id)</c>. The id breaks ties, so the cursor stays stable when several
/// rows share a timestamp. Opaque to clients: URL-safe base64 of <c>created_at|id</c>.
/// </summary>
public readonly record struct PageCursor(string CreatedAt, string Id)
{
    private const int MaxEncodedLength = 400;

    public string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes(CreatedAt + "|" + Id)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>Total: any malformed, oversized, control-char or non-UTF-8 input is just "false" (never throws).</summary>
    public static bool TryDecode(string encoded, out PageCursor cursor)
    {
        cursor = default;
        if (encoded.Length is 0 or > MaxEncodedLength)
        {
            return false;
        }

        var padded = encoded.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return false;
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var bar = text.IndexOf('|', StringComparison.Ordinal);
        if (bar <= 0 || bar == text.Length - 1 || text.Any(char.IsControl))
        {
            return false;
        }

        cursor = new PageCursor(text[..bar], text[(bar + 1)..]);
        return true;
    }
}

/// <summary>Validated page parameters of a list endpoint: <c>limit</c> (default 200, 1..1000) and an optional <c>before</c> cursor.</summary>
public sealed record PageRequest(int Limit, PageCursor? Before)
{
    public const int DefaultLimit = 200;
    public const int MaxLimit = 1000;

    /// <summary>Blank values mean "not provided". The error message never echoes the offending value.</summary>
    public static bool TryParse(string? limit, string? before, [NotNullWhen(true)] out PageRequest? page, [NotNullWhen(false)] out string? error)
    {
        page = null;
        error = null;

        var parsedLimit = DefaultLimit;
        if (!string.IsNullOrWhiteSpace(limit)
            && (!int.TryParse(limit.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out parsedLimit) || parsedLimit is < 1 or > MaxLimit))
        {
            error = $"limit must be an integer between 1 and {MaxLimit}.";
            return false;
        }

        PageCursor? cursor = null;
        if (!string.IsNullOrWhiteSpace(before))
        {
            if (!PageCursor.TryDecode(before.Trim(), out var decoded))
            {
                error = "before must be a cursor returned by a previous page.";
                return false;
            }

            cursor = decoded;
        }

        page = new PageRequest(parsedLimit, cursor);
        return true;
    }
}

/// <summary>One page of a newest-first list; <see cref="NextCursor"/> is non-null only when more rows follow.</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor)
{
    public Page<TOut> Map<TOut>(Func<T, TOut> map) => new(Items.Select(map).ToList(), NextCursor);
}
