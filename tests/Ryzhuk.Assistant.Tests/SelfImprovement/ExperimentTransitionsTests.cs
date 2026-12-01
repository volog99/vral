using Ryzhuk.Assistant.Core.SelfImprovement;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>TASK-017: the experiment state machine allows three moves, forward only; the other thirteen pairs are rejected.</summary>
public sealed class ExperimentTransitionsTests
{
    public static TheoryData<ExperimentStatus, ExperimentStatus, bool> AllPairs()
    {
        var data = new TheoryData<ExperimentStatus, ExperimentStatus, bool>();
        foreach (var from in Enum.GetValues<ExperimentStatus>())
        {
            foreach (var to in Enum.GetValues<ExperimentStatus>())
            {
                var allowed = (from, to) is
                    (ExperimentStatus.Sandbox, ExperimentStatus.Measured)
                    or (ExperimentStatus.Measured, ExperimentStatus.Promoted)
                    or (ExperimentStatus.Promoted, ExperimentStatus.RolledBack);
                data.Add(from, to, allowed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Only_the_three_forward_moves_are_allowed(ExperimentStatus from, ExperimentStatus to, bool expected)
    {
        Assert.Equal(expected, ExperimentTransitions.IsAllowed(from, to));
    }

    [Fact]
    public void All_sixteen_pairs_are_covered_and_exactly_three_are_allowed()
    {
        var pairs = AllPairs().Select(row => ((ExperimentStatus)row[0], (ExperimentStatus)row[1], (bool)row[2])).ToList();

        Assert.Equal(16, pairs.Count);
        Assert.Equal(3, pairs.Count(p => p.Item3));
    }

    [Fact]
    public void An_undefined_status_is_never_allowed()
    {
        Assert.False(ExperimentTransitions.IsAllowed((ExperimentStatus)99, ExperimentStatus.Measured));
        Assert.False(ExperimentTransitions.IsAllowed(ExperimentStatus.Sandbox, (ExperimentStatus)99));
    }

    [Theory]
    [InlineData(ExperimentStatus.Sandbox, "sandbox")]
    [InlineData(ExperimentStatus.Measured, "measured")]
    [InlineData(ExperimentStatus.Promoted, "promoted")]
    [InlineData(ExperimentStatus.RolledBack, "rolled_back")]
    public void The_wire_form_round_trips(ExperimentStatus status, string wire)
    {
        Assert.Equal(wire, ExperimentStatuses.ToWire(status));
        Assert.True(ExperimentStatuses.TryParse(wire, out var parsed));
        Assert.Equal(status, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sandbox")]
    [InlineData("rolledback")]
    public void An_unknown_wire_value_is_refused(string? wire)
    {
        Assert.False(ExperimentStatuses.TryParse(wire, out _));
    }
}
