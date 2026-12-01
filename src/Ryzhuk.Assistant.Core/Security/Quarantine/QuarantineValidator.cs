using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>
/// Strict validator for the quarantined extractor's JSON answer: exact property set, no coercion,
/// bounded size and depth, Text normalised. Never throws on hostile input.
/// </summary>
public static class QuarantineValidator
{
    private const int MaxJsonChars = 16 * 1024;
    private const int MaxDepth = 4;

    private static readonly IReadOnlyDictionary<string, object> None = new Dictionary<string, object>();

    public static bool TryValidate(QuarantineSchema schema, string json, out IReadOnlyDictionary<string, object> values)
    {
        values = None;
        if (schema is null || string.IsNullOrEmpty(json) || json.Length > MaxJsonChars)
        {
            return false;
        }

        try
        {
            if (Encoding.UTF8.GetByteCount(json) > MaxJsonChars)
            {
                return false;
            }

            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var result = ReadObject(schema, document.RootElement);
            if (result is null)
            {
                return false;
            }

            values = result;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return false;
        }
    }

    private static Dictionary<string, object>? ReadObject(QuarantineSchema schema, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fields = schema.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            // Unknown or duplicate property names (escapes already decoded by Name) are refused.
            if (!fields.TryGetValue(property.Name, out var field) || result.ContainsKey(property.Name))
            {
                return null;
            }

            var value = ReadValue(field, property.Value);
            if (value is null)
            {
                return null;
            }

            result[property.Name] = value;
        }

        return result.Count == fields.Count ? result : null;
    }

    private static object? ReadValue(QuarantineField field, JsonElement element)
    {
        switch (field.Kind)
        {
            case QuarantineFieldKind.Enum:
                var token = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
                return token is not null && field.Allowed!.Contains(token, StringComparer.Ordinal) ? token : null;
            case QuarantineFieldKind.Bool:
                return element.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
            case QuarantineFieldKind.Integer:
                return element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var number) && number >= field.Min && number <= field.Max
                    ? number
                    : null;
            default:
                if (element.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var text = NormaliseText(element.GetString()!);
                return text.Length <= field.MaxLength ? text : null;
        }
    }

    /// <summary>Drops control, format and line/paragraph separator characters (NUL, BOM, bidi overrides, U+2028/2029), then NFC and trim.</summary>
    internal static string NormaliseText(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                continue;
            }

            builder.Append(rune.ToString());
        }

        // string.Normalize is a no-op under InvariantGlobalization, so CanonicalComposition guarantees the common NFC pairs.
        return CanonicalComposition.Compose(builder.ToString().Normalize(NormalizationForm.FormC)).Trim();
    }
}
