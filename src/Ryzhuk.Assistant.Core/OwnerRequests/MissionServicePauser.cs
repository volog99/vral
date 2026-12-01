using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;

namespace Ryzhuk.Assistant.Core.OwnerRequests;

/// <summary>Production <see cref="IMissionPauser"/>: the mission service's own pause (stop at the next safe point) and resume (queued, idempotent).</summary>
public sealed class MissionServicePauser(MissionService missions) : IMissionPauser
{
    public bool Exists(string missionId) => missions.Get(missionId) is not null;

    public bool Pause(string missionId, string reason)
    {
        // Only a running or draft mission is changed by a pause; anything else (paused by the owner, the emergency stop or a limit, awaiting
        // approval, terminal) stays as it is, and the caller must not think it owns that pause.
        if (missions.Get(missionId) is not { Status: MissionStatus.Running or MissionStatus.Draft })
        {
            return false;
        }

        // A stop the owner already requested on a running mission (pause or cancel) is never overwritten, and the ticket claims no pause then.
        return missions.Pause(missionId, reason, yieldToPendingStop: true) is not null;
    }

    public bool IsPausedForRequest(string missionId) => missions.Get(missionId) switch
    {
        { Status: MissionStatus.Paused, PauseReason: { } reason } => IsTicketReason(reason),
        { Status: MissionStatus.Running } => missions.PendingStop(missionId) is { Target: MissionStatus.Paused } stop && IsTicketReason(stop.Reason),
        _ => false,
    };

    public async Task<bool> ResumeAsync(string missionId, CancellationToken ct)
    {
        // A ticket's pause the runner has not applied yet is simply withdrawn (atomic, only if it still is exactly this ticket's stop);
        // otherwise a mission still paused with a ticket's reason is resumed. Anything else is not the ticket's to undo.
        var mission = missions.Get(missionId);
        if (mission is { Status: MissionStatus.Running })
        {
            return missions.PendingStop(missionId) is { Target: MissionStatus.Paused } stop && IsTicketReason(stop.Reason)
                && missions.WithdrawPendingStop(missionId, stop.Target, stop.Reason);
        }

        if (mission is not { Status: MissionStatus.Paused, PauseReason: { } reason } || !IsTicketReason(reason))
        {
            return false;
        }

        // Re-read inside the mission service's stop gate: an owner pause that took the pause over since the check above is never undone.
        return await missions.TryResumeAsync(missionId, OwnerRequestService.PauseReasonPrefix, ct).ConfigureAwait(false);
    }

    private static bool IsTicketReason(string reason) => reason.StartsWith(OwnerRequestService.PauseReasonPrefix, StringComparison.Ordinal);
}
