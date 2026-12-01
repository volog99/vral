using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ryzhuk.Assistant.Core.Missions;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>
/// TASK-044b1: the pure rules of the level 4 mission limits (no I/O, no clock of its own: the caller passes "now").
/// Effective limit = the mission's own value, otherwise the owner's global cap, and NEVER above that cap: a create request above
/// it is refused (<see cref="MissionLimitCodes.MissionLimitExceedsCap"/>) and a stored row above it (legacy, or edited by hand)
/// is clamped down to it, so no path lets a mission outgrow the owner's cap.
/// </summary>
public static class MissionLimitsEvaluator
{
    /// <summary>The fixed audit/approval label of a kind. Closed set.</summary>
    public static string KindLabel(MissionLimitKind kind) => kind switch
    {
        MissionLimitKind.Budget => "budget",
        MissionLimitKind.Deadline => "deadline",
        MissionLimitKind.Steps => "steps",
        MissionLimitKind.ReviewCycles => "review_cycles",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown mission limit kind"),
    };

    /// <summary>The <c>PauseReason</c> a mission gets when the kind is hit. Closed set, no text.</summary>
    public static string PauseReason(MissionLimitKind kind) => "limit_" + KindLabel(kind);

    /// <summary>
    /// Checks a create request against the caps. Null when valid, otherwise a closed-set code: <c>mission_limit_invalid</c> for a
    /// value that cannot be a limit (non-positive, or a deadline that is not in the future), <c>mission_limit_exceeds_cap</c> for a
    /// value above the cap (equal to the cap is valid).
    /// </summary>
    public static string? Validate(MissionLimitRequest request, GlobalMissionCaps caps, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(caps);
        if (!caps.IsValid)
        {
            return MissionLimitCodes.Level4LimitsUnavailable;
        }

        if (request.BudgetEur <= 0m
            || request.MaxSteps is <= 0
            || request.MaxReviewCycles is <= 0
            || (request.DeadlineUtc is { } deadline && deadline <= now))
        {
            return MissionLimitCodes.MissionLimitInvalid;
        }

        if (request.BudgetEur > caps.MaxBudgetEur
            || request.MaxSteps > caps.MaxSteps
            || request.MaxReviewCycles > caps.MaxReviewCycles
            || (request.DeadlineUtc is { } later && later > AddHoursSaturating(now, caps.MaxDurationHours)))
        {
            return MissionLimitCodes.MissionLimitExceedsCap;
        }

        return null;
    }

    /// <summary>
    /// Checks the owner's change of ONE mission's limits (044b2). Only the provided fields are looked at. Null when valid, otherwise a
    /// closed-set code: <c>level4_limits_unavailable</c> (the caps are not valid), <c>mission_limit_invalid</c> (nothing to change, a
    /// non-positive value, a deadline that is not in the future, or an unreadable creation time) or <c>mission_limit_exceeds_cap</c>
    /// (a value above the cap; equal is valid). The deadline cap runs from the CREATION of the mission, like <see cref="TryEffective"/>.
    /// </summary>
    public static string? ValidateUpdate(MissionRecord mission, MissionLimitUpdate update, GlobalMissionCaps caps, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mission);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(caps);
        if (!caps.IsValid)
        {
            return MissionLimitCodes.Level4LimitsUnavailable;
        }

        if (update.IsEmpty
            || update.BudgetEur is <= 0m
            || update.MaxSteps is <= 0
            || update.MaxReviewCycles is <= 0
            || (update.DeadlineUtc is { } deadline && deadline <= now))
        {
            return MissionLimitCodes.MissionLimitInvalid;
        }

        if (update.BudgetEur > caps.MaxBudgetEur
            || update.MaxSteps > caps.MaxSteps
            || update.MaxReviewCycles > caps.MaxReviewCycles)
        {
            return MissionLimitCodes.MissionLimitExceedsCap;
        }

        if (update.DeadlineUtc is { } requested)
        {
            if (!TryParseInstant(mission.CreatedAt, out var createdAt))
            {
                return MissionLimitCodes.MissionLimitInvalid;
            }

            if (requested > AddHoursSaturating(createdAt, caps.MaxDurationHours))
            {
                return MissionLimitCodes.MissionLimitExceedsCap;
            }
        }

        return null;
    }

    /// <summary>
    /// The limits that apply to <paramref name="mission"/>. False (the caller denies level 4) when the caps are not valid or a stored
    /// value cannot be interpreted; there is no fallback to a looser limit.
    /// </summary>
    public static bool TryEffective(MissionRecord mission, GlobalMissionCaps caps, [NotNullWhen(true)] out EffectiveMissionLimits? limits)
    {
        ArgumentNullException.ThrowIfNull(mission);
        ArgumentNullException.ThrowIfNull(caps);
        limits = null;
        if (!caps.IsValid || !TryParseInstant(mission.CreatedAt, out var createdAt))
        {
            return false;
        }

        var capDeadline = AddHoursSaturating(createdAt, caps.MaxDurationHours);
        var deadline = capDeadline;
        if (mission.DeadlineUtc is not null)
        {
            if (!TryParseInstant(mission.DeadlineUtc, out var own))
            {
                return false;
            }

            deadline = own < capDeadline ? own : capDeadline;
        }

        limits = new EffectiveMissionLimits(
            Math.Min(mission.BudgetCapEur, caps.MaxBudgetEur),
            deadline,
            Math.Min(mission.MaxSteps ?? caps.MaxSteps, caps.MaxSteps),
            Math.Min(mission.MaxReviewCycles ?? caps.MaxReviewCycles, caps.MaxReviewCycles));
        return true;
    }

    /// <summary>The first limit that is hit, in the order budget, deadline, steps, review cycles; null when none is.</summary>
    public static MissionLimitKind? FirstHit(MissionRecord mission, EffectiveMissionLimits limits, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mission);
        ArgumentNullException.ThrowIfNull(limits);
        if (mission.SpentEur >= limits.BudgetEur)
        {
            return MissionLimitKind.Budget;
        }

        if (now > limits.DeadlineUtc)
        {
            return MissionLimitKind.Deadline;
        }

        if (mission.StepCount >= limits.MaxSteps)
        {
            return MissionLimitKind.Steps;
        }

        if (mission.ReviewCycles >= limits.MaxReviewCycles)
        {
            return MissionLimitKind.ReviewCycles;
        }

        return null;
    }

    private static bool TryParseInstant(string text, out DateTimeOffset value) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value);

    /// <summary>from + hours, saturating at the largest representable instant (a huge hand-edited cap must not throw).</summary>
    private static DateTimeOffset AddHoursSaturating(DateTimeOffset from, int hours) =>
        hours >= (DateTimeOffset.MaxValue - from).TotalHours ? DateTimeOffset.MaxValue : from.AddHours(hours);
}
