namespace Ryzhuk.Assistant.Core.Roadmap;

/// <summary>
/// Normalized, lower-case roadmap statuses. Allowed values per level: phase <c>done|in_progress|todo</c>;
/// task <c>done|in_progress|paused|blocked|next|todo</c>; step <c>done|in_progress|todo</c>. Anything else is <see cref="Unknown"/>.
/// </summary>
public static class RoadmapStatus
{
    public const string Done = "done";
    public const string InProgress = "in_progress";
    public const string Paused = "paused";
    public const string Blocked = "blocked";
    public const string Next = "next";
    public const string Todo = "todo";
    public const string Unknown = "unknown";
}

public sealed record RoadmapStep(string Title, string Status, string? Note);

public sealed record RoadmapWork(string Role, string? AgentType, string What);

public sealed record RoadmapIssue(string Title, string Text);

public sealed record RoadmapTask(
    string Id,
    string Title,
    string Status,
    string? Summary,
    string? Now,
    IReadOnlyList<RoadmapStep> Steps,
    IReadOnlyList<RoadmapWork> Work,
    IReadOnlyList<RoadmapIssue> Issues,
    string? Result);

public sealed record RoadmapPhase(string Id, string Title, string Status, DateOnly? CompletedOn, IReadOnlyList<RoadmapTask> Tasks);

public sealed record RoadmapDocument(int Version, DateTimeOffset? UpdatedAt, string Project, IReadOnlyList<RoadmapPhase> Phases);

/// <summary>
/// Result of reading <c>docs/ROADMAP.json</c>. With a non-null <see cref="Error"/> (one of <c>source_root_not_found</c>, <c>not_found</c>,
/// <c>link_skipped</c>, <c>too_large</c>, <c>invalid_json</c>, <c>unsupported_version</c>, <c>read_failed</c>) <see cref="Roadmap"/> is null.
/// <see cref="Warnings"/> carry structural codes only (for example <c>unknown_status: phases[1].tasks[3].status</c>), never file text.
/// </summary>
public sealed record RoadmapLoadResult(RoadmapDocument? Roadmap, string? Error, IReadOnlyList<string> Warnings);
