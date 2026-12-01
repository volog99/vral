using System.Text.Json;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Tests.Executors;

public sealed class ExecutorRegistryTests
{
    private static async Task<string[]> SelectIdsAsync(ExecutorRig rig, TaskPackage package) =>
        [.. (await rig.Registry.SelectAsync(package, CancellationToken.None)).Select(e => e.Id)];

    [Fact]
    public async Task Select_filters_by_capability_availability_and_budget()
    {
        using var rig = new ExecutorRig();

        // Research: only ryzhuk-os is configured; both api executors have no key, claude-code has no Research capability.
        Assert.Equal(["ryzhuk-os"], await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Research)));

        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        Assert.Equal(["ryzhuk-os", "anthropic-api"], await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Research)));

        // A package budget below the api estimate (0.10) but above ryzhuk-os (0.05) leaves only ryzhuk-os.
        Assert.Equal(["ryzhuk-os"], await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Research, maxEur: 0.07m)));

        // A budget below every estimate selects nothing.
        Assert.Empty(await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Research, maxEur: 0.01m)));
    }

    [Fact]
    public async Task Subscription_executors_come_first_for_code_and_cost_nothing_extra()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.CodexAdapter.Availability = CodingAgentAvailability.Available;

        var ids = await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.Equal("claude-code", ids[0]);
        Assert.DoesNotContain("codex-cli", ids);
    }

    [Fact]
    public async Task A_selection_with_no_capability_flag_selects_nothing()
    {
        using var rig = new ExecutorRig();

        Assert.Empty(await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.None)));
        Assert.Empty(await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Code | ExecutorCapabilities.Research)));
    }

    [Fact]
    public async Task Codex_missing_from_the_path_is_unavailable_with_an_honest_reason()
    {
        using var rig = new ExecutorRig();
        rig.CodexAdapter.Availability = CodingAgentAvailability.Missing;

        var availability = await rig.Codex.GetAvailabilityAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.Contains("PATH", availability.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("codex-cli", await SelectIdsAsync(rig, ExecutorRig.Package(ExecutorCapabilities.Code)));
    }

    [Fact]
    public async Task Codex_on_the_path_but_without_a_sandboxed_runner_is_still_unavailable_and_never_runs()
    {
        using var rig = new ExecutorRig();
        rig.CodexAdapter.Availability = CodingAgentAvailability.Available;

        var availability = await rig.Codex.GetAvailabilityAsync(CancellationToken.None);
        var result = await rig.RunAsync("codex-cli", ExecutorRig.Package(ExecutorCapabilities.Code));

        Assert.False(availability.IsAvailable);
        Assert.Equal("unavailable", result.ReasonCode);
        Assert.Equal(0, rig.CodexAdapter.RunCalls);
    }

    [Fact]
    public async Task Codex_with_a_runner_and_on_the_path_is_available_and_submits_through_it()
    {
        using var rig = new ExecutorRig();
        var submitter = new FakeCodingTaskSubmitter { Result = new CodingTaskSubmission("task-codex", "appr-codex", null) };
        var codex = new CodexCliExecutor(rig.CodexAdapter, submitter, rig.Time, rig.Options);
        rig.CodexAdapter.Availability = CodingAgentAvailability.Available;
        var service = new ExecutionService(new ExecutorRegistry([codex], rig.Store), rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, rig.Policy, rig.Credentials, rig.OwnerToken);

        var result = await service.RunAsync("codex-cli", ExecutorRig.Package(ExecutorCapabilities.Code), ExecutorRig.Owner, "corr-codex", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Submitted, result.Status);
        Assert.Equal("task-codex", result.ExternalRef);
    }

    [Theory]
    [InlineData(CodingAgentAvailability.AuthRequired)]
    [InlineData(CodingAgentAvailability.Unsupported)]
    [InlineData(CodingAgentAvailability.Error)]
    public async Task Every_non_available_cli_status_is_unavailable(CodingAgentAvailability status)
    {
        using var rig = new ExecutorRig();
        rig.ClaudeAdapter.Availability = status;

        var availability = await rig.ClaudeCode.GetAvailabilityAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(availability.Reason));
    }

    [Fact]
    public async Task Cli_status_is_cached_for_a_minute_so_a_panel_refresh_does_not_probe_the_binary_every_time()
    {
        using var rig = new ExecutorRig();

        await rig.ClaudeCode.GetAvailabilityAsync(CancellationToken.None);
        await rig.ClaudeCode.GetAvailabilityAsync(CancellationToken.None);

        Assert.Equal(1, rig.ClaudeAdapter.StatusCalls);
    }

    [Fact]
    public async Task A_cli_status_probe_that_throws_is_unavailable_not_a_crash()
    {
        using var rig = new ExecutorRig();
        var claude = new ClaudeCodeExecutor(new ThrowingAdapter(), rig.Submitter, rig.Time, rig.Options);

        var availability = await claude.GetAvailabilityAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
    }

    [Fact]
    public async Task List_reports_every_executor_with_availability_reason_and_cost_and_no_secret()
    {
        using var rig = new ExecutorRig();
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);

        var list = await rig.Registry.ListAsync(CancellationToken.None);

        Assert.Equal(["ryzhuk-os", "claude-code", "codex-cli", "anthropic-api", "openai-api"], list.Select(s => s.Id));
        Assert.True(list.Single(s => s.Id == "anthropic-api").IsAvailable);
        var openAi = list.Single(s => s.Id == "openai-api");
        Assert.False(openAi.IsAvailable);
        Assert.Equal("chiave mancante", openAi.Reason);
        Assert.DoesNotContain(ExecutorRig.Key, JsonSerializer.Serialize(list), StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_executor_ids_are_rejected_at_construction()
    {
        using var rig = new ExecutorRig();

        Assert.Throws<ArgumentException>(() => new ExecutorRegistry([rig.Anthropic, rig.Anthropic], rig.Store));
    }

    [Fact]
    public async Task Find_is_exact_and_case_sensitive()
    {
        using var rig = new ExecutorRig();
        await Task.CompletedTask;

        Assert.NotNull(rig.Registry.Find("claude-code"));
        Assert.Null(rig.Registry.Find("Claude-Code"));
        Assert.Null(rig.Registry.Find(""));
        Assert.Null(rig.Registry.Find(null));
    }

    private sealed class ThrowingAdapter : ICodingAgentProviderAdapter
    {
        public CodingAgentProvider Provider => CodingAgentProvider.ClaudeCode;

        public Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("boom");

        public Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException("boom");
    }
}
