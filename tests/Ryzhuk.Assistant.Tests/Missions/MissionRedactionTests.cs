using System.Net.Http.Json;
using System.Text.Json;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>SECFIX1 slice 4 (SEC-AUDIT-1016 F7): mission step payloads and tool output never persist a secret.</summary>
public sealed class MissionStoreRedactionTests : IDisposable
{
    private static readonly string Token = "sk-" + new string('c', 30);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-mission-redact-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private MissionStore NewStore(Func<string, RedactionResult>? redact = null) =>
        new(new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions")), redact is null ? null : new StoredSecretRedaction(redact));

    [Fact]
    public void AppendStep_RedactsSecretsAndKeepsValidJson()
    {
        var store = NewStore();
        var payload = JsonSerializer.Serialize(new { name = "fs.read", arguments = "{\"path\":\".env\"}", ok = true, detail = "OPENAI_KEY=" + Token + "\r\nnon-ascii \u00e8\u4e2d\uFEFF" });

        store.AppendStep("m1", 1, "tool_call", payload);

        var stored = store.ListSteps("m1").Single().DetailJson;
        Assert.DoesNotContain(Token, stored);
        Assert.Contains("[REDACTED:", stored);
        using var doc = JsonDocument.Parse(stored);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("\u00e8\u4e2d", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public void AppendStep_IncompleteRedactionFailsClosed()
    {
        var store = NewStore(_ => new RedactionResult(string.Empty, false));

        store.AppendStep("m1", 1, "tool_call", JsonSerializer.Serialize(new { detail = "raw " + Token }));

        var stored = store.ListSteps("m1").Single().DetailJson;
        Assert.DoesNotContain(Token, stored);
        Assert.DoesNotContain("raw", stored);
        Assert.Contains("[REDACTION_INCOMPLETE]", stored);
    }

    private static MissionRecord NewRecord(string transcriptJson, string? diff, string? summary, string? pauseReason) => new()
    {
        Id = "m-save",
        Goal = "g",
        WorkingFolder = "/tmp/x",
        Branch = "b",
        BudgetCapEur = 1m,
        AcceptanceCriteria = [],
        Status = MissionStatus.Paused,
        TranscriptJson = transcriptJson,
        Diff = diff,
        Summary = summary,
        PauseReason = pauseReason,
        CreatedAt = "2026-09-29T00:00:00Z",
        UpdatedAt = "2026-09-29T00:00:00Z",
    };

    [Fact]
    public void Save_RedactsTranscriptDiffSummaryAndPauseReasonAndKeepsTranscriptJsonValid()
    {
        var store = NewStore();
        var transcript = JsonSerializer.Serialize(new[] { new { role = "review_request", content = " ctx\r\n+OPENAI_KEY=" + Token + "\r\nè中﻿\0" } });

        store.Save(NewRecord(transcript, "diff --git a/x b/x\n OPENAI_KEY=" + Token + "\n", "APPROVE " + Token, "quoted " + Token));
        store.Save(NewRecord(transcript, "diff --git a/x b/x\n OPENAI_KEY=" + Token + "\n", "APPROVE " + Token, "quoted " + Token)); // the UPDATE path too

        var record = store.Get("m-save")!;
        foreach (var field in new[] { record.TranscriptJson, record.Diff, record.Summary, record.PauseReason })
        {
            Assert.DoesNotContain(Token, field);
            Assert.Contains("[REDACTED:", field);
        }

        using var doc = JsonDocument.Parse(record.TranscriptJson);
        Assert.Contains("è中", doc.RootElement[0].GetProperty("content").GetString());
    }

    [Fact]
    public void Save_IncompleteRedactionFailsClosedAndNullsStayNull()
    {
        var store = NewStore(_ => new RedactionResult(string.Empty, false));

        store.Save(NewRecord(JsonSerializer.Serialize(new[] { new { content = "raw " + Token } }), "raw diff " + Token, null, "raw " + Token));

        var record = store.Get("m-save")!;
        foreach (var field in new[] { record.TranscriptJson, record.Diff, record.PauseReason })
        {
            Assert.DoesNotContain(Token, field);
            Assert.DoesNotContain("raw", field);
            Assert.Contains("[REDACTION_INCOMPLETE]", field);
        }

        Assert.Null(record.Summary);
    }

    [Fact]
    public void AppendStep_NonJsonPayloadIsRedactedAsText()
    {
        var store = NewStore();

        store.AppendStep("m1", 1, "odd", "not json " + Token + "\0");

        Assert.DoesNotContain(Token, store.ListSteps("m1").Single().DetailJson);
    }
}

[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionRedactionTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";
    private static readonly string Token = "sk-" + new string('d', 30);

    [Fact]
    public async Task ToolOutputSecretNotPersisted()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        var repoPath = MissionIntegrationTests.InitSourceRepo(dataRoot);
        File.WriteAllText(Path.Combine(repoPath, ".env"), "OPENAI_API_KEY=" + Token + "\nMODE=dev\n");
        MissionIntegrationTests.RunGit(repoPath, "add", "-f", ".env");
        MissionIntegrationTests.RunGit(repoPath, "commit", "-q", "-m", "env di prova");
        MissionIntegrationTests.WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-redact";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // The first turn is slow so /pause lands inside it; the pause is applied right after the fs.read tool call (mid-turn safe point).
        fakeAdapter.ChatResponseDelay = TimeSpan.FromMilliseconds(1500);
        fakeAdapter.EnqueueChatResponse(MissionIntegrationTests.ExecutorToolCall("fs.read", """{"path":".env"}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });

        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
        try
        {
            var created = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Leggi .env",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (fakeAdapter.ChatCallCount < 1 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.Equal(1, fakeAdapter.ChatCallCount);
            var pause = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/pause"));
            Assert.True(pause.IsSuccessStatusCode);
            var result = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("status").GetString());

            var store = host.App.Services.GetRequiredService<MissionStore>();
            var steps = store.ListSteps(missionId);
            var readStep = Assert.Single(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("fs.read"));
            Assert.Contains("\"ok\":true", readStep.DetailJson);
            Assert.Contains("[REDACTED:", readStep.DetailJson);
            Assert.All(steps, s => Assert.DoesNotContain(Token, s.DetailJson));

            var record = store.Get(missionId)!;
            Assert.DoesNotContain(Token, record.TranscriptJson);
            Assert.Contains("[REDACTED:", record.TranscriptJson);
            Assert.DoesNotContain(Token, record.Summary ?? "");
            Assert.DoesNotContain(Token, record.PauseReason ?? "");

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll().Where(a => a.Action.StartsWith("mission.", StringComparison.Ordinal)).ToList();
            Assert.Contains(audit, a => a.Action == "mission.tool_call:fs.read");
            Assert.All(audit, a => Assert.DoesNotContain(Token, JsonSerializer.Serialize(a)));

            // Production wiring: the ledger the host resolves from DI redacts too (no test-only constructor argument).
            var ledger = host.App.Services.GetRequiredService<AuditLedger>();
            var written = ledger.Write("owner", "mission.redaction_probe", "allow", reason: Token, detail: Token);
            Assert.DoesNotContain(Token, written.Reason + written.Detail);
            Assert.Contains("[REDACTED:", written.Detail);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    /// <summary>
    /// SECFIX1 slice 4 review finding 1: the review diff (git diff with 3 context lines) carries a tracked secret next to an edited
    /// line into the transcript (review_request), Mission.Diff, Summary and the DTO. Production wiring (no test-only redaction).
    /// </summary>
    [Fact]
    public async Task ReviewDiffSecretNotPersisted()
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        var repoPath = MissionIntegrationTests.InitSourceRepo(dataRoot);
        File.WriteAllText(Path.Combine(repoPath, "settings.txt"), "alpha=1\nbeta=2\nOPENAI_API_KEY=" + Token + "\nMODE=dev\ngamma=3\n");
        MissionIntegrationTests.RunGit(repoPath, "add", "settings.txt");
        MissionIntegrationTests.RunGit(repoPath, "commit", "-q", "-m", "settings di prova");
        MissionIntegrationTests.WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-redact-diff";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // The executor edits the line NEXT to the secret, then asks for the review; the reviewer approves (the Summary is stored too).
        fakeAdapter.EnqueueChatResponse(MissionIntegrationTests.ExecutorToolCall("fs.edit", """{"path":"settings.txt","old_str":"MODE=dev","new_str":"MODE=prod"}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: ok" } });

        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await StartHostWithHostGitDiffAsync(dataRoot);
        try
        {
            var created = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Metti MODE=prod",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            var dto = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);
            // The terminal state depends on the machine (approval delivers through a Docker sandbox: "completed" with Docker, "failed" without).
            // With Docker the delivery REPLACES Mission.Diff with the quarantine diff (base..branch, committed work only): this executor never
            // commits, so that diff is legitimately empty there. The review diff itself (what the reviewer model got) is always persisted, before
            // the delivery, as the review_request transcript message and the "review_requested" step: that is what must stay reviewable and masked.
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var record = store.Get(missionId)!;
            var diff = record.Diff ?? "";
            var reviewStep = Assert.Single(store.ListSteps(missionId), s => s.Kind == "review_requested");
            var reviewDiff = JsonDocument.Parse(reviewStep.DetailJson).RootElement.GetProperty("diff").GetString()!;
            Assert.Contains("+MODE=prod", reviewDiff); // the real change is still reviewable
            Assert.Contains("[REDACTED:", reviewDiff); // the context line with the secret is masked, not dropped silently
            Assert.DoesNotContain(Token, reviewDiff);
            Assert.DoesNotContain(Token, diff);
            Assert.DoesNotContain(Token, record.TranscriptJson);
            Assert.Contains("review_request", record.TranscriptJson);
            Assert.DoesNotContain(Token, record.Summary ?? "");
            Assert.DoesNotContain(Token, record.PauseReason ?? "");
            Assert.DoesNotContain(Token, dto.GetRawText());
            Assert.All(host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId), s => Assert.DoesNotContain(Token, s.DetailJson));

            // The models (executor/reviewer) never received the raw secret either.
            Assert.All(fakeAdapter.ChatRequestJsons, request => Assert.DoesNotContain(Token, request));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    /// <summary>
    /// SECFIX1 slice 4 review finding 2: redaction ran on the already truncated tool output, so a token straddling the 4000-char
    /// cut was stored partially. The token starts at char 3985 of the output: 15 chars of it sit before the cut.
    /// </summary>
    [Theory]
    [InlineData("fs.read")]
    [InlineData("fs.search")]
    public async Task TokenStraddlingTruncationCutIsMasked(string tool)
    {
        var dataRoot = MissionIntegrationTests.NewTempDataRoot();
        var repoPath = MissionIntegrationTests.InitSourceRepo(dataRoot);
        // fs.read: output = file text, token at 3980 + 1 + 4 = 3985. fs.search: output = "n.txt:1: zzmatch <x*3964>see <token>", token at 17 + 3964 + 4 = 3985 too.
        // A bare token after a neutral word, so only the token pattern (not a KEY=value rule over the whole line) can match.
        var content = tool == "fs.read"
            ? new string('x', 3980) + "\nsee " + Token + "\n"
            : "zzmatch " + new string('x', 3964) + "see " + Token + "\n";
        var fileName = tool == "fs.read" ? "big.txt" : "n.txt";
        File.WriteAllText(Path.Combine(repoPath, fileName), content);
        MissionIntegrationTests.RunGit(repoPath, "add", fileName);
        MissionIntegrationTests.RunGit(repoPath, "commit", "-q", "-m", "file grande");
        MissionIntegrationTests.WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-redact-cut";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatResponseDelay = TimeSpan.FromMilliseconds(1500);
        fakeAdapter.EnqueueChatResponse(tool == "fs.read"
            ? MissionIntegrationTests.ExecutorToolCall("fs.read", """{"path":"big.txt"}""")
            : MissionIntegrationTests.ExecutorToolCall("fs.search", """{"query":"zzmatch"}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });

        using var envGuard = MissionIntegrationTests.EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await MissionIntegrationTests.TestHost.StartAsync(dataRoot);
        try
        {
            var created = await host.Client.SendAsync(MissionIntegrationTests.OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Leggi il file grande",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (fakeAdapter.ChatCallCount < 1 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            Assert.Equal(1, fakeAdapter.ChatCallCount);
            var pause = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/pause"));
            Assert.True(pause.IsSuccessStatusCode);
            await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);

            var store = host.App.Services.GetRequiredService<MissionStore>();
            var fragment = Token[..12]; // "sk-" + 9 chars: any 12+ char piece of the token would contain this prefix
            var steps = store.ListSteps(missionId);
            var toolStep = Assert.Single(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains(tool));
            Assert.Contains("\"ok\":true", toolStep.DetailJson);
            Assert.All(steps, s => Assert.DoesNotContain(fragment, s.DetailJson));
            var record = store.Get(missionId)!;
            Assert.DoesNotContain(fragment, record.TranscriptJson);
            Assert.DoesNotContain(fragment, record.Summary ?? "");
            Assert.DoesNotContain(fragment, record.PauseReason ?? "");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    /// <summary>
    /// The real host and clone manager, except that the review diff is computed by the host's git (the production diff runs in a Docker
    /// sandbox that CI and dev machines may not have): same unified diff with 3 context lines, no secret handling of its own.
    /// </summary>
    private static async Task<DiffHost> StartHostWithHostGitDiffAsync(string dataRoot)
    {
        Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport.SeedGenerousCaps(dataRoot);
        var app = AssistantApiHost.Build(args: [], dataRootOverride: dataRoot, portOverride: 0, configureServices: services =>
        {
            services.RemoveAll<IWorktreeManager>();
            services.AddSingleton<IWorktreeManager>(sp => new HostGitDiffWorktrees(sp.GetRequiredService<IsolatedCloneManager>()));
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        return new DiffHost(app, client);
    }

    private sealed class DiffHost(Microsoft.AspNetCore.Builder.WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public Microsoft.AspNetCore.Builder.WebApplication App { get; } = app;
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class HostGitDiffWorktrees(IWorktreeManager inner) : IWorktreeManager
    {
        public Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct) => inner.CreateAsync(repositoryId, missionId, baseRef, ct);

        public Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct) => inner.StageFilesAsync(handle, relativeFilePaths, ct);

        public Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct) => inner.CleanupAsync(handle, keep, ct);

        public Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct) => inner.ReconcileOrphansAsync(expectedActiveWorktreePaths, ct);

        public Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct) =>
            // safe.directory=*: when the host runs as root (CI containers, dev sandboxes) the isolated clone is chowned to 1000:1000 for the
            // container (HostMissionFolderOwner) and git refuses a repository owned by another user ("dubious ownership"), which hung the mission.
            Task.FromResult(MissionIntegrationTests.RunGit(worktreePath, "-c", "safe.directory=*", "diff", baseSha ?? "HEAD"));

        public bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir) => inner.Reattach(repositoryId, worktreeRealRoot, sourceRepoPath, gitDir);
    }
}
