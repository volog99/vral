using System.Text.Json;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Security.Quarantine;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class QuarantineSchemaTests
{
    private static QuarantineField Flag(string name = "flag") => new(name, QuarantineFieldKind.Bool);

    private static List<QuarantineField> Fields(int count) =>
        Enumerable.Range(0, count).Select(i => Flag($"f{i}")).ToList();

    private static QuarantineField EnumField(int values) =>
        new("kind", QuarantineFieldKind.Enum, Enumerable.Range(0, values).Select(i => $"v{i}").ToList());

    public static TheoryData<string> BadCases() => new()
    {
        "zero_fields", "seventeen_fields", "uppercase_name", "leading_digit_name", "empty_name", "name_33_chars",
        "duplicate_names", "enum_without_allowed", "enum_empty_allowed", "enum_33_values", "enum_bad_value",
        "enum_value_33_chars", "text_maxlength_0", "text_maxlength_501", "integer_min_gt_max", "bad_schema_name",
    };

    private static (string Name, IReadOnlyList<QuarantineField> Fields) Build(string c) => c switch
    {
        "zero_fields" => ("s", []),
        "seventeen_fields" => ("s", Fields(17)),
        "uppercase_name" => ("s", [Flag("Flag")]),
        "leading_digit_name" => ("s", [Flag("1flag")]),
        "empty_name" => ("s", [Flag("")]),
        "name_33_chars" => ("s", [Flag("a" + new string('b', 32))]),
        "duplicate_names" => ("s", [Flag("a"), Flag("a")]),
        "enum_without_allowed" => ("s", [new("kind", QuarantineFieldKind.Enum)]),
        "enum_empty_allowed" => ("s", [EnumField(0)]),
        "enum_33_values" => ("s", [EnumField(33)]),
        "enum_bad_value" => ("s", [new("kind", QuarantineFieldKind.Enum, ["Ok Value"])]),
        "enum_value_33_chars" => ("s", [new("kind", QuarantineFieldKind.Enum, [new string('a', 33)])]),
        "text_maxlength_0" => ("s", [new("note", QuarantineFieldKind.Text, MaxLength: 0)]),
        "text_maxlength_501" => ("s", [new("note", QuarantineFieldKind.Text, MaxLength: 501)]),
        "integer_min_gt_max" => ("s", [new("n", QuarantineFieldKind.Integer, Min: 5, Max: 4)]),
        "bad_schema_name" => ("Bad Name", [Flag()]),
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    [Theory]
    [MemberData(nameof(BadCases))]
    public void Invalid_schemas_are_refused(string badCase)
    {
        var (name, fields) = Build(badCase);

        Assert.False(QuarantineSchema.TryCreate(name, fields, out var schema));
        Assert.Null(schema);
    }

    [Fact]
    public void Schemas_at_the_real_caps_are_accepted()
    {
        Assert.True(QuarantineSchema.TryCreate("s", Fields(16), out _));
        Assert.True(QuarantineSchema.TryCreate("s", Fields(1), out _));
        Assert.True(QuarantineSchema.TryCreate("s", [EnumField(32)], out _));
        Assert.True(QuarantineSchema.TryCreate("s", [new("note", QuarantineFieldKind.Text, MaxLength: 500)], out _));
        Assert.True(QuarantineSchema.TryCreate("s", [new("note", QuarantineFieldKind.Text, MaxLength: 1)], out _));
        Assert.True(QuarantineSchema.TryCreate("s", [new("n", QuarantineFieldKind.Integer, Min: 4, Max: 4)], out _));
        Assert.True(QuarantineSchema.TryCreate("s", [Flag("a" + new string('b', 31))], out _));
    }

    [Fact]
    public void Json_schema_forbids_extra_properties()
    {
        Assert.True(QuarantineSchema.TryCreate("triage", [
            new("kind", QuarantineFieldKind.Enum, ["spam", "ok"]),
            new("flag", QuarantineFieldKind.Bool),
            new("count", QuarantineFieldKind.Integer, Min: 0, Max: 10),
            new("note", QuarantineFieldKind.Text, MaxLength: 40),
        ], out var schema));

        var structured = StructuredOutputSchema.FromJson(schema!.Name, schema.ToJsonSchema());
        var root = structured.Schema;

        Assert.Equal("object", root.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.False, root.GetProperty("additionalProperties").ValueKind);
        Assert.Equal(["kind", "flag", "count", "note"], root.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray());
        var props = root.GetProperty("properties");
        Assert.Equal(["spam", "ok"], props.GetProperty("kind").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("boolean", props.GetProperty("flag").GetProperty("type").GetString());
        Assert.Equal(10, props.GetProperty("count").GetProperty("maximum").GetInt64());
        Assert.Equal(40, props.GetProperty("note").GetProperty("maxLength").GetInt32());
    }
}
