using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Summary;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>FEATP1B: the owner feedback per action card type. Real SQLite in a temp directory.</summary>
public sealed class CardFeedbackStoreTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-cardfb-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;

    public CardFeedbackStoreTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void CardFeedbackStore_upserts_one_row_per_type()
    {
        var store = new CardFeedbackStore(_paths);

        store.Set(ActionCardType.GoalStalled, CardFeedbackValues.NotUseful, At);
        store.Set(ActionCardType.BudgetNearCap, CardFeedbackValues.Hide, At);
        var last = store.Set(ActionCardType.GoalStalled, CardFeedbackValues.Useful, At.AddHours(1));

        var rows = store.List();
        Assert.True(rows.Count == 2, "expected one row per type, observed " + rows.Count);
        Assert.Equal(new[] { "budget_near_cap", "goal_stalled" }, rows.Select(r => ActionCardTypeNames.ToWire(r.Type)).ToArray());
        var stalled = rows.Single(r => r.Type == ActionCardType.GoalStalled);
        Assert.Equal(CardFeedbackValues.Useful, stalled.Value);
        Assert.Equal(last.UpdatedAt, stalled.UpdatedAt);
        Assert.Equal(At.AddHours(1), DateTimeOffset.Parse(stalled.UpdatedAt, System.Globalization.CultureInfo.InvariantCulture));
        // A second store over the same file sees the same rows (persisted, not cached).
        Assert.Equal(2, new CardFeedbackStore(_paths).List().Count);
    }

    [Fact]
    public void CardFeedbackStore_uses_connection_factory()
    {
        var store = new CardFeedbackStore(_paths);
        store.Set(ActionCardType.GoalStalled, CardFeedbackValues.Hide, At);
        _ = store.List();

        // SqliteConnectionFactory.Open sets WAL (persistent in the file); a bare connection leaves the default rollback journal.
        using var probe = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        probe.Open();
        using var command = probe.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void CardFeedbackStore_count_matches_known_rows_and_reset()
    {
        var store = new CardFeedbackStore(_paths);
        Assert.Equal(0, store.Count());
        store.Set(ActionCardType.GoalStalled, CardFeedbackValues.Hide, At);
        store.Set(ActionCardType.BudgetNearCap, CardFeedbackValues.Useful, At);
        Assert.Equal(2, store.Count());
        Assert.Equal(2, store.Reset());
        Assert.Equal(0, store.Count());
    }

    [Fact]
    public void CardFeedbackStore_ignores_malformed_rows()
    {
        var store = new CardFeedbackStore(_paths);
        store.Set(ActionCardType.GoalStalled, CardFeedbackValues.Hide, At);
        Insert("no_such_type", CardFeedbackValues.Useful);
        Insert("approvals_waiting", "boh");
        Insert("goal_deadline_soon\0", CardFeedbackValues.Useful);
        Insert("budget_near_cap", new string('x', 10_000));

        var rows = store.List();

        var observed = string.Join(" | ", rows.Select(r => r.Type + ":" + r.Value));
        Assert.True(rows.Count == 1, "expected only the valid row, observed: " + observed);
        Assert.Equal((ActionCardType.GoalStalled, CardFeedbackValues.Hide), (rows[0].Type, rows[0].Value));
    }

    [Fact]
    public void CardFeedbackStore_reset_returns_removed_count()
    {
        var store = new CardFeedbackStore(_paths);
        Assert.Equal(0, store.Reset());
        store.Set(ActionCardType.GoalStalled, CardFeedbackValues.Hide, At);
        store.Set(ActionCardType.ApprovalsWaiting, CardFeedbackValues.Useful, At);

        Assert.Equal(2, store.Reset());

        Assert.Empty(store.List());
        Assert.Equal(0, store.Reset());
    }

    [Fact]
    public void CardFeedbackStore_stores_no_card_text_columns()
    {
        _ = new CardFeedbackStore(_paths);

        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(summary_card_feedback);";
        var columns = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                columns.Add(reader.GetString(1));
            }
        }

        Assert.Equal(new[] { "type", "updated_at", "value" }, columns.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void CardFeedbackStore_refuses_an_unknown_value_and_stores_nothing()
    {
        var store = new CardFeedbackStore(_paths);

        Assert.Throws<ArgumentException>(() => store.Set(ActionCardType.GoalStalled, "boh", At));
        Assert.Throws<ArgumentException>(() => store.Set(ActionCardType.GoalStalled, string.Empty, At));
        Assert.ThrowsAny<ArgumentException>(() => store.Set((ActionCardType)99, CardFeedbackValues.Hide, At));

        Assert.Empty(store.List());
    }

    [Theory]
    [InlineData("goal_deadline_soon", ActionCardType.GoalDeadlineSoon)]
    [InlineData("approvals_waiting", ActionCardType.ApprovalsWaiting)]
    [InlineData("budget_near_cap", ActionCardType.BudgetNearCap)]
    [InlineData("goal_stalled", ActionCardType.GoalStalled)]
    [InlineData("drift", ActionCardType.Drift)]
    public void TypeNames_parse_the_wire_names(string wire, ActionCardType expected)
    {
        Assert.True(ActionCardTypeNames.TryParse(wire, out var type));
        Assert.Equal(expected, type);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("GOAL_STALLED")]
    [InlineData("goal_stalled ")]
    [InlineData("goal_stalled\0")]
    [InlineData("1")]
    public void TypeNames_refuse_anything_else(string? wire)
    {
        Assert.False(ActionCardTypeNames.TryParse(wire, out _));
    }

    private void Insert(string type, string value)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO summary_card_feedback (type, value, updated_at) VALUES ($t, $v, $u);";
        command.Parameters.AddWithValue("$t", type);
        command.Parameters.AddWithValue("$v", value);
        command.Parameters.AddWithValue("$u", At.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }
}
