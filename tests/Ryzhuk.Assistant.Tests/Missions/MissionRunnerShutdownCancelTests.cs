using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// QUALFIX1 slice 1 (audit R7): a host shutdown (the caller's token, not the emergency stop) that cancels the model call must leave the mission
/// resumable (still Running, no chat_error step, not Paused) and let the cancellation propagate; only a real model fault pauses the mission.
/// In-process Kestrel host with the production defaults.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionRunnerShutdownCancelTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    private static MissionRecord Seed(string id) => new()
    {
        Id = id,
        Goal = "seeded for the shutdown cancel test",
        WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-cancel-not-used"),
        Branch = "rz/cancel-test",
        RepositoryId = "test-repo",
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Running,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
    };

    [Fact]
    public async Task Shutdown_cancel_during_the_model_call_leaves_the_mission_running_and_propagates_the_cancellation()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        const string peerToken = "test-peer-token-mission-shutdown-cancel";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatResponseDelay = TimeSpan.FromSeconds(30);
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var runner = host.App.Services.GetRequiredService<MissionRunner>();
            store.Save(Seed("m-shutdown"));

            using var shutdown = new CancellationTokenSource();
            var run = runner.RunToCompletionAsync("m-shutdown", shutdown.Token);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (fakeAdapter.ChatCallCount == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.True(fakeAdapter.ChatCallCount >= 1, "the model call must be in flight before the shutdown");
            await shutdown.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            var mission = store.Get("m-shutdown")!;
            Assert.Equal(MissionStatus.Running, mission.Status);
            Assert.DoesNotContain(store.ListSteps("m-shutdown"), s => s.Kind is "chat_error" or "kill_switch" or "budget_exceeded");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task A_real_model_fault_still_pauses_the_mission_with_the_reason()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        const string peerToken = "test-peer-token-mission-model-fault";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        // Nothing listens on this port: the provider is unreachable, a real model fault.
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", "http://127.0.0.1:1");
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var runner = host.App.Services.GetRequiredService<MissionRunner>();
            store.Save(Seed("m-fault"));

            var result = await runner.RunToCompletionAsync("m-fault", CancellationToken.None);

            Assert.Equal(MissionStatus.Paused, result.Status);
            Assert.Contains(store.ListSteps("m-fault"), s => s.Kind == "chat_error");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }
}
