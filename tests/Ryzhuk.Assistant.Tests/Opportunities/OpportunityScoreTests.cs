using Ryzhuk.Assistant.Core.Opportunities;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Opportunities;

public sealed class OpportunityScoreTests
{
    private static double Score(double cost = 50, double hours = 20, double revenue = 900, double prob = 0.5, int days = 30, double fit = 1, double risk = 0) =>
        OpportunityScore.Compute(cost, hours, revenue, prob, days, fit, risk).Score;

    [Fact]
    public void Compute_matches_hand_calculation()
    {
        // denom = 50 + 20*15 = 350; ratio = 900*0.5/350; base = 100*ratio/(ratio+1) = 56.25; timeFactor = 1/(1+30/90) = 0.75.
        var b = OpportunityScore.Compute(50, 20, 900, 0.5, 30, 1, 0);
        Assert.Equal(450.0 / 350.0, b.Ratio, 10);
        Assert.Equal(56.25, b.Base, 10);
        Assert.Equal(0.75, b.TimeFactor, 10);
        Assert.Equal(1, b.FitFactor, 10);
        Assert.Equal(1, b.RiskFactor, 10);
        Assert.Equal(42.19, b.Score); // 56.25 * 0.75 = 42.1875
        // fit 0 and risk 1 halve it twice more: 56.25 * 0.75 * 0.5 * 0.5 = 10.546875
        Assert.Equal(10.55, Score(fit: 0, risk: 1));
    }

    [Fact]
    public void Compute_is_monotonic()
    {
        var baseline = Score();
        Assert.True(Score(cost: 500) < baseline);
        Assert.True(Score(hours: 200) < baseline);
        Assert.True(Score(days: 300) < baseline);
        Assert.True(Score(risk: 0.5) < baseline);
        Assert.True(Score(fit: 0.5) < baseline);
        Assert.True(Score(revenue: 9000) > baseline);
        Assert.True(Score(prob: 0.9) > baseline);
        Assert.True(Score(prob: 0.4, fit: 0.9, risk: 0.2) < Score(prob: 0.4, fit: 1, risk: 0.2));
    }

    [Fact]
    public void Compute_uses_denominator_one_for_zero_cost_and_hours()
    {
        var b = OpportunityScore.Compute(0, 0, 10, 0.5, 0, 1, 0);
        Assert.Equal(5.0, b.Ratio, 10);
        Assert.Equal(83.33, b.Score); // 100 * 5/6
        Assert.Equal(0, OpportunityScore.Compute(0, 0, 0, 0, 0, 1, 0).Score);
    }

    [Fact]
    public void Compute_stays_within_0_100_for_extreme_finite_inputs()
    {
        var b = OpportunityScore.Compute(0, 0, 1e300, 1, 0, 1, 0);
        Assert.InRange(b.Score, 0, 100);
    }

    [Theory]
    [InlineData(double.NaN, 0, 1, 0.5, 1, 0)]
    [InlineData(double.PositiveInfinity, 0, 1, 0.5, 1, 0)]
    [InlineData(0, double.NaN, 1, 0.5, 1, 0)]
    [InlineData(0, 0, double.PositiveInfinity, 0.5, 1, 0)]
    [InlineData(0, 0, 1, double.NaN, 1, 0)]
    [InlineData(0, 0, 1, 0.5, double.NegativeInfinity, 0)]
    [InlineData(0, 0, 1, 0.5, 1, double.NaN)]
    [InlineData(double.MaxValue, double.MaxValue, 1, 0.5, 1, 0)]
    public void Compute_rejects_non_finite(double cost, double hours, double revenue, double prob, double fit, double risk) =>
        Assert.ThrowsAny<ArgumentException>(() => OpportunityScore.Compute(cost, hours, revenue, prob, 10, fit, risk));
}
