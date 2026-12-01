using Ryzhuk.Assistant.Core.Runtime;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Approvals;

/// <summary>FEATS2-A criterion 4: one shared formatter for the decision-time token.</summary>
public sealed class DecisionTimingTests
{
    private static readonly DateTimeOffset T0 = new(2099, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Formats_clamps_and_unknown()
    {
        Assert.Equal("decide_ms", DecisionTiming.Token);
        Assert.Equal("unknown", DecisionTiming.Unknown);
        Assert.Equal(31_536_000_000L, DecisionTiming.MaxMs);
        Assert.Equal("decide_ms=1500", DecisionTiming.Format(T0, T0.AddMilliseconds(1500)));
        Assert.Equal("decide_ms=0", DecisionTiming.Format(T0, T0));
        Assert.Equal("decide_ms=3600000", DecisionTiming.Format(T0, T0.AddHours(1).ToOffset(TimeSpan.FromHours(5))));
        Assert.Equal("decide_ms=unknown", DecisionTiming.Format(null, T0));
        Assert.Equal("decide_ms=unknown", DecisionTiming.Format(T0, T0.AddMilliseconds(-1)));
        Assert.Equal("decide_ms=" + DecisionTiming.MaxMs, DecisionTiming.Format(T0, T0.AddDays(365).AddMinutes(1)));
        Assert.Equal("decide_ms=" + DecisionTiming.MaxMs, DecisionTiming.Format(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
        Assert.Equal("decide_ms=250", DecisionTiming.FormatIso(T0.ToString("O"), T0.AddMilliseconds(250)));
        Assert.Equal("decide_ms=unknown", DecisionTiming.FormatIso("not-a-date", T0));
        Assert.Equal("decide_ms=unknown", DecisionTiming.FormatIso("", T0));
        Assert.Equal("decide_ms=unknown", DecisionTiming.FormatIso(null, T0));
    }
}
