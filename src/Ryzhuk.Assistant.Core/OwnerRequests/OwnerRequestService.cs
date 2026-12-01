using System.Collections.Concurrent;
using System.Globalization;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.OwnerRequests;

/// <summary>
/// Owner requests (TASK-047a2): the assistant never treats a missing resource as a dead end; it opens a request with what, why, Italian step-by-step
/// instructions, cost, expected benefit, deadline and a fallback. Threat model: a request is only a QUESTION. Opening one (owner or
/// assistant) grants nothing, and a "yes" to a capital/tool request authorises no spending by itself: the spend still goes through the budget limits
/// and per-action approvals. Only the owner answers or marks done (checked here and in the API). A refused, partial or expired ask continues the work on the
/// fallback at budget zero and is asked again only with new evidence (hash of the evidence compared with every earlier ask of the same thing); an identical
/// open ask is refused and at most <see cref="OwnerRequestStore.MaxOpen"/> stay open, so an injected assistant cannot flood the owner. The audit
/// record carries ids, kind and status, never the text. A blocker ticket (captcha/kyc/2fa/signature/funds) pauses its mission and, on any outcome (done, yes, no, partial or expiry), resumes it on the
/// recorded fallback at budget zero, only when this very request changed the mission state, it is still paused by a ticket and no other blocker of it is open
/// (a mission the owner paused or cancelled by hand, or with an owner stop pending, is never restarted; old rows without the flag are never auto-resumed). The answer is saved in the working memory as a decision tagged untrusted (the text came from the assistant).
/// </summary>
public sealed class OwnerRequestService
{
    public const int MaxWhatLength = 200;
    public const int MaxTextLength = 500;
    public const int MaxSteps = 20;
    public const int MaxStepLength = 300;
    public const double MaxCostEur = 1_000_000_000;

    /// <summary>Start of the pause reason a blocker ticket gives its mission; the mission is resumed only while it still carries it.</summary>
    public const string PauseReasonPrefix = "in attesa del proprietario: richiesta ";

    private readonly OwnerRequestStore _store;
    private readonly AuditLedger _audit;
    private readonly TimeProvider _time;
    private readonly IMissionPauser _missions;
    private readonly IRequestMemorySink _memory;
    private readonly ConcurrentDictionary<long, Task> _resumes = new();
    private long _resumeSeq;

    public OwnerRequestService(OwnerRequestStore store, AuditLedger audit, TimeProvider time, IMissionPauser missions, IRequestMemorySink memory)
    {
        _store = store;
        _audit = audit;
        _time = time;
        _missions = missions;
        _memory = memory;
    }

