using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Observability;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>The fixed kinds of morning action card, in tie-break order (FEATP1A).</summary>
public enum ActionCardType
{
    GoalDeadlineSoon,
    ApprovalsWaiting,
    BudgetNearCap,
    GoalStalled,
    Drift,
}

/// <summary>One action card: a short Italian text, a priority (1 = most urgent) and a GET route that shows the subject. Never carries a write action.</summary>
public sealed record ActionCard(string Id, ActionCardType Type, int Priority, string Text, string? GoalTitle, string ActionMethod, string ActionPath);

/// <param name="Items">At most <see cref="StoreActionCardSource.MaxCards"/> cards, most urgent first.</param>
/// <param name="Others">How many further cards did not fit.</param>
public sealed record ActionCardWindow(IReadOnlyList<ActionCard> Items, int Others);

/// <summary>The action cards of the morning summary; read-only. <c>null</c> = the source cannot answer, which is not the same as none.</summary>
public interface IActionCardSource
{
    Task<ActionCardWindow?> ListAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IActionCardSource"/> over the goals, approvals, missions and budget (FEATP1A). Fixed rules, no model: a deadline within three
/// days, a goal idle for a week, approvals waiting for at least half of their 24h lifetime (missions awaiting approval for more than a day) and the month's spend at 80% of its cap. Read-only; a failing
/// store answers <c>null</c> and only the exception type is logged (cancellation still propagates). The goal title is carried only in
/// <see cref="ActionCard.GoalTitle"/> (cut), never in the text.
/// </summary>
internal sealed class StoreActionCardSource(GoalService goals, ApprovalsService approvals, MissionStore missions, BudgetService? budget, ILogger<StoreActionCardSource>? logger = null, CardFeedbackStore? feedback = null, DriftSentinel? drift = null) : IActionCardSource
{
    internal const int MaxCards = 7;
    internal const int MaxGoalTitleLength = 80;
    internal const int DeadlineDays = 3;
    internal const int StalledDays = 7;
    // An ApprovalStore record lives 24h (ApprovalsService.Enqueue): it counts from half of that, while it can still expire unanswered.
    internal const int ApprovalWaitHours = 12;
    internal const int MissionWaitHours = 24;
    internal const int BudgetPercent = 80;
    internal const int MinPriority = 1;
    internal const int MaxPriority = 3;

    private const string Get = "GET";
    private const string GoalsPrefix = "/v1/assistant/goals/";

    private readonly CardFeedbackStore? _feedback = feedback;
    private readonly DriftSentinel? _drift = drift;
    private readonly ILogger<StoreActionCardSource> _logger = logger ?? NullLogger<StoreActionCardSource>.Instance;

