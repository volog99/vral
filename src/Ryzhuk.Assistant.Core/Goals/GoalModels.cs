namespace Ryzhuk.Assistant.Core.Goals;

/// <summary>Goal statuses (TASK-041a). Stored as these exact lowercase names.</summary>
public static class GoalStatuses
{
    public const string Active = "active";
    public const string Done = "done";
    public const string Paused = "paused";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Active, Done, Paused, Cancelled];
}

/// <summary>Activity statuses (TASK-041a). Stored as these exact lowercase names.</summary>
public static class ActivityStatuses
{
    public const string Todo = "todo";
    public const string Doing = "doing";
    public const string Done = "done";
    public const string Blocked = "blocked";

    public static readonly IReadOnlyList<string> All = [Todo, Doing, Done, Blocked];
}

/// <summary>
/// A goal with a numeric metric. <paramref name="ParentId"/> null means top level (at most <see cref="GoalService.MaxDepth"/> levels).
/// The progress percentage is never stored: see <see cref="GoalView"/>.
/// </summary>
public sealed record Goal(
    string Id,
    string? ParentId,
    string Title,
    string Metric,
    string Unit,
    double Target,
    double Current,
    IReadOnlyList<string> Criteria,
    string Status,
    DateTimeOffset? Deadline,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A goal with its computed progress (0..100) and the ids of its direct sub-goals, in creation order.</summary>
public sealed record GoalView(Goal Goal, double ProgressPercent, IReadOnlyList<string> ChildIds);

/// <summary>A step towards a goal. <paramref name="MissionId"/> is a plain text link to a mission, never validated against the mission store.</summary>
public sealed record Activity(
    string Id,
    string GoalId,
    string Title,
    string Status,
    IReadOnlyList<string> DependsOn,
    DateTimeOffset? Deadline,
    string NextAction,
    string? MissionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record NewGoal(
    string Title,
    double Target,
    double Current = 0,
    string Metric = "",
    string Unit = "",
    IReadOnlyList<string>? Criteria = null,
    DateTimeOffset? Deadline = null,
    string? ParentId = null,
    string Status = GoalStatuses.Active);

/// <summary>A patch: a null field is left unchanged. <paramref name="ClearDeadline"/> removes the deadline (and wins over <paramref name="Deadline"/>).</summary>
public sealed record GoalUpdate(
    string? Title = null,
    string? Metric = null,
    string? Unit = null,
    double? Target = null,
    double? Current = null,
    IReadOnlyList<string>? Criteria = null,
    DateTimeOffset? Deadline = null,
    bool ClearDeadline = false,
    string? Status = null);

public sealed record NewActivity(
    string GoalId,
    string Title,
    IReadOnlyList<string>? DependsOn = null,
    DateTimeOffset? Deadline = null,
    string? NextAction = null,
    string? MissionId = null);

/// <summary>
/// A patch: a null field is left unchanged. An empty <paramref name="NextAction"/> or <paramref name="MissionId"/> clears it;
/// <paramref name="ClearDeadline"/> removes the deadline (and wins over <paramref name="Deadline"/>).
/// </summary>
public sealed record ActivityUpdate(
    string? Title = null,
    string? Status = null,
    IReadOnlyList<string>? DependsOn = null,
    DateTimeOffset? Deadline = null,
    bool ClearDeadline = false,
    string? NextAction = null,
    string? MissionId = null);

/// <summary>Invalid input or a refused transition (bad value, unknown parent, depth, dependency rule). Nothing was stored.</summary>
public sealed class GoalValidationException(string message) : ArgumentException(message);

/// <summary>The goal or activity to change does not exist.</summary>
public sealed class GoalNotFoundException(string message) : KeyNotFoundException(message);
