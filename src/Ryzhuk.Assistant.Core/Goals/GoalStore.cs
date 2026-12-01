using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Goals;

/// <summary>
/// Goals and their activities (TASK-041a) in the shared <c>assistant.db</c>: same pattern as <c>BudgetStore</c> (one connection per
/// call, WAL, <see cref="SqliteConnectionFactory"/>, <c>CREATE TABLE IF NOT EXISTS</c>). Every statement is parameterised. The
/// foreign keys cascade as a safety net; <see cref="DeleteTree"/> also deletes explicitly, in one transaction.
/// </summary>
public sealed class GoalStore
{
    private const string SelectGoals = "SELECT id, parent_id, title, metric, unit, target, current_value, criteria_json, status, deadline, created_at, updated_at FROM goals";
    private const string SelectActivities = "SELECT id, goal_id, title, status, depends_on_json, deadline, next_action, mission_id, created_at, updated_at FROM goal_activities";

    private readonly string _connectionString;

    public GoalStore(AssistantDataPaths paths)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabasePath }.ToString();
        EnsureSchema();
    }

    public static string NewGoalId() => "gol-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public static string NewActivityId() => "act-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public void InsertGoal(Goal goal)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO goals (id, parent_id, title, metric, unit, target, current_value, criteria_json, status, deadline, created_at, updated_at)
            VALUES ($id, $parent, $title, $metric, $unit, $target, $current, $criteria, $status, $deadline, $created, $updated)
            """;
        BindGoal(command, goal);
        command.ExecuteNonQuery();
    }

    /// <summary>Replaces every editable column of an existing goal; false when it does not exist.</summary>
    public bool ReplaceGoal(Goal goal)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE goals SET title = $title, metric = $metric, unit = $unit, target = $target, current_value = $current,
                criteria_json = $criteria, status = $status, deadline = $deadline, updated_at = $updated
            WHERE id = $id
            """;
        BindGoal(command, goal);
        return command.ExecuteNonQuery() > 0;
    }

    public Goal? GetGoal(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectGoals + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadGoal(reader) : null;
    }

    /// <summary>Every goal in creation order (insertion order breaks ties).</summary>
    public IReadOnlyList<Goal> ListGoals()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectGoals + " ORDER BY created_at, rowid";
        using var reader = command.ExecuteReader();
        var goals = new List<Goal>();
        while (reader.Read())
        {
            goals.Add(ReadGoal(reader));
        }

        return goals;
    }

    /// <summary>Deletes the given goals and all their activities in one transaction (all or nothing).</summary>
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The two statements are literals of this method; the goal id is a bound parameter.")]
    public void DeleteTree(IReadOnlyCollection<string> goalIds)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var table in new[] { "DELETE FROM goal_activities WHERE goal_id = $id", "DELETE FROM goals WHERE id = $id" })
        {
            foreach (var id in goalIds)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = table;
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    public void InsertActivity(Activity activity)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO goal_activities (id, goal_id, title, status, depends_on_json, deadline, next_action, mission_id, created_at, updated_at)
            VALUES ($id, $goal, $title, $status, $depends, $deadline, $next, $mission, $created, $updated)
            """;
        BindActivity(command, activity);
        command.ExecuteNonQuery();
    }

    /// <summary>Replaces every editable column of an existing activity; false when it does not exist.</summary>
    public bool ReplaceActivity(Activity activity)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE goal_activities SET title = $title, status = $status, depends_on_json = $depends, deadline = $deadline,
                next_action = $next, mission_id = $mission, updated_at = $updated
            WHERE id = $id
            """;
        BindActivity(command, activity);
        return command.ExecuteNonQuery() > 0;
    }

    public Activity? GetActivity(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectActivities + " WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadActivity(reader) : null;
    }

    /// <summary>The activities of one goal, or of every goal when <paramref name="goalId"/> is null, in creation order.</summary>
    public IReadOnlyList<Activity> ListActivities(string? goalId = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SelectActivities + " WHERE ($goal IS NULL OR goal_id = $goal) ORDER BY created_at, rowid";
        command.Parameters.AddWithValue("$goal", (object?)goalId ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var activities = new List<Activity>();
        while (reader.Read())
        {
            activities.Add(ReadActivity(reader));
        }

        return activities;
    }

    private static void BindGoal(SqliteCommand command, Goal goal)
    {
        command.Parameters.AddWithValue("$id", goal.Id);
        command.Parameters.AddWithValue("$parent", (object?)goal.ParentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", goal.Title);
        command.Parameters.AddWithValue("$metric", goal.Metric);
        command.Parameters.AddWithValue("$unit", goal.Unit);
        command.Parameters.AddWithValue("$target", goal.Target);
        command.Parameters.AddWithValue("$current", goal.Current);
        command.Parameters.AddWithValue("$criteria", JsonSerializer.Serialize(goal.Criteria));
        command.Parameters.AddWithValue("$status", goal.Status);
        command.Parameters.AddWithValue("$deadline", FormatOptional(goal.Deadline));
        command.Parameters.AddWithValue("$created", Format(goal.CreatedAt));
        command.Parameters.AddWithValue("$updated", Format(goal.UpdatedAt));
    }

    private static void BindActivity(SqliteCommand command, Activity activity)
    {
        command.Parameters.AddWithValue("$id", activity.Id);
        command.Parameters.AddWithValue("$goal", activity.GoalId);
        command.Parameters.AddWithValue("$title", activity.Title);
        command.Parameters.AddWithValue("$status", activity.Status);
        command.Parameters.AddWithValue("$depends", JsonSerializer.Serialize(activity.DependsOn));
        command.Parameters.AddWithValue("$deadline", FormatOptional(activity.Deadline));
        command.Parameters.AddWithValue("$next", activity.NextAction);
        command.Parameters.AddWithValue("$mission", (object?)activity.MissionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", Format(activity.CreatedAt));
        command.Parameters.AddWithValue("$updated", Format(activity.UpdatedAt));
    }

    private static Goal ReadGoal(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.IsDBNull(1) ? null : reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetDouble(5),
        reader.GetDouble(6),
        JsonSerializer.Deserialize<List<string>>(reader.GetString(7)) ?? [],
        reader.GetString(8),
        reader.IsDBNull(9) ? null : Parse(reader.GetString(9)),
        Parse(reader.GetString(10)),
        Parse(reader.GetString(11)));

    private static Activity ReadActivity(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        JsonSerializer.Deserialize<List<string>>(reader.GetString(4)) ?? [],
        reader.IsDBNull(5) ? null : Parse(reader.GetString(5)),
        reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        Parse(reader.GetString(8)),
        Parse(reader.GetString(9)));

    private static string Format(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static object FormatOptional(DateTimeOffset? value) => value is { } at ? Format(at) : DBNull.Value;

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS goals (
                id TEXT PRIMARY KEY,
                parent_id TEXT REFERENCES goals (id) ON DELETE CASCADE,
                title TEXT NOT NULL,
                metric TEXT NOT NULL,
                unit TEXT NOT NULL,
                target REAL NOT NULL,
                current_value REAL NOT NULL,
                criteria_json TEXT NOT NULL,
                status TEXT NOT NULL,
                deadline TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_goals_parent ON goals (parent_id);
            CREATE TABLE IF NOT EXISTS goal_activities (
                id TEXT PRIMARY KEY,
                goal_id TEXT NOT NULL REFERENCES goals (id) ON DELETE CASCADE,
                title TEXT NOT NULL,
                status TEXT NOT NULL,
                depends_on_json TEXT NOT NULL,
                deadline TEXT,
                next_action TEXT NOT NULL,
                mission_id TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_goal_activities_goal ON goal_activities (goal_id);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open() => SqliteConnectionFactory.Open(_connectionString);
}
