using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>Kind of one quarantined field. Only <see cref="Text"/> carries free text, and it never reaches the planner.</summary>
public enum QuarantineFieldKind
{
    Enum,
    Bool,
    Integer,
    Text,
}

/// <summary>One field of a <see cref="QuarantineSchema"/>; the bounds apply to the kind that uses them.</summary>
public sealed record QuarantineField(
    string Name,
    QuarantineFieldKind Kind,
    IReadOnlyList<string>? Allowed = null,
    int MaxLength = 200,
    long Min = 0,
    long Max = 1000);

/// <summary>
/// Fixed, bounded shape the quarantined extractor must answer with (CaMeL-lite). Built only through
/// <see cref="TryCreate"/>, which enforces the caps, so every instance is already valid.
/// </summary>
public sealed partial record QuarantineSchema
{
    private QuarantineSchema(string name, IReadOnlyList<QuarantineField> fields)
    {
        Name = name;
        Fields = fields;
    }

    public string Name { get; }

    public IReadOnlyList<QuarantineField> Fields { get; }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex EnumValuePattern();

    /// <summary>Validates and builds a schema: 1..16 fields, unique lowercase names, bounded enums/text/integers.</summary>
    public static bool TryCreate(string name, IReadOnlyList<QuarantineField> fields, out QuarantineSchema? schema)
    {
        schema = null;
        if (name is null || fields is null || !IsName(name) || fields.Count is < 1 or > 16)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (field is null || !IsName(field.Name) || !seen.Add(field.Name) || !IsFieldValid(field))
            {
                return false;
            }
        }

        schema = new QuarantineSchema(name, fields.ToArray());
        return true;
    }

    /// <summary>JSON-schema text (object, additionalProperties false, every field required) for <c>StructuredOutputSchema.FromJson</c>.</summary>
    public string ToJsonSchema()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("type", "object");
            w.WriteBoolean("additionalProperties", false);
            w.WriteStartArray("required");
            foreach (var field in Fields)
            {
                w.WriteStringValue(field.Name);
            }

            w.WriteEndArray();
            w.WriteStartObject("properties");
            foreach (var field in Fields)
            {
                w.WriteStartObject(field.Name);
                switch (field.Kind)
                {
                    case QuarantineFieldKind.Enum:
                        w.WriteString("type", "string");
                        w.WriteStartArray("enum");
                        foreach (var value in field.Allowed!)
                        {
                            w.WriteStringValue(value);
                        }

                        w.WriteEndArray();
                        break;
                    case QuarantineFieldKind.Bool:
                        w.WriteString("type", "boolean");
                        break;
                    case QuarantineFieldKind.Integer:
                        w.WriteString("type", "integer");
                        w.WriteNumber("minimum", field.Min);
                        w.WriteNumber("maximum", field.Max);
                        break;
                    default:
                        w.WriteString("type", "string");
                        w.WriteNumber("maxLength", field.MaxLength);
                        break;
                }

                w.WriteEndObject();
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool IsName(string name) => NamePattern().IsMatch(name);

    private static bool IsFieldValid(QuarantineField field) => field.Kind switch
    {
        QuarantineFieldKind.Enum => field.Allowed is { Count: >= 1 and <= 32 } allowed
            && allowed.All(v => v is not null && EnumValuePattern().IsMatch(v))
            && allowed.Distinct(StringComparer.Ordinal).Count() == allowed.Count,
        QuarantineFieldKind.Bool => true,
        QuarantineFieldKind.Integer => field.Min <= field.Max,
        QuarantineFieldKind.Text => field.MaxLength is >= 1 and <= 500,
        _ => false,
    };
}
