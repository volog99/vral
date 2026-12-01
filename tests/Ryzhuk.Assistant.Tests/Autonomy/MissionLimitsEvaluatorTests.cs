using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>TASK-044b1: the pure rules. Effective limit = mission value ?? global cap, never above the cap; closed-set error codes.</summary>
public sealed class MissionLimitsEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly GlobalMissionCaps Caps = new(100m, 24, 200, 3);

    private static MissionRecord Record(
        decimal budget = 10m,
        decimal spent = 0m,
        int steps = 0,
        int cycles = 0,
        string? deadline = null,
        int? maxSteps = null,
        int? maxCycles = null,
        DateTimeOffset? createdAt = null) => new()
        {
            Id = "mission-test",
            Goal = "g",
            WorkingFolder = "w",
            Branch = "b",
            BudgetCapEur = budget,
            SpentEur = spent,
            AcceptanceCriteria = [],
            Status = MissionStatus.Running,
            TranscriptJson = "[]",
            StepCount = steps,
            ReviewCycles = cycles,
            DeadlineUtc = deadline,
            MaxSteps = maxSteps,
            MaxReviewCycles = maxCycles,
            CreatedAt = (createdAt ?? Now).ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt = Now.ToString("O", CultureInfo.InvariantCulture),
        };

    // ---- Validate (create time) ----

    [Fact]
    public void ValidateAcceptsMissionValuesBelowOrEqualToTheCaps()
    {
        Assert.Null(MissionLimitsEvaluator.Validate(new MissionLimitRequest(100m, Now.AddHours(24), 200, 3), Caps, Now)); // exactly the caps
        Assert.Null(MissionLimitsEvaluator.Validate(new MissionLimitRequest(0.01m, Now.AddMinutes(1), 1, 1), Caps, Now));
        Assert.Null(MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, null, null), Caps, Now)); // unset = global cap
    }

    [Fact]
    public void ValidateRejectsEveryKindAboveTheCap()
    {
        Assert.Equal("mission_limit_exceeds_cap", MissionLimitsEvaluator.Validate(new MissionLimitRequest(100.01m, null, null, null), Caps, Now));
        Assert.Equal("mission_limit_exceeds_cap", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, Now.AddHours(24).AddSeconds(1), null, null), Caps, Now));
        Assert.Equal("mission_limit_exceeds_cap", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, 201, null), Caps, Now));
        Assert.Equal("mission_limit_exceeds_cap", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, null, 4), Caps, Now));
        Assert.Equal("mission_limit_exceeds_cap", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, int.MaxValue, null), Caps, Now));
    }

    [Fact]
    public void ValidateRejectsNonPositiveOrPastValuesAsInvalid()
    {
        Assert.Equal("mission_limit_invalid", MissionLimitsEvaluator.Validate(new MissionLimitRequest(0m, null, null, null), Caps, Now));
        Assert.Equal("mission_limit_invalid", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, 0, null), Caps, Now));
        Assert.Equal("mission_limit_invalid", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, null, null, -1), Caps, Now));
        Assert.Equal("mission_limit_invalid", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, Now, null, null), Caps, Now)); // not in the future
        Assert.Equal("mission_limit_invalid", MissionLimitsEvaluator.Validate(new MissionLimitRequest(5m, Now.AddDays(-1), null, null), Caps, Now));
    }

    // ---- Effective ----

    [Fact]
    public void EffectiveIsMissionValueOtherwiseGlobalCap()
    {
        var withValues = Record(budget: 10m, deadline: Now.AddHours(2).ToString("O", CultureInfo.InvariantCulture), maxSteps: 7, maxCycles: 2);
        Assert.True(MissionLimitsEvaluator.TryEffective(withValues, Caps, out var effective));
        Assert.Equal(new EffectiveMissionLimits(10m, Now.AddHours(2), 7, 2), effective);

        // Legacy row: no deadline / steps / cycles columns => the global caps, deadline = created_at + MaxDurationHours.
        Assert.True(MissionLimitsEvaluator.TryEffective(Record(budget: 10m), Caps, out var legacy));
        Assert.Equal(new EffectiveMissionLimits(10m, Now.AddHours(24), 200, 3), legacy);
    }

    [Fact]
    public void EffectiveNeverExceedsTheCapEvenOnLegacyOrEditedRows()
    {
        var tooBig = Record(budget: 5000m, deadline: Now.AddDays(30).ToString("O", CultureInfo.InvariantCulture), maxSteps: 99999, maxCycles: 99);
        Assert.True(MissionLimitsEvaluator.TryEffective(tooBig, Caps, out var effective));
        Assert.Equal(new EffectiveMissionLimits(100m, Now.AddHours(24), 200, 3), effective);
    }

    [Fact]
    public void EffectiveIsUnavailableWhenARowCannotBeInterpreted()
    {
        Assert.False(MissionLimitsEvaluator.TryEffective(Record() with { CreatedAt = "not a date" }, Caps, out _));
        Assert.False(MissionLimitsEvaluator.TryEffective(Record(deadline: "tomorrow-ish"), Caps, out _));
        Assert.False(MissionLimitsEvaluator.TryEffective(Record(), new GlobalMissionCaps(0m, 24, 200, 3), out _)); // a non-positive cap is unavailable
    }

    [Fact]
    public void EffectiveDeadlineHonoursAnEarlierMissionDeadlineAndCapsALaterOne()
    {
        Assert.True(MissionLimitsEvaluator.TryEffective(Record(deadline: Now.AddHours(1).ToString("O", CultureInfo.InvariantCulture)), Caps, out var early));
        Assert.Equal(Now.AddHours(1), early.DeadlineUtc);

        // An offset deadline is compared as an instant.
        var offset = new DateTimeOffset(2026, 10, 16, 14, 0, 0, TimeSpan.FromHours(2));
        Assert.True(MissionLimitsEvaluator.TryEffective(Record(deadline: offset.ToString("O", CultureInfo.InvariantCulture)), Caps, out var viaOffset));
        Assert.Equal(offset.ToUniversalTime(), viaOffset.DeadlineUtc.ToUniversalTime());
    }

    // ---- FirstHit ----

    private static EffectiveMissionLimits Limits(MissionRecord record)
    {
        Assert.True(MissionLimitsEvaluator.TryEffective(record, Caps, out var effective));
        return effective;
    }

    [Fact]
    public void NothingIsHitBelowEveryLimit()
    {
        var record = Record(budget: 10m, spent: 9.99m, steps: 199, cycles: 2);
        Assert.Null(MissionLimitsEvaluator.FirstHit(record, Limits(record), Now.AddHours(24))); // deadline is "now > deadline": equal is not a hit
    }

    [Fact]
    public void BudgetIsHitWhenSpentReachesTheCap()
    {
        var record = Record(budget: 10m, spent: 10m);
        Assert.Equal(MissionLimitKind.Budget, MissionLimitsEvaluator.FirstHit(record, Limits(record), Now));
        var over = Record(budget: 10m, spent: 10.01m);
        Assert.Equal(MissionLimitKind.Budget, MissionLimitsEvaluator.FirstHit(over, Limits(over), Now));
    }

    [Fact]
    public void DeadlineIsHitStrictlyAfterTheInstant()
    {
        var record = Record();
        var limits = Limits(record);
        Assert.Null(MissionLimitsEvaluator.FirstHit(record, limits, limits.DeadlineUtc));
        Assert.Equal(MissionLimitKind.Deadline, MissionLimitsEvaluator.FirstHit(record, limits, limits.DeadlineUtc.AddTicks(1)));
    }

    [Fact]
    public void StepsAndReviewCyclesAreHitAtTheMaximum()
    {
        var steps = Record(steps: 200);
        Assert.Equal(MissionLimitKind.Steps, MissionLimitsEvaluator.FirstHit(steps, Limits(steps), Now));
        var cycles = Record(cycles: 3);
        Assert.Equal(MissionLimitKind.ReviewCycles, MissionLimitsEvaluator.FirstHit(cycles, Limits(cycles), Now));
    }

    [Fact]
    public void WhenSeveralAreHitTheOrderIsBudgetDeadlineStepsCycles()
    {
        var all = Record(budget: 10m, spent: 10m, steps: 200, cycles: 3);
        Assert.Equal(MissionLimitKind.Budget, MissionLimitsEvaluator.FirstHit(all, Limits(all), Now.AddDays(5)));
        var noBudget = Record(steps: 200, cycles: 3);
        Assert.Equal(MissionLimitKind.Deadline, MissionLimitsEvaluator.FirstHit(noBudget, Limits(noBudget), Now.AddDays(5)));
        Assert.Equal(MissionLimitKind.Steps, MissionLimitsEvaluator.FirstHit(noBudget, Limits(noBudget), Now));
    }

    [Fact]
    public void ClosedSetLabelsAndPauseReasons()
    {
        Assert.Equal(["budget", "deadline", "steps", "review_cycles"], Enum.GetValues<MissionLimitKind>().Select(MissionLimitsEvaluator.KindLabel));
        Assert.Equal(["limit_budget", "limit_deadline", "limit_steps", "limit_review_cycles"], Enum.GetValues<MissionLimitKind>().Select(MissionLimitsEvaluator.PauseReason));
    }
}
