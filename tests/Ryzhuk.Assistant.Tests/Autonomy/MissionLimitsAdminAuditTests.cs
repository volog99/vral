using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>SECFIX-USE1 (review 044b2 finding 3): the limits change audit carries the real old and new numbers, written by the server.</summary>
public sealed class MissionLimitsAdminAuditTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-assistant-limits-audit-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly MissionStore _missions;
    private readonly MissionLimitsStore _caps;
    private readonly AuditLedger _audit;
    private readonly MissionLimitsAdmin _admin;

    public MissionLimitsAdminAuditTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _missions = new MissionStore(_paths);
        _caps = new MissionLimitsStore(_paths);
        _audit = new AuditLedger(_paths);
        _admin = new MissionLimitsAdmin(_missions, _caps, _audit, new MutableClock(Start));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private List<string> Details() => _audit.ReadAll().Where(r => r.Action == "autonomy.limits_change").Select(r => r.Detail).ToList();

    [Fact]
    public void AuditCarriesOldAndNewValues()
    {
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(ShippedExampleCaps)); // 100 EUR / 24 h / 200 steps / 3 cycles
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(new(250.5m, 48, 300, 5)));

        var mission = NewRecord(Iso(Start), "mission-0123456789ab") with { BudgetCapEur = 10m, MaxSteps = 7 };
        _missions.Save(mission);
        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, new(40m, Start.AddHours(5), null, 2)));

        var details = Details();
        Assert.Equal(3, details.Count);
        Assert.Equal("kind=caps old=none new=budget:100,hours:24,steps:200,cycles:3", details[0]);
        Assert.Equal("kind=caps old=budget:100,hours:24,steps:200,cycles:3 new=budget:250.5,hours:48,steps:300,cycles:5", details[1]);
        Assert.Equal(
            $"kind=mission id={mission.Id} old=budget:10,deadline:none,steps:7,cycles:none new=budget:40,deadline:{Start.AddHours(5):O},steps:7,cycles:2",
            details[2]);
    }

    [Fact]
    public void AuditLinesAreServerGeneratedNumbersOnly_AndStayReadableInTheHistory()
    {
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(ShippedExampleCaps));
        var mission = NewRecord(Iso(Start), "mission-0123456789ab") with { BudgetCapEur = 10m };
        _missions.Save(mission);
        Assert.Equal(LimitsChangeStatus.Applied, _admin.UpdateMission(mission.Id, new(20m, null, 9, null)));

        Assert.All(Details(), d => Assert.Matches(@"^kind=(caps|mission)( id=mission-[0-9a-f]{12})? old=[0-9a-z:.,\-+TZ]+ new=[0-9a-z:.,\-+TZ]+$", d));
        var events = new AutonomyHistoryService(_audit).RecentLimits(10);
        Assert.Equal([("mission", mission.Id), ("caps", null)], events.Select(e => (e.Scope, e.MissionId)));
    }

    [Fact]
    public void BudgetWithExcessScaleIsWrittenWithAtMostTwoDecimals_AndStaysReadableInTheHistory()
    {
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(new(1000000.0000000000000m, 24, 200, 3)));
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(new(12.3456m, 24, 200, 3)));
        Assert.Equal(LimitsChangeStatus.Applied, _admin.SetCaps(ShippedExampleCaps));

        var details = Details();
        Assert.Equal("kind=caps old=none new=budget:1000000,hours:24,steps:200,cycles:3", details[0]);
        Assert.Equal("kind=caps old=budget:1000000,hours:24,steps:200,cycles:3 new=budget:12.35,hours:24,steps:200,cycles:3", details[1]);
        Assert.Equal(3, new AutonomyHistoryService(_audit).RecentLimits(10).Count);
    }

    [Fact]
    public void TheHistoryReaderToleratesALongBudgetScaleWrittenByAnOlderBuild()
    {
        _audit.Write(actor: "owner", action: "autonomy.limits_change", outcome: "allow", reason: "level 4 caps change",
            detail: "kind=caps old=none new=budget:1000000.0000000000000,hours:24,steps:200,cycles:3");

        Assert.Single(new AutonomyHistoryService(_audit).RecentLimits(10));
    }
}
