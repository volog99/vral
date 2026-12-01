using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Storage;

/// <summary>OPS2c F4: the table/column/type text of the additive migrations (EnsureColumn) is validated before it is put in DDL.</summary>
public sealed class SqlSchemaNamesTests
{
    [Theory]
    [InlineData("coding_tasks")]
    [InlineData("origin_channel")]
    [InlineData("_x1")]
    public void Identifier_accepts_plain_names(string name) => Assert.Equal(name, SqlSchemaNames.Identifier(name));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    [InlineData("a;DROP TABLE x")]
    [InlineData("a'--")]
    [InlineData("a\"b")]
    [InlineData("1abc")]
    [InlineData("a-b")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("caff\u00E8")]
    [InlineData("a\u202Eb")]
    public void Identifier_rejects_anything_that_is_not_a_plain_ascii_name(string name) =>
        Assert.Throws<ArgumentException>(() => SqlSchemaNames.Identifier(name));

    [Fact]
    public void Identifier_rejects_null_and_overlong_names()
    {
        Assert.Throws<ArgumentException>(() => SqlSchemaNames.Identifier(null!));
        Assert.Throws<ArgumentException>(() => SqlSchemaNames.Identifier(new string('a', 65)));
        Assert.Equal(new string('a', 64), SqlSchemaNames.Identifier(new string('a', 64)));
    }

    [Theory]
    [InlineData("TEXT")]
    [InlineData("TEXT NULL")]
    [InlineData("INTEGER")]
    [InlineData("INTEGER NOT NULL DEFAULT 0")]
    [InlineData("TEXT NOT NULL DEFAULT '[]'")]
    [InlineData("TEXT NOT NULL DEFAULT 'none'")]
    public void ColumnDefinition_accepts_the_shapes_the_stores_use(string definition) =>
        Assert.Equal(definition, SqlSchemaNames.ColumnDefinition(definition));

    [Theory]
    [InlineData("")]
    [InlineData("TEXT; DROP TABLE x")]
    [InlineData("TEXT DEFAULT 'a'' OR 1=1 --'")]
    [InlineData("TEXT DEFAULT (SELECT 1)")]
    [InlineData("TEXT\nNOT NULL")]
    [InlineData("TEXT DEFAULT 'x\0y'")]
    [InlineData("BLOB DEFAULT 'a' -- c")]
    public void ColumnDefinition_rejects_everything_else(string definition) =>
        Assert.Throws<ArgumentException>(() => SqlSchemaNames.ColumnDefinition(definition));
}
