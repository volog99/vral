namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// PANEL-P3a: one item of the owner's «Da decidere» list (<c>GET /v1/assistant/decisions</c>), normalized from a pending approval or an open
/// owner request. <see cref="Title"/>, <see cref="Effect"/> and <see cref="DefaultIt"/> (for approvals) come from a closed vocabulary;
/// <see cref="Subject"/> and <see cref="Why"/> are the source's own text, trimmed, and are data, never markup.
/// </summary>
public sealed record DecisionItemDto
{
    /// <summary><c>approval:&lt;id&gt;</c> or <c>request:&lt;id&gt;</c>.</summary>
    public required string Id { get; init; }

    /// <summary><c>approval</c> or <c>owner_request</c>.</summary>
    public required string Source { get; init; }

    public required string SourceId { get; init; }

    public required string Area { get; init; }

    public required string Kind { get; init; }

    public required string Title { get; init; }

    public required string Subject { get; init; }

    public required string Why { get; init; }

    public required string Effect { get; init; }

    /// <summary><c>low</c>, <c>medium</c>, <c>high</c> or <c>external</c>; an unknown kind is always <c>high</c>.</summary>
    public required string Risk { get; init; }

    public DateTimeOffset? DeadlineAt { get; init; }

    /// <summary>What happens if the owner does nothing.</summary>
    public required string DefaultIt { get; init; }

    /// <summary>Similar items share it; a high-risk item's key is its own id, so it is never grouped.</summary>
    public required string GroupKey { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The approval's resource hash (sent back as <c>current_hash</c> on approve); null for owner requests.</summary>
    public string? ResourceHash { get; init; }
}

/// <summary>
/// <see cref="Truncated"/> is true when the cap cut the live items: never a silent cut. Pending approvals whose expiry is at or before now
/// (<see cref="ExpiredSkipped"/>) or cannot be read (<see cref="UnparsableSkipped"/>) are left out of <see cref="Items"/> and only counted, so
/// they never crowd a live decision out of the capped list (PANEL-P3aFIX1).
/// </summary>
public sealed record DecisionListDto(IReadOnlyList<DecisionItemDto> Items, bool Truncated, int ExpiredSkipped = 0, int UnparsableSkipped = 0);
