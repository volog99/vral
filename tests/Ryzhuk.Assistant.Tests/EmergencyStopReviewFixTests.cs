using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Quarantine;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// SECFIX1 slice 1, security-review round: the flag mirrors the mode even when a commit throws half way (m1), a persisted stop survives a
/// config row that lost it (m2), resume/reject/create cannot slip a Running mission past the stop (m3, m4), the quarantine delivery is held
/// by the stop (m5) and the production DI wires the stop into the broker (m7). In-process Kestrel host, temp data root, production defaults.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class EmergencyStopReviewFixTests : IDisposable
{
    private const string StopRoute = "/v1/assistant/emergency-stop";
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    private readonly string _dataRoot = MissionIntegrationTests.NewTempDataRoot();

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    private static MissionRecord Seed(string id, MissionStatus status, string pauseReason = "", string transcriptJson = "[]") => new()
    {
        Id = id,
        Goal = "seeded for the emergency stop review tests",
        WorkingFolder = Path.Combine(Path.GetTempPath(), "rz-stop-not-used"),
        Branch = "rz/stop-test",
        RepositoryId = "test-repo",
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = status,
        PauseReason = pauseReason.Length == 0 ? null : pauseReason,
        TranscriptJson = transcriptJson,
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
    };

    /// <summary>An audit ledger that can fail one action (m1) and run a callback right after one action is written (m5).</summary>
    private sealed class HookLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        private volatile string? _failAction;
        private volatile string? _afterAction;
        private Action? _afterWrite;

        public void FailOn(string action) => _failAction = action;

        public void After(string action, Action callback)
        {
            _afterWrite = callback;
            _afterAction = action;
        }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            if (string.Equals(_failAction, action, StringComparison.Ordinal))
            {
                throw new IOException("audit disk is gone");
            }

            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            if (string.Equals(_afterAction, action, StringComparison.Ordinal))
            {
                _afterAction = null;
                _afterWrite?.Invoke();
            }

            return record;
        }
    }

    private sealed class SpyQuarantine : IMissionQuarantine
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<QuarantineDeliveryResult> DeliverAsync(string repositoryId, string missionId, string branch, string worktreePath, string? baseSha, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new QuarantineDeliveryResult { Ok = true, ImportCommand = "git fetch spy", QuarantinePath = "spy" });
        }
    }

    /// <summary>Delivery that reports it started and then waits for its token (the stop cancels it).</summary>
    private sealed class BlockingQuarantine : IMissionQuarantine
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public async Task<QuarantineDeliveryResult> DeliverAsync(string repositoryId, string missionId, string branch, string worktreePath, string? baseSha, CancellationToken ct)
        {
            _started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new QuarantineDeliveryResult { Ok = true, ImportCommand = "git fetch never", QuarantinePath = "never" };
        }
    }

    /// <summary>The real clone manager, except that the emergency stop engages once the first clone is done (the stop lands mid-create).</summary>
    private sealed class EngageAfterCloneWorktrees(IWorktreeManager inner, CapabilityEmergencyStop stop) : IWorktreeManager
    {
        public async Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct)
        {
            var result = await inner.CreateAsync(repositoryId, missionId, baseRef, ct);
            stop.Engage();
            return result;
        }

        public Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct) => inner.StageFilesAsync(handle, relativeFilePaths, ct);

        public Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct) => inner.CleanupAsync(handle, keep, ct);

        public Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct) => inner.ReconcileOrphansAsync(expectedActiveWorktreePaths, ct);

        public Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct) => inner.ComputeDiffAsync(repositoryId, worktreePath, baseSha, ct);

        public bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir) => inner.Reattach(repositoryId, worktreeRealRoot, sourceRepoPath, gitDir);
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }

        public T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private static async Task<Host> StartAsync(string dataRoot, Action<IServiceCollection>? configure = null)
    {
        Autonomy.MissionLimitsTestSupport.SeedGenerousCaps(dataRoot);
        var app = AssistantApiHost.Build(args: [], dataRootOverride: dataRoot, portOverride: 0, configureServices: configure);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Host { App = app, Client = client };
    }

    private static async Task<HttpResponseMessage> SendOwnerAsync(Host host, HttpMethod method, string path, object? body = null) =>
        await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(method, path, body));

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private static string ScalarOnDatabase(string dataRoot, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(dataRoot).DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    // m1 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Snapshot_restored_into_the_stop_keeps_the_flag_on_even_when_the_policy_version_audit_throws()
    {
        var ledger = new HookLedger(new AssistantDataPaths(_dataRoot));
        await using var host = await StartAsync(_dataRoot, services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(ledger);
        });
        var flag = host.Get<CapabilityEmergencyStop>();

        using (var stop = await SendOwnerAsync(host, HttpMethod.Post, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        var snapshot = await host.Get<SnapshotService>().CreateAsync("full", automatic: false); // taken DURING the stop
        using (var leave = await SendOwnerAsync(host, HttpMethod.Delete, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        }

        using (var patch = await SendOwnerAsync(host, HttpMethod.Patch, "/v1/assistant/policies/asr_min_confidence", new { value = 0.9 }))
        {
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode); // the restore will have a policy change to version
        }

        Assert.False(flag.IsActive);
        ledger.FailOn("policy.version_created");

        Assert.ThrowsAny<Exception>(() => host.Get<SnapshotService>().Restore(snapshot.Id));

        // The commit assigned the restored (stopped) config before the audit threw: the flag must follow the mode, not stay behind it.
        Assert.Equal(AutonomyMode.EmergencyStop, host.Get<AssistantService>().GetConfig().AutonomyMode);
        Assert.True(flag.IsActive, "the mode is emergency_stop but the flag is off");
    }

    [Fact]
    public async Task Snapshot_restored_into_the_stop_pauses_missions_and_remembers_the_mode_to_resume_to()
    {
        await using var host = await StartAsync(_dataRoot);
        var assistant = host.Get<AssistantService>();
        var before = assistant.GetConfig().AutonomyMode;
        using (var stop = await SendOwnerAsync(host, HttpMethod.Post, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        var snapshot = await host.Get<SnapshotService>().CreateAsync("full", automatic: false); // taken DURING the stop
        using (var leave = await SendOwnerAsync(host, HttpMethod.Delete, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        }

        host.Get<MissionStore>().Save(Seed("m-restore", MissionStatus.Running));

        host.Get<SnapshotService>().Restore(snapshot.Id);

        Assert.True(host.Get<CapabilityEmergencyStop>().IsActive);
        Assert.Equal(MissionStatus.Paused, host.Get<MissionStore>().Get("m-restore")!.Status);
        using (var leave = await SendOwnerAsync(host, HttpMethod.Delete, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        }

        Assert.Equal(before, assistant.GetConfig().AutonomyMode);
        Assert.False(host.Get<CapabilityEmergencyStop>().IsActive);
    }

    // m2 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Persisted_runtime_stop_is_kept_when_the_config_row_lost_it_after_a_restart()
    {
        await using (var first = await StartAsync(_dataRoot))
        {
            using var stop = await SendOwnerAsync(first, HttpMethod.Post, StopRoute);
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        // The failure window of ApplyEmergencyStopUnversioned: the runtime state says emergency_stop, the config row save failed and still says supervised.
        var row = ScalarOnDatabase(_dataRoot, "SELECT json FROM config WHERE id = 1");
        Assert.Contains("\"emergency_stop\"", row, StringComparison.Ordinal);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_dataRoot).DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE config SET json = replace(json, '\"emergency_stop\"', '\"supervised\"') WHERE id = 1;";
            Assert.Equal(1, update.ExecuteNonQuery());
        }

        Assert.DoesNotContain("emergency_stop", ScalarOnDatabase(_dataRoot, "SELECT json FROM config WHERE id = 1"), StringComparison.Ordinal);

        await using var second = await StartAsync(_dataRoot);

        Assert.Equal(AutonomyMode.EmergencyStop, second.Get<AssistantService>().GetConfig().AutonomyMode);
        Assert.True(second.Get<CapabilityEmergencyStop>().IsActive, "a persisted stop was lost by the restart");
    }

    // m3 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Resume_racing_the_engage_cannot_leave_a_running_mission_behind_the_stop()
    {
        await using var host = await StartAsync(_dataRoot);
        var store = host.Get<MissionStore>();
        var missions = host.Get<MissionService>();
        var flag = host.Get<CapabilityEmergencyStop>();
        store.Save(Seed("m-race", MissionStatus.Paused, "pausa del proprietario"));

        // Deterministic interleaving: an open write transaction holds the resume's save; the stop engages (flag, then the mission pause, the same
        // order AssistantService uses) while the resume is between its stop check and its save; then the save lands.
        using var hold = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_dataRoot).DatabasePath, Pooling = false }.ToString());
        hold.Open();
        using (var begin = hold.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE;";
            begin.ExecuteNonQuery();
        }

        var resume = Task.Run(() => missions.ResumeAsync("m-race", CancellationToken.None));
        // Explicit gate instead of a sleep: the resume holds the stop gate (it read the mission and passed the stop check) while its save waits for the write lock.
        Assert.True(SpinWait.SpinUntil(() => missions.StopGateHeld || resume.IsCompleted, TimeSpan.FromSeconds(30)), "the resume never reached the stop gate");
        Assert.False(resume.IsCompleted, "the resume finished while the write lock was held: " + resume.Exception);
        flag.Engage();

        // The sweep runs on a dedicated thread so the test can observe that it is parked on the gate (WaitSleepJoin) before the save is released.
        var pauseAllDone = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseAllThread = new Thread(() =>
        {
            try
            {
                pauseAllDone.SetResult(missions.PauseAllForEmergencyStop());
            }
            catch (Exception ex)
            {
                pauseAllDone.SetException(ex);
            }
        })
        { IsBackground = true };
        pauseAllThread.Start();
        Assert.True(
            SpinWait.SpinUntil(() => pauseAllDone.Task.IsCompleted || pauseAllThread.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(30)),
            "the stop sweep neither finished nor waited for the gate");
        using (var commit = hold.CreateCommand())
        {
            commit.CommandText = "COMMIT;";
            commit.ExecuteNonQuery();
        }

        try
        {
            await resume.WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (CapabilityEmergencyStopException)
        {
            // refusing is as good as pausing
        }

        await pauseAllDone.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // A queue worker of the host may have leased the resumed mission just before the sweep; it then pauses the mission itself on its first stop
        // check. Wait for that run to end (observable lease + status), never for a fixed time, then assert the final state.
        Assert.True(
            SpinWait.SpinUntil(() => !MissionRunner.HasLeaseEntry("m-race") && store.Get("m-race")!.Status != MissionStatus.Running, TimeSpan.FromSeconds(30)),
            "the mission stayed Running behind the stop");
        Assert.Equal(MissionStatus.Paused, store.Get("m-race")!.Status);
    }

    // m4 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Mission_creation_is_refused_with_409_when_the_stop_engages_after_the_gate_and_nothing_is_cloned_stored_or_queued()
    {
        var repoPath = MissionIntegrationTests.InitSourceRepo(_dataRoot);
        try
        {
            MissionIntegrationTests.WriteAllowlistConfig(_dataRoot, repoPath);
            await using var host = await StartAsync(_dataRoot);

            // A real stop is already denied by the policy gate (403); the 409 is the belt-and-braces answer when the flag is up but the gate
            // let the request through (the stop engaged between the decision and the service call).
            host.Get<CapabilityEmergencyStop>().Engage();
            var body = new MissionCreateRequest
            {
                Goal = "creata sotto stop",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            };
            using var response = await SendOwnerAsync(host, HttpMethod.Post, "/v1/assistant/missions", body);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("emergency_stop_active", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
            Assert.Empty(host.Get<MissionStore>().ListAll());
            Assert.Null(await host.Get<IMissionQueue>().DequeueAsync(CancellationToken.None));
            Assert.Contains(host.Get<AuditLedger>().ReadAll(), r => r.Action == "mission.emergency_stop_refused:create" && r.Outcome == "deny");

            // the service itself refuses too (chat actions and every other caller go through it)
            await Assert.ThrowsAsync<CapabilityEmergencyStopException>(() => host.Get<MissionService>().CreateAsync(body, null, CancellationToken.None));
            Assert.Empty(host.Get<MissionStore>().ListAll());

            host.Get<CapabilityEmergencyStop>().Reset();
            using var created = await SendOwnerAsync(host, HttpMethod.Post, "/v1/assistant/missions", body);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        finally
        {
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Fact]
    public async Task Mission_creation_under_a_real_stop_is_denied_and_creates_nothing()
    {
        var repoPath = MissionIntegrationTests.InitSourceRepo(_dataRoot);
        try
        {
            MissionIntegrationTests.WriteAllowlistConfig(_dataRoot, repoPath);
            await using var host = await StartAsync(_dataRoot);
            using (var stop = await SendOwnerAsync(host, HttpMethod.Post, StopRoute))
            {
                Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
            }

            using var response = await SendOwnerAsync(host, HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "creata sotto stop",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Empty(host.Get<MissionStore>().ListAll());
            Assert.Null(await host.Get<IMissionQueue>().DequeueAsync(CancellationToken.None));
        }
        finally
        {
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    // m5 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Quarantine_delivery_is_not_started_when_the_stop_engages_right_before_it()
    {
        const string peerToken = "test-peer-token-mission-stop-quarantine";
        TestPeerToken.Write(Path.Combine(_dataRoot, PeerTokenFileName), peerToken);
        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);

        var ledger = new HookLedger(new AssistantDataPaths(_dataRoot));
        var spy = new SpyQuarantine();
        await using var host = await StartAsync(_dataRoot, services =>
        {
            services.RemoveAll<AuditLedger>();
            services.AddSingleton<AuditLedger>(ledger);
            services.RemoveAll<IMissionQuarantine>();
            services.AddSingleton<IMissionQuarantine>(spy);
        });

        // The stop engages on the worker thread right after the reviewer's approval is audited and before the delivery starts.
        ledger.After("mission.complete", () => host.Get<AssistantService>().EngageEmergencyStop(ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli), Guid.NewGuid().ToString("n")));
        var transcript = JsonSerializer.Serialize(new[]
        {
            new RyzhukOsChatMessage { Role = "system", Content = "executor" },
            new RyzhukOsChatMessage { Role = "user", Content = "goal" },
            new RyzhukOsChatMessage { Role = "review_request", Content = "diff --git a/x b/x" },
        }, RyzhukJson.Options);
        var store = host.Get<MissionStore>();
        store.Save(Seed("m-deliver", MissionStatus.Running, transcriptJson: transcript));
        await host.Get<IMissionQueue>().EnqueueAsync("m-deliver", CancellationToken.None);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (store.Get("m-deliver")!.Status == MissionStatus.Running && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.True(host.Get<CapabilityEmergencyStop>().IsActive, "the hook never engaged the stop (the mission did not reach its approval)");
        Assert.Equal(0, spy.Calls);
        var mission = store.Get("m-deliver")!;
        Assert.Equal(MissionStatus.Paused, mission.Status);
        Assert.Equal("emergency_stop", mission.PauseReason);
    }

    // review round 2 ----------------------------------------------------------------------------------------------------------------------

    private static MissionCreateRequest CreateBody(string goal) => new()
    {
        Goal = goal,
        Branch = "ignorato-per-worktree",
        RepositoryId = "test-repo",
        BaseRef = "main",
        BudgetCapEur = 5m,
    };

    [Fact]
    public async Task Stop_engaging_mid_clone_stores_the_mission_paused_with_the_stop_reason_and_does_not_queue_it()
    {
        var repoPath = MissionIntegrationTests.InitSourceRepo(_dataRoot);
        try
        {
            MissionIntegrationTests.WriteAllowlistConfig(_dataRoot, repoPath);
            await using var host = await StartAsync(_dataRoot, services =>
            {
                services.RemoveAll<IWorktreeManager>();
                services.AddSingleton<IWorktreeManager>(sp => new EngageAfterCloneWorktrees(sp.GetRequiredService<IsolatedCloneManager>(), sp.GetRequiredService<CapabilityEmergencyStop>()));
            });

            var record = await host.Get<MissionService>().CreateAsync(CreateBody("stop in the middle of the clone"), null, CancellationToken.None);

            Assert.True(host.Get<CapabilityEmergencyStop>().IsActive);
            Assert.Equal(MissionStatus.Paused, record.Status);
            Assert.Equal("emergency_stop", record.PauseReason);
            var stored = host.Get<MissionStore>().Get(record.Id)!;
            Assert.Equal(MissionStatus.Paused, stored.Status);
            Assert.Equal("emergency_stop", stored.PauseReason);
            Assert.Null(await host.Get<IMissionQueue>().DequeueAsync(CancellationToken.None));
            Assert.Contains(host.Get<AuditLedger>().ReadAll(), r => r.Action == "mission.pause" && r.Reason == "emergency_stop" && r.NodeId == $"mission:{record.Id}");
        }
        finally
        {
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Fact]
    public async Task Quarantine_delivery_cancelled_by_the_stop_while_running_leaves_the_mission_paused_not_failed()
    {
        const string peerToken = "test-peer-token-mission-stop-delivery-cancel";
        TestPeerToken.Write(Path.Combine(_dataRoot, PeerTokenFileName), peerToken);
        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });
        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);

        var blocking = new BlockingQuarantine();
        await using var host = await StartAsync(_dataRoot, services =>
        {
            services.RemoveAll<IMissionQuarantine>();
            services.AddSingleton<IMissionQuarantine>(blocking);
        });
        var transcript = JsonSerializer.Serialize(new[]
        {
            new RyzhukOsChatMessage { Role = "system", Content = "executor" },
            new RyzhukOsChatMessage { Role = "user", Content = "goal" },
            new RyzhukOsChatMessage { Role = "review_request", Content = "diff --git a/x b/x" },
        }, RyzhukJson.Options);
        var store = host.Get<MissionStore>();
        store.Save(Seed("m-cancel", MissionStatus.Running, transcriptJson: transcript));
        await host.Get<IMissionQueue>().EnqueueAsync("m-cancel", CancellationToken.None);

        await blocking.Started.WaitAsync(TimeSpan.FromSeconds(20)); // the delivery is running
        host.Get<AssistantService>().EngageEmergencyStop(ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli), Guid.NewGuid().ToString("n"));

        // The delivery is cancelled by the stop; the mission must settle Paused (a stop is not a failure) and stay so.
        await Task.Delay(1500);
        var mission = store.Get("m-cancel")!;
        Assert.Equal(MissionStatus.Paused, mission.Status);
        Assert.Equal("emergency_stop", mission.PauseReason);
        Assert.DoesNotContain(host.Get<AuditLedger>().ReadAll(), r => r.Action == "mission.quarantine_failed");
    }

    [Fact]
    public async Task Runtime_task_creation_under_a_flag_only_stop_creates_nothing()
    {
        await using var host = await StartAsync(_dataRoot);
        host.Get<CapabilityEmergencyStop>().Engage(); // flag only: the mode is still supervised, so the gate does not deny

        using var response = await SendOwnerAsync(host, HttpMethod.Post, "/v1/assistant/runtime/tasks", new { goal = "task under the stop" });

        // A runtime task without mission_id has no repository_id, so Validate refuses it (422) before the gate and the stop check are reached:
        // the 409 emergency_stop_active branch in RuntimeTasksEndpoints is belt-and-braces only. What matters is that nothing is created.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(host.Get<MissionStore>().ListAll());
        Assert.Null(await host.Get<IMissionQueue>().DequeueAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Chat_mission_creation_under_a_flag_only_stop_is_rejected_without_an_allow_audit_or_a_mission()
    {
        var repoPath = MissionIntegrationTests.InitSourceRepo(_dataRoot);
        try
        {
            MissionIntegrationTests.WriteAllowlistConfig(_dataRoot, repoPath);
            await using var host = await StartAsync(_dataRoot);
            host.Get<CapabilityEmergencyStop>().Engage(); // the stop engaged after the gate's decision: the gate allows, the service refuses
            var proposal = new ChatProposal("p-stop", "c-stop", "crea una missione", ["passo uno"], "proposed", null, DateTimeOffset.UtcNow.ToString("O"), null, "test-repo");

            var result = await host.Get<IChatActions>().CreateMissionAsync(proposal, ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "corr-chat-stop", CancellationToken.None);

            Assert.Equal(ChatActionKind.Rejected, result.Kind);
            Assert.Null(result.Id);
            Assert.Empty(host.Get<MissionStore>().ListAll());
            Assert.Null(await host.Get<IMissionQueue>().DequeueAsync(CancellationToken.None));
            Assert.DoesNotContain(host.Get<AuditLedger>().ReadAll(), r => r.Action == "mission.create" && r.Outcome == "allow");
            Assert.Contains(host.Get<AuditLedger>().ReadAll(), r => r.Action == "mission.emergency_stop_refused:create" && r.Outcome == "deny");
        }
        finally
        {
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    // m7 ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Production_di_broker_honours_the_emergency_stop()
    {
        await using var host = await StartAsync(_dataRoot);
        var broker = host.Get<ICommandBroker>();
        Assert.IsType<CommandBroker>(broker);
        using (var stop = await SendOwnerAsync(host, HttpMethod.Post, StopRoute))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        var result = await broker.ExecuteAsync(new CommandExecutionRequest
        {
            RepositoryId = "test-repo",
            WorktreePath = _dataRoot,
            Program = "git",
            Arguments = ["status"],
        }, CancellationToken.None);

        Assert.False(result.Allowed);
        Assert.False(result.Started);
        Assert.Contains("emergency", result.DenyReason, StringComparison.OrdinalIgnoreCase);
    }
}
