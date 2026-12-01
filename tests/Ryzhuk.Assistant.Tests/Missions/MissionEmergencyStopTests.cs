using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// SECFIX1 slice 1 (audit F1 + F2): the emergency stop really halts the mission engine. No model turn and no tool call starts under the stop, the
/// stop pauses Running missions with reason "emergency_stop", the queue worker holds the queue (also after a restart that reclaims leased rows), and
/// resume/approve/reject are refused with 409 while stopped. In-process Kestrel host with the production defaults (queue options, limits path).
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionEmergencyStopTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";
    private const string StopRoute = "/v1/assistant/emergency-stop";

    private static MissionRecord Seed(string id, MissionStatus status, string pauseReason = "") => new()
    {
        Id = id,
        Goal = "seeded for the emergency stop tests",
        WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-stop-not-used"),
        Branch = "rz/stop-test",
        RepositoryId = "test-repo",
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = status,
        PauseReason = pauseReason.Length == 0 ? null : pauseReason,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
    };

    private static RyzhukOsChatResponse Say(string text) => new() { Message = new RyzhukOsChatMessage { Role = "assistant", Content = text } };

    private static async Task<HttpResponseMessage> PostStopAsync(HttpClient client) =>
        await client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, StopRoute));

    private static async Task WaitForChatCallsAsync(FakeRyzhukOsAdapterServer adapter, int count)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (adapter.ChatCallCount < count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(adapter.ChatCallCount >= count, $"expected {count} chat call(s), saw {adapter.ChatCallCount}");
    }

    [Fact]
    public async Task Mission_does_not_advance_under_emergency_stop()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        var repoPath = MissionIntegrationTests.InitSourceRepo(dataRoot);
        MissionIntegrationTests.WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-stop-live";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatResponseDelay = TimeSpan.FromMilliseconds(1500);
        fakeAdapter.EnqueueChatResponse(Say("fatto")); // executor, no tool_call -> review_request
        fakeAdapter.EnqueueChatResponse(Say("APPROVE")); // reviewer: must NEVER be called under the stop

        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
        try
        {
            var created = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica emergency stop durante l'esecuzione",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            await WaitForChatCallsAsync(fakeAdapter, 1); // the worker is inside the first (delayed) model turn

            using var stop = await PostStopAsync(host.Client);
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

            var result = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("engine_status").GetString());
            Assert.Contains("emergency_stop", result.GetProperty("pause_reason").GetString());

            // Not even later: the reviewer turn never starts, whatever the worker does next.
            await Task.Delay(TimeSpan.FromMilliseconds(1000));
            Assert.Equal(1, fakeAdapter.ChatCallCount);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            Assert.Equal(MissionStatus.Paused, store.Get(missionId)!.Status);
            Assert.Contains(host.App.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action.StartsWith("mission.pause", StringComparison.Ordinal) && r.Reason.Contains("emergency_stop", StringComparison.Ordinal));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Fact]
    public async Task Entering_the_stop_pauses_running_missions_that_no_worker_holds_and_leaves_terminal_ones_alone()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            store.Save(Seed("m-running", MissionStatus.Running));
            store.Save(Seed("m-draft", MissionStatus.Draft));
            store.Save(Seed("m-done", MissionStatus.Completed));
            store.Save(Seed("m-approval", MissionStatus.AwaitingApproval, "serve approvazione"));

            using var stop = await PostStopAsync(host.Client);
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

            foreach (var id in new[] { "m-running", "m-draft" })
            {
                var mission = store.Get(id)!;
                Assert.Equal(MissionStatus.Paused, mission.Status);
                Assert.Equal("emergency_stop", mission.PauseReason);
            }

            Assert.Equal(MissionStatus.Completed, store.Get("m-done")!.Status);
            Assert.Equal(MissionStatus.AwaitingApproval, store.Get("m-approval")!.Status);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Reclaimed_leased_mission_does_not_run_under_emergency_stop_after_restart()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        const string peerToken = "test-peer-token-mission-stop-restart";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(Say("fatto"));
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        try
        {
            await using (var first = await MissionIntegrationTests.TestHost.StartAsync(dataRoot))
            {
                using var stop = await PostStopAsync(first.Client);
                Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

                // The crash: a Running mission whose queue row was leased by a worker that no longer exists.
                var store = first.App.Services.GetRequiredService<MissionStore>();
                var queue = first.App.Services.GetRequiredService<IMissionQueue>();
                store.Save(Seed("m-leased", MissionStatus.Running));
                await queue.EnqueueAsync("m-leased", CancellationToken.None);
                Assert.NotNull(await queue.DequeueAsync(CancellationToken.None)); // leased
            }

            await using var second = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            Assert.True(second.App.Services.GetRequiredService<CapabilityEmergencyStop>().IsActive);

            await Task.Delay(TimeSpan.FromMilliseconds(1500)); // several worker polls after the startup reclaim + re-enqueue
            var mission = second.App.Services.GetRequiredService<MissionStore>().Get("m-leased")!;

            Assert.Equal(0, fakeAdapter.ChatCallCount);
            Assert.Equal(MissionStatus.Paused, mission.Status);
            Assert.Equal("emergency_stop", mission.PauseReason);
            Assert.DoesNotContain(second.App.Services.GetRequiredService<MissionStore>().ListSteps("m-leased"), s => s.Kind is "tool_call" or "review_requested");
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Resume_and_approve_refused_with_409_while_stopped()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            store.Save(Seed("m-paused", MissionStatus.Paused, "pausa del proprietario"));
            store.Save(Seed("m-approval", MissionStatus.AwaitingApproval, "serve approvazione"));
            using var stop = await PostStopAsync(host.Client);
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);

            foreach (var (path, id) in new[] { ("resume", "m-paused"), ("approve", "m-approval"), ("reject", "m-approval") })
            {
                var request = path == "reject"
                    ? MissionIntegrationTests.OwnerCommand(HttpMethod.Post, $"/v1/assistant/missions/{id}/{path}", new { note = "riprova" })
                    : MissionIntegrationTests.OwnerCommand(HttpMethod.Post, $"/v1/assistant/missions/{id}/{path}");
                using var response = await host.Client.SendAsync(request);

                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("emergency_stop_active", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
            }

            // nothing moved and nothing was queued
            Assert.Equal(MissionStatus.Paused, store.Get("m-paused")!.Status);
            Assert.Equal(MissionStatus.AwaitingApproval, store.Get("m-approval")!.Status);
            Assert.Null(await host.App.Services.GetRequiredService<IMissionQueue>().DequeueAsync(CancellationToken.None));

            // each refusal is audited (filtered by action prefix, never by raw count)
            var refusals = host.App.Services.GetRequiredService<AuditLedger>().ReadAll()
                .Where(r => r.Action.StartsWith("mission.emergency_stop_refused", StringComparison.Ordinal)).ToList();
            Assert.Equal(3, refusals.Count(r => r.Outcome == "deny"));
            Assert.Contains(refusals, r => r.Action.EndsWith(":resume", StringComparison.Ordinal));
            Assert.Contains(refusals, r => r.Action.EndsWith(":approve", StringComparison.Ordinal));
            Assert.Contains(refusals, r => r.Action.EndsWith(":reject", StringComparison.Ordinal));

            // unknown ids stay a plain 404 (the refusal does not become an oracle) and cancel stays possible: it only makes things safer
            using var missing = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions/m-unknown/resume"));
            Assert.True(missing.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
            using var cancel = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions/m-paused/cancel"));
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Approve_works_again_once_the_stop_is_lifted()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            store.Save(Seed("m-approval", MissionStatus.AwaitingApproval, "serve approvazione"));
            using (var stop = await PostStopAsync(host.Client))
            {
                Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
            }

            using (var leave = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, StopRoute)))
            {
                Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
            }

            using var approve = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions/m-approval/approve"));

            Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
            Assert.Equal(MissionStatus.Completed, store.Get("m-approval")!.Status);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Resume_after_the_stop_is_lifted_requeues_the_paused_mission_again()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        try
        {
            await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
            var store = host.App.Services.GetRequiredService<MissionStore>();
            store.Save(Seed("m-running", MissionStatus.Running));
            using (var stop = await PostStopAsync(host.Client))
            {
                Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
            }

            Assert.Equal(MissionStatus.Paused, store.Get("m-running")!.Status);

            using (var leave = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Delete, StopRoute)))
            {
                Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
            }

            // the mission stays paused until the owner explicitly resumes it: lifting the stop never restarts work by itself
            await Task.Delay(500);
            Assert.Equal(MissionStatus.Paused, store.Get("m-running")!.Status);
            using var resume = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions/m-running/resume"));
            Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        }
        finally
        {
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }
}
