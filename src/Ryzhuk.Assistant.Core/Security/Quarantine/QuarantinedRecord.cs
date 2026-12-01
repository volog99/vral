using System.Globalization;

namespace Ryzhuk.Assistant.Core.Security.Quarantine;

/// <summary>
/// A validated extractor answer: Enum/Bool/Integer values stay typed (bounded by the schema), Text values live only in
/// the <see cref="QuarantinedVault"/> and are referenced by handle. The planner sees only <see cref="RenderForPlanner"/>.
/// </summary>
public sealed record QuarantinedRecord(
    string Schema,
    string Source,
    IReadOnlyDictionary<string, object> Typed,
    IReadOnlyDictionary<string, string> TextHandles)
{
    /// <summary>Splits a validated answer: typed values are kept, Text values are moved into <paramref name="vault"/>.</summary>
    public static QuarantinedRecord From(
        QuarantineSchema schema,
        IReadOnlyDictionary<string, object> validated,
        string source,
        QuarantinedVault vault)
    {
        var typed = new Dictionary<string, object>(StringComparer.Ordinal);
        var handles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in schema.Fields)
        {
            var value = validated[field.Name];
            if (field.Kind == QuarantineFieldKind.Text)
            {
                handles[field.Name] = vault.Put(field.Name, (string)value, source);
            }
            else
            {
                typed[field.Name] = value;
            }
        }

        return new QuarantinedRecord(schema.Name, source, typed, handles);
    }

    /// <summary>Stable <c>field=value</c> pairs for the planner (typed values first, then text handles); Text appears only as <c>&lt;untrusted:HANDLE&gt;</c>.</summary>
    public string RenderForPlanner()
    {
        var parts = new List<string>(Typed.Count + TextHandles.Count);
        foreach (var (name, value) in Typed)
        {
            parts.Add(name + "=" + Format(value));
        }

        foreach (var (name, handle) in TextHandles)
        {
            parts.Add($"{name}=<untrusted:{handle}>");
        }

        return string.Join("; ", parts);
    }

    /// <summary>Names the schema only: typed values and handles are never printed.</summary>
    public override string ToString() => $"QuarantinedRecord(Schema={Schema})";

    private static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
