using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Fabric;

/// <summary>
/// Canonical JSON for signed peer envelopes (TASK-019b). Byte-compatible with Ryzhuk OS <c>canonical_json</c>
/// (<c>json.dumps(sort_keys=True, separators=(",", ":"), ensure_ascii=False)</c>) on the subset we accept:
/// object keys are ASCII (so sorting by UTF-16 code unit equals sorting by code point), strings are escaped like Python
/// (<c>"</c>, <c>\</c>, <c>\b \f \n \r \t</c> and other control characters below 0x20 as lowercase <c>\u00xx</c>; everything else,
/// including non-ASCII and U+007F, is emitted as raw UTF-8), numbers are integers within ±(2^53-1) only. Anything else (floats,
/// exponents, "-0", duplicate keys, odd keys, huge or deeply nested input) is reported as non-canonical instead of being
/// normalised: two implementations must never disagree about the signed bytes.
/// Tree model: <c>SortedDictionary&lt;string, object?&gt;</c>, <c>List&lt;object?&gt;</c>, <c>string</c>, <c>long</c>, <c>bool</c>, <c>null</c>.
/// </summary>
internal static class PeerCanonicalJson
{
    internal const int MaxBytes = 256 * 1024;
    internal const int MaxDepth = 32;
    internal const int MaxKeyLength = 64;
    internal const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Parses strict JSON (no comments, no trailing commas, one value). Returns false when the text is not valid JSON
    /// (<paramref name="nonCanonical"/> is then true only for over-size / over-depth input). Returns true with the tree when
    /// it is valid JSON; <paramref name="nonCanonical"/> tells whether it also breaks a canonical-form rule.
    /// </summary>
    internal static bool TryParse(ReadOnlySpan<byte> utf8, out object? root, out bool nonCanonical)
    {
        root = null;
        nonCanonical = false;
        if (utf8.Length > MaxBytes)
        {
            nonCanonical = true;
            return false;
        }

        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = MaxDepth + 8 });
        var flags = new Flags();
        try
        {
            if (!reader.Read())
            {
                return false;
            }

            var value = ReadValue(ref reader, 1, flags);
            if (reader.Read())
            {
                return false;
            }

            root = value;
            nonCanonical = flags.NonCanonical;
            return true;
        }
        catch (DepthExceededException)
        {
            root = null;
            nonCanonical = true;
            return false;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Strict UTF-8 conversion; null when the text holds a lone surrogate.</summary>
    internal static byte[]? TryEncode(string text)
    {
        try
        {
            return StrictUtf8.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Canonical UTF-8 bytes of a tree produced by <see cref="TryParse"/> or built with the same node types.</summary>
    internal static byte[] Serialize(object? node)
    {
        var builder = new StringBuilder();
        Write(builder, node);
        return StrictUtf8.GetBytes(builder.ToString());
    }

    private static void Write(StringBuilder builder, object? node)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case bool b:
                builder.Append(b ? "true" : "false");
                break;
            case long l:
                builder.Append(l.ToString(CultureInfo.InvariantCulture));
                break;
            case string s:
                WriteString(builder, s);
                break;
            case SortedDictionary<string, object?> obj:
                builder.Append('{');
                var first = true;
                foreach (var (key, value) in obj)
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    WriteString(builder, key);
                    builder.Append(':');
                    Write(builder, value);
                }

                builder.Append('}');
                break;
            case List<object?> array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Write(builder, array[i]);
                }

                builder.Append(']');
                break;
            default:
                throw new ArgumentException("Unsupported canonical JSON node.", nameof(node));
        }
    }

    private static void WriteString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case < ' ':
                    builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        builder.Append('"');
    }

    private static object? ReadValue(ref Utf8JsonReader reader, int depth, Flags flags)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                return ReadObject(ref reader, depth, flags);
            case JsonTokenType.StartArray:
                return ReadArray(ref reader, depth, flags);
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.True:
                return true;
            case JsonTokenType.False:
                return false;
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                if (TryReadInteger(reader.ValueSpan, out var number))
                {
                    return number;
                }

                flags.NonCanonical = true;
                return null;
            default:
                throw new JsonException();
        }
    }

    private static SortedDictionary<string, object?> ReadObject(ref Utf8JsonReader reader, int depth, Flags flags)
    {
        if (depth > MaxDepth)
        {
            throw new DepthExceededException();
        }

        var result = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException();
            }

            var key = reader.GetString()!;
            if (!IsCanonicalKey(key))
            {
                flags.NonCanonical = true;
            }

            if (!reader.Read())
            {
                throw new JsonException();
            }

            var value = ReadValue(ref reader, depth + 1, flags);
            if (!result.TryAdd(key, value))
            {
                flags.NonCanonical = true;
            }
        }

        throw new JsonException();
    }

    private static List<object?> ReadArray(ref Utf8JsonReader reader, int depth, Flags flags)
    {
        if (depth > MaxDepth)
        {
            throw new DepthExceededException();
        }

        var result = new List<object?>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return result;
            }

            result.Add(ReadValue(ref reader, depth + 1, flags));
        }

        throw new JsonException();
    }

    /// <summary>Keys are 1..64 ASCII characters from <c>[A-Za-z0-9_.-]</c>.</summary>
    private static bool IsCanonicalKey(string key)
    {
        if (key.Length is 0 or > MaxKeyLength)
        {
            return false;
        }

        foreach (var c in key)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Plain decimal integer (no fraction, exponent, leading zero or "-0") within ±(2^53-1).</summary>
    private static bool TryReadInteger(ReadOnlySpan<byte> raw, out long value)
    {
        value = 0;
        var digits = raw.Length > 0 && raw[0] == (byte)'-' ? raw[1..] : raw;
        if (digits.Length is 0 or > 16)
        {
            return false;
        }

        foreach (var b in digits)
        {
            if (b is < (byte)'0' or > (byte)'9')
            {
                return false;
            }
        }

        if (digits[0] == (byte)'0' && (digits.Length > 1 || raw.Length != digits.Length))
        {
            return false; // leading zero is invalid JSON anyway; "-0" is refused on purpose
        }

        if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        return value is >= -MaxSafeInteger and <= MaxSafeInteger;
    }

    private sealed class Flags
    {
        public bool NonCanonical { get; set; }
    }

    private sealed class DepthExceededException : Exception;
}
