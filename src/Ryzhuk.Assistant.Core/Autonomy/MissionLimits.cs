namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>The stop conditions of a level 4 mission (TASK-044b1). The closed set: nothing else is ever named in an audit line or an approval.</summary>
public enum MissionLimitKind
{
    Budget,
    Deadline,
    Steps,
    ReviewCycles,
}

/// <summary>Machine codes shared by the engine, the validation and (in 044b2) the owner endpoints. All are closed-set and free of user text.</summary>
public static class MissionLimitCodes
{
    /// <summary>The owner has not set (or the engine cannot read) the global caps: level 4 is denied.</summary>
    public const string Level4LimitsUnavailable = "level4_limits_unavailable";

    /// <summary>A mission limit is above the owner's global cap.</summary>
    public const string MissionLimitExceedsCap = "mission_limit_exceeds_cap";

    /// <summary>A mission limit is not a usable value (non-positive, or a deadline that is not in the future).</summary>
    public const string MissionLimitInvalid = "mission_limit_invalid";

    /// <summary>The caps sent by the owner are missing, null or not positive (044b2).</summary>
    public const string CapsInvalid = "caps_invalid";

    /// <summary>The caps sent by the owner are above the hard bounds of <see cref="MissionLimitBounds"/> (044b2).</summary>
    public const string CapsOutOfRange = "caps_out_of_range";

    /// <summary>The action of the audit line and of the owner approval raised when a limit is hit.</summary>
    public const string LimitHitAuditAction = "mission.limit_hit";

    /// <summary>The <c>action_kind</c> of the owner approval raised when a limit is hit. The approval is a notification: approving it never raises a limit.</summary>
    public const string ApprovalActionKind = "mission.limit";
}

/// <summary>
/// The owner's global mission caps. There is NO default value anywhere: a fresh install has no caps, which means level 4 is
/// denied until the owner sets them. All four numbers must be positive.
/// </summary>
public sealed record GlobalMissionCaps(decimal MaxBudgetEur, int MaxDurationHours, int MaxSteps, int MaxReviewCycles)
{
    public bool IsValid => MaxBudgetEur > 0m && MaxDurationHours > 0 && MaxSteps > 0 && MaxReviewCycles > 0;
}

/// <summary>What a create request asks for. <see cref="BudgetEur"/> is mandatory on a mission; the other three fall back to the global caps when null.</summary>
public sealed record MissionLimitRequest(decimal BudgetEur, DateTimeOffset? DeadlineUtc, int? MaxSteps, int? MaxReviewCycles);

/// <summary>The limits that apply to one mission right now: mission value ?? global cap, never above the cap.</summary>
public sealed record EffectiveMissionLimits(decimal BudgetEur, DateTimeOffset DeadlineUtc, int MaxSteps, int MaxReviewCycles);

/// <summary>
/// The closed hard bounds of the global caps (044b2): the owner may set any positive cap up to these values, never above. They are
/// constants, not options: a typo such as an extra zero must not turn level 4 into an open-ended spend.
/// </summary>
public static class MissionLimitBounds
{
    public const decimal MaxBudgetEur = 1_000_000m;

    /// <summary>One year.</summary>
    public const int MaxDurationHours = 8760;

    public const int MaxSteps = 100_000;

    public const int MaxReviewCycles = 100_000;

    /// <summary>True when every cap is within its bound (positivity is checked by <see cref="GlobalMissionCaps.IsValid"/>).</summary>
    public static bool Contains(GlobalMissionCaps caps) =>
        caps.MaxBudgetEur <= MaxBudgetEur && caps.MaxDurationHours <= MaxDurationHours && caps.MaxSteps <= MaxSteps && caps.MaxReviewCycles <= MaxReviewCycles;
}

/// <summary>The owner's change of one mission's limits (044b2): every field is optional, a null field is left as it is.</summary>
public sealed record MissionLimitUpdate(decimal? BudgetEur, DateTimeOffset? DeadlineUtc, int? MaxSteps, int? MaxReviewCycles)
{
    public bool IsEmpty => BudgetEur is null && DeadlineUtc is null && MaxSteps is null && MaxReviewCycles is null;
}
