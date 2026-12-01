using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Missions;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>The outcome of an owner change of the level 4 limits (<see cref="MissionLimitsAdmin"/>). Closed set, no text.</summary>
public enum LimitsChangeStatus
{
    /// <summary>The change is stored and its audit line is written.</summary>
    Applied,

    /// <summary>A value is missing, not positive, or there is nothing to change.</summary>
    Invalid,

    /// <summary>A global cap is above the hard bounds of <see cref="MissionLimitBounds"/>.</summary>
    OutOfRange,

    /// <summary>A mission limit is above the global cap.</summary>
    ExceedsCap,

    /// <summary>The global caps are not set (or unreadable): level 4 is denied, no mission limit can be changed.</summary>
    Unavailable,

    NotFound,

    /// <summary>The mission is Completed, Failed or Cancelled.</summary>
    Terminal,

    /// <summary>The change was stored but its audit line could not be written, so it was undone. Nothing changed.</summary>
    AuditFailed,

    /// <summary>The caps file or the mission row could not be written. Nothing changed.</summary>
    StoreFailed,
}

/// <summary>
/// TASK-044b2: the ONLY writer of the owner's level 4 limits: the global caps (<see cref="MissionLimitsStore.Save"/>) and the limits of
/// one mission (<see cref="MissionStore.UpdateLimits"/>). Every change is validated against the hard bounds / the caps, stored, and
/// audited with <see cref="AutonomyHistoryService.RecordCapsChange"/> / <see cref="AutonomyHistoryService.RecordMissionLimitsChange"/>
/// (fixed format, no client text). The audit is part of the change: when the line cannot be written the change is undone and
/// <see cref="LimitsChangeStatus.AuditFailed"/> is returned, so no limit is ever changed without a record. Changes are serialized, so
/// concurrent owner calls cannot interleave a read-modify-write. Raising a limit never resumes a mission: resuming stays a separate,
/// explicit owner action. The caller (the HTTP layer) has already proven the owner; this class trusts nothing else it is given.
/// </summary>
public sealed class MissionLimitsAdmin
{
    private readonly MissionStore _missions;
    private readonly MissionLimitsStore _limitsStore;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    public MissionLimitsAdmin(MissionStore missions, MissionLimitsStore limitsStore, AuditLedger audit, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(missions);
        ArgumentNullException.ThrowIfNull(limitsStore);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);
        _missions = missions;
        _limitsStore = limitsStore;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>Sets the four global caps. Positive and within <see cref="MissionLimitBounds"/>, otherwise nothing is written.</summary>
    public LimitsChangeStatus SetCaps(GlobalMissionCaps caps)
    {
        ArgumentNullException.ThrowIfNull(caps);
        if (!caps.IsValid)
        {
            return LimitsChangeStatus.Invalid;
        }

        if (!MissionLimitBounds.Contains(caps))
        {
            return LimitsChangeStatus.OutOfRange;
        }

        lock (_gate)
        {
            var previousAvailable = _limitsStore.TryRead(out var previous);
            try
            {
                _limitsStore.Save(caps);
            }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                return LimitsChangeStatus.StoreFailed;
            }

            try
            {
                AutonomyHistoryService.RecordCapsChange(_audit, previousAvailable ? previous : null, caps);
            }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                // Fail closed: a change that cannot be audited does not happen. Back to the previous caps (or none: level 4 denied).
                try
                {
                    _limitsStore.Reset(previous);
                }
                catch (Exception rollback) when (IsStorageFailure(rollback))
                {
                    // Best effort: the failure is reported either way and the caller never sees the cause.
                }

                return LimitsChangeStatus.AuditFailed;
            }

            return LimitsChangeStatus.Applied;
        }
    }

    /// <summary>
    /// Changes the limits of one mission. Only the provided fields change. Validated by <see cref="MissionLimitsEvaluator.ValidateUpdate"/>
    /// against the CURRENT caps; the mission status is not touched (a paused mission stays paused).
    /// </summary>
    public LimitsChangeStatus UpdateMission(string missionId, MissionLimitUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_gate)
        {
            if (!_limitsStore.TryRead(out var caps))
            {
                return LimitsChangeStatus.Unavailable;
            }

            // Only ids as the engine generates them can name a mission: anything else never reaches the store.
            if (!AutonomyHistoryService.IsMissionId(missionId))
            {
                return LimitsChangeStatus.NotFound;
            }

            MissionRecord? mission;
            try
            {
                mission = _missions.Get(missionId);
            }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                return LimitsChangeStatus.StoreFailed;
            }

            if (mission is null)
            {
                return LimitsChangeStatus.NotFound;
            }

            var refusal = MissionLimitsEvaluator.ValidateUpdate(mission, update, caps, _clock.GetUtcNow());
            if (refusal is not null)
            {
                return refusal switch
                {
                    MissionLimitCodes.MissionLimitExceedsCap => LimitsChangeStatus.ExceedsCap,
                    MissionLimitCodes.Level4LimitsUnavailable => LimitsChangeStatus.Unavailable,
                    _ => LimitsChangeStatus.Invalid,
                };
            }

            var deadline = update.DeadlineUtc is { } requested
                ? requested.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : mission.DeadlineUtc;
            MissionLimitsUpdateResult result;
            try
            {
                result = _missions.UpdateLimits(
                    missionId,
                    update.BudgetEur ?? mission.BudgetCapEur,
                    deadline,
                    update.MaxSteps ?? mission.MaxSteps,
                    update.MaxReviewCycles ?? mission.MaxReviewCycles);
            }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                return LimitsChangeStatus.StoreFailed;
            }

            if (result != MissionLimitsUpdateResult.Updated)
            {
                return result == MissionLimitsUpdateResult.Terminal ? LimitsChangeStatus.Terminal : LimitsChangeStatus.NotFound;
            }

            try
            {
                AutonomyHistoryService.RecordMissionLimitsChange(
                    _audit,
                    missionId,
                    new MissionLimitsSnapshot(mission.BudgetCapEur, mission.DeadlineUtc, mission.MaxSteps, mission.MaxReviewCycles),
                    new MissionLimitsSnapshot(update.BudgetEur ?? mission.BudgetCapEur, deadline, update.MaxSteps ?? mission.MaxSteps, update.MaxReviewCycles ?? mission.MaxReviewCycles));
            }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                try
                {
                    _missions.UpdateLimits(missionId, mission.BudgetCapEur, mission.DeadlineUtc, mission.MaxSteps, mission.MaxReviewCycles);
                }
                catch (Exception rollback) when (IsStorageFailure(rollback))
                {
                    // Best effort: the failure is reported either way and the caller never sees the cause.
                }

                return LimitsChangeStatus.AuditFailed;
            }

            return LimitsChangeStatus.Applied;
        }
    }

    // The exceptions of a file or database that cannot be written: reported as a closed status, never echoed.
    private static bool IsStorageFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or SqliteException;
}
