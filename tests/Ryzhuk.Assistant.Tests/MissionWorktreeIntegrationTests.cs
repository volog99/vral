using Ryzhuk.Assistant.Core.Broker;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Verifica end-to-end di T-061/T-061f (RFC-020 §4, ADR-114): una missione con
/// <c>repository_id</c> lavora in un CLONE isolato (mai la copia di lavoro del
/// proprietario, mai un <c>git worktree</c> del suo repository), con ogni git di
/// missione instradato al sandbox container, tramite il Command Broker configurato
/// via <c>command-allowlist.json</c>. Stesso schema di <see
/// cref="MissionIntegrationTests"/> (host reale, FakeRyzhukOsAdapterServer).
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionWorktreeIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [SkippableFact]
    public async Task Missione_con_repository_id_lavora_in_worktree_isolato_e_non_tocca_la_copia_di_lavoro_del_proprietario()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var sourceRepo = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, sourceRepo);

        var headBefore = RunGit(sourceRepo, "rev-parse", "HEAD").Trim();
        var statusBefore = RunGit(sourceRepo, "status", "--porcelain");

        const string peerToken = "test-peer-token-mission-worktree";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // comando fuori elenco per questo repository (solo 'dotnet build/test' e git di sola lettura+add+commit sono ammessi).
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"npm","args":["install"]}"""));
        // push: negato sempre, anche su repository governato dal broker.
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["push"]}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"hello.txt","content":"ciao dal worktree"}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["add","hello.txt"]}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["commit","-m","hello.txt dal worktree"]}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: ok" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Aggiungi hello.txt nel worktree",
                Branch = "ignorato-per-worktree",
                BudgetCapEur = 5m,
                RepositoryId = "test-repo",
                BaseRef = "main",
            }));

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var missionId = body.GetProperty("result").GetProperty("id").GetString()!;
            // T-019b3: la missione gira in background, si aspetta lo stato finale del turno.
            var result = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());
            Assert.Equal("rz/" + result.GetProperty("id").GetString(), result.GetProperty("branch").GetString());
            Assert.Contains("hello.txt", result.GetProperty("diff").GetString());

            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(result.GetProperty("id").GetString()!);
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("npm") && s.DetailJson.Contains("\"ok\":false"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("push") && s.DetailJson.Contains("mai consentito"));
            // Nessun passo 'git.branch': il branch e' gia' stato creato dal Worktree Manager alla creazione della missione, MAI da un 'git checkout -b' diretto.
            Assert.DoesNotContain(steps, s => s.Kind == "git.branch");

            // T-061f (ADR-114): a missione completata il clone isolato si rimuove; il
            // branch 'rz/<id>' NON resta nel repository sorgente (nessun collegamento
            // scrivibile verso di esso e' mai esistito) — il risultato da rivedere e'
            // il bundle/repository di quarantena (T-061f requisito 3), non trattato
            // in questo test.
            var worktreePath = host.App.Services.GetRequiredService<MissionStore>().Get(missionId)!.WorkingFolder;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (Directory.Exists(worktreePath) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50);
            }

            Assert.False(Directory.Exists(worktreePath), "il worktree isolato va rimosso a missione completata");
            // T-061f (ADR-114): il branch 'rz/<id>' vive SOLO nel clone isolato (ormai
            // rimosso) — mai nel repository sorgente (nessun 'git worktree' che lo
            // condivida): a differenza di T-061, qui non resta piu' nel sorgente.
            Assert.Empty(RunGit(sourceRepo, "branch", "--list", "rz/" + missionId));
        }
        finally
        {
            await host.DisposeAsync();
        }

        // Verifica obbligatoria del contratto T-061: la copia di lavoro originale resta
        // IDENTICA (git status --porcelain e HEAD uguali prima e dopo la missione).
        var headAfter = RunGit(sourceRepo, "rev-parse", "HEAD").Trim();
        var statusAfter = RunGit(sourceRepo, "status", "--porcelain");
        Assert.Equal(headBefore, headAfter);
        Assert.Equal(statusBefore, statusAfter);
        Assert.False(File.Exists(Path.Combine(sourceRepo, "hello.txt")));

        TestDirectories.DeleteRecursive(dataRoot);
        TestDirectories.DeleteRecursive(sourceRepo);
    }

    private static void WriteAllowlistConfig(string dataRoot, string sourceRepo)
    {
        // T-061f requisito 2 (ADR-114): un clone isolato (IsolatedCloneManager) non ha
        // un gitdir attendibile da registrare sull'host — ogni git di missione gira
        // ORA nel sandbox container ("sandbox": "container", schema 1.1), mai
        // sull'host. Immagine reale gia' pubblicata nello schema/esempio canonico del
        // sito (docs/contracts/examples/command-allowlist.example.json): include git
        // (verificato: 'git version 2.43.0').
        var config = new
        {
            schemaVersion = "1.1",
            repositories = new[]
            {
                new
                {
                    repositoryId = "test-repo",
                    sourcePath = sourceRepo,
                    containerImage = "mcr.microsoft.com/dotnet/sdk:10.0@sha256:35d40304542c8689331f8cab17c65926cdf48fe711e289321d71924b230a7d29",
                    commands = new object[]
                    {
                        new { program = "git", args = new[] { "status" }, sandbox = "container" },
                        new { program = "git", args = new[] { "diff" }, sandbox = "container" },
                        new { program = "git", args = new[] { "show", "--stat", "-p", "HEAD" }, sandbox = "container" },
                        new { program = "git", args = new[] { "add", "<path>" }, sandbox = "container" },
                        new { program = "git", args = new[] { "commit", "-m", "<value>" }, sandbox = "container" },
                        new { program = "dotnet", args = new[] { "build" }, sandbox = "container" },
                        new { program = "dotnet", args = new[] { "test" }, sandbox = "container" },
                    },
                },
            },
        };
        File.WriteAllText(Path.Combine(dataRoot, "command-allowlist.json"), JsonSerializer.Serialize(config));
    }

    private static RyzhukOsChatResponse ExecutorToolCall(string toolName, string argumentsJson) => new()
    {
        Message = new RyzhukOsChatMessage
        {
            Role = "assistant",
            ToolCalls =
            [
                new RyzhukOsToolCall
                {
                    Id = "call-" + Guid.NewGuid().ToString("n")[..8],
                    Function = new RyzhukOsToolCallFunction { Name = toolName, Arguments = argumentsJson },
                },
            ],
        },
        CostEur = 0.01m,
    };

    private static string InitSourceRepo(string dataRoot)
    {
        var repoPath = Path.Combine(dataRoot, "..", "rzt-wtm-src-" + Guid.NewGuid());
        repoPath = Path.GetFullPath(repoPath);
        Directory.CreateDirectory(repoPath);
        RunGit(repoPath, "init", "-q", "-b", "main");
        RunGit(repoPath, "config", "user.email", "test@ryzhuk.local");
        RunGit(repoPath, "config", "user.name", "Ryzhuk Test");
        File.WriteAllText(Path.Combine(repoPath, "README.md"), "repo sorgente di prova T-061\n");
        RunGit(repoPath, "add", ".");
        RunGit(repoPath, "commit", "-q", "-m", "commit iniziale");
        return repoPath;
    }

    private static string RunGit(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} fallito: {stderr}");
        }

        return stdout;
    }

    private static HttpRequestMessage OwnerCommand(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: RyzhukJson.Options);
        }

        return request;
    }

    private static string NewTempDataRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-wt-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class TestHost : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }

        public static async Task<TestHost> StartAsync(string dataRoot)
        {
            // TASK-044b1: a mission needs the owner's global caps (none by default = level 4 denied).
            Ryzhuk.Assistant.Tests.Autonomy.MissionLimitsTestSupport.SeedGenerousCaps(dataRoot);
            var app = AssistantApiHost.Build(args: [], dataRootOverride: dataRoot, portOverride: 0);
            await app.StartAsync();

            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
            var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();

            var client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return new TestHost { App = app, Client = client };
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class EnvVarGuard : IDisposable
    {
        private readonly string _name;
        private readonly string? _original;

        private EnvVarGuard(string name, string? original)
        {
            _name = name;
            _original = original;
        }

        public static EnvVarGuard Set(string name, string value)
        {
            var original = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
            return new EnvVarGuard(name, original);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _original);
    }
}
