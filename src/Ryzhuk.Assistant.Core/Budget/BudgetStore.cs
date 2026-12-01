using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Budget;

/// <summary>
/// The budget (TASK-042a) in the shared <c>assistant.db</c>: same pattern as <c>MemoryStore</c> (one connection per call, WAL,
/// <see cref="SqliteConnectionFactory"/>, <c>CREATE TABLE IF NOT EXISTS</c>). Money is integer cents. The settings are a single
/// row seeded with <see cref="BudgetSettings.Default"/> the first time; it is only ever replaced as a whole, in one statement.
/// </summary>
public sealed class BudgetStore
{
    private const string SelectEntries = "SELECT id, kind, amount_cents, recurrence, date, description, project, category, created_at FROM budget_entries";
    private const string DateFormat = "yyyy-MM-dd";

    private readonly string _connectionString;

    public BudgetStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewEntryId() => "bud-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public BudgetSettings GetSettings()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT capital_cents, mode, per_operation_cents, per_day_cents, per_month_cents, project_limits_json, target_name, target_cents FROM budget_settings WHERE id = 1";
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException("budget_settings row missing");
        }

        // A stored mode this build does not know is read as the most restrictive one that still lets the owner decide.
        var mode = BudgetMoney.TryParseMode(reader.GetString(1), out var parsed) ? parsed : SpendMode.AskAlways;
        var projects = JsonSerializer.Deserialize<Dictionary<string, long>>(reader.GetString(5)) ?? [];
        return new BudgetSettings(
            reader.GetInt64(0),
            mode,
            new BudgetLimits(
                reader.IsDBNull(2) ? null : reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                new Dictionary<string, long>(projects, StringComparer.OrdinalIgnoreCase)),
            reader.GetString(6),
            reader.GetInt64(7));
    }

    /// <param name="beforeCommit">Runs inside the transaction after the write (the allow audit): when it throws, nothing was stored.</param>
    public void SaveSettings(BudgetSettings settings, DateTimeOffset updatedAt, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE budget_settings SET
                capital_cents = $capital, mode = $mode,
                per_operation_cents = $perOperation, per_day_cents = $perDay, per_month_cents = $perMonth,
                project_limits_json = $projects, target_name = $targetName, target_cents = $target, updated_at = $updated
            WHERE id = 1
            """;
        command.Parameters.AddWithValue("$capital", settings.CapitalCents);
        command.Parameters.AddWithValue("$mode", BudgetMoney.ModeName(settings.Mode));
        command.Parameters.AddWithValue("$perOperation", (object?)settings.Limits.PerOperationCents ?? DBNull.Value);
        command.Parameters.AddWithValue("$perDay", (object?)settings.Limits.PerDayCents ?? DBNull.Value);
        command.Parameters.AddWithValue("$perMonth", (object?)settings.Limits.PerMonthCents ?? DBNull.Value);
        command.Parameters.AddWithValue("$projects", JsonSerializer.Serialize(settings.Limits.PerProjectMonthCents));
        command.Parameters.AddWithValue("$targetName", settings.TargetName);
        command.Parameters.AddWithValue("$target", settings.TargetCents);
        command.Parameters.AddWithValue("$updated", updatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        beforeCommit?.Invoke();
        transaction.Commit();
    }

    /// <param name="beforeCommit">Runs inside the transaction after the write (the allow audit): when it throws, nothing was stored.</param>
    public void Insert(BudgetEntry entry, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO budget_entries (id, kind, amount_cents, recurrence, date, description, project, category, created_at)
            VALUES ($id, $kind, $amount, $recurrence, $date, $description, $project, $category, $created)
            """;
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$kind", entry.Kind);
        command.Parameters.AddWithValue("$amount", entry.AmountCents);
        command.Parameters.AddWithValue("$recurrence", entry.Recurrence);
        command.Parameters.AddWithValue("$date", entry.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$description", entry.Description);
        command.Parameters.AddWithValue("$project", (object?)entry.Project ?? DBNull.Value);
        command.Parameters.AddWithValue("$category", (object?)entry.Category ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", entry.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        beforeCommit?.Invoke();
        transaction.Commit();
    }

    public BudgetEntry? Get(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectEntries + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>Deletes one entry; false when it does not exist (then <paramref name="beforeCommit"/> does not run).</summary>
    /// <param name="beforeCommit">Runs inside the transaction after the delete (the allow audit): when it throws, the entry is still stored.</param>
    public bool Delete(string id, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM budget_entries WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        beforeCommit?.Invoke();
        transaction.Commit();
        return true;
    }

    /// <summary>Every entry, newest first. The sums need all of them; the panel shows only the head.</summary>
    public IReadOnlyList<BudgetEntry> List()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectEntries + " ORDER BY date DESC, created_at DESC, id ASC";
        using var reader = command.ExecuteReader();
        var entries = new List<BudgetEntry>();
        while (reader.Read())
        {
            entries.Add(Read(reader));
        }

        return entries;
    }

    private static BudgetEntry Read(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetInt64(2),
        reader.GetString(3),
        DateOnly.ParseExact(reader.GetString(4), DateFormat, CultureInfo.InvariantCulture),
        reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS budget_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                capital_cents INTEGER NOT NULL,
                mode TEXT NOT NULL,
                per_operation_cents INTEGER,
                per_day_cents INTEGER,
                per_month_cents INTEGER,
                project_limits_json TEXT NOT NULL,
                target_name TEXT NOT NULL,
                target_cents INTEGER NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS budget_entries (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                amount_cents INTEGER NOT NULL,
                recurrence TEXT NOT NULL,
                date TEXT NOT NULL,
                description TEXT NOT NULL,
                project TEXT,
                category TEXT,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_budget_entries_date ON budget_entries (date);
            """;
        command.ExecuteNonQuery();

        // The seeded defaults go in once; INSERT OR IGNORE keeps whatever the owner has set on every later start.
        using var seed = connection.CreateCommand();
        seed.CommandText = """
            INSERT OR IGNORE INTO budget_settings
                (id, capital_cents, mode, per_operation_cents, per_day_cents, per_month_cents, project_limits_json, target_name, target_cents, updated_at)
            VALUES (1, $capital, $mode, 0, 0, 0, '{}', $targetName, 0, $updated)
            """;
        seed.Parameters.AddWithValue("$capital", BudgetSettings.Default.CapitalCents);
        seed.Parameters.AddWithValue("$mode", BudgetMoney.ModeName(BudgetSettings.Default.Mode));
        seed.Parameters.AddWithValue("$targetName", BudgetSettings.Default.TargetName);
        seed.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        seed.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
