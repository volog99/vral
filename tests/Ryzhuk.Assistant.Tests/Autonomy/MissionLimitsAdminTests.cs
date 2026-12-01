using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>
/// TASK-044b2: the owner's changes of the level 4 limits (global caps and per-mission limits) with the real stores and the real
/// ledger on a temp data root, a fixed clock. The HTTP shell is covered by <see cref="MissionLimitsApiTests"/>.
/// </summary>
public sealed class MissionLimitsAdminTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-limits-admin-" + Guid.NewGuid().ToString("n"));
    private readonly MutableClock _clock = new(Start);
    private readonly AssistantDataPaths _paths;
    private readonly MissionStore _missions;
    private readonly MissionLimitsStore _caps;
    private AuditLedger _audit;
    private MissionLimitsAdmin _admin;

    public MissionLimitsAdminTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _missions = new MissionStore(_paths);
        _caps = new MissionLimitsStore(_paths);
        _audit = new AuditLedger(_paths);
        _admin = new MissionLimitsAdmin(_missions, _caps, _audit, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private int ChangeCount() => AuditAssert.CountByAction(_audit.ReadAll(), "autonomy.limits_change");

    private MissionRecord Seed(Func<MissionRecord, MissionRecord>? edit = null)
    {
        var record = NewRecord(Iso(Start), "mission-0123456789ab") with { BudgetCapEur = 10m };
        record = edit?.Invoke(record) ?? record;
        _missions.Save(record);
        return record;
    }

    // MissionRecord equality compares its list members by reference, so "nothing changed" is checked on the limit columns, status and timestamp.
    private void AssertUnchanged(MissionRecord before)
    {
        var after = _missions.Get(before.Id)!;
        Assert.Equal(
            (before.BudgetCapEur, before.DeadlineUtc, before.MaxSteps, before.MaxReviewCycles, before.Status, before.PauseReason, before.UpdatedAt),
            (after.BudgetCapEur, after.DeadlineUtc, after.MaxSteps, after.MaxReviewCycles, after.Status, after.PauseReason, after.UpdatedAt));
    }

    private static MissionLimitUpdate Update(decimal? budget = null, DateTimeOffset? deadline = null, int? steps = null, int? cycles = null) =>
        new(budget, deadline, steps, cycles);

    // ---- global caps ----

    [Fact]
    public void SetCaps_Valid_SavesAndWritesExactlyOneStructuredAuditLine()
    {
        Assert.False(_caps.TryRead(out _));

        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(ShippedExampleCaps));

        Assert.True(_caps.TryRead(out var saved));
        Assert.Equal(ShippedExampleCaps, saved);
        var line = Assert.Single(_audit.ReadAll(), r => r.Action == "autonomy.limits_change");
        Assert.Equal("kind=caps old=none new=budget:100,hours:24,steps:200,cycles:3", line.Detail);
        Assert.Equal("owner", line.Actor);
        Assert.Equal("allow", line.Outcome);

        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(GenerousCaps));
        Assert.Equal(2, ChangeCount());
        Assert.Equal("kind=caps old=budget:100,hours:24,steps:200,cycles:3 new=budget:1000,hours:8760,steps:100000,cycles:100", _audit.ReadAll().Last(r => r.Action == "autonomy.limits_change").Detail);
    }

    [Fact]
    public void SetCaps_AtTheShippedHardBounds_IsAccepted()
    {
        var atBounds = new GlobalMissionCaps(MissionLimitBounds.MaxBudgetEur, MissionLimitBounds.MaxDurationHours, MissionLimitBounds.MaxSteps, MissionLimitBounds.MaxReviewCycles);

        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(atBounds));

        Assert.Equal((1_000_000m, 8760, 100_000, 100_000), (MissionLimitBounds.MaxBudgetEur, MissionLimitBounds.MaxDurationHours, MissionLimitBounds.MaxSteps, MissionLimitBounds.MaxReviewCycles));
        Assert.True(_caps.TryRead(out var saved));
        Assert.Equal(atBounds, saved);
    }

    public static TheoryData<decimal, int, int, int, LimitsChangeStatus> RejectedCaps => new()
    {
        { 0m, 24, 200, 3, LimitsChangeStatus.Invalid },
        { -1m, 24, 200, 3, LimitsChangeStatus.Invalid },
        { 100m, 0, 200, 3, LimitsChangeStatus.Invalid },
        { 100m, 24, -5, 3, LimitsChangeStatus.Invalid },
        { 100m, 24, 200, 0, LimitsChangeStatus.Invalid },
        { 1_000_000.01m, 24, 200, 3, LimitsChangeStatus.OutOfRange },
        { 100m, 8761, 200, 3, LimitsChangeStatus.OutOfRange },
        { 100m, 24, 100_001, 3, LimitsChangeStatus.OutOfRange },
        { 100m, 24, 200, 100_001, LimitsChangeStatus.OutOfRange },
        { 100m, 24, int.MaxValue, 3, LimitsChangeStatus.OutOfRange },
        { decimal.MaxValue, 24, 200, 3, LimitsChangeStatus.OutOfRange },
    };

    [Theory]
    [MemberData(nameof(RejectedCaps))]
    public void SetCaps_Rejected_SavesNothing_AndAuditsNothing(decimal budget, int hours, int steps, int cycles, LimitsChangeStatus expected)
    {
        _caps.Save(ShippedExampleCaps);

        Assert.Equal(expected, _admin.SetCaps(new GlobalMissionCaps(budget, hours, steps, cycles)));

        Assert.True(_caps.TryRead(out var kept));
        Assert.Equal(ShippedExampleCaps, kept);
        Assert.Equal(0, ChangeCount());
    }

    [Fact]
    public void SetCaps_WhenTheAuditWriteFails_RollsBackToUnavailable()
    {
        _audit = new FailingAuditLedger(_paths);
        _admin = new MissionLimitsAdmin(_missions, _caps, _audit, _clock);

        Assert.Equal(LimitsChangeStatus.AuditFailed, _admin.SetCaps(ShippedExampleCaps));

        Assert.False(_caps.TryRead(out _)); // level 4 stays denied: a change that cannot be audited does not happen
        Assert.False(File.Exists(_paths.MissionLimitsPath));
    }

    [Fact]
    public void SetCaps_WhenTheAuditWriteFails_RestoresThePreviousCaps()
    {
        _caps.Save(ShippedExampleCaps);
        _audit = new FailingAuditLedger(_paths);
        _admin = new MissionLimitsAdmin(_missions, _caps, _audit, _clock);

        Assert.Equal(LimitsChangeStatus.AuditFailed, _admin.SetCaps(GenerousCaps));

        Assert.True(_caps.TryRead(out var kept));
        Assert.Equal(ShippedExampleCaps, kept);
    }

    [Fact]
    public async Task SetCaps_ConcurrentCalls_LeaveAValidFile_AndOneAuditLineEach()
    {
        var tasks = Enumerable.Range(1, 24)
            .Select(i => Task.Run(() => _admin.SetCaps(new GlobalMissionCaps(i, 24, 200 + i, 3))))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal(LimitsChangeStatus.Applied, r));
        Assert.True(_caps.TryRead(out var final));
        Assert.True(final.IsValid);
        Assert.Equal(24, ChangeCount());
    }

    // ---- per-mission limits ----

    [Fact]
    public void UpdateMission_AboveTheCap_IsRefused_EqualToTheCapIsAccepted()
    {
        _caps.Save(ShippedExampleCaps); // 100 EUR / 24 h / 200 steps / 3 cycles
        var mission = Seed();

        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(budget: 100.01m)));
        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(steps: 201)));
        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(cycles: 4)));
        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(deadline: Start.AddHours(24).AddSeconds(1))));
        AssertUnchanged(mission);
        Assert.Equal(0, ChangeCount());

        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, Update(100m, Start.AddHours(24), 200, 3)));
        var stored = _missions.Get(mission.Id)!;
        Assert.Equal((100m, 200, 3), (stored.BudgetCapEur, stored.MaxSteps, stored.MaxReviewCycles));
        Assert.Equal(Start.AddHours(24), DateTimeOffset.Parse(stored.DeadlineUtc!, System.Globalization.CultureInfo.InvariantCulture));
        var line = Assert.Single(_audit.ReadAll(), r => r.Action == "autonomy.limits_change");
        Assert.StartsWith($"kind=mission id={mission.Id} old=budget:10,", line.Detail, StringComparison.Ordinal);
        Assert.Equal("owner", line.Actor);
    }

    [Fact]
    public void UpdateMission_TheDeadlineCapIsMeasuredFromTheMissionCreation_NotFromNow()
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed();
        _clock.Advance(TimeSpan.FromHours(20)); // creation + 24 h is now only 4 h away

        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(deadline: Start.AddHours(30))));
        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, Update(deadline: Start.AddHours(23))));
    }

    [Fact]
    public void UpdateMission_OnlyTheProvidedFieldsChange()
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed(m => m with { MaxSteps = 50, MaxReviewCycles = 2, DeadlineUtc = Iso(Start.AddHours(5)) });

        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, Update(steps: 60)));

        var stored = _missions.Get(mission.Id)!;
        Assert.Equal((10m, 60, 2, Iso(Start.AddHours(5))), (stored.BudgetCapEur, stored.MaxSteps, stored.MaxReviewCycles, stored.DeadlineUtc));
    }

    public static TheoryData<decimal?, int?, int?, double?> InvalidMissionUpdates => new()
    {
        { null, null, null, null },        // nothing to change
        { 0m, null, null, null },
        { -5m, null, null, null },
        { null, 0, null, null },
        { null, -1, null, null },
        { null, null, 0, null },
        { null, null, null, -1 },          // a deadline in the past (hours relative to now)
        { null, null, null, 0 },           // a deadline equal to now is not in the future
    };

    [Theory]
    [MemberData(nameof(InvalidMissionUpdates))]
    public void UpdateMission_NonPositiveOrEmpty_IsInvalid_AndChangesNothing(decimal? budget, int? steps, int? cycles, double? deadlineHours)
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed();
        DateTimeOffset? deadline = deadlineHours is { } hours ? Start.AddHours(hours) : null;

        Assert.Equal(LimitsChangeStatus.Invalid, _admin.UpdateMission(mission.Id, new MissionLimitUpdate(budget, deadline, steps, cycles)));

        AssertUnchanged(mission);
        Assert.Equal(0, ChangeCount());
    }

    [Fact]
    public void UpdateMission_UnknownTerminalAndUnavailableCaps()
    {
        var mission = Seed();

        // No caps yet: level 4 is denied, nothing is written.
        Assert.Equal(LimitsChangeStatus.Unavailable, _admin.UpdateMission(mission.Id, Update(budget: 5m)));

        _caps.Save(ShippedExampleCaps);
        Assert.Equal(LimitsChangeStatus.NotFound, _admin.UpdateMission("mission-ffffffffffff", Update(budget: 5m)));
        _missions.Save(mission with { Status = MissionStatus.Completed });
        Assert.Equal(LimitsChangeStatus.Terminal, _admin.UpdateMission(mission.Id, Update(budget: 5m)));

        Assert.Equal(10m, _missions.Get(mission.Id)!.BudgetCapEur);
        Assert.Equal(0, ChangeCount());
    }

    [Fact]
    public void UpdateMission_CorruptCapsFile_IsUnavailable()
    {
        _caps.Save(ShippedExampleCaps);
        File.WriteAllText(_paths.MissionLimitsPath, "{ corrupt");
        var mission = Seed();

        Assert.Equal(LimitsChangeStatus.Unavailable, _admin.UpdateMission(mission.Id, Update(budget: 5m)));
        AssertUnchanged(mission);
    }

    [Fact]
    public void UpdateMission_WhenTheAuditWriteFails_RestoresThePreviousLimits()
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed(m => m with { MaxSteps = 50, DeadlineUtc = Iso(Start.AddHours(5)) });
        _audit = new FailingAuditLedger(_paths);
        _admin = new MissionLimitsAdmin(_missions, _caps, _audit, _clock);

        Assert.Equal(LimitsChangeStatus.AuditFailed, _admin.UpdateMission(mission.Id, Update(20m, Start.AddHours(6), 60, 2)));

        var stored = _missions.Get(mission.Id)!;
        Assert.Equal((10m, 50, (int?)null, Iso(Start.AddHours(5))), (stored.BudgetCapEur, stored.MaxSteps, stored.MaxReviewCycles, stored.DeadlineUtc));
    }

    [Fact]
    public void UpdateMission_RaisingTheLimitOfAPausedMission_DoesNotResumeIt()
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed(m => m with { Status = MissionStatus.Paused, PauseReason = "limit_budget", SpentEur = 10m });

        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, Update(budget: 50m)));

        var stored = _missions.Get(mission.Id)!;
        Assert.Equal(MissionStatus.Paused, stored.Status);
        Assert.Equal("limit_budget", stored.PauseReason);
        Assert.Equal(50m, stored.BudgetCapEur);
    }

    // ---- lowering the global cap below an existing mission value ----

    [Fact]
    public void LoweringTheGlobalCapBelowAMissionValue_ClampsTheMission_AndNothingThrows()
    {
        _caps.Save(ShippedExampleCaps);
        var mission = Seed(m => m with { BudgetCapEur = 80m, SpentEur = 30m, MaxSteps = 150, MaxReviewCycles = 3, DeadlineUtc = Iso(Start.AddHours(20)) });

        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(new GlobalMissionCaps(25m, 4, 40, 1)));

        // The stored row is left alone (the owner can still look at what was granted)...
        Assert.Equal(80m, _missions.Get(mission.Id)!.BudgetCapEur);
        // ...but the engine reads the clamped value: 25 EUR, 4 h after creation, 40 steps, 1 review cycle.
        Assert.True(_caps.TryRead(out var caps));
        Assert.True(MissionLimitsEvaluator.TryEffective(_missions.Get(mission.Id)!, caps, out var effective));
        Assert.Equal((25m, Start.AddHours(4), 40, 1), (effective.BudgetEur, effective.DeadlineUtc, effective.MaxSteps, effective.MaxReviewCycles));
        Assert.Equal(MissionLimitKind.Budget, MissionLimitsEvaluator.FirstHit(_missions.Get(mission.Id)! with { SpentEur = 25m }, effective, Start));
        // 30 EUR already spent is above the lowered 25 EUR cap: the engine pauses the mission (a hit), it does not throw.
        Assert.Equal(MissionLimitKind.Budget, MissionLimitsEvaluator.FirstHit(_missions.Get(mission.Id)!, effective, Start));
        Assert.Null(MissionLimitsEvaluator.FirstHit(_missions.Get(mission.Id)! with { SpentEur = 10m }, effective, Start));

        // And the owner cannot raise the mission above the lowered cap.
        Assert.Equal(LimitsChangeStatus.ExceedsCap, _admin.UpdateMission(mission.Id, Update(budget: 80m)));
    }

    // ---- no other writer ----

    [Fact]
    public void NoProductionCodeOtherThanTheAdminWritesCapsOrMissionLimits()
    {
        var files = Directory.EnumerateFiles(FindSourceRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        var capsWriters = new System.Text.RegularExpressions.Regex(@"\w*[lL]imits\w*\.(Save|Reset)\(");

        var updateCallers = files.Where(f => File.ReadAllText(f).Contains(".UpdateLimits(", StringComparison.Ordinal)).Select(Path.GetFileName).ToList();
        var capsCallers = files.Where(f => capsWriters.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();

        // MissionLimitsAdmin is the only caller of MissionStore.UpdateLimits, MissionLimitsStore.Save and MissionLimitsStore.Reset.
        Assert.Equal(["MissionLimitsAdmin.cs"], updateCallers);
        Assert.Equal(["MissionLimitsAdmin.cs"], capsCallers);
    }

    private static string FindSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "Ryzhuk.Assistant.Core")))
        {
            directory = directory.Parent;
        }

        return Path.Combine((directory ?? throw new DirectoryNotFoundException("repository root not found")).FullName, "src");
    }

    /// <summary>A ledger that refuses to write the limits-change line: the audit is part of the change.</summary>
    private sealed class FailingAuditLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == "autonomy.limits_change" ? throw new IOException("disk full") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
