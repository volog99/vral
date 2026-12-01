using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>FEATS2-A criterion 3: mission.approve / mission.reject audit lines carry the time spent in awaiting_approval.</summary>
public sealed class MissionDecisionTimingTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mission-decide-" + Guid.NewGuid().ToString("n"));
    private readonly MissionStore _store;
    private readonly AuditLedger _audit;
    private readonly MissionService _missions;
    private readonly TestClock _clock = new(T0);

    public MissionDecisionTimingTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(paths);
        _store = new MissionStore(paths);
        _missions = new MissionService(_store, _audit, new SqliteMissionQueue(paths), new MissionCancellationRegistry(), new CommandAllowlistProvider(paths), null!, new MissionLimitsStore(paths), _clock, new CapabilityEmergencyStop());
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private void Seed(string id, string updatedAt)
    {
        _store.Save(new MissionRecord
        {
            Id = id,
            Goal = "decision timing",
            WorkingFolder = Path.Combine(_root, "wf"),
            Branch = "rz/test",
            BudgetCapEur = 1m,
            AcceptanceCriteria = [],
            Status = MissionStatus.AwaitingApproval,
            TranscriptJson = "[]",
            CreatedAt = T0.ToString("O"),
            UpdatedAt = updatedAt,
        });
    }

    private AuditRecord Single(string action) => Assert.Single(_audit.ReadAll(), r => r.Action == action);

    [Fact]
    public async Task Approve_writes_decide_ms()
    {
        Seed("m-1", T0.ToString("O"));
        _clock.Advance(TimeSpan.FromMilliseconds(4200));

        await _missions.ApproveAsync("m-1");

        var line = Single("mission.approve");
        Assert.Equal("decide_ms=4200", line.Detail);
        Assert.Equal("approvazione manuale del proprietario", line.Reason);
    }

    [Fact]
    public async Task Reject_writes_decide_ms()
    {
        Seed("m-2", T0.ToString("O"));
        Seed("m-3", "not-a-date");
        _clock.Advance(TimeSpan.FromSeconds(90));

        await _missions.RejectAsync("m-2", "fix the tests", CancellationToken.None);
        await _missions.RejectAsync("m-3", "second", CancellationToken.None);

        var rejects = _audit.ReadAll().Where(r => r.Action == "mission.reject").ToList();
        Assert.Equal(2, rejects.Count);
        Assert.Equal("decide_ms=90000", Assert.Single(rejects, r => r.Reason == "fix the tests").Detail);
        Assert.Equal("decide_ms=unknown", Assert.Single(rejects, r => r.Reason == "second").Detail);
    }
}
