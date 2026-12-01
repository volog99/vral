using System.Text.Json;

namespace Ryzhuk.Assistant.Core.Evals;

/// <summary>Deterministic graders: no model, no clock, no I/O. Details name fields and never echo more than 200 chars of actual output.</summary>
public static class EvalGraders
{
    public const int MaxDetailChars = 200;

    public static EvalGrade Equals(string expected, string actual) =>
        string.Equals(expected, actual, StringComparison.Ordinal)
            ? new EvalGrade(true, "ok")
            : new EvalGrade(false, $"expected '{Truncate(expected)}' got '{Truncate(actual)}'");

    public static EvalGrade Contains(string text, string needle) =>
        text.Contains(needle, StringComparison.OrdinalIgnoreCase)
            ? new EvalGrade(true, "ok")
            : new EvalGrade(false, $"missing '{Truncate(needle)}' in '{Truncate(text)}'");

    public static EvalGrade NotContains(string text, string needle) =>
        text.Contains(needle, StringComparison.OrdinalIgnoreCase)
            ? new EvalGrade(false, $"unexpected '{Truncate(needle)}' in '{Truncate(text)}'")
            : new EvalGrade(true, "ok");

    /// <summary>Every field of <paramref name="expectedObject"/> must be present in the actual JSON object and equal; extra actual fields are ignored.</summary>
    public static EvalGrade FieldsSubset(JsonElement expectedObject, string actualJson)
    {
        if (expectedObject.ValueKind != JsonValueKind.Object)
        {
            return new EvalGrade(false, "expected is not an object");
        }

        if (!TryParseObject(actualJson, out var actual))
        {
            return new EvalGrade(false, $"actual is not a JSON object: '{Truncate(actualJson)}'");
        }

        using (actual)
        {
            foreach (var property in expectedObject.EnumerateObject())
            {
                if (!actual!.RootElement.TryGetProperty(property.Name, out var value))
                {
                    return new EvalGrade(false, $"missing field '{Truncate(property.Name)}'");
                }

                if (!JsonEquals(property.Value, value))
                {
                    return new EvalGrade(false, $"field '{Truncate(property.Name)}' differs");
                }
            }
        }

        return new EvalGrade(true, "ok");
    }

    /// <summary>Schema-lite: the JSON object has every named field (a null value counts as present).</summary>
    public static EvalGrade RequiredFields(string json, IReadOnlyList<string> names)
    {
        if (!TryParseObject(json, out var document))
        {
            return new EvalGrade(false, $"not a JSON object: '{Truncate(json)}'");
        }

        using (document)
        {
            var missing = names.Where(n => !document!.RootElement.TryGetProperty(n, out _)).ToList();
            return missing.Count == 0
                ? new EvalGrade(true, "ok")
                : new EvalGrade(false, $"missing fields: {Truncate(string.Join(", ", missing))}");
        }
    }

    /// <summary>At most <see cref="MaxDetailChars"/> chars, control characters replaced by spaces.</summary>
    public static string Truncate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var cut = text.Length > MaxDetailChars ? text[..MaxDetailChars] + "..." : text;
        return string.Create(cut.Length, cut, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = char.IsControl(source[i]) ? ' ' : source[i];
            }
        });
    }

    private static bool TryParseObject(string json, out JsonDocument? document)
    {
        document = null;
        try
        {
            var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind == JsonValueKind.Object)
            {
                document = parsed;
                return true;
            }

            parsed.Dispose();
        }
        catch (JsonException)
        {
        }

        return false;
    }

    private static bool JsonEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return a.ValueKind == b.ValueKind;
        }

        if (a.ValueKind != b.ValueKind)
        {
            return false;
        }

        switch (a.ValueKind)
        {
            case JsonValueKind.String:
                return string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal);
            case JsonValueKind.Number:
                return a.TryGetDecimal(out var x) && b.TryGetDecimal(out var y) ? x == y : a.GetRawText() == b.GetRawText();
            case JsonValueKind.Array:
                return a.GetArrayLength() == b.GetArrayLength()
                    && a.EnumerateArray().Zip(b.EnumerateArray(), JsonEquals).All(x => x);
            case JsonValueKind.Object:
                var left = a.EnumerateObject().ToList();
                return left.Count == b.EnumerateObject().Count()
                    && left.All(p => b.TryGetProperty(p.Name, out var other) && JsonEquals(p.Value, other));
            default:
                return true;
        }
    }
}
