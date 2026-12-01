using System.Text.RegularExpressions;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>
/// OPS2c F4 (CA2100): SQLite cannot bind a table, column or type as a parameter, so the additive migrations
/// (<c>EnsureColumn</c>) put those names into DDL text. Every such name goes through here first: today all callers pass
/// code constants, and this keeps it that way if one ever passes anything else (fail-closed: <see cref="ArgumentException"/>).
/// Values are never built into SQL text; they are always bound parameters.
/// </summary>
public static partial class SqlSchemaNames
{
    private const int MaxIdentifierLength = 64;

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();

    // TEXT|INTEGER|REAL|BLOB [NULL | NOT NULL] [DEFAULT <integer> | DEFAULT '<short literal without quotes>']
    [GeneratedRegex(@"^(TEXT|INTEGER|REAL|BLOB)( NOT NULL| NULL)?( DEFAULT (-?[0-9]{1,18}|'[A-Za-z0-9_\[\]]{0,32}'))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ColumnDefinitionPattern();

    /// <summary>A plain ASCII SQL identifier (letters, digits, underscore; not starting with a digit; at most 64 chars).</summary>
    public static string Identifier(string name)
    {
        if (name is null || name.Length is 0 or > MaxIdentifierLength || !IdentifierPattern().IsMatch(name))
        {
            throw new ArgumentException("Not a plain SQL identifier.", nameof(name));
        }

        return name;
    }

    /// <summary>The column type/constraint text of an <c>ALTER TABLE ... ADD COLUMN</c>: only the fixed shapes the stores use.</summary>
    public static string ColumnDefinition(string definition)
    {
        if (definition is null || definition.Length > 80 || !ColumnDefinitionPattern().IsMatch(definition))
        {
            throw new ArgumentException("Not an accepted column definition.", nameof(definition));
        }

        return definition;
    }
}
