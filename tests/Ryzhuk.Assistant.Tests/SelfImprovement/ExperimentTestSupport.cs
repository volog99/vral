using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.SelfImprovement;

/// <summary>Shared seeding for the experiment tests: a coding task driven through the real store to the state a test needs.</summary>
internal static class ExperimentTestSupport
{
    public const string BaseSha = "0123456789abcdef0123456789abcdef01234567";
    public const string CommitSha = "fedcba9876543210fedcba9876543210fedcba98";

    /// <summary>
    /// Inserts a task and moves it to <paramref name="target"/> through the allowed edges. Quarantine stores a small patch; the
    /// <c>Adopted</c> move records the promotion's branch and commit (<paramref name="commitBranch"/>, <paramref name="commitSha"/>;
    /// by default <c>rz/&lt;id&gt;</c> and <see cref="CommitSha"/>).
    /// </summary>
    public static CodingTaskRecord SeedTask(
        ICodingTaskStore store,
        string repositoryId,
        IReadOnlyList<string>? requiredChecks = null,
        CodingTaskStatus target = CodingTaskStatus.Adopted,
        string? commitBranch = "",
        string? commitSha = CommitSha,
        string baseSha = BaseSha)
    {
        var id = CodingTaskIds.New();
        store.Insert(CodingTaskRecord.CreatePending(
            id, "PROMPT-CANARY-5c1e implement the change", repositoryId, baseSha, CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default,
            "approval-" + id, DateTimeOffset.UtcNow, requiredChecks: requiredChecks));

        CodingTaskStatus[] path = target switch
        {
            CodingTaskStatus.PendingApproval => [],
            CodingTaskStatus.Quarantined => [.. Head(), CodingTaskStatus.Quarantined],
            CodingTaskStatus.PromotionPending => [.. Head(), CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending],
            CodingTaskStatus.Adopted => [.. Head(), CodingTaskStatus.Quarantined, CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted],
            CodingTaskStatus.Discarded => [.. Head(), CodingTaskStatus.Quarantined, CodingTaskStatus.Discarded],
            CodingTaskStatus.Failed => [CodingTaskStatus.Queued, CodingTaskStatus.Failed],
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };

        var branch = commitBranch == "" ? "rz/" + id : commitBranch;
        var from = CodingTaskStatus.PendingApproval;
        foreach (var next in path)
        {
            var moved = store.TryTransition(id, from, next, next switch
            {
                CodingTaskStatus.Quarantined => t => t with
                {
                    PatchSha256 = new string('c', 64),
                    PatchBytes = 12,
                    FilesChanged = 1,
                    WriteTreeId = new string('b', 40),
                    SensitiveFlags = [],
                    PatchFiles = ["a.cs"],
                },
                CodingTaskStatus.Adopted => t => t with { CommitBranch = branch, CommitSha = commitSha },
                _ => null,
            });
            Assert.True(moved, $"Seeding {id}: {from} -> {next} refused.");
            from = next;
        }

        return store.Get(id)!;

        static CodingTaskStatus[] Head() =>
            [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting];
    }
}
