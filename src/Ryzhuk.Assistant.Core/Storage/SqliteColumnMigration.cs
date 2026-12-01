using Microsoft.Data.Sqlite;

namespace Ryzhuk.Assistant.Core.Storage;

/// <summary>Additive column migration for stores whose table may have been created by an older schema (no data is rewritten).</summary>
internal static class SqliteColumnMigration
{
    /// <summary>Adds <paramref name="column"/> when missing. Table, column and type are code constants, never input.</summary>
    public static void AddColumnIfMissing(SqliteConnection connection, string table, string column, string columnType)
    {
        if (!IsPlainIdentifier(table) || !IsPlainIdentifier(column) || !IsPlainIdentifier(columnType))
        {
            throw new ArgumentException("migration identifiers must be plain word characters");
        }

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column;";
            check.Parameters.AddWithValue("$table", table);
            check.Parameters.AddWithValue("$column", column);
            if (Convert.ToInt64(check.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
        }

        try
        {
            using var alter = connection.CreateCommand();
#pragma warning disable CA2100 // identifiers are code constants validated by IsPlainIdentifier; SQLite cannot parameterize DDL
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {columnType};";
#pragma warning restore CA2100
            alter.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // Another store instance migrated between the check and the ALTER.
        }
    }

    private static bool IsPlainIdentifier(string value) => value.Length > 0 && value.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_');
}
