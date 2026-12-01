using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b2: the four limit columns of a mission (budget, deadline, steps, review cycles) are written once at creation and then
/// changed ONLY by <see cref="MissionStore.UpdateLimits"/>; an upsert (every engine checkpoint) never moves them.
/// </summary>
public sealed class MissionStoreLimitsTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-store-limits-" + Guid.NewGuid().ToString("n"));

    public MissionStoreLimitsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private MissionStore NewStore() => new(new AssistantDataPaths(_root));

    // MissionRecord equality compares its list members by reference: compare the limit columns, status and timestamp.
    private static void AssertUnchanged(MissionRecord before, MissionRecord after) => Assert.Equal(
        (before.BudgetCapEur, before.DeadlineUtc, before.MaxSteps, before.MaxReviewCycles, before.Status, before.UpdatedAt),
        (after.BudgetCapEur, after.DeadlineUtc, after.MaxSteps, after.MaxReviewCycles, after.Status, after.UpdatedAt));

    private static MissionRecord WithLimits() => NewRecord(Iso(Start)) with
    {
        BudgetCapEur = 10m,
        DeadlineUtc = Iso(Start.AddHours(5)),
        MaxSteps = 50,
        MaxReviewCycles = 2,
    };

    [Fact]
    public void UpsertDoesNotChangeTheLimitColumns_ButUpdateLimitsDoes()
    {
        var store = NewStore();
        var original = WithLimits();
        store.Save(original);

        // A checkpoint save that carries different limit values: everything else is written, the limits are not.
        store.Save(original with { BudgetCapEur = 999m, DeadlineUtc = Iso(Start.AddHours(900)), MaxSteps = 9999, MaxReviewCycles = 99, SpentEur = 3m, StepCount = 4 });
        var afterUpsert = store.Get(original.Id)!;
        Assert.Equal(10m, afterUpsert.BudgetCapEur);
        Assert.Equal(Iso(Start.AddHours(5)), afterUpsert.DeadlineUtc);
        Assert.Equal(50, afterUpsert.MaxSteps);
        Assert.Equal(2, afterUpsert.MaxReviewCycles);
        Assert.Equal(3m, afterUpsert.SpentEur);
        Assert.Equal(4, afterUpsert.StepCount);

        var result = store.UpdateLimits(original.Id, 20m, Iso(Start.AddHours(6)), 60, 3);

        Assert.Equal(MissionLimitsUpdateResult.Updated, result);
        var afterUpdate = store.Get(original.Id)!;
        Assert.Equal(20m, afterUpdate.BudgetCapEur);
        Assert.Equal(Iso(Start.AddHours(6)), afterUpdate.DeadlineUtc);
        Assert.Equal(60, afterUpdate.MaxSteps);
        Assert.Equal(3, afterUpdate.MaxReviewCycles);
        // Nothing else moved: not the progress, not the status, not the transcript.
        Assert.Equal(
            (afterUpsert.SpentEur, afterUpsert.StepCount, afterUpsert.ReviewCycles, afterUpsert.Status, afterUpsert.PauseReason, afterUpsert.TranscriptJson, afterUpsert.Goal),
            (afterUpdate.SpentEur, afterUpdate.StepCount, afterUpdate.ReviewCycles, afterUpdate.Status, afterUpdate.PauseReason, afterUpdate.TranscriptJson, afterUpdate.Goal));
    }

    [Fact]
    public void UpdateLimitsCanClearAnOptionalLimitBackToTheGlobalCap()
    {
        var store = NewStore();
        var original = WithLimits();
        store.Save(original);

        Assert.Equal(MissionLimitsUpdateResult.Updated, store.UpdateLimits(original.Id, 10m, null, null, null));

        var after = store.Get(original.Id)!;
        Assert.Null(after.DeadlineUtc);
        Assert.Null(after.MaxSteps);
        Assert.Null(after.MaxReviewCycles);
    }

    [Theory]
    [InlineData(MissionStatus.Completed)]
    [InlineData(MissionStatus.Failed)]
    [InlineData(MissionStatus.Cancelled)]
    public void UpdateLimitsRefusesATerminalMission_AndChangesNothing(MissionStatus status)
    {
        var store = NewStore();
        var original = WithLimits() with { Status = status };
        store.Save(original);

        Assert.Equal(MissionLimitsUpdateResult.Terminal, store.UpdateLimits(original.Id, 99m, null, 999, 9));

        AssertUnchanged(original, store.Get(original.Id)!);
    }

    [Theory]
    [InlineData(MissionStatus.Draft)]
    [InlineData(MissionStatus.Running)]
    [InlineData(MissionStatus.Paused)]
    [InlineData(MissionStatus.AwaitingApproval)]
    public void UpdateLimitsAcceptsEveryNonTerminalMission_AndNeverChangesItsStatus(MissionStatus status)
    {
        var store = NewStore();
        var original = WithLimits() with { Status = status, PauseReason = status == MissionStatus.Paused ? "limit_budget" : null };
        store.Save(original);

        Assert.Equal(MissionLimitsUpdateResult.Updated, store.UpdateLimits(original.Id, 12m, null, 51, 2));

        var after = store.Get(original.Id)!;
        Assert.Equal(status, after.Status);
        Assert.Equal(original.PauseReason, after.PauseReason);
    }

    [Theory]
    [InlineData("mission-doesnotexist")]
    [InlineData("x' OR '1'='1")]
    [InlineData("")]
    [InlineData("mission-\0nul")]
    public void UpdateLimitsOnAnUnknownOrHostileIdIsNotFound_AndTouchesNoRow(string id)
    {
        var store = NewStore();
        var original = WithLimits();
        store.Save(original);

        Assert.Equal(MissionLimitsUpdateResult.NotFound, store.UpdateLimits(id, 99m, null, 999, 9));

        AssertUnchanged(original, store.Get(original.Id)!);
    }
}
