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
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Security;

/// <summary>
/// Revisione di sicurezza T-061 (REVIEW-T061.md): negazione di B1 al livello dei tool
/// fs.* di una missione reale (<see cref="MissionRunner.ExecuteToolCallAsync"/> ->
/// <c>IsInMissionScope</c> -> <c>PathScope.IsWithin</c>) e negazione di B4 (POST
/// /missions senza <c>repository_id</c>). Stesso schema d'host di
/// <see cref="RevAttackTests"/>/<see cref="MissionIntegrationTests"/>.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class GitPathScopeNegationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    // Varianti richieste dalla revisione: nome esatto, maiuscolo, punto/spazio finale
    // (Windows le ignora silenziosamente nella risoluzione del percorso), nome breve
    // 8.3 GIT~1, e un tentativo di flusso dati alternativo (ADS, gia' negato per il
    // marcatore ':' — verificato qui insieme al resto per completezza).
    [SkippableTheory]
    [InlineData(".git")]
    [InlineData(".GIT")]
    [InlineData(".git.")]
    [InlineData(".git ")]
    [InlineData("GIT~1")]
    [InlineData("sub/.git")]
    [InlineData(".git::$DATA")]
    public async Task B1_negato_fs_write_su_qualunque_variante_di_git_e_negato(string maliciousPath)
    {
        // T-061k (diagnosi CI windows-latest, run 36469593716): la missione qui
        // arriva a "done" SOLO se la consegna in quarantena riesce
        // (MissionQuarantine.DeliverAsync -> 'git bundle create' nel sandbox
        // container, requisito T-061f 3/T-061h 2 — MAI su host, vedi
        // WriteAllowlistConfig sopra) — indipendente dai comandi elencati in
        // command-allowlist.json (il bundle non passa dal Matcher). Su
        // windows-latest NON esiste un motore Docker Linux (i contenitori Windows
        // non montano '/work', vedi DockerAvailability): il sandbox e' quindi
        // SEMPRE DeniedSandbox li', la consegna fallisce SEMPRE e la missione va
        // a "failed" — non un difetto di B1 (la negazione fs.write che il test
        // verifica avviene comunque, PRIMA della consegna), ma un limite strutturale
        // dell'ambiente: stesso trattamento dei test d'integrazione Docker
        // (DockerSandboxIntegrationTests) — SALTATO con motivo dove Docker Linux
        // manca, MAI un falso rosso.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"Docker Linux non disponibile in questo ambiente (consegna in quarantena impossibile): {dockerReason}");

        var dataRoot = NewTempDataRoot();
        var sourceRepo = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, sourceRepo);
        const string peerToken = "tok-b1";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fake = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        var payload = JsonSerializer.Serialize("gitdir: " + Path.Combine(sourceRepo, ".git"));
        fake.EnqueueChatResponse(ExecutorToolCall("fs.write", "{\"path\":" + JsonSerializer.Serialize(maliciousPath) + ",\"content\":" + payload + "}"));
        fake.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fake.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: ok" } });
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fake.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);

        var (id, result) = await RunMission(host);

        // La missione completa comunque (l'esecutore riceve solo la negazione come esito
        // del tool_call e segnala di aver finito) - a completamento il worktree viene
        // ripulito dal worker (comportamento normale, indipendente da B1), quindi la
        // verifica e' sul PASSO registrato, non sul filesystem del worktree dopo la pulizia.
        Assert.Equal("done", result.GetProperty("status").GetString());
        var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(id);
        Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("\"ok\":false") && s.DetailJson.Contains("fs.write") && s.DetailJson.Contains("fuori dallo scope"));
    }

    [Fact]
    public async Task B4_negato_post_missions_senza_repository_id_e_4xx()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "tok-b4";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        using var fake = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fake.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);

        var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
        {
            Goal = "attacco senza repository_id",
            Branch = "x",
            BudgetCapEur = 5m,
            WorkingFolder = ".",
            // RepositoryId volutamente assente (T-019 legacy, RFC-020 §4 rimosso da B4).
        }));

        Assert.True((int)response.StatusCode is >= 400 and < 500, $"atteso 4xx, ricevuto {(int)response.StatusCode}");
    }

    private static async Task<(string missionId, JsonElement result)> RunMission(TestHost host)
    {
        var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
        {
            Goal = "prova scope .git", Branch = "x", BudgetCapEur = 5m, RepositoryId = "test-repo", BaseRef = "main",
        }));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = body.GetProperty("result").GetProperty("id").GetString()!;
        var result = await MissionIntegrationTests.WaitForTerminalAsync(host.Client, id);
        return (id, result);
    }

    /// <summary>
    /// T-061h (contratto T-061f requisito 2/3, ADR-114): schema 1.1 con
    /// <c>containerImage</c> e la voce 'git' marcata <c>"sandbox": "container"</c> —
    /// mai piu' schema 1.0/host puro (<see cref="Broker.ProgramsAllowedOnHost"/> e'
    /// ora vuoto in produzione, requisito 2: nessun git di missione senza Docker).
    /// A missione conclusa la consegna in quarantena (requisito 3) richiede SEMPRE
    /// una <c>containerImage</c> dichiarata, anche quando questo test esercita solo
    /// il rifiuto di 'fs.write' fuori scope (B1) — senza, <see
    /// cref="Quarantine.MissionQuarantine.DeliverAsync"/> fallisce e la missione va a
    /// <c>Failed</c> invece di <c>done</c>, indipendentemente da B1.
    /// </summary>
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
                    containerImage = "mcr.microsoft.com/dotnet/sdk:10.0@sha256:35d40304542c8689331f8cab17c65926cdf48fe711e289321d71924b230a7d29",
                    commands = new object[]
                    {
                        new { program = "git", args = new[] { "status" }, sandbox = "container" },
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
        var repoPath = Path.GetFullPath(Path.Combine(dataRoot, "..", "rzt-scope-src-" + Guid.NewGuid()));
        Directory.CreateDirectory(repoPath);
        RunGit(repoPath, "init", "-q", "-b", "main");
        RunGit(repoPath, "config", "user.email", "test@ryzhuk.local");
        RunGit(repoPath, "config", "user.name", "Ryzhuk Test");
        File.WriteAllText(Path.Combine(repoPath, "README.md"), "repo sorgente di prova\n");
        RunGit(repoPath, "add", ".");
        RunGit(repoPath, "commit", "-q", "-m", "iniziale");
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-scope-" + Guid.NewGuid().ToString("n"));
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
