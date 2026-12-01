using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.FailureMemory;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-016: failed coding tasks feed the failure memory, and a new task snapshots the earlier failures of its repository.</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleFailureMemoryTests : CodingTaskLifecycleTestBase
{
    private const string AgentErrorJson = """{"type":"result","subtype":"error_max_turns","is_error":true,"result":"gave up"}""";

    private static FailureMemoryQuery Everything { get; } = new(null, null, null, null, FailureMemoryStore.MaxLimit);

    private static void FailWithAgentError(Harness h) =>
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(AgentErrorJson));

    // ---------------------------------------------------------------- recording

    [Fact]
    public async Task FailureMemory_FailedTask_IsRecordedWithoutPromptOrOutput()
    {
        using var h = new Harness(withFailureMemory: true);
        var promptCanary = "PROMPT-CANARY-" + Guid.NewGuid().ToString("N");
        var secret = "ghp_" + new string('b', 36);
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.Success(
            $$"""{"type":"result","subtype":"error_max_turns","is_error":true,"result":"leaked {{secret}} here"}"""));

        var task = await h.RunAsync(prompt: DefaultPrompt + " " + promptCanary);

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        var entry = Assert.Single(h.FailureMemory!.Search(Everything));
        Assert.Equal("coding_task", entry.SourceType);
        Assert.Equal(task.Id, entry.SourceId);
        Assert.Equal(RepoId, entry.RepositoryId);
        Assert.Equal("agent_reported_error", task.ErrorCode);
        Assert.Equal("agent_reported_error", entry.Code);
        Assert.Equal("open", entry.Status);
        Assert.Equal(1, entry.Attempts);
        Assert.Equal(CodingTaskHashing.ProviderName(task.Provider), entry.Provider);
        var stored = JsonSerializer.Serialize(entry, RyzhukJson.Options);
        Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(promptCanary, stored, StringComparison.Ordinal);
        Assert.DoesNotContain("gave up", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailureMemory_SecondFailureOfTheSameKind_IncrementsAttemptsAndIsRecurring()
    {
        using var h = new Harness(withFailureMemory: true);
        FailWithAgentError(h);

        var first = await h.RunAsync();
        var second = await h.RunAsync();

        var entry = Assert.Single(h.FailureMemory!.Search(Everything));
        Assert.Equal(2, entry.Attempts);
        Assert.Equal("recurring", entry.Status);
        Assert.Equal(second.Id, entry.SourceId);
        Assert.NotEqual(first.Id, entry.SourceId);
    }

    [Fact]
    public async Task FailureMemory_SameCodeInAnotherRepository_StaysASeparateRow()
    {
        using var h = new Harness(withFailureMemory: true);
        h.FailureMemory!.Record(new FailureMemoryInput(
            FailureMemorySources.CodingTask, "ct-aaaaaaaaaaaa", "other-repo", "claude_code", "agent_reported_error", "Earlier failure.", false));
        FailWithAgentError(h);

        await h.RunAsync();

        var entries = h.FailureMemory.Search(Everything);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Equal(1, e.Attempts));
        Assert.Contains(entries, e => e.RepositoryId == "other-repo");
        Assert.Contains(entries, e => e.RepositoryId == RepoId);
    }

    [Fact]
    public async Task FailureMemory_TimedOutTask_IsRecorded()
    {
        using var h = new Harness(withFailureMemory: true);
        h.Executor.Behavior = (_, _) => Task.FromResult(FakeCodingAgentProcessExecutor.TimedOut());

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.TimedOut, task.Status);
        var entry = Assert.Single(h.FailureMemory!.Search(Everything));
        Assert.Equal("task_timeout", entry.Code);
        Assert.Equal(task.Id, entry.SourceId);
    }

    [Fact]
    public async Task FailureMemory_SucceededTask_RecordsNothing()
    {
        using var h = new Harness(withFailureMemory: true);

        await h.RunToQuarantinedAsync();

        Assert.Empty(h.FailureMemory!.Search(Everything));
    }

    [Fact]
    public void FailureMemory_DeniedTask_RecordsNothing()
    {
        using var h = new Harness(withFailureMemory: true);
        var (_, approvalId) = h.Submit();

        Assert.Equal(ApprovalActionOutcome.Denied, h.Approvals.Deny(approvalId).Outcome);

        Assert.Empty(h.FailureMemory!.Search(Everything));
    }

    [Fact]
    public async Task FailureMemory_StoreThatThrows_NeverChangesTheTaskOutcome()
    {
        var store = new ThrowingFailureMemory();
        using var h = new Harness(failureMemoryOverride: store);
        FailWithAgentError(h);

        var task = await h.RunAsync();

        Assert.Equal(CodingTaskStatus.Failed, task.Status);
        Assert.Equal("agent_reported_error", task.ErrorCode);
        Assert.True(store.RecordCalls >= 1, "The failure must have been offered to the store.");
        Assert.False(Directory.Exists(h.TaskPaths.TaskRoot(task.Id)));
        var audited = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.failure_memory_error" && r.Reason == "record_failed");
        Assert.Contains("InvalidOperationException", audited.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(ThrowingFailureMemory.ErrorText, audited.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailureMemory_UnreadableStoreAtSubmit_SubmitStillWorks_NoPriorFailures_AndTheErrorIsAudited()
    {
        var store = new ThrowingFailureMemory();
        using var h = new Harness(failureMemoryOverride: store);

        var task = await h.RunToQuarantinedAsync();

        Assert.Null(task.PriorFailures);
        Assert.Equal(0, store.RecordCalls);
        var audited = Assert.Single(h.Audit.ReadAll(), r => r.Action == "coding_task.failure_memory_error");
        Assert.Equal("prior_failures_unavailable", audited.Reason);
        Assert.Equal(task.Id, JsonDocument.Parse(audited.Detail).RootElement.GetProperty("taskId").GetString());
        Assert.DoesNotContain(ThrowingFailureMemory.ErrorText, audited.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void FailureMemory_NewTask_SnapshotLeavesOutInfrastructureFailures_ButTheyStayInTheStore()
    {
        using var h = new Harness(withFailureMemory: true);
        for (var i = 0; i < 5; i++)
        {
            h.FailureMemory!.Record(Failure(RepoId, $"code_{i}"));
        }

        h.FailureMemory!.Record(Failure(RepoId, "host_restarted"));
        h.FailureMemory.Record(Failure(RepoId, "queue_full"));

        var (task, _) = h.Submit();

        Assert.Equal(
            ["code_4", "code_3", "code_2", "code_1", "code_0"],
            h.Get(task.Id).PriorFailures!.Select(p => p.Code));
        var stored = h.FailureMemory.Search(Everything).Select(e => e.Code).ToArray();
        Assert.Contains("host_restarted", stored);
        Assert.Contains("queue_full", stored);
    }

    // ---------------------------------------------------------------- prior failures on a new task

    [Fact]
    public void FailureMemory_NewTask_SnapshotsUpToFiveNewestFailuresOfItsRepository()
    {
        using var h = new Harness(withFailureMemory: true);
        for (var i = 0; i < 7; i++)
        {
            h.FailureMemory!.Record(Failure(RepoId, $"code_{i}"));
        }

        h.FailureMemory!.Record(Failure("other-repo", "elsewhere"));

        var (task, _) = h.Submit();

        var prior = Assert.IsAssignableFrom<IReadOnlyList<PriorFailure>>(h.Get(task.Id).PriorFailures);
        Assert.Equal(["code_6", "code_5", "code_4", "code_3", "code_2"], prior.Select(p => p.Code));
        Assert.All(prior, p => Assert.Equal(1, p.Attempts));
        Assert.All(prior, p => Assert.Equal("open", p.Status));
        Assert.All(prior, p => Assert.False(string.IsNullOrEmpty(p.Message)));
    }

    [Fact]
    public void FailureMemory_NewTask_WithOnlyFailuresOfAnotherRepository_HasNoPriorFailures()
    {
        using var h = new Harness(withFailureMemory: true);
        h.FailureMemory!.Record(Failure("other-repo", "elsewhere"));

        var (task, _) = h.Submit();

        Assert.Empty(h.Get(task.Id).PriorFailures ?? []);
    }

    [Fact]
    public void FailureMemory_PriorFailures_AreASnapshotNotALiveView()
    {
        using var h = new Harness(withFailureMemory: true);
        h.FailureMemory!.Record(Failure(RepoId, "before_submit"));
        var (task, _) = h.Submit();

        h.FailureMemory.Record(Failure(RepoId, "after_submit"));

        Assert.Equal(["before_submit"], h.Get(task.Id).PriorFailures!.Select(p => p.Code));
    }

    [Fact]
    public void FailureMemory_PriorFailures_DoNotChangeTheApprovalHash()
    {
        using var h = new Harness(withFailureMemory: true);
        var (without, _) = h.Submit();
        Assert.Empty(h.Get(without.Id).PriorFailures ?? []);
        h.FailureMemory!.Record(Failure(RepoId, "agent_reported_error"));

        var (with, approvalId) = h.Submit();

        Assert.NotEmpty(h.Get(with.Id).PriorFailures!);
        Assert.Equal(without.ResourceHash, with.ResourceHash);
        Assert.Equal(with.ResourceHash, h.ApprovalStore.Get(approvalId)!.ResourceHash);
    }

    [Fact]
    public async Task FailureMemory_PriorFailures_SurviveTheWholeRun_AndTheTaskStillRuns()
    {
        using var h = new Harness(withFailureMemory: true);
        h.FailureMemory!.Record(Failure(RepoId, "check_failed"));
        var (task, approvalId) = h.Submit();
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(approvalId)).Outcome);

        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        var done = h.Get(task.Id);
        Assert.Equal(CodingTaskStatus.Quarantined, done.Status);
        Assert.Equal(["check_failed"], done.PriorFailures!.Select(p => p.Code));
    }

    [Fact]
    public async Task FailureMemory_PriorFailureText_NeverReachesTheAgentPrompt()
    {
        using var h = new Harness(withFailureMemory: true);
        var canary = "PRIOR-CANARY-" + Guid.NewGuid().ToString("N");
        h.FailureMemory!.Record(new FailureMemoryInput(
            FailureMemorySources.CodingTask, "ct-aaaaaaaaaaaa", RepoId, "claude_code", "check_failed", canary, false));

        await h.RunToQuarantinedAsync();

        Assert.NotEmpty(h.Executor.Calls);
        Assert.All(h.Executor.Calls, call => Assert.DoesNotContain(canary, string.Join('\n', call.Arguments), StringComparison.Ordinal));
        Assert.All(h.Executor.Calls, call => Assert.DoesNotContain(canary, call.StandardInput ?? "", StringComparison.Ordinal));
    }

    private static FailureMemoryInput Failure(string repository, string code) =>
        new(FailureMemorySources.CodingTask, "ct-bbbbbbbbbbbb", repository, "claude_code", code, "Something failed earlier.", false);

    private sealed class ThrowingFailureMemory : IFailureMemoryStore
    {
        public const string ErrorText = "The failure memory is broken at C:\\secret\\place.";

        public int RecordCalls { get; private set; }

        public void Record(FailureMemoryInput failure)
        {
            RecordCalls++;
            throw new InvalidOperationException(ErrorText);
        }

        public IReadOnlyList<FailureMemoryEntry> Search(FailureMemoryQuery query) =>
            throw new InvalidOperationException(ErrorText);

        public IReadOnlyList<FailureMemoryEntry> Recent(string repositoryId, int limit) =>
            throw new InvalidOperationException(ErrorText);
    }
}
