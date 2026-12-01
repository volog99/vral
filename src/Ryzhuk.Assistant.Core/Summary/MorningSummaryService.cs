using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Orchestration;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>What the assistant did since <c>Since</c>: counts only, never any text of a conversation, approval or audit entry.</summary>
public sealed record MorningSummaryDone(
    int ChatMessages,
    int MissionsCompleted,
    int MissionsFailed,
    int ApprovalsDecided,
    int BudgetMovements,
    int MissionActions,
    int OtherActions)
{
    public int Total => ChatMessages + MissionsCompleted + MissionsFailed + ApprovalsDecided + BudgetMovements + MissionActions + OtherActions;
}

/// <summary>One approval awaiting the owner: the action kind name and the short id only (never the reason or the payload).</summary>
public sealed record MorningSummaryApproval(string Kind, string ShortId);

/// <summary>What waits for the owner. <paramref name="Approvals"/> is capped to <see cref="MorningSummaryService.MaxListedApprovals"/>.</summary>
public sealed record MorningSummaryPending(int ApprovalCount, int Proposals, int? ModelProposals, IReadOnlyList<MorningSummaryApproval> Approvals);

/// <summary>
/// TASK046C3: the delegated work at build time (counts and amounts only, never a goal or activity title). <c>Verified</c> = completed
/// with certainty <see cref="AgentCertainty.Alta"/>, <c>Waiting</c> = approval required, <c>Failed</c> = failed or refused, all on
/// the steps of active goals; spend in cents for today and this month next to each limit (null = no limit). <c>Partial</c>: the
/// overview was capped or a step could not be read, so the counts are lower bounds, never exact.
/// </summary>
public sealed record MorningSummaryOrchestrator(
    int ActiveGoals,
    int Verified,
    int Waiting,
    int Failed,
    long DaySpentCents,
    long? DayLimitCents,
    long MonthSpentCents,
    long? MonthLimitCents,
    bool Partial = false);

public sealed record MorningSummary(
    DateTimeOffset Since,
    DateTimeOffset GeneratedAt,
    MorningSummaryDone Done,
    MorningSummaryPending Pending,
    IReadOnlyList<MorningSummaryOpportunity>? Opportunities,
    int OpportunitiesTotal,
    int OpportunitiesNew,
    string Text,
    MorningSummaryOrchestrator? Orchestrator = null,
    IReadOnlyList<ActionCard>? Cards = null,
    int CardsOther = 0,
    Ryzhuk.Assistant.Core.Autonomy.DecisionFatigue? Fatigue = null);

/// <summary>The number of model parameter proposals the owner could apply now (read-only; <c>null</c> when the source cannot answer, which is not the same as zero).</summary>
public interface IPendingModelProposalSource
{
    Task<int?> CountApplicableAsync(CancellationToken cancellationToken);
}

/// <summary>
/// TASK-049a: the deterministic Italian morning summary (no model involved). <see cref="BuildAsync"/> and
/// <see cref="PreviewAsync"/> only read; <see cref="SendAsync"/> builds the same summary and then appends ONE
/// <see cref="SentAction"/> audit entry (counts only), whose <c>until</c> (the <c>now</c> the summary was built at, else its own time) is the <c>since</c> of the next summary. Sending it to the owner
/// is a separate slice (TASK-049b): this service neither schedules nor transmits anything.
/// </summary>
public sealed class MorningSummaryService
{
    public const string SentAction = "summary.morning.sent";
    public const int MaxListedApprovals = 5;
    public const int MaxListedOpportunities = 5;

    private static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(24);

    private readonly AuditLedger _audit;
    private readonly ApprovalsService _approvals;
    private readonly ConversationStore _conversations;
    private readonly MissionStore _missions;
    private readonly IPendingModelProposalSource _modelProposals;
    private readonly IOpportunitySource? _opportunities;
    private readonly OrchestratorOverview? _overview;
    private readonly BudgetService? _budget;
    private readonly IActionCardSource? _cards;
    private readonly Ryzhuk.Assistant.Core.Autonomy.DecisionFatigueService? _fatigue;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public MorningSummaryService(
        AuditLedger audit,
        ApprovalsService approvals,
        ConversationStore conversations,
        MissionStore missions,
        IPendingModelProposalSource modelProposals,
        TimeProvider? timeProvider = null,
        IOpportunitySource? opportunities = null,
        OrchestratorOverview? overview = null,
        BudgetService? budget = null,
        IActionCardSource? cards = null,
        Ryzhuk.Assistant.Core.Autonomy.DecisionFatigueService? fatigue = null)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(missions);
        ArgumentNullException.ThrowIfNull(modelProposals);
        _audit = audit;
        _approvals = approvals;
        _conversations = conversations;
        _missions = missions;
        _modelProposals = modelProposals;
        _opportunities = opportunities;
        _overview = overview;
        _budget = budget;
        _cards = cards;
        _fatigue = fatigue;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The <c>until</c> of the last <see cref="SentAction"/> entry (its own time when it has none), or <paramref name="now"/> minus 24 hours when there is none.</summary>
    public DateTimeOffset ResolveSince(DateTimeOffset now) => LastSent(_audit.ReadAll()) ?? now - DefaultWindow;

