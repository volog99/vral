using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.SelfImprovement;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Ryzhuk.Assistant.Tests.Broker;
using Ryzhuk.Assistant.Tests.Missions;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Policy;

/// <summary>
/// PERMREAL1C (spec permessi-reali §4.2 row repo_read): the <c>repo_read</c> toggle really protects clone creation, the mission context,
/// every mission turn and tool call, and GET /self-inspection. Off: nothing is created, read or run; on (supervised default): unchanged.
/// </summary>
[Trait("Category", "Slow")]
public sealed class RepoReadPermissionTests : IDisposable
{
    private const string RepoId = "test-repo";
    private const string Capability = "repo_read";
    private const string FullSha = "0123456789abcdef0123456789abcdef01234567";

    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-repo-read-" + Guid.NewGuid().ToString("n"));

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static void SetRepoRead(AssistantService assistant, PermissionToggle state)
    {
        var patch = assistant.PatchConfig(
            new ConfigPatch { Permissions = new Dictionary<string, PermissionEntry> { [Capability] = new() { State = state, Scope = ["missions"] } } },
            Owner,
            "repo-read-" + state);
        Assert.NotNull(patch.UpdatedConfig);
    }

    // ---- 1. clone creation ------------------------------------------------------------------------------------------------------------

    private (IsolatedCloneManager Manager, AssistantDataPaths Paths, string Source) BuildManager(IPermissionCheck check, AuditLedger audit, AssistantDataPaths paths)
    {
        var source = Path.Combine(_root, "source-repo");
        Directory.CreateDirectory(Path.Combine(source, ".git")); // a marker only: a git process on it could not resolve anything
        var allowlist = new CommandAllowlistProvider(new CommandAllowlistConfig
        {
            SchemaVersion = "1.1",
            Repositories = [new CommandAllowlistRepository { RepositoryId = RepoId, SourcePath = source, ContainerImage = "rz-mission-test@sha256:" + new string('0', 64), Commands = [] }],
        });
        return (new IsolatedCloneManager(allowlist, paths, audit, new LocalProcessSandbox(), check), paths, source);
    }

    private AssistantDataPaths NewPaths()
    {
        var dataRoot = Path.Combine(_root, "data");
        Directory.CreateDirectory(dataRoot);
        return new AssistantDataPaths(dataRoot, Path.Combine(dataRoot, "missions"));
    }

