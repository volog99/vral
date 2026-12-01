using Ryzhuk.Assistant.Core.CodingAgents;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class CodingAgentStatusServiceTests
{
    [Fact]
    public async Task Returns_safe_error_for_one_failed_provider_and_continues()
    {
        var service = new CodingAgentStatusService(
        [
            new FakeAdapter(CodingAgentProvider.ClaudeCode, throwOnStatus: true),
            new FakeAdapter(CodingAgentProvider.OpenAiCodex, new CodingAgentProviderStatus(
                CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Available, "test-version"))
        ]);

        var statuses = await service.GetStatusesAsync();

        Assert.Equal(2, statuses.Count);
        Assert.Equal(CodingAgentAvailability.Error, statuses[0].Availability);
        Assert.Equal("provider_probe_failed", statuses[0].DetailCode);
        Assert.Equal(CodingAgentAvailability.Available, statuses[1].Availability);
        Assert.Equal("test-version", statuses[1].Version);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        var service = new CodingAgentStatusService(
        [
            new FakeAdapter(CodingAgentProvider.ClaudeCode, throwOnStatus: false)
        ]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetStatusesAsync(cancellation.Token));
    }

    private sealed class FakeAdapter : ICodingAgentProviderAdapter
    {
        private readonly CodingAgentProviderStatus? _status;
        private readonly bool _throwOnStatus;

        public FakeAdapter(CodingAgentProvider provider, CodingAgentProviderStatus? status = null, bool throwOnStatus = false)
        {
            Provider = provider;
            _status = status;
            _throwOnStatus = throwOnStatus;
        }

        public CodingAgentProvider Provider { get; }

        public Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken)
        {
            if (_throwOnStatus)
                throw new InvalidOperationException("sensitive path or credential detail");

            return Task.FromResult(_status ?? new CodingAgentProviderStatus(
                Provider, CodingAgentAvailability.Missing));
        }

        public Task<CodingAgentTaskResult> RunTaskAsync(
            CodingAgentTaskRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new CodingAgentTaskResult(
                request.TaskId, Provider, false, false, false, null, string.Empty,
                "not_supported_in_fake", TimeSpan.Zero));
    }
}
