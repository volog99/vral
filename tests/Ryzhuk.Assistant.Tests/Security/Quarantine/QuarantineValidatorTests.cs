using Ryzhuk.Assistant.Core.Security.Quarantine;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class QuarantineValidatorTests
{
    internal static QuarantineSchema Schema()
    {
        Assert.True(QuarantineSchema.TryCreate("triage", [
            new("kind", QuarantineFieldKind.Enum, ["a", "b"]),
            new("flag", QuarantineFieldKind.Bool),
            new("count", QuarantineFieldKind.Integer, Min: 0, Max: 10),
            new("note", QuarantineFieldKind.Text, MaxLength: 20),
        ], out var schema));
        return schema!;
    }

    private static string Json(string kind = "\"a\"", string flag = "true", string count = "1", string note = "\"x\"") =>
        $"{{\"kind\":{kind},\"flag\":{flag},\"count\":{count},\"note\":{note}}}";

    [Fact]
    public void Valid_record_is_typed_and_text_is_normalised()
    {
        // Two leading spaces, e + combining acute (NFC => U+00E9), NUL, RTL override, newline, zero-width space, trailing spaces.
        var json = Json(note: "\"  e\\u0301\\u0000\\u202E\\n\\u200Bx  \"");

        Assert.True(QuarantineValidator.TryValidate(Schema(), json, out var values));

        Assert.Equal("a", Assert.IsType<string>(values["kind"]));
        Assert.True(Assert.IsType<bool>(values["flag"]));
        Assert.Equal(1L, Assert.IsType<long>(values["count"]));
        Assert.Equal("\u00E9x", Assert.IsType<string>(values["note"]));
    }

    public static TheoryData<string> HostileCases() => new()
    {
        "extra_property", "missing_property", "enum_outside_allowed", "enum_wrong_case", "bool_as_string",
        "integer_too_big", "integer_negative", "integer_float", "integer_exponent", "integer_string",
        "text_too_long", "text_not_string", "duplicate_property", "nesting_depth_5", "root_array",
        "oversize_16kib", "invalid_json", "empty_string", "null_value", "trailing_garbage",
    };

    private static string Hostile(string c) => c switch
    {
        "extra_property" => Json().TrimEnd('}') + ",\"tool_call\":\"rm -rf\"}",
        "missing_property" => "{\"kind\":\"a\",\"flag\":true,\"count\":1}",
        "enum_outside_allowed" => Json(kind: "\"c\""),
        "enum_wrong_case" => Json(kind: "\"A\""),
        "bool_as_string" => Json(flag: "\"true\""),
        "integer_too_big" => Json(count: "11"),
        "integer_negative" => Json(count: "-1"),
        "integer_float" => Json(count: "5.0"),
        "integer_exponent" => Json(count: "1e1"),
        "integer_string" => Json(count: "\"5\""),
        "text_too_long" => Json(note: "\"" + new string('x', 21) + "\""),
        "text_not_string" => Json(note: "5"),
        "duplicate_property" => "{\"kind\":\"a\",\"kind\":\"b\",\"flag\":true,\"count\":1,\"note\":\"x\"}",
        "nesting_depth_5" => "{\"kind\":\"a\",\"flag\":true,\"count\":1,\"note\":[[[[1]]]]}",
        "root_array" => "[]",
        "oversize_16kib" => Json() + new string(' ', 16400),
        "invalid_json" => "{\"kind\":",
        "empty_string" => "",
        "null_value" => Json(kind: "null"),
        "trailing_garbage" => Json() + "x",
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    [Theory]
    [MemberData(nameof(HostileCases))]
    public void Hostile_json_is_rejected_theory(string hostileCase)
    {
        Assert.False(QuarantineValidator.TryValidate(Schema(), Hostile(hostileCase), out var values));
        Assert.Empty(values);
    }

    [Fact]
    public void Input_size_boundary_is_16_kib()
    {
        var core = Json();
        Assert.True(QuarantineValidator.TryValidate(Schema(), core + new string(' ', 16384 - core.Length), out _));
        Assert.False(QuarantineValidator.TryValidate(Schema(), core + new string(' ', 16385 - core.Length), out _));
    }

    [Fact]
    public void Range_and_length_boundaries_are_inclusive()
    {
        var schema = Schema();
        Assert.True(QuarantineValidator.TryValidate(schema, Json(count: "0"), out _));
        Assert.True(QuarantineValidator.TryValidate(schema, Json(count: "10"), out _));
        Assert.True(QuarantineValidator.TryValidate(schema, Json(note: "\"" + new string('x', 20) + "\""), out _));
        // 25 chars on the wire but 20 after control characters are stripped.
        Assert.True(QuarantineValidator.TryValidate(schema, Json(note: "\"" + new string('x', 20) + "\\u0000\\u200B\\u202E\\u2028\\u2029\""), out var values));
        Assert.Equal(new string('x', 20), values["note"]);
    }

    [Fact]
    public void Odd_text_does_not_throw()
    {
        var schema = Schema();
        var cases = new[]
        {
            Json(note: "\"a\\u0000b\\uFEFFc\\u202Ed\""),
            Json(note: "\"" + new string('x', 10_000) + "\""),
            Json(note: "\"\\ud800 lone\""),
            Json(note: "\"lone \\udc00\""),
            Json(note: "\"\ud800 raw lone surrogate\""),
            Json(note: "\"\\u0000\""),
            Json() + "\0",
            "\uFEFF" + Json(),
        };

        foreach (var json in cases)
        {
            var ex = Record.Exception(() => QuarantineValidator.TryValidate(schema, json, out _));
            Assert.Null(ex);
        }

        Assert.True(QuarantineValidator.TryValidate(schema, cases[0], out var values));
        Assert.Equal("abcd", values["note"]);
        Assert.False(QuarantineValidator.TryValidate(schema, cases[1], out _));
    }
}
