using System.Globalization;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;

namespace Ryzhuk.Assistant.Core.Summary;

/// <summary>
/// WEEKLY1: the spend of the last 7 days next to the month's caps and the forecast. Amounts are integer cents; a cap is null when
/// the owner set none; <paramref name="CapReachedOn"/> is null unless <paramref name="Status"/> is <see cref="SpendForecast.AtRisk"/>.
/// </summary>
public sealed record WeeklySummaryBudget(
    long Spent7dCents,
    long AvgPerDayCents,
    long? PerDayCents,
    long? PerMonthCents,
    long MonthSpentCents,
    DateOnly? CapReachedOn,
    string Status);

public sealed record WeeklySummary(
    DateTimeOffset Since,
    DateTimeOffset Until,
    MorningSummaryDone Done,
    MorningSummaryPending Pending,
    WeeklySummaryBudget Budget,
    string TextIt,
    RoutingWeek? Routing = null);

/// <summary>
/// WEEKLY1: the weekly summary. The counts come from <see cref="MorningSummaryService.BuildAsync"/> over (now - 7 days, now]
/// (the audit scan is not repeated here); the budget block comes from <see cref="BudgetService"/>. Read-only: nothing is written or audited.
/// </summary>
public sealed class WeeklySummaryService(MorningSummaryService morning, BudgetService budget, TimeProvider? timeProvider = null, RoutingRegretStore? routing = null)
{
    public const int WindowDays = SpendForecast.WindowDays;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<WeeklySummary> BuildAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var since = now.AddDays(-WindowDays);
        var counts = await morning.BuildAsync(since, now, cancellationToken).ConfigureAwait(false);
        var window = budget.GetSpendSince();
        var limits = budget.GetSpendAgainstLimits();
        var forecast = SpendForecast.Evaluate(window.SpentCents, limits.MonthSpentCents, limits.PerMonthCents, window.Today);
        var block = new WeeklySummaryBudget(
            window.SpentCents, forecast.AvgPerDayCents, limits.PerDayCents, limits.PerMonthCents, limits.MonthSpentCents, forecast.CapReachedOn, forecast.Status);
        var text = WeeklySummaryRenderer.Render(since, now, _time.LocalTimeZone, counts.Done, counts.Pending, block);
        if (routing is null)
        {
            return new WeeklySummary(since, now, counts.Done, counts.Pending, block, text);
        }

        RoutingWeek week;
        try
        {
            week = routing.Aggregate(since, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The routing block is a nice-to-have: an unreadable store must not lose done/pending/budget.
            return new WeeklySummary(since, now, counts.Done, counts.Pending, block, text);
        }

        return new WeeklySummary(since, now, counts.Done, counts.Pending, block, text + " " + RoutingSentence(week), week);
    }

    /// <summary>FEATR3: one sentence on how often routed answers were redone or corrected; a trend, never a verdict on one answer.</summary>
    internal static string RoutingSentence(RoutingWeek week)
    {
        if (week.Answers <= 0)
        {
            return "Instradamento: nessuna risposta instradata registrata questa settimana (il conteggio richiede la tracciatura attiva).";
        }

        var percent = (int)Math.Round(100.0 * week.Redone / week.Answers, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"Instradamento: su {week.Answers} risposte instradate, {week.Redone} rifatte o corrette ({percent}%), da leggere come tendenza.");
    }
}
