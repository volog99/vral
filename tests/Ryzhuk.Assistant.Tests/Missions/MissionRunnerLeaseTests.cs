using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// QUALFIX1 S6 (audit R6): the in-process mission lease table must not grow for the process lifetime (one entry per mission id ever run), and the
/// "one worker per mission" invariant must still hold. In-process Kestrel host with the production defaults.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionRunnerLeaseTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    private static MissionRecord Seed(string id) => new()
    {
        Id = id,
        Goal = "seeded for the lease tests",
        WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-lease-not-used"),
        Branch = "rz/lease-test",
        RepositoryId = "test-repo",
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Running,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
    };

    [Fact]
    public async Task Lease_table_holds_no_entry_for_missions_that_ran_to_completion()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "test-peer-token-lease-done");
        // Nothing listens on this port: every run ends quickly with the mission paused (a real, terminal turn outcome).
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", "http://127.0.0.1:1");
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var runner = host.App.Services.GetRequiredService<MissionRunner>();
            var ids = Enumerable.Range(0, 5).Select(i => "m-lease-done-" + i).ToList();
            foreach (var id in ids)
            {
                store.Save(Seed(id));
                await runner.RunToCompletionAsync(id, CancellationToken.None);
            }

            Assert.All(ids, id => Assert.False(MissionRunner.HasLeaseEntry(id), id));
            Assert.All(ids, id => Assert.False(MissionRunner.IsLeased(id), id));
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Two_concurrent_runs_of_one_mission_never_run_two_turns_and_the_entry_goes_away_after_cancel()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        const string peerToken = "test-peer-token-lease-concurrent";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatResponseDelay = TimeSpan.FromSeconds(30);
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var runner = host.App.Services.GetRequiredService<MissionRunner>();
            store.Save(Seed("m-lease-conc"));

            using var first = new CancellationTokenSource();
            var run = runner.RunToCompletionAsync("m-lease-conc", first.Token);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (fakeAdapter.ChatCallCount == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.True(fakeAdapter.ChatCallCount >= 1, "the first run must be inside its model call");
            Assert.True(MissionRunner.IsLeased("m-lease-conc"));

            // The second caller is refused the lease at once and gets the current record; no second turn starts.
            var second = await runner.RunToCompletionAsync("m-lease-conc", CancellationToken.None);
            Assert.Equal(MissionStatus.Running, second.Status);
            Assert.Equal(1, fakeAdapter.ChatCallCount);
            Assert.True(MissionRunner.IsLeased("m-lease-conc"), "the refused caller must not release the first run's lease");

            await first.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            Assert.False(MissionRunner.IsLeased("m-lease-conc"));
            Assert.False(MissionRunner.HasLeaseEntry("m-lease-conc"));
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task A_run_cancelled_before_it_starts_leaves_no_lease_entry()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "test-peer-token-lease-precancel");
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", "http://127.0.0.1:1");
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            host.App.Services.GetRequiredService<MissionStore>().Save(Seed("m-lease-precancel"));
            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.App.Services.GetRequiredService<MissionRunner>().RunToCompletionAsync("m-lease-precancel", cts.Token));

            Assert.False(MissionRunner.HasLeaseEntry("m-lease-precancel"));
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }
}
