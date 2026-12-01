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

namespace Ryzhuk.Assistant.Tests.Missions;

/// <summary>
/// INCARICO MIS, verifica end-to-end su una missione reale (stesso schema d'host di
/// <see cref="MissionWorktreeIntegrationTests"/>): <c>fs.edit</c> e <c>fs.read</c> a
/// intervalli passano dal dispatch di <c>MissionRunner</c> nel clone isolato, e il
/// contesto del repository (<see cref="IMissionContextProvider"/>) compare nel messaggio
/// di sistema inviato all'esecutore e al revisore, senza essere persistito nella trascrizione.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionToolsContextIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [SkippableFact]
    public async Task Missione_usa_fs_edit_e_fs_read_a_intervalli_e_riceve_il_contesto_del_repository()
    {
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var sourceRepo = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, sourceRepo);

        const string peerToken = "test-peer-token-mission-mis";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.read", """{"path":"listino.txt","start_line":2,"end_line":2}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.edit", """{"path":"listino.txt","old_str":"sconto = 5\nfine","new_str":"sconto = 7\nfine"}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.edit", """{"path":".git/config","old_str":"[core]","new_str":"[core]\n\thooksPath = /tmp"}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["add","listino.txt"]}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["commit","-m","sconto a 7"]}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: ok" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Porta lo sconto del listino a 7",
                Branch = "ignorato-per-worktree",
                BudgetCapEur = 5m,
                RepositoryId = "test-repo",
                BaseRef = "main",
            }));

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var missionId = body.GetProperty("result").GetProperty("id").GetString()!;
            var result = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());
            Assert.Contains("+sconto = 7", result.GetProperty("diff").GetString());

            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("fs.read") && s.DetailJson.Contains("\"ok\":true") && s.DetailJson.Contains("righe 2-2 di 3"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("fs.edit") && s.DetailJson.Contains("\"ok\":true") && s.DetailJson.Contains("sostituite 1 occorrenze"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("fs.edit") && s.DetailJson.Contains("\"ok\":false") && s.DetailJson.Contains("fuori dallo scope"));

            // Il contesto e' nel messaggio di sistema della prima chiamata (esecutore) e
            // dell'ultima (revisore), con le descrizioni degli strumenti aggiornate.
            var requests = fakeAdapter.ChatRequestJsons;
            Assert.Equal(7, requests.Count);
            foreach (var json in new[] { requests[0], requests[^1] })
            {
                using var doc = JsonDocument.Parse(json);
                var system = doc.RootElement.GetProperty("messages").EnumerateArray().First(m => m.GetProperty("role").GetString() == "system").GetProperty("content").GetString()!;
                Assert.Contains(RepositoryMapContextProvider.Heading, system);
                Assert.Contains("README-MIS-MARCATORE", system);
                Assert.Contains("listino.txt", system);
            }

            // Esecutore: istruzioni sugli strumenti; revisore: messaggio di sistema proprio, senza strumenti.
            Assert.Contains("usa fs.edit", requests[0]);
            Assert.Contains("REVISORE", requests[^1]);
            Assert.DoesNotContain("Sei l'esecutore", requests[^1].Replace("\\u0027", "'"));

            Assert.Contains("fs.edit", requests[0]);
            Assert.Contains("start_line", requests[0]);

            // Mai persistito nella trascrizione: si ricalcola alla ripresa.
            var transcript = host.App.Services.GetRequiredService<MissionStore>().Get(missionId)!.TranscriptJson;
            Assert.DoesNotContain(RepositoryMapContextProvider.Heading.Replace("'", "\\u0027"), transcript);
            Assert.DoesNotContain("README-MIS-MARCATORE", transcript);
        }
        finally
        {
            await host.DisposeAsync();
        }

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
        var repoPath = Path.Combine(dataRoot, "..", "rzt-mis-src-" + Guid.NewGuid());
        repoPath = Path.GetFullPath(repoPath);
        Directory.CreateDirectory(repoPath);
        RunGit(repoPath, "init", "-q", "-b", "main");
        RunGit(repoPath, "config", "user.email", "test@ryzhuk.local");
        RunGit(repoPath, "config", "user.name", "Ryzhuk Test");
        File.WriteAllText(Path.Combine(repoPath, "README.md"), "repo di prova MIS: README-MIS-MARCATORE\n");
        File.WriteAllText(Path.Combine(repoPath, "listino.txt"), "prezzo base = 10\r\nsconto = 5\r\nfine\r\n");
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-mis-" + Guid.NewGuid().ToString("n"));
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