    /// <summary>Read-only preview since the last sent summary: appends nothing.</summary>
    public Task<MorningSummary> PreviewAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        return BuildAsync(ResolveSince(now), now, cancellationToken);
    }

    /// <summary>Builds the summary, then appends the one audit entry that moves the next <c>since</c> forward.</summary>
    public async Task<MorningSummary> SendAsync(string actor, string correlationId, CancellationToken cancellationToken)
    {
        // Serialized: a second call must see the entry of the first as its own "since".
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            var summary = await BuildAsync(ResolveSince(now), now, cancellationToken).ConfigureAwait(false);
            _audit.Write(
                actor: actor,
                action: SentAction,
                outcome: "ok",
                detail: string.Create(
                    CultureInfo.InvariantCulture,
                    $"until={now:O} correlation={correlationId} since={summary.Since:O} done={summary.Done.Total} approvals={summary.Pending.ApprovalCount} proposals={summary.Pending.Proposals} model_proposals={(summary.Pending.ModelProposals?.ToString(CultureInfo.InvariantCulture) ?? "unknown")} opportunities={(summary.Opportunities is null ? "unknown" : summary.OpportunitiesTotal.ToString(CultureInfo.InvariantCulture))}"));
            return summary;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>Pure aggregation of what happened in (<paramref name="since"/>, <paramref name="now"/>] and of what waits now.</summary>
    public async Task<MorningSummary> BuildAsync(DateTimeOffset since, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var done = CountDone(since, now);
        var pending = await CountPendingAsync(cancellationToken).ConfigureAwait(false);
        var window = await ListOpportunitiesAsync(since, now, cancellationToken).ConfigureAwait(false);
        var orchestrator = SnapshotOrchestrator();
        var cards = await ListCardsAsync(now, cancellationToken).ConfigureAwait(false);
        var text = MorningSummaryRenderer.Render(since, done, pending, window, _time.LocalTimeZone, orchestrator);
        return new MorningSummary(since, now, done, pending, window?.Items, window?.Total ?? 0, window?.New ?? 0, text, orchestrator, cards?.Items, cards?.Others ?? 0, _fatigue?.Compute());
    }

    /// <summary>No source registered is "none"; a source that cannot answer or throws is "unavailable" (<c>null</c>), never an invented zero. Cards never reach the rendered text.</summary>
    private async Task<ActionCardWindow?> ListCardsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_cards is null)
        {
            return new ActionCardWindow([], 0);
        }

        try
        {
            return await _cards.ListAsync(now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Overview or budget not registered, or either read throws: "unavailable" (<c>null</c>), never an invented zero.</summary>
    private MorningSummaryOrchestrator? SnapshotOrchestrator()
    {
        if (_overview is null || _budget is null)
        {
            return null;
        }

        try
        {
            int active = 0, verified = 0, waiting = 0, failed = 0;
            var overview = _overview.Build();
            var partial = overview.Truncated;
            foreach (var goal in overview.Goals.Where(g => g.Status == Goals.GoalStatuses.Active))
            {
                active++;
                foreach (var step in goal.Steps)
                {
                    if (step.RunStatus == OrchestratorOverview.Unknown)
                    {
                        partial = true;
                    }
                    else if (step.RunStatus == nameof(ExecutionStatus.Completed) && step.Certainty == AgentCertainty.Alta)
                    {
                        verified++;
                    }
                    else if (step.RunStatus == nameof(ExecutionStatus.ApprovalRequired))
                    {
                        waiting++;
                    }
                    else if (step.RunStatus is nameof(ExecutionStatus.Failed) or nameof(ExecutionStatus.Refused))
                    {
                        failed++;
                    }
                }
            }

            var spend = _budget.GetSpendAgainstLimits();
            return new MorningSummaryOrchestrator(active, verified, waiting, failed, spend.DaySpentCents, spend.PerDayCents, spend.MonthSpentCents, spend.PerMonthCents, partial);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>No source registered (a host without research) is "none"; a source that cannot answer or throws is "unavailable" (<c>null</c>), never an invented zero.</summary>
    private async Task<OpportunityWindow?> ListOpportunitiesAsync(DateTimeOffset since, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_opportunities is null)
        {
            return new OpportunityWindow([], 0, 0);
        }

        try
        {
            return await _opportunities.ListAsync(since, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private MorningSummaryDone CountDone(DateTimeOffset since, DateTimeOffset now)
    {
        // Deliberately on the full ReadAll (QUALFIX1-S7): the window is time-based ("since" can be arbitrarily old) and the ledger's wall-clock
        // "at" is not guaranteed monotonic, so a bounded ReadRecent window cannot be proven equivalent. ResolveSince stays on ReadAll for the same reason.
        int chat = 0, approvals = 0, budget = 0, missionActions = 0, other = 0;
        foreach (var record in _audit.ReadAll())
        {
            if (!TryParse(record.At, out var at) || at <= since || at > now || record.Action == SentAction)
            {
                continue;
            }

            switch (Categorize(record.Action))
            {
                case AuditCategory.Chat: chat++; break;
                case AuditCategory.Approval: approvals++; break;
                case AuditCategory.Budget: budget++; break;
                case AuditCategory.Mission: missionActions++; break;
                default: other++; break;
            }
        }

        int completed = 0, failed = 0;
        foreach (var mission in _missions.ListAll())
        {
            if (!TryParse(mission.UpdatedAt, out var updated) || updated <= since || updated > now)
            {
                continue;
            }

            if (mission.Status == MissionStatus.Completed)
            {
                completed++;
            }
            else if (mission.Status == MissionStatus.Failed)
            {
                failed++;
            }
        }

        return new MorningSummaryDone(chat, completed, failed, approvals, budget, missionActions, other);
    }

    private async Task<MorningSummaryPending> CountPendingAsync(CancellationToken cancellationToken)
    {
        var approvals = _approvals.ListPending()
            .OrderBy(a => a.CreatedAt, StringComparer.Ordinal)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();
        var listed = approvals.Take(MaxListedApprovals).Select(a => new MorningSummaryApproval(KindName(a), ShortId(a.Id))).ToList();
        var proposals = _conversations.CountProposals(ProposalStatus.AwaitingOwnerConfirmation);
        var modelProposals = await _modelProposals.CountApplicableAsync(cancellationToken).ConfigureAwait(false);
        return new MorningSummaryPending(approvals.Count, proposals, modelProposals, listed);
    }

    private static DateTimeOffset? LastSent(IReadOnlyList<AuditRecord> records)
    {
        // The window of a sent summary ends at the "now" it was built at, which precedes the entry's own time when building was slow:
        // using the entry's time would drop what was written in between from both windows.
        DateTimeOffset? last = null;
        DateTimeOffset lastAt = default;
        foreach (var record in records)
        {
            if (record.Action == SentAction && TryParse(record.At, out var at) && (last is null || at > lastAt))
            {
                lastAt = at;
                last = TryUntil(record.Detail, out var until) ? until : at;
            }
        }

        return last;
    }

    private static bool TryUntil(string? detail, out DateTimeOffset until)
    {
        until = default;
        const string prefix = "until=";
        if (detail is null || !detail.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var end = detail.IndexOf(' ', StringComparison.Ordinal);
        return TryParse(end < 0 ? detail[prefix.Length..] : detail[prefix.Length..end], out until);
    }

    private static bool TryParse(string value, out DateTimeOffset result) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result);

    private enum AuditCategory { Chat, Approval, Budget, Mission, Other }

    /// <summary>Maps an audit action to a category by its name only; an unknown action is "other".</summary>
    private static AuditCategory Categorize(string action) => action switch
    {
        "chat.message" => AuditCategory.Chat,
        "approval_approve" or "approval_deny" or "approval_auto_deny" => AuditCategory.Approval,
        "budget.model_spend" or "budget.entry.add" => AuditCategory.Budget,
        _ when action.StartsWith("mission.", StringComparison.Ordinal) => AuditCategory.Mission,
        _ => AuditCategory.Other,
    };

    /// <summary>The dispatch key of the action (a short fixed name such as <c>tool_call.execute</c>), else the approval kind; never free text.</summary>
    private static string KindName(ApprovalItemDto approval)
    {
        var key = approval.ActionKind;
        return key.Length is > 0 and <= 48 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-')
            ? key
            : RyzhukJson.EnumLabel(approval.Kind);
    }

    /// <summary>The prefix plus the first 8 characters of the identifier (<c>appr-1a2b3c4d</c>).</summary>
    internal static string ShortId(string id)
    {
        var dash = id.IndexOf('-', StringComparison.Ordinal);
        var length = Math.Min(id.Length, dash >= 0 ? dash + 9 : 8);
        return id[..length];
    }
}
