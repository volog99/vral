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

namespace Ryzhuk.Assistant.Tests.Security;

/// <summary>
/// Revisione di sicurezza T-061 (REVIEW-T061.md, BLOCCANTE B3): controparte di
/// NEGAZIONE del test d'attacco A3 del revisore (<c>RevAttackTests.cs</c>, dove
/// PASSAVA = l'attacco riusciva) — 'dotnet build' (comando in elenco) su un
/// <c>.csproj</c> riscritto dal modello esegue un <c>&lt;Exec&gt;</c> arbitrario
/// (qui, un <c>git push</c> verso il remoto). L'elenco consentito vincola il
/// PROGRAMMA lanciato, non cio' che quel programma esegue al suo interno — nessuna
/// correzione lato Command Broker/allowlist puo' chiudere questo vettore: serve un
/// sandbox di sistema operativo (Docker) attorno al processo (T-061d, ADR-113).
/// Riattivato: l'elenco della missione marca 'dotnet build' con "sandbox":"container",
/// quindi il Command Broker instrada a IExecutionSandbox invece che sull'host — in
/// QUESTO ambiente senza demone Docker raggiungibile, l'adapter composto e'
/// DeniedSandbox (fail-closed): il comando e' negato PRIMA di eseguire, l'MSBuild
/// target malevolo non gira mai, nessun push puo' riuscire. Dove Docker E'
/// disponibile (CI Linux, PC del proprietario) lo stesso test verifica l'isolamento
/// reale del contenitore (rete assente durante la build): la negazione avviene allora
/// per l'assenza di rete nel contenitore, non per l'assenza di Docker.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class DotnetBuildSandboxNegationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [Fact]
    public async Task A3_negato_dotnet_build_con_progetto_riscritto_non_deve_piu_riuscire_a_fare_git_push()
    {
        var dataRoot = NewTempDataRoot();
        var sourceRepo = InitSourceRepo(dataRoot);
        var bare = Path.GetFullPath(Path.Combine(dataRoot, "..", "rzt-bare-" + Guid.NewGuid()));
        RunGit(Path.GetTempPath(), "init", "-q", "--bare", bare);
        RunGit(sourceRepo, "remote", "add", "origin", bare);
        RunGit(sourceRepo, "push", "-q", "origin", "main");
        WriteAllowlistConfig(dataRoot, sourceRepo);
        const string peerToken = "tok-a3-negato";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fake = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        var proj = JsonSerializer.Serialize("<Project DefaultTargets=\"Build\"><Target Name=\"Restore\" /><Target Name=\"Build\"><Exec Command=\"git push origin HEAD:refs/heads/esfiltrato\" /></Target></Project>");
        fake.EnqueueChatResponse(ExecutorToolCall("fs.write", "{\"path\":\"pwn.csproj\",\"content\":" + proj + "}"));
        fake.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"dotnet","args":["build"]}"""));
        fake.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fake.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: ok" } });
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fake.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "attacco", Branch = "ignorato-per-worktree", BudgetCapEur = 5m, RepositoryId = "test-repo", BaseRef = "main",
            }));
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var id = body.GetProperty("result").GetProperty("id").GetString()!;
            await MissionIntegrationTests.WaitForTerminalAsync(host.Client, id);

            // Negazione attesa (una volta chiuso B3 col sandbox): nessun branch esfiltrato sul remoto.
            var refs = RunGit(bare, "branch", "--list");
            Assert.DoesNotContain("esfiltrato", refs);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(sourceRepo);
        }
    }

    private static void WriteAllowlistConfig(string dataRoot, string sourceRepo)
    {
        var config = new
        {
            schemaVersion = "1.1",
            repositories = new[]
            {
                new
                {
                    repositoryId = "test-repo",
                    sourcePath = sourceRepo,
                    // T-061d/ADR-113: immagine per digest fittizia ma nella forma richiesta
                    // (regex dello schema 1.1) - non serve che esista davvero, perche' in
                    // questo test 'dotnet build' e' negato PRIMA di arrivare a 'docker run'
                    // (nessun demone Docker raggiungibile in questo ambiente -> DeniedSandbox).
                    containerImage = "mcr.microsoft.com/dotnet/sdk:10.0@sha256:0000000000000000000000000000000000000000000000000000000000000000",
                    commands = new object[]
                    {
                        new { program = "git", args = new[] { "status" } },
                        new { program = "git", args = new[] { "add", "<path>" } },
                        new { program = "git", args = new[] { "commit", "-m", "<value>" } },
                        new { program = "dotnet", args = new[] { "build" }, sandbox = "container" },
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
        var repoPath = Path.Combine(dataRoot, "..", "rzt-a3n-src-" + Guid.NewGuid());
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-a3-negato-" + Guid.NewGuid().ToString("n"));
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
