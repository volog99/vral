namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Read view of one D8 permission (GET /permissions, PERMREAL1A): the stored fields of <see cref="PermissionEntry"/> plus whether the
/// permission is enforced anywhere. <see cref="PermissionEntry"/> stays the PATCH input.
/// </summary>
public sealed record PermissionView
{
    public required PermissionToggle State { get; init; }

    public IReadOnlyList<string> Scope { get; init; } = [];

    public bool OwnerCommandOnly { get; init; }

    /// <summary>False while the permission has no enforcement site (its toggle changes nothing).</summary>
    public required bool Enforced { get; init; }

    /// <summary>"on" | "off" | "not_enforced": the stored state, except "not_enforced" for a permission that is not enforced.</summary>
    public required string EffectiveState { get; init; }
}

/// <summary>Values of <see cref="PermissionView.EffectiveState"/> that are not a stored state.</summary>
public static class PermissionEffectiveStates
{
    public const string NotEnforced = "not_enforced";
}