    public Task<ActionCardWindow?> ListAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var cards = new List<ActionCard>();
            AddGoalCards(cards, now);
            AddApprovalsCard(cards, now);
            AddBudgetCard(cards);
            AddDriftCards(cards);
            var ordered = ApplyFeedback(cards)
                .OrderBy(c => c.Priority)
                .ThenBy(c => c.Type)
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .ToList();
            var items = ordered.Take(MaxCards).ToList();
            return Task.FromResult<ActionCardWindow?>(new ActionCardWindow(items, ordered.Count - items.Count));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the exception type: its message may carry a path.
            _logger.LogWarning("Action cards unavailable for the morning summary ({ExceptionType})", ex.GetType().Name);
            return Task.FromResult<ActionCardWindow?>(null);
        }
    }

    /// <summary>
    /// FEATP1B: a hidden type is dropped (so it is neither shown nor counted in "others"); "non_utile" lowers a card by one priority step and
    /// "utile" raises it by one, always within 1..3. The returned priority is the corrected one.
    /// </summary>
    private IEnumerable<ActionCard> ApplyFeedback(List<ActionCard> cards)
    {
        if (_feedback is null)
        {
            return cards;
        }

        var byType = _feedback.List().ToDictionary(f => f.Type, f => f.Value);
        if (byType.Count == 0)
        {
            return cards;
        }

        return cards
            .Where(c => !byType.TryGetValue(c.Type, out var value) || value != CardFeedbackValues.Hide)
            .Select(c => byType.TryGetValue(c.Type, out var value) ? c with { Priority = Adjust(c.Priority, value) } : c);
    }

    private static int Adjust(int priority, string value) => value switch
    {
        CardFeedbackValues.NotUseful => Math.Min(MaxPriority, priority + 1),
        CardFeedbackValues.Useful => Math.Max(MinPriority, priority - 1),
        _ => priority,
    };

    private void AddGoalCards(List<ActionCard> cards, DateTimeOffset now)
    {
        var horizon = now.AddDays(DeadlineDays);
        var idleSince = now.AddDays(-StalledDays);
        foreach (var view in goals.ListGoals(status: GoalStatuses.Active))
        {
            var goal = view.Goal;
            if (goal.Deadline is { } deadline && deadline <= horizon)
            {
                cards.Add(GoalCard(goal, "deadline:", ActionCardType.GoalDeadlineSoon, 1, DeadlineText(deadline - now)));
            }

            var lastActivity = goals.ListActivities(goal.Id).Aggregate(goal.UpdatedAt, (latest, a) => a.UpdatedAt > latest ? a.UpdatedAt : latest);
            if (lastActivity <= idleSince)
            {
                var days = (int)Math.Floor((now - lastActivity).TotalDays);
                cards.Add(GoalCard(goal, "stalled:", ActionCardType.GoalStalled, 2, "Obiettivo fermo da " + days.ToString(CultureInfo.InvariantCulture) + " giorni"));
            }
        }
    }

    private static string DeadlineText(TimeSpan remaining)
    {
        if (remaining < TimeSpan.Zero)
        {
            return "Scadenza superata";
        }

        if (remaining < TimeSpan.FromHours(24))
        {
            return "Scadenza entro 24 ore";
        }

        var days = (int)Math.Ceiling(remaining.TotalDays);
        return days == 1 ? "Scadenza tra 1 giorno" : "Scadenza tra " + days.ToString(CultureInfo.InvariantCulture) + " giorni";
    }

    /// <summary>The id carries the type so one goal can make a deadline card and a stalled card with distinct ids.</summary>
    private static ActionCard GoalCard(Goal goal, string idPrefix, ActionCardType type, int priority, string text) =>
        new(idPrefix + goal.Id, type, priority, text, CutTitle(goal.Title), Get, GoalsPrefix + goal.Id);

    private static string CutTitle(string title)
    {
        if (title.Length <= MaxGoalTitleLength)
        {
            return title;
        }

        // Never end on half of a surrogate pair.
        var length = char.IsHighSurrogate(title[MaxGoalTitleLength - 1]) ? MaxGoalTitleLength - 1 : MaxGoalTitleLength;
        return title[..length];
    }

    private void AddApprovalsCard(List<ActionCard> cards, DateTimeOffset now)
    {
        // Two sources, two cards: each action route lists only what its own card counts.
        var approvalsSince = now.AddHours(-ApprovalWaitHours);
        var approvalCount = approvals.ListPending().Count(a => TryParse(a.CreatedAt) is { } created && created <= approvalsSince && TryParse(a.ExpiresAt) is { } expires && expires > now);
        if (approvalCount > 0)
        {
            var text = approvalCount == 1
                ? "1 approvazione aspetta da almeno 12 ore"
                : approvalCount.ToString(CultureInfo.InvariantCulture) + " approvazioni aspettano da almeno 12 ore";
            cards.Add(new ActionCard("approvals", ActionCardType.ApprovalsWaiting, 1, text, null, Get, "/v1/assistant/approvals"));
        }

        var missionsSince = now.AddHours(-MissionWaitHours);
        var missionCount = missions.ListAll().Count(m => m.Status == MissionStatus.AwaitingApproval && TryParse(m.UpdatedAt) is { } updated && updated <= missionsSince);
        if (missionCount > 0)
        {
            var text = missionCount == 1
                ? "1 missione aspetta la tua approvazione da più di un giorno"
                : missionCount.ToString(CultureInfo.InvariantCulture) + " missioni aspettano la tua approvazione da più di un giorno";
            cards.Add(new ActionCard("missions-awaiting", ActionCardType.ApprovalsWaiting, 1, text, null, Get, "/v1/assistant/missions"));
        }
    }

    private void AddBudgetCard(List<ActionCard> cards)
    {
        if (budget is null)
        {
            return;
        }

        var spend = budget.GetSpendAgainstLimits();
        if (spend.PerMonthCents is not > 0 || spend.MonthSpentCents * 100 < BudgetPercent * spend.PerMonthCents.Value)
        {
            return;
        }

        var percent = spend.MonthSpentCents * 100 / spend.PerMonthCents.Value;
        cards.Add(new ActionCard("budget-month", ActionCardType.BudgetNearCap, 2, "Spesa del mese: " + percent.ToString(CultureInfo.InvariantCulture) + "% del tetto", null, Get, "/v1/assistant/budget"));
    }

    /// <summary>
    /// FEATO3: one card per drift signal (errors, latency, tokens); the text is fixed and numbers-only, the route lists the traces. The scan is
    /// skipped when the type is hidden, and a failing span read drops only these cards (only the exception type is logged).
    /// </summary>
    private void AddDriftCards(List<ActionCard> cards)
    {
        if (_drift is null || _feedback?.List().Any(f => f.Type == ActionCardType.Drift && f.Value == CardFeedbackValues.Hide) == true)
        {
            return;
        }

        try
        {
            foreach (var signal in _drift.Evaluate())
            {
                cards.Add(new ActionCard(signal.Id, ActionCardType.Drift, 2, signal.Text, null, Get, "/v1/assistant/traces"));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Drift cards unavailable for the morning summary ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>An unreadable date is "not eligible", never an exception and never an assumed value.</summary>
    private static DateTimeOffset? TryParse(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
}

/// <summary>The fixed JSON names of <see cref="ActionCardType"/>.</summary>
public static class ActionCardTypeNames
{
    public static string ToWire(ActionCardType type) => type switch
    {
        ActionCardType.GoalDeadlineSoon => "goal_deadline_soon",
        ActionCardType.ApprovalsWaiting => "approvals_waiting",
        ActionCardType.BudgetNearCap => "budget_near_cap",
        ActionCardType.GoalStalled => "goal_stalled",
        ActionCardType.Drift => "drift",        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown action card type."),
    };

    /// <summary>The exact wire name only: no case folding, no trim, no number.</summary>
    public static bool TryParse(string? wire, out ActionCardType type)
    {
        foreach (var candidate in Enum.GetValues<ActionCardType>())
        {
            if (string.Equals(ToWire(candidate), wire, StringComparison.Ordinal))
            {
                type = candidate;
                return true;
            }
        }

        type = default;
        return false;
    }
}
