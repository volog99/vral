using System.Security.Cryptography;
using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>
/// Seeds finished coding tasks (TASK-029 tests) straight into the store, each with the REAL run approval the exporter checks:
/// an approval for <c>coding_task:&lt;id&gt;</c> carrying the task's resource hash, in the requested state.
/// </summary>
internal sealed class DatasetSeeder(ICodingTaskStore store, ApprovalsService approvals, ApprovalStore approvalStore, CodingTaskPaths paths)
{
    public const string Repo = "ryzhuk-assistant";

    public sealed record Seeded(string Id, string Prompt, string? PatchSha256);

    /// <param name="target">The final status; the path to it follows the state machine.</param>
    /// <param name="approval">State of the run approval. <c>Approved</c> is the normal case of an Adopted or Discarded task.</param>
    /// <param name="approvalHashOverride">When set, the approval carries this hash instead of the task's (a mismatching approval).</param>
    /// <param name="approvalActionKindOverride">When set, the approval has this action kind instead of <c>coding_task.run</c>.</param>
    /// <param name="approvalResourceRefOverride">When set, the approval refers to this resource instead of <c>coding_task:&lt;id&gt;</c>.</param>
    public Seeded Seed(
        CodingTaskStatus target,
        string prompt = "refactor the parser",
        string? patch = null,
        string? resultExcerpt = null,
        DateTimeOffset? createdAt = null,
        ApprovalState approval = ApprovalState.Approved,
        string? approvalHashOverride = null,
        IReadOnlyList<Ryzhuk.Assistant.Core.FailureMemory.PriorFailure>? priorFailures = null,
        string? approvalActionKindOverride = null,
        string? approvalResourceRefOverride = null)
    {
        var id = CodingTaskIds.New();
        var hash = CodingTaskHashing.RunHash(prompt, Repo, new string('a', 40), CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default);
        var item = approvals.Enqueue(
            ApprovalKind.Approval,
            approvalResourceRefOverride ?? "coding_task:" + id,
            approvalHashOverride ?? hash,
            "test",
            "run",
            approvalActionKindOverride ?? "coding_task.run",
            "{}",
            snapshotRequired: false);
        var stored = approvalStore.Get(item.Id)!;
        approvalStore.Update(stored with { State = approval });

        // The failure snapshot is written at creation only, like the service does.
        store.Insert(CodingTaskRecord.CreatePending(
            id, prompt, Repo, new string('a', 40), CodingAgentProvider.ClaudeCode, CodingTaskLimits.Default, item.Id, createdAt ?? DateTimeOffset.UtcNow)
            with { PriorFailures = priorFailures });

        var bytes = Encoding.UTF8.GetBytes(patch ?? "diff --git a/seed b/seed\n+seed\n");
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var hasPatch = false;
        var from = CodingTaskStatus.PendingApproval;
        foreach (var next in PathTo(target))
        {
            var quarantine = next == CodingTaskStatus.Quarantined;
            hasPatch |= quarantine;
            Assert.True(
                store.TryTransition(id, from, next, quarantine
                    ? t => t with
                    {
                        PatchSha256 = sha,
                        PatchBytes = bytes.Length,
                        FilesChanged = 2,
                        WriteTreeId = new string('b', 40),
                        ResultExcerpt = resultExcerpt,
                        Duration = TimeSpan.FromSeconds(3),
                        EstimatedCostUsd = 0.25m,
                    }
                    : null),
                $"Seeding {id}: {from} -> {next} refused.");
            from = next;
        }

        if (target == CodingTaskStatus.Adopted)
        {
            Directory.CreateDirectory(paths.QuarantineDir(id));
            File.WriteAllBytes(Path.Combine(paths.QuarantineDir(id), "result.patch"), bytes);
        }

        return new Seeded(id, prompt, hasPatch ? sha : null);
    }

    private static CodingTaskStatus[] PathTo(CodingTaskStatus target)
    {
        CodingTaskStatus[] quarantined =
            [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.Collecting, CodingTaskStatus.Quarantined];
        return target switch
        {
            CodingTaskStatus.PendingApproval => [],
            CodingTaskStatus.Denied or CodingTaskStatus.Expired => [target],
            CodingTaskStatus.Queued => [CodingTaskStatus.Queued],
            CodingTaskStatus.Cancelled => [CodingTaskStatus.Queued, CodingTaskStatus.Cancelled],
            CodingTaskStatus.Failed => [CodingTaskStatus.Queued, CodingTaskStatus.Failed],
            CodingTaskStatus.TimedOut => [CodingTaskStatus.Queued, CodingTaskStatus.Preparing, CodingTaskStatus.Running, CodingTaskStatus.TimedOut],
            CodingTaskStatus.Quarantined => quarantined,
            CodingTaskStatus.Adopted => [.. quarantined, CodingTaskStatus.PromotionPending, CodingTaskStatus.Adopted],
            CodingTaskStatus.Discarded => [.. quarantined, CodingTaskStatus.Discarded],
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
    }
}
