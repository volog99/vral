using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>TRUST10B2: the updated_at compare-and-swap of the mission approve is a clause of the UPDATE itself, tested without the service hash check in front of it.</summary>
public sealed class MissionStoreCasTests : IDisposable
{
    private const string Stamp = "2026-11-27T10:00:00.0000000+00:00";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-mission-cas-" + Guid.NewGuid().ToString("n"));

    public MissionStoreCasTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void MissionStore_TryApprove_StaleUpdatedAt_Refuses()
    {
        var store = new MissionStore(new AssistantDataPaths(Path.Combine(_root, "data"), Path.Combine(_root, "missions")));
        var mission = new MissionRecord
        {
            Id = "mis-cas",
            Goal = "goal",
            WorkingFolder = "work",
            Branch = "branch",
            BudgetCapEur = 1m,
            AcceptanceCriteria = ["done"],
            Status = MissionStatus.AwaitingApproval,
            TranscriptJson = "[]",
            Diff = "diff",
            CreatedAt = Stamp,
            UpdatedAt = Stamp,
        };
        store.Save(mission);
        var approved = mission with { Status = MissionStatus.Completed, UpdatedAt = "2026-11-27T10:00:05.0000000+00:00" };

        var refused = store.TryApprove(approved, "2026-11-27T09:59:59.0000000+00:00");

        Assert.False(refused);
        Assert.Equal((MissionStatus.AwaitingApproval, Stamp), (store.Get(mission.Id)!.Status, store.Get(mission.Id)!.UpdatedAt));
        Assert.True(store.TryApprove(approved, Stamp));
        Assert.Equal(MissionStatus.Completed, store.Get(mission.Id)!.Status);
    }
}
