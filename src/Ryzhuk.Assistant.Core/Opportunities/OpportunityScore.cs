namespace Ryzhuk.Assistant.Core.Opportunities;

/// <summary>The intermediate values of <see cref="OpportunityScore.Compute"/>, so the panel can show how a score came about.</summary>
public sealed record OpportunityScoreBreakdown(double Ratio, double Base, double TimeFactor, double FitFactor, double RiskFactor, double Score);

/// <summary>Deterministic opportunity score (0..100); pure and static, no clock and no model.</summary>
public static class OpportunityScore
{
    /// <summary>Owner time is valued at this many euros per hour in the cost denominator.</summary>
    public const double HourlyValueEur = 15;

    /// <summary>
    /// <c>denom = max(1, cost + ownerHours * 15)</c>; <c>ratio = revenue * probability / denom</c>; <c>base = 100 * ratio / (ratio + 1)</c>;
    /// <c>timeFactor = 1 / (1 + days / 90)</c>; <c>fitFactor = 0.5 + 0.5 * fit</c>; <c>riskFactor = 1 - 0.5 * risk</c>;
    /// <c>score = round(base * timeFactor * fitFactor * riskFactor, 2)</c> clamped to 0..100.
    /// More cost, hours, days or risk lowers the score; more revenue, probability or fit raises it.
    /// Callers validate ranges (probability, fit and risk in 0..1, the rest non-negative); this method only guarantees that a
    /// NaN/Infinity input or intermediate value throws <see cref="ArgumentOutOfRangeException"/> instead of producing a score.
    /// </summary>
    public static OpportunityScoreBreakdown Compute(double costEur, double ownerHours, double expectedRevenue90dEur, double probability, int timeToFirstEuroDays, double fit, double risk)
    {
        var denom = Finite(Math.Max(1, costEur + ownerHours * HourlyValueEur), "cost/hours");
        var ratio = Finite(expectedRevenue90dEur * probability / denom, "revenue/probability");
        var baseScore = Finite(100 * ratio / (ratio + 1), "ratio");
        var timeFactor = Finite(1 / (1 + (double)timeToFirstEuroDays / 90), "days");
        var fitFactor = Finite(0.5 + 0.5 * fit, "fit");
        var riskFactor = Finite(1 - 0.5 * risk, "risk");
        var score = Math.Clamp(Math.Round(baseScore * timeFactor * fitFactor * riskFactor, 2, MidpointRounding.AwayFromZero), 0, 100);
        return new OpportunityScoreBreakdown(ratio, baseScore, timeFactor, fitFactor, riskFactor, Finite(score, "score"));
    }

    private static double Finite(double value, string what) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(what, "The input produced a non-finite value.");
}
