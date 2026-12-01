namespace Ryzhuk.Assistant.Core.Budget;

/// <summary>The forecast at the 7-day spend rate: status, whole cents per day and the day the monthly cap would be reached (null = not before month end).</summary>
public sealed record SpendForecastResult(string Status, long AvgPerDayCents, DateOnly? CapReachedOn);

/// <summary>
/// WEEKLY1: pure forecast of the monthly cap. The average is the spend of the last <see cref="WindowDays"/> days over
/// <see cref="WindowDays"/>; the day the cap is reached is computed with integer cents only (no floating point), rounding up to a
/// whole day, and is reported only when it falls within the calendar month of <c>today</c>.
/// </summary>
public static class SpendForecast
{
    public const int WindowDays = 7;

    public const string NoCap = "nessun_tetto";
    public const string UnderControl = "sotto_controllo";
    public const string AtRisk = "a_rischio";
    public const string Exceeded = "superato";

    public static SpendForecastResult Evaluate(long spentWindowCents, long monthSpentCents, long? monthCapCents, DateOnly today)
    {
        var average = spentWindowCents / WindowDays;
        if (monthCapCents is not { } cap)
        {
            return new SpendForecastResult(NoCap, average, null);
        }

        if (monthSpentCents > cap)
        {
            return new SpendForecastResult(Exceeded, average, null);
        }

        if (spentWindowCents <= 0)
        {
            return new SpendForecastResult(UnderControl, average, null);
        }

        // Whole days d with d * (spentWindow / 7) >= remaining, i.e. d = ceil(remaining * 7 / spentWindow); 0 = the cap is reached today.
        var remaining = cap - monthSpentCents;
        var days = checked((remaining * WindowDays) + spentWindowCents - 1) / spentWindowCents;
        var daysLeftInMonth = DateTime.DaysInMonth(today.Year, today.Month) - today.Day;
        return days <= daysLeftInMonth
            ? new SpendForecastResult(AtRisk, average, today.AddDays((int)days))
            : new SpendForecastResult(UnderControl, average, null);
    }
}
