using Ryzhuk.Assistant.Core.Budget;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Summary;

/// <summary>WEEKLY1: the pure spend forecast (integer cents, calendar month boundaries), no host and no clock.</summary>
public sealed class SpendForecastTests
{
    [Theory]
    // No cap at all: nothing to forecast.
    [InlineData(2026, 11, 10, 700L, 1000L, null, "nessun_tetto", null)]
    // Zero spend in the window: under control, nothing is ever reached.
    [InlineData(2026, 11, 10, 0L, 0L, 5000L, "sotto_controllo", null)]
    // 100 cents a day, 1000 left, 10 days from the 10th of a 30-day month: day 20.
    [InlineData(2026, 11, 10, 700L, 1000L, 2000L, "a_rischio", "2026-11-20")]
    // The month is already over the cap.
    [InlineData(2026, 11, 10, 700L, 2500L, 2000L, "superato", null)]
    // Exactly at the cap with spend still running: reached today.
    [InlineData(2026, 11, 10, 700L, 2000L, 2000L, "a_rischio", "2026-11-10")]
    // Not divisible: 1000 cents in 7 days, 1000 left = exactly 7 days.
    [InlineData(2026, 11, 10, 1000L, 0L, 1000L, "a_rischio", "2026-11-17")]
    // Rounds up to the next whole day: 1000 in 7 days, 1001 left needs 8 days (7.007 rounded up).
    [InlineData(2026, 11, 10, 1000L, 0L, 1001L, "a_rischio", "2026-11-18")]
    // 28-day month (Feb 2027): reached on the last day, then one day too late.
    [InlineData(2027, 2, 27, 700L, 1900L, 2000L, "a_rischio", "2027-02-28")]
    [InlineData(2027, 2, 28, 700L, 1900L, 2000L, "sotto_controllo", null)]
    // 29-day month (Feb 2028, leap year).
    [InlineData(2028, 2, 28, 700L, 1900L, 2000L, "a_rischio", "2028-02-29")]
    [InlineData(2028, 2, 29, 700L, 1900L, 2000L, "sotto_controllo", null)]
    // 30-day month (April).
    [InlineData(2026, 4, 29, 700L, 1900L, 2000L, "a_rischio", "2026-04-30")]
    [InlineData(2026, 4, 30, 700L, 1900L, 2000L, "sotto_controllo", null)]
    // 31-day month (December): the forecast never spills into January.
    [InlineData(2026, 12, 30, 700L, 1900L, 2000L, "a_rischio", "2026-12-31")]
    [InlineData(2026, 12, 31, 700L, 1900L, 2000L, "sotto_controllo", null)]
    public void SpendForecast_Cases(int year, int month, int day, long spent7d, long monthSpent, long? cap, string expectedStatus, string? expectedDate)
    {
        var result = SpendForecast.Evaluate(spent7d, monthSpent, cap, new DateOnly(year, month, day));

        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedDate, result.CapReachedOn?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void SpendForecast_Average_IsTheWholeCentsOfTheSevenDayWindow()
    {
        var result = SpendForecast.Evaluate(2000, 3000, 3500, new DateOnly(2026, 11, 27));

        Assert.Equal(285, result.AvgPerDayCents);
        Assert.Equal(new DateOnly(2026, 11, 29), result.CapReachedOn);
    }

    [Fact]
    public void SpendForecast_HugeAmounts_DoNotOverflow()
    {
        var result = SpendForecast.Evaluate(BudgetMoney.MaxCents, 0, BudgetMoney.MaxCents, new DateOnly(2026, 11, 1));

        Assert.Equal("a_rischio", result.Status);
        Assert.Equal(new DateOnly(2026, 11, 8), result.CapReachedOn);
    }
}
