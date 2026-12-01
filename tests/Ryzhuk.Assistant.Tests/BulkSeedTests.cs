using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TESTSPEED2: a row seeded by <see cref="BulkSeed"/> reads back exactly like the same record written by the production store.</summary>
public sealed class BulkSeedTests : IDisposable
{
    private readonly string _viaStore = Path.Combine(Path.GetTempPath(), "rz-bulkseed-store-" + Guid.NewGuid().ToString("n"));
    private readonly string _viaSeed = Path.Combine(Path.GetTempPath(), "rz-bulkseed-seed-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_viaStore);
        TestDirectories.DeleteRecursive(_viaSeed);
    }

    private static string Json(object? value) => JsonSerializer.Serialize(value, RyzhukJson.Options);

    [Fact]
    public void A_seeded_mission_reads_back_like_a_saved_one_with_every_column_set()
    {
        var record = new MissionRecord
        {
            Id = "m-seed",
            Goal = "goal èò ✓",
            TaskContract = "contract",
            WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-bulkseed-not-used"),
            Branch = "rz/seed",
            RepositoryId = "repo",
            BaseSha = new string('a', 40),
            GitDir = "gitdir",
            ManifestFingerprintJson = """{"a.csproj":"00"}""",
            BudgetCapEur = 1.25m,
            SpentEur = 0.5m,
            AcceptanceCriteria = ["one", "two"],
            Status = MissionStatus.Paused,
            PauseReason = "paused",
            TranscriptJson = """[{"role":"user","content":"hi"}]""",
            StepCount = 3,
            ReviewCycles = 1,
            DeadlineUtc = "2030-01-01T00:00:00.0000000+00:00",
            MaxSteps = 9,
            MaxReviewCycles = 2,
            BranchCreated = true,
            Diff = "diff",
            ImportCommand = "import",
            Summary = "summary",
            PendingSubTasks = ["sub"],
            CreatedAt = "2026-10-01T08:00:00.0000000+00:00",
            UpdatedAt = "2026-10-01T09:00:00.0000000+00:00",
        };
        var saved = new MissionStore(new AssistantDataPaths(_viaStore));
        saved.Save(record);
        var seededPaths = new AssistantDataPaths(_viaSeed);
        var seeded = new MissionStore(seededPaths);
        BulkSeed.Missions(seededPaths.DatabasePath, [record]);

        Assert.Equal(Json(saved.Get(record.Id)), Json(seeded.Get(record.Id)));
        Assert.Equal(Json(record), Json(seeded.Get(record.Id)));
    }

    [Fact]
    public void A_seeded_approval_reads_back_like_an_inserted_one()
    {
        var record = new ApprovalRecord
        {
            Id = "a-seed",
            Kind = ApprovalKind.Approval,
            ResourceRef = "res:1",
            ResourceHash = "h1",
            State = ApprovalState.Pending,
            RequestedBy = "test",
            Reason = "reason èò",
            CreatedAt = "2026-10-01T08:00:00.0000000+00:00",
            ExpiresAt = "2030-01-01T00:00:00.0000000+00:00",
            ActionKind = "test.seed",
            PayloadJson = """{"k":1}""",
            SnapshotRequired = true,
        };
        var saved = new ApprovalStore(new AssistantDataPaths(_viaStore));
        saved.Insert(record);
        var seededPaths = new AssistantDataPaths(_viaSeed);
        var seeded = new ApprovalStore(seededPaths);
        BulkSeed.Approvals(seededPaths.DatabasePath, [record]);

        Assert.Equal(Json(saved.Get(record.Id)), Json(seeded.Get(record.Id)));
        Assert.Equal(Json(record), Json(seeded.Get(record.Id)));
    }
}
