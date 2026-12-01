using System.Buffers;
using System.Text;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Api.Trust;

/// <summary>
/// Finds a JSON object with two properties of the same name (TRUST11B3FIX). The approved text binds the raw body, which keeps duplicate keys, while the
/// handlers bind it with <see cref="RyzhukJson.Options"/> and take the last one: a body that shows one value and applies another must be refused.
/// The comparison follows the project options (case-insensitive when they are); names are compared after JSON unescaping, so an escaped name counts.
/// A malformed document is not this class's business: it answers false and leaves the error to the handler.
/// </summary>
internal static class JsonDuplicateKeys
{
    private const int DefaultMaxDepth = 64;
    private const string RawPrefix = "\u0000raw:";
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static bool Has(string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var start = bytes.AsSpan().StartsWith(Bom) ? Bom.Length : 0;
        var maxDepth = RyzhukJson.Options.MaxDepth > 0 ? RyzhukJson.Options.MaxDepth : DefaultMaxDepth;
        var comparer = RyzhukJson.Options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var reader = new Utf8JsonReader(bytes.AsSpan(start), new JsonReaderOptions { MaxDepth = maxDepth });
        var objects = new Stack<HashSet<string>?>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        objects.Push(new HashSet<string>(comparer));
                        break;
                    case JsonTokenType.StartArray:
                        objects.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        objects.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        if (!objects.Peek()!.Add(NameKey(ref reader)))
                        {
                            return true;
                        }

                        break;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// The comparison key of a property name. A name with a lone surrogate escape cannot be decoded, yet the handler skips such a member and applies a
    /// later duplicate, so the scan must go on: the name becomes a key from its raw bytes behind a NUL marker. Such a name can never match a property of
    /// the handler, so only two identical raw names count as a duplicate (a decoded name that spells the marker would only over-refuse).
    /// </summary>
    private static string NameKey(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            var raw = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray();
            return RawPrefix + Convert.ToHexString(raw);
        }
    }
}