    public OwnerRequest Open(OwnerRequestInput input, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (actor is not (OwnerRequestActors.Owner or OwnerRequestActors.Assistant))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidState, "Only the owner or the assistant can open a request.");
        }

        var now = _time.GetUtcNow();
        Validate(input, now);
        // The mission store shares assistant.db, so the pause cannot run inside the insert transaction: check the mission first, pause after the commit.
        if (input.Blocker is not null && !_missions.Exists(input.MissionId!))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidMission, "Unknown mission.");
        }

        var opened = _store.Insert(input, actor, now, saved => Audit("owner_request.opened", saved, actor, ct));
        if (opened.Blocker is not null)
        {
            try
            {
                // This request owns the pause only if its call changed the mission, or the mission is already paused for another blocker ticket
                // (the last ticket to resolve then resumes it). A mission the owner paused by hand is never owned, so it is never resumed here.
                var changed = _missions.Pause(opened.MissionId!, PauseReasonPrefix + opened.Id);
                if (changed || _missions.IsPausedForRequest(opened.MissionId!))
                {
                    _store.MarkMissionPaused(opened.Id);
                    opened = opened with { PausedMission = true };
                }
                else
                {
                    Warn("owner_request.pause_failed", opened);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn("owner_request.pause_failed", opened);
            }
        }

        return opened;
    }

    /// <summary>One tap: yes, no or partial (owner only). The first resolution wins; a request that is no longer open is refused. Completes after the mission resume was attempted.</summary>
    public async Task<OwnerRequest> AnswerAsync(string id, string answer, string? note, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        if (!OwnerRequestAnswers.IsKnown(answer))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidAnswer, "The answer is yes, no or partial.");
        }

        var resolved = Resolve(id, answer, note, actor, ct);
        if (AfterResolution(resolved))
        {
            await ResumeAfterResolutionAsync(resolved).ConfigureAwait(false);
        }

        return resolved;
    }

    /// <summary>The owner did the human step (captcha, KYC, signature, ...): the request is done and its mission resumes (completes after the resume was attempted).</summary>
    public async Task<OwnerRequest> MarkDoneAsync(string id, string? note, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var resolved = Resolve(id, OwnerRequestStatuses.Done, note, actor, ct);
        if (AfterResolution(resolved))
        {
            await ResumeAfterResolutionAsync(resolved).ConfigureAwait(false);
        }

        return resolved;
    }

    /// <summary>
    /// Synchronous <see cref="MarkDoneAsync"/> for <c>CoordinatorCards.Resolve</c> only: it runs inside a lock and cannot await. The mission resume is
    /// handed to a tracked background task (see <see cref="WhenResumesIdleAsync"/>) instead of blocking the caller on it.
    /// </summary>
    public OwnerRequest MarkDone(string id, string? note, string actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwner(actor);
        var resolved = Resolve(id, OwnerRequestStatuses.Done, note, actor, ct);
        if (AfterResolution(resolved))
        {
            ScheduleResume(resolved);
        }

        return resolved;
    }

    /// <summary>Expires every open request whose deadline passed (fallback at budget zero; the ticket's paused mission resumes under the same guard as any answer). Returns how many.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var count = 0;
        foreach (var overdue in _store.ListOverdue(_time.GetUtcNow()))
        {
            ct.ThrowIfCancellationRequested();
            if (TryExpire(overdue, ct) is not { } resolved)
            {
                continue;
            }

            if (AfterResolution(resolved))
            {
                await ResumeAfterResolutionAsync(resolved).ConfigureAwait(false);
            }

            count++;
        }

        return count;
    }

    /// <summary>Completes when every mission resume handed to the background (synchronous sweep, <see cref="MarkDone"/>) has ended (shutdown and tests).</summary>
    public Task WhenResumesIdleAsync() => Task.WhenAll(_resumes.Values);

    public OwnerRequest? Get(string id)
    {
        SweepQuietly();
        return _store.Get(id);
    }

    public IReadOnlyList<OwnerRequest> List(string? status, int limit)
    {
        if (status is not null && !OwnerRequestStatuses.IsKnown(status))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidState, "Unknown status.");
        }

        SweepQuietly();
        return _store.List(status, limit);
    }

    public IReadOnlyList<OwnerRequestEvent> History(string id) => _store.History(id);

    /// <summary>The committed part of a resolution (store row and its audit). The caller then runs <see cref="AfterResolution"/>.</summary>
    private OwnerRequest Resolve(string id, string status, string? note, string actor, CancellationToken ct)
    {
        if (note is not null && (note.Length > MaxTextLength || note.Any(IsForbiddenControl)))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "The note is at most 500 characters of plain text.");
        }

        SweepQuietly();
        var stored = string.IsNullOrWhiteSpace(note) ? null : note;
        if (!_store.TryResolve(id, status, stored, actor, _time.GetUtcNow(), out var resolved, saved => Audit("owner_request.answered", saved, actor, ct)))
        {
            throw _store.Get(id) is null
                ? new OwnerRequestException(OwnerRequestCodes.NotFound, "Unknown request.")
                : new OwnerRequestException(OwnerRequestCodes.InvalidState, "The request is no longer open.");
        }

        return resolved!;
    }

    private OwnerRequest? TryExpire(OwnerRequest overdue, CancellationToken ct) =>
        _store.TryResolve(overdue.Id, OwnerRequestStatuses.Expired, null, OwnerRequestActors.System, _time.GetUtcNow(), out var resolved, saved => Audit("owner_request.expired", saved, OwnerRequestActors.System, ct))
            ? resolved
            : null;

    /// <summary>
    /// After the commit, the synchronous part: remember the outcome and decide whether the paused mission is to be resumed (returns true then).
    /// A failure here never undoes the owner's answer; it is audited. The resume itself (<see cref="ResumeAfterResolutionAsync"/>) is awaited by the async
    /// request paths; the synchronous callers (the read sweep behind Get/List, <see cref="MarkDone"/> inside CoordinatorCards' lock) must not block a
    /// thread on the mission service, so they hand it to <see cref="ScheduleResume"/>.
    /// </summary>
    private bool AfterResolution(OwnerRequest resolved)
    {
        // No cancellation check here: the resolution is committed, so the memory record and the resume decision must happen whatever the caller's token does.
        try
        {
            var line = resolved.Status == OwnerRequestStatuses.Done
                ? $"Richiesta {resolved.Id} ({resolved.What}): fatta dal titolare."
                : $"Richiesta {resolved.Id} ({resolved.What}): risposta {resolved.Status}." + (resolved.BudgetZero ? $" Si prosegue a budget zero con: {resolved.Fallback}" : string.Empty);
            _memory.RecordDecision(Truncate(line, 2000), resolved.AnswerNote ?? "Risposta del titolare a una richiesta", Memory.MemoryTrust.Tag("owner-request:" + resolved.Id));
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            Warn("owner_request.memory_failed", resolved);
        }

        // Threat model: a mission the owner paused by hand must not be restarted by the ticket's resolution. Whatever the outcome (done, yes, no,
        // partial or expiry: the fallback was recorded just above and the work goes on at budget zero), resume only when this very request paused
        // the mission, it is still paused with a ticket's reason (no owner pause/cancel, no pending owner stop) and no other blocker ticket of it is
        // open. Rows from before the paused_mission column (flag 0) are never auto-resumed: the audit notice tells the owner.
        if (resolved.Blocker is null || resolved.MissionId is null)
        {
            return false;
        }

        if (!resolved.PausedMission)
        {
            Warn("owner_request.mission_left_paused", resolved);
            return false;
        }

        return true;
    }

    /// <summary>The guarded mission resume of a resolved ticket (see <see cref="AfterResolution"/>); a failure is audited and never undoes the answer. The answer is committed, so the resume takes no cancellable token.</summary>
    private async Task ResumeAfterResolutionAsync(OwnerRequest resolved)
    {
        try
        {
            if (_store.HasOpenBlocker(resolved.MissionId!) || !_missions.IsPausedForRequest(resolved.MissionId!))
            {
                return;
            }

            if (!await _missions.ResumeAsync(resolved.MissionId!, CancellationToken.None).ConfigureAwait(false))
            {
                // The owner took the pause over between the check and the resume: nothing was resumed, so no resume is audited.
                Warn("owner_request.mission_left_paused", resolved);
                return;
            }

            _audit.Write(actor: resolved.Status == OwnerRequestStatuses.Expired ? OwnerRequestActors.System : OwnerRequestActors.Owner, action: "owner_request.mission_resumed", outcome: "ok", detail: $"id={resolved.Id} status={resolved.Status}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn("owner_request.resume_failed", resolved);
        }
    }

    /// <summary>
    /// Runs the resume of a resolved ticket on a tracked background task (the model of <c>ExperimentService._running</c>): it has no caller to throw to, so every
    /// failure, a cancellation included, ends as the audit notice and the task never faults. It never takes the caller's token: the resolution is already committed.
    /// </summary>
    private void ScheduleResume(OwnerRequest resolved)
    {
        var key = Interlocked.Increment(ref _resumeSeq);
        var run = Task.Run(async () =>
        {
            try
            {
                await ResumeAfterResolutionAsync(resolved).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Warn("owner_request.resume_failed", resolved);
            }
        });
        _resumes[key] = run;

        // Deregistered only once the task ended, so WhenResumesIdleAsync cannot report idle while the resume audit is still being written.
        _ = run.ContinueWith(
            finished => _resumes.TryRemove(KeyValuePair.Create(key, finished)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>The read-path sweep: expires overdue requests and defers any mission resume to the background (reads never wait on the mission service).</summary>
    private void SweepQuietly()
    {
        try
        {
            foreach (var overdue in _store.ListOverdue(_time.GetUtcNow()))
            {
                if (TryExpire(overdue, CancellationToken.None) is { } resolved && AfterResolution(resolved))
                {
                    ScheduleResume(resolved);
                }
            }
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // A read never fails because the sweep could not be audited: the request simply stays open until the next sweep.
        }
    }

    private void Audit(string action, OwnerRequest row, string actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _audit.Write(actor: actor, action: action, outcome: "ok", detail: $"id={row.Id} kind={row.Kind} status={row.Status}" + (row.BudgetZero ? " budget_zero=true" : string.Empty));
    }

    private void Warn(string action, OwnerRequest row)
    {
        try
        {
            _audit.Write(actor: "system", action: action, outcome: "error", detail: $"id={row.Id}");
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // Nothing more can be recorded; the answer itself is already stored and audited.
        }
    }

    private static bool IsStoreFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;

    private static void RequireOwner(string actor)
    {
        if (actor != OwnerRequestActors.Owner)
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidState, "Only the owner answers a request.");
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private static void Validate(OwnerRequestInput input, DateTimeOffset now)
    {
        if (!OwnerRequestKinds.IsKnown(input.Kind))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidKind, "Unknown kind.");
        }

        Text(input.What, MaxWhatLength);
        Text(input.Why, MaxTextLength);
        Text(input.ExpectedBenefit, MaxTextLength);
        Text(input.Fallback, MaxTextLength);
        if (input.Evidence is not null && (input.Evidence.Length > MaxTextLength || input.Evidence.Any(IsForbiddenControl)))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "Invalid evidence.");
        }

        if (input.Steps is null || input.Steps.Count > MaxSteps || input.Steps.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > MaxStepLength || s.Any(IsForbiddenControl)))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "Invalid steps.");
        }

        if ((input.Kind == OwnerRequestKinds.HumanAction || input.Blocker is not null) && input.Steps.Count == 0)
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "A human action needs step-by-step instructions.");
        }

        if (!double.IsFinite(input.CostEur) || input.CostEur < 0 || input.CostEur > MaxCostEur)
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "Invalid cost.");
        }

        if (input.Deadline is { } deadline && deadline <= now)
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "The deadline must be in the future.");
        }

        if (input.Blocker is not null && (!OwnerRequestBlockers.IsKnown(input.Blocker) || string.IsNullOrWhiteSpace(input.MissionId)))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "A blocker is a known kind and names its mission.");
        }

        foreach (var id in new[] { input.MissionId, input.SubjectId })
        {
            if (id is not null && (id.Length is 0 or > 100 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))))
            {
                throw new OwnerRequestException(OwnerRequestCodes.InvalidField, "Invalid id.");
            }
        }
    }

    private static void Text(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(IsForbiddenControl))
        {
            throw new OwnerRequestException(OwnerRequestCodes.InvalidField, $"Text fields are 1..{max.ToString(CultureInfo.InvariantCulture)} characters of plain text.");
        }
    }

    private static bool IsForbiddenControl(char c) => char.IsControl(c) && c is not ('\r' or '\n' or '\t');
}

public static class OwnerRequestActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
    public const string System = "system";
}