    [Fact]
    public async Task Clone_creation_denied_when_repo_read_off_creates_nothing()
    {
        var ledgerPaths = NewPaths();
        var audit = new AuditLedger(ledgerPaths);
        var (check, policy) = TestPermissionChecks.Toggle(audit, allowed: false);
        var (manager, paths, source) = BuildManager(check, audit, ledgerPaths);
        var cloneRoot = Path.Combine(_root, "task-clone-root");

        var created = await manager.CreateAsync(RepoId, "m-repo-read-1", "main", CancellationToken.None);
        var atCommit = await manager.CreateAtCommitAsync(RepoId, cloneRoot, "ct-0001", FullSha, CancellationToken.None);

        Assert.False(created.Ok);
        Assert.DoesNotContain("baseRef", created.Error, StringComparison.Ordinal); // never got as far as asking git for the base
        Assert.False(atCommit.Ok);
        Assert.Equal(CloneAtCommitErrors.PermissionDenied, atCommit.ErrorCode);
        Assert.False(Directory.Exists(paths.MissionsDirectory), "the missions directory must not even be created");
        Assert.False(Directory.Exists(cloneRoot), "the clone root of a coding task / measurement must not be created");
        Assert.Equal([Capability, Capability], policy.Asked);

        var denied = audit.ReadAll().Where(r => r.Action == "permission.denied").ToList();
        Assert.Equal(2, denied.Count);
        Assert.All(denied, r =>
        {
            Assert.Equal(Capability, r.Capability);
            Assert.DoesNotContain(source, r.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(_root, r.Detail + r.Reason, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("action=repo.clone", r.Detail, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Clone_creation_fails_closed_when_the_check_throws_and_the_allowlist_answer_still_comes_first()
    {
        var ledgerPaths = NewPaths();
        var (manager, paths, _) = BuildManager(new ThrowingCheck(), new AuditLedger(ledgerPaths), ledgerPaths);
        var cloneRoot = Path.Combine(_root, "task-clone-root-2");

        var created = await manager.CreateAsync(RepoId, "m-repo-read-2", "main", CancellationToken.None);
        var atCommit = await manager.CreateAtCommitAsync(RepoId, cloneRoot, "ct-0002", FullSha, CancellationToken.None);
        var unknown = await manager.CreateAtCommitAsync("no-such-repo", cloneRoot, "ct-0003", FullSha, CancellationToken.None);

        Assert.False(created.Ok);
        Assert.Equal(CloneAtCommitErrors.PermissionDenied, atCommit.ErrorCode);
        Assert.Equal(CloneAtCommitErrors.RepositoryNotAllowed, unknown.ErrorCode);
        Assert.False(Directory.Exists(paths.MissionsDirectory));
        Assert.False(Directory.Exists(cloneRoot));
    }

    private sealed class ThrowingCheck : IPermissionCheck
    {
        public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true) =>
            throw new InvalidOperationException("check broke");
    }

    // ---- 2. mission context -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Mission_context_is_empty_when_repo_read_off()
    {
        var work = Path.Combine(_root, "work");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "AGENTS.md"), "# Agents\nrules for the fixture\n");
        File.WriteAllText(Path.Combine(work, "a.txt"), "alpha\n");
        var audit = new AuditLedger(NewPaths());
        var (check, policy) = TestPermissionChecks.Toggle(audit, allowed: true);
        var provider = new RepositoryMapContextProvider(SecretRedactor.FromFile(Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json")), check);
        var mission = SeedRecord("m-ctx", work);

        var allowed = await provider.BuildAsync(mission, CancellationToken.None);
        policy.Allowed = false;
        var denied = await provider.BuildAsync(mission, CancellationToken.None);

        Assert.Contains("a.txt", allowed, StringComparison.Ordinal);
        Assert.Equal("", denied);
        Assert.Contains(Capability, policy.Asked);
    }

    // ---- 3. mission turns and tool calls ----------------------------------------------------------------------------------------------

    private static MissionRecord SeedRecord(string id, string work) => new()
    {
        Id = id,
        Goal = "seeded for the repo_read tests",
        WorkingFolder = work,
        Branch = "rz/repo-read",
        RepositoryId = RepoId,
        BranchCreated = true,
        BudgetCapEur = 5m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Running,
        TranscriptJson = "[]",
        CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
    };

    private static void AssertPausedForRepoRead(MissionRecord result, RunnerHost host)
    {
        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.PauseReason));
        Assert.Contains("lettura dei repository", result.PauseReason, StringComparison.Ordinal);
        Assert.DoesNotContain(Capability, result.PauseReason, StringComparison.Ordinal); // plain Italian, no technical name
        Assert.Contains(host.Service<AuditLedger>().ReadAll(), r => r.Action == "mission.pause" && r.Reason == result.PauseReason);
    }

    [Fact]
    public async Task Running_mission_pauses_before_next_turn_when_repo_read_turned_off()
    {
        RunnerHost? host = null;
        var chatCalls = 0;
        await using var h = host = RunnerHost.Create(call =>
        {
            Interlocked.Exchange(ref chatCalls, call);
            // The owner switches repo_read off while the first turn is in flight; the turn itself answers without a tool call.
            SetRepoRead(host!.Service<AssistantService>(), PermissionToggle.Off);
            return new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } };
        });
        host.Seed("m-turn");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-turn", CancellationToken.None);

        AssertPausedForRepoRead(result, host);
        Assert.Equal(1, Volatile.Read(ref chatCalls)); // the reviewer turn never started
    }

    [Fact]
    public async Task A_mission_whose_repo_read_is_already_off_does_not_start_its_first_turn()
    {
        await using var host = RunnerHost.Create(_ => throw new InvalidOperationException("no model call expected with repo_read off"));
        SetRepoRead(host.Service<AssistantService>(), PermissionToggle.Off);
        host.Seed("m-first");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-first", CancellationToken.None);

        AssertPausedForRepoRead(result, host);
        Assert.DoesNotContain(host.Service<MissionStore>().ListSteps("m-first"), s => s.Kind == "tool_call");
    }

    [Fact]
    public async Task Tool_call_not_executed_when_repo_read_turned_off()
    {
        RunnerHost? host = null;
        await using var h = host = RunnerHost.Create(_ =>
        {
            SetRepoRead(host!.Service<AssistantService>(), PermissionToggle.Off); // off between the model answer and its tool calls
            return RunnerScript.TwoReads();
        });
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        host.Seed("m-tool");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-tool", CancellationToken.None);

        AssertPausedForRepoRead(result, host);
        Assert.DoesNotContain(host.Service<MissionStore>().ListSteps("m-tool"), s => s.Kind == "tool_call");
        Assert.DoesNotContain(host.Service<AuditLedger>().ReadAll(), r => r.Action.StartsWith("mission.tool_call:", StringComparison.Ordinal));
        Assert.DoesNotContain("alpha", result.TranscriptJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_cancel_wins_over_repo_read_pause()
    {
        await using var host = RunnerHost.Create(_ => throw new InvalidOperationException("no model call expected with repo_read off"));
        SetRepoRead(host.Service<AssistantService>(), PermissionToggle.Off);
        host.Seed("m-cancel");
        var registry = host.Service<MissionCancellationRegistry>();
        registry.RequestStop("m-cancel", MissionStatus.Cancelled, "annullata dal proprietario");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-cancel", CancellationToken.None);

        Assert.Equal(MissionStatus.Cancelled, result.Status);
        Assert.False(registry.TryConsume("m-cancel", out _, out _), "the owner request must have been consumed, not left for after the resume");
    }

    [Fact]
    public async Task Pause_reason_is_mode_text_when_denied_by_mode()
    {
        await using var host = RunnerHost.Create(_ => throw new InvalidOperationException("no model call expected while the assistant is paused"));
        var assistant = host.Service<AssistantService>();
        Assert.Equal(PermissionToggle.On, assistant.GetConfig().Permissions[Capability].State); // the toggle is ON: only the runtime state denies
        Assert.False(assistant.Start(Owner, "repo-read-start").Conflict);
        Assert.False(assistant.Pause(Owner, "repo-read-pause").Conflict);
        host.Seed("m-mode");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-mode", CancellationToken.None);

        Assert.Equal(MissionStatus.Paused, result.Status);
        Assert.Contains(PolicyReasonText.Italian(PolicyReasonText.PausedDenialReason), result.PauseReason, StringComparison.Ordinal);
        Assert.DoesNotContain("Riaccendilo", result.PauseReason, StringComparison.Ordinal); // switching the toggle on again would not help
        Assert.DoesNotContain(Capability, result.PauseReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Measure_reports_permission_denied_when_repo_read_off()
    {
        var ledgerPaths = NewPaths();
        var audit = new AuditLedger(ledgerPaths);
        var (check, _) = TestPermissionChecks.Toggle(audit, allowed: false);
        var (manager, _, _) = BuildManager(check, audit, ledgerPaths);
        var factory = new IsolatedExperimentCloneFactory(manager, new CodingTaskPaths(ledgerPaths));

        var ex = await Assert.ThrowsAsync<ExperimentMeasureException>(() =>
            factory.CreateAsync(RepoId, "exp-0123456789ab", ExperimentSide.Base, FullSha, null, CancellationToken.None));

        Assert.Equal(ExperimentMeasureReasons.PermissionDenied, ex.Reason);
    }

    // ---- 4. GET /self-inspection ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Self_inspection_returns_403_when_repo_read_off()
    {
        var sourceRoot = Path.Combine(_root, "fixture-repo");
        Directory.CreateDirectory(sourceRoot);
        File.WriteAllText(Path.Combine(sourceRoot, "AGENTS.md"), "# Agents\n");
        File.WriteAllText(Path.Combine(sourceRoot, "Fixture.sln"), "Microsoft Visual Studio Solution File\n");
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _root,
            portOverride: 0,
            configureServices: services => services.AddSingleton(new RepositorySelfInspectionOptions { ConfiguredSourceRoot = sourceRoot, StartDirectory = sourceRoot }));
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

            async Task<(HttpStatusCode Status, string Body)> GetAsync()
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/self-inspection");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
                request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
                using var response = await client.SendAsync(request, cts.Token);
                return (response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
            }

            var on = await GetAsync();
            SetRepoRead(app.Services.GetRequiredService<AssistantService>(), PermissionToggle.Off);
            var off = await GetAsync();

            Assert.Equal(HttpStatusCode.OK, on.Status);
            Assert.Equal(HttpStatusCode.Forbidden, off.Status);
            Assert.DoesNotContain("fixture-repo", off.Body, StringComparison.Ordinal);
            Assert.DoesNotContain("root_name", off.Body, StringComparison.Ordinal);
            Assert.DoesNotContain(sourceRoot, off.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(token, off.Body, StringComparison.Ordinal);
            Assert.Contains(app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    // ---- 5. on in supervised ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Repo_read_on_in_supervised_changes_nothing()
    {
        await using var host = RunnerHost.Create(call => call == 1
            ? RunnerScript.TwoReads()
            : new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        Assert.Equal(AutonomyMode.Supervised, host.Service<AssistantService>().GetConfig().AutonomyMode);
        Assert.Equal(PermissionToggle.On, host.Service<AssistantService>().GetConfig().Permissions[Capability].State);
        File.WriteAllText(Path.Combine(host.Work, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(host.Work, "b.txt"), "beta\n");
        host.Seed("m-on");

        var result = await host.Service<MissionRunner>().RunToCompletionAsync("m-on", CancellationToken.None);

        Assert.DoesNotContain("repository", result.PauseReason ?? "", StringComparison.Ordinal);
        Assert.Equal(2, host.Service<MissionStore>().ListSteps("m-on").Count(s => s.Kind == "tool_call"));
        Assert.DoesNotContain(host.Service<AuditLedger>().ReadAll(), r => r.Action == "permission.denied" && r.Capability == Capability);
    }
}
