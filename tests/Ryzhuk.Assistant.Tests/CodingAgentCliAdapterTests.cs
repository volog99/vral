using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class CodingAgentCliAdapterTests
{
    [Fact]
    public async Task Claude_adapter_refuses_valid_task_until_approval_backed_runner_exists()
    {
        ICodingAgentProviderAdapter adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter();
        var result = await adapter.RunTaskAsync(ValidRequest(), CancellationToken.None);

        Assert.False(result.Started);
        Assert.False(result.Completed);
        Assert.Equal("approved_worktree_runner_not_configured", result.ErrorCode);
        Assert.Empty(result.Output);
    }

    [Fact]
    public async Task Codex_adapter_refuses_valid_task_until_approval_backed_runner_exists()
    {
        ICodingAgentProviderAdapter adapter = new CodingAgentCliAdapter.OpenAiCodexAdapter();
        var result = await adapter.RunTaskAsync(ValidRequest(), CancellationToken.None);

        Assert.False(result.Started);
        Assert.False(result.Completed);
        Assert.Equal("approved_worktree_runner_not_configured", result.ErrorCode);
        Assert.Empty(result.Output);
    }

    [Fact]
    public async Task Invalid_task_is_rejected_before_any_process_is_started()
    {
        ICodingAgentProviderAdapter adapter = new CodingAgentCliAdapter.ClaudeCodeAdapter();
        var result = await adapter.RunTaskAsync(ValidRequest() with { TaskId = "../escape" }, CancellationToken.None);

        Assert.False(result.Started);
        Assert.Equal("task_id_invalid", result.ErrorCode);
        Assert.Empty(result.Output);
    }

    private static CodingAgentTaskRequest ValidRequest() => new(
        "task-bridge-test",
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ryzhuk-assistant-test-worktree")),
        "Read-only repository structure inspection.",
        CodingAgentTaskMode.ReadOnlyInspection,
        TimeSpan.FromMinutes(1),
        4_000);
}
