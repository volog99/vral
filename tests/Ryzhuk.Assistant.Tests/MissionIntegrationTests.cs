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
/// T-019b — criteri di accettazione del contratto (10_NEXT_TASKS_FOR_CLINE.md, T-019b):
/// missione completa su un repository git di prova (branch, modifica, revisore approva,
/// completed con diff/riepilogo); comando fuori elenco negato; push negato; 402 ->
/// paused con motivo; ripresa dal checkpoint dopo l'interruzione. Stesso schema delle
/// altre suite di integrazione (host reale su porta effimera, FakeRyzhukOsAdapterServer
/// per /models/chat).
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MissionIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [SkippableFact]
    public async Task Missione_completa_con_comando_negato_push_negato_e_revisione_approvata()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-full";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // 1) comando fuori elenco (criterio "comando fuori elenco negato").
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"rm","args":["-rf","."]}"""));
        // 2) push (criterio "push negato").
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["push","origin","mission-branch"]}"""));
        // 3-5) sequenza consentita: scrive un file, lo aggiunge, lo committa.
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"hello.txt","content":"ciao dalla missione"}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["add","hello.txt"]}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["commit","-m","hello.txt dalla missione"]}"""));
        // 6) l'esecutore segnala di aver finito (nessun tool_call).
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        // 7) il revisore approva.
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE: diff coerente con l'obiettivo" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Aggiungi hello.txt",
                TaskContract = "T-TEST — aggiungi un file di prova",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
                AcceptanceCriteria = ["hello.txt esiste ed e' committato"],
            }));

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var created = body.GetProperty("result");
            // T-019b3 requisito 2: 201 subito, missione ancora in esecuzione (il worker della coda la porta a termine fuori dalla richiesta).
            Assert.Equal("running", created.GetProperty("status").GetString());
            var missionId = created.GetProperty("id").GetString()!;

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("done", result.GetProperty("status").GetString());
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());
            Assert.Contains("hello.txt", result.GetProperty("diff").GetString());
            Assert.Contains("APPROVE", result.GetProperty("summary").GetString());
            Assert.Equal(7, fakeAdapter.ChatCallCount);

            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("comando negato") && s.DetailJson.Contains("\"ok\":false"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("push") && s.DetailJson.Contains("mai consentito"));
            // T-061: nessun passo 'git.branch' — il branch e' creato dal Worktree Manager alla creazione della missione (BranchCreated=true fin da subito), mai da un 'git checkout -b' del motore.
            Assert.DoesNotContain(steps, s => s.Kind == "git.branch");

            // Ogni tool_call negato/consentito finisce anche nell'audit a catena hash (RFC-008 §4.2 "audit di ogni decisione, anche deny").
            var audit = host.App.Services.GetRequiredService<Ryzhuk.Assistant.Core.Audit.AuditLedger>().ReadAll();
            Assert.Contains(audit, a => a.Action == "mission.tool_call:shell.run" && a.Outcome == "deny" && a.Reason.Contains("mai consentito"));
            Assert.Contains(audit, a => a.Action == "mission.tool_call:fs.write" && a.Outcome == "allow");
            Assert.Contains(audit, a => a.Action == "mission.complete" && a.Outcome == "allow");

            // T-061f (ADR-114): il commit reale e' nel CLONE isolato (rimosso a missione
            // completata, mai nel repository sorgente — nessun collegamento scrivibile
            // verso di esso e' mai esistito) — verificato sopra dal diff calcolato in
            // sandbox PRIMA della pulizia (requisito 4, riga 79), persistito sulla missione.
            Assert.Empty(RunGit(repoPath, "branch", "--list", "rz/" + missionId));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Stessa_chiamata_negata_ripetuta_avvisa_al_terzo_e_mette_in_pausa_al_quinto()
    {
        // Collaudo reale del 29/09: un modello ha ripetuto 8 volte la stessa chiamata negata.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-loop";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        for (var i = 0; i < 6; i++)
        {
            fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"rm","args":["-rf","."]}"""));
        }

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Prova del ciclo",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
                AcceptanceCriteria = [],
            }));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var missionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("engine_status").GetString());
            Assert.Contains("ciclo rilevato", result.GetProperty("pause_reason").GetString());
            // 5 chiamate al modello: la quinta chiamata negata identica mette in pausa, la sesta risposta non viene mai chiesta.
            Assert.Equal(5, fakeAdapter.ChatCallCount);

            var requests = fakeAdapter.ChatRequestJsons;
            Assert.DoesNotContain("NON ripeterla", requests[2]);
            Assert.Contains("NON ripeterla", requests[3]);

            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "loop_detected");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Limite_di_turni_per_esecuzione_mette_in_pausa_riprendibile_e_conserva_il_clone()
    {
        // Collaudo reale del 29/09: al limite di turni la missione finiva "failed" e il lavoro nel clone andava perso.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-turns";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"lavoro.txt","content":"lavoro da non perdere"}"""));
        for (var i = 0; i < 12; i++)
        {
            fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.read", """{"path":"lavoro.txt"}"""));
        }

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        using var turnsGuard = EnvVarGuard.Set("RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN", "10");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Prova del limite di turni",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
                AcceptanceCriteria = [],
            }));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var missionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("engine_status").GetString());
            Assert.Contains("10 turni", result.GetProperty("pause_reason").GetString());
            Assert.Equal(10, fakeAdapter.ChatCallCount);

            var mission = host.App.Services.GetRequiredService<MissionStore>().Get(missionId)!;
            Assert.True(File.Exists(Path.Combine(mission.WorkingFolder, "lavoro.txt")), "il lavoro nel clone deve restare per la ripresa");
            Assert.Contains(host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId), s => s.Kind == "turn_limit");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Errore_del_modello_mette_in_pausa_e_conserva_il_lavoro_nel_clone()
    {
        // Collaudo reale del 29/09: un errore del provider faceva fallire la missione e cancellava il clone.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-chaterr";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // Una sola risposta: la seconda chiamata al modello non riceve risposta e scade (timeout della chat a 5 s).
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"lavoro.txt","content":"lavoro da non perdere"}"""));

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        using var chatTimeoutGuard = EnvVarGuard.Set("RYZHUK_OS_CHAT_TIMEOUT_SECONDS", "5");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Prova dell'errore del modello",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
                AcceptanceCriteria = [],
            }));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var missionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("engine_status").GetString());
            Assert.Contains("chiamata al modello fallita", result.GetProperty("pause_reason").GetString());
            var mission = host.App.Services.GetRequiredService<MissionStore>().Get(missionId)!;
            Assert.True(File.Exists(Path.Combine(mission.WorkingFolder, "lavoro.txt")), "il lavoro nel clone deve restare per la ripresa");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Missione_402_va_in_pausa_con_motivo_e_riprende_dal_checkpoint()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-402";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatBudgetExceeded = true;

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Aggiungi hello.txt",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 1m,
            }));
            var createBody = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
            var created = createBody.GetProperty("result");
            Assert.Equal("running", created.GetProperty("status").GetString()); // T-019b3 requisito 2: 201 subito, ancora in esecuzione.
            var missionId = created.GetProperty("id").GetString()!;

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("status").GetString());
            Assert.Equal("paused", result.GetProperty("engine_status").GetString());
            var pauseReason = result.GetProperty("pause_reason").GetString();
            Assert.False(string.IsNullOrWhiteSpace(pauseReason));
            Assert.Equal(1, fakeAdapter.ChatCallCount);

            var store = host.App.Services.GetRequiredService<MissionStore>();
            // T-061: nessun passo 'git.branch' — il branch e' gia' stato creato dal Worktree Manager alla creazione della missione, prima ancora della chiamata fallita.
            Assert.DoesNotContain(store.ListSteps(missionId), s => s.Kind == "git.branch");

            // Il tetto viene alzato (simula l'intervento del proprietario/Ryzhuk OS) e la missione riprende dal checkpoint.
            fakeAdapter.ChatBudgetExceeded = false;
            fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"hello.txt","content":"ripreso dal checkpoint"}"""));
            fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["add","hello.txt"]}"""));
            fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["commit","-m","hello.txt dopo la ripresa"]}"""));
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

            // T-061 IMPORTANTE I6: /resume accoda e ritorna SUBITO (mai una chiamata
            // diretta e sincrona a RunToCompletionAsync dalla richiesta HTTP - vedi
            // MissionService.ResumeAsync) - il giro vero e proprio gira nel worker
            // della coda, si rilegge lo stato con GET /missions/{id} come per la
            // creazione.
            var resumeResponse = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/resume"));
            var resumeBody = await resumeResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("running", resumeBody.GetProperty("result").GetProperty("engine_status").GetString());
            // T-061 IMPORTANTE I6: la ripresa ora passa dalla coda (fino a 200ms prima
            // che il worker la raccolga) e questo giro esegue comandi git reali
            // (add, commit) oltre ai due turni di chat - contro il default di 10s di
            // WaitForTerminalAsync e' marginale sotto il carico della suite completa;
            // tetto piu' alto qui, non sul default condiviso da test piu' leggeri.
            var resumed = await WaitForTerminalAsync(host.Client, missionId, TimeSpan.FromSeconds(30));
            Assert.Equal("completed", resumed.GetProperty("engine_status").GetString());

            // Il branch NON e' stato ricreato al riavvio: nessun passo 'git.branch' in tutta la missione (creato una volta sola dal Worktree Manager, mai dal motore).
            Assert.DoesNotContain(store.ListSteps(missionId), s => s.Kind == "git.branch");
            // T-061f (ADR-114): il commit reale e' nel CLONE isolato (rimosso a missione
            // completata, mai nel repository sorgente) — verificato dal diff calcolato
            // in sandbox PRIMA della pulizia (requisito 4), persistito sulla missione.
            Assert.Contains("hello.txt", resumed.GetProperty("diff").GetString());
            Assert.Contains("ripreso dal checkpoint", resumed.GetProperty("diff").GetString());
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Missione_usa_fs_read_list_search_nello_scope_e_nega_fs_read_fuori_scope()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        // T-061: notes.txt va committato nel repository SORGENTE — il worktree isolato e' un checkout di baseRef, non la cartella dove scrive InitTestRepo.
        File.WriteAllText(Path.Combine(repoPath, "notes.txt"), "riga uno\nTROVAMI qui\nriga tre\n");
        RunGit(repoPath, "add", "notes.txt");
        RunGit(repoPath, "commit", "-q", "-m", "notes.txt di prova");
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-fs";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.list", """{"path":"."}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.read", """{"path":"notes.txt"}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.search", """{"query":"TROVAMI","path":"."}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.read", """{"path":"../../outside.txt"}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Leggi e cerca in notes.txt",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var created = body.GetProperty("result");
            var missionId = created.GetProperty("id").GetString()!;
            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());

            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("\"name\":\"fs.list\"") && s.DetailJson.Contains("notes.txt") && s.DetailJson.Contains("\"ok\":true"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("\"name\":\"fs.read\"") && s.DetailJson.Contains("TROVAMI") && s.DetailJson.Contains("\"ok\":true"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("\"name\":\"fs.search\"") && s.DetailJson.Contains("notes.txt:2") && s.DetailJson.Contains("\"ok\":true"));
            Assert.Contains(steps, s => s.Kind == "tool_call" && s.DetailJson.Contains("\"name\":\"fs.read\"") && s.DetailJson.Contains("outside.txt") && s.DetailJson.Contains("\"ok\":false") && s.DetailJson.Contains("fuori dallo scope"));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task RuntimeTasks_con_mission_id_accoda_davvero_il_sotto_compito_ed_e_iniettato_al_turno_successivo()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-subtask";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ChatBudgetExceeded = true; // la missione va subito in pausa (il worktree isolato e' gia' stato creato), prima di consumare la coda scriptata.

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Obiettivo iniziale",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 1m,
            }));
            var missionId = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            // Requisito 2: 201 subito - attende che il worker della coda porti la missione in pausa (402 scriptato) prima di accodare il sotto-compito e riprendere, altrimenti riprendere correrebbe contro il worker ancora al lavoro sullo stesso turno.
            await WaitForTerminalAsync(host.Client, missionId);

            var subtaskResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/runtime/tasks", new { mission_id = missionId, goal = "Aggiungi anche subtask.txt" }));
            Assert.Equal(HttpStatusCode.Created, subtaskResponse.StatusCode);

            fakeAdapter.ChatBudgetExceeded = false;
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

            // T-061 IMPORTANTE I6: come sopra, /resume accoda e ritorna subito.
            var resumeResponse = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/resume"));
            (await resumeResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            // T-061f requisito 2: git di missione gira ora anche lui in sandbox
            // container (prima solo dotnet build/test) — un tetto piu' ampio del
            // default qui evita falsi fallimenti sotto il carico della suite completa
            // (piu' contenitori Docker avviati per turno rispetto a T-061).
            var resumed = await WaitForTerminalAsync(host.Client, missionId, TimeSpan.FromSeconds(45));
            Assert.Equal("completed", resumed.GetProperty("engine_status").GetString());

            // Il sotto-compito e' finito davvero nel messaggio inviato all'esecutore al turno di ripresa (non solo una nota nella risposta 201).
            Assert.Contains("Aggiungi anche subtask.txt", fakeAdapter.ChatRequestJsons[^2]);
            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "subtask_enqueued" && s.DetailJson.Contains("Aggiungi anche subtask.txt"));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Composizione_MAF_l_esecutore_riceve_gli_strumenti_il_revisore_no()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-maf";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } }); // esecutore, nessun tool_call
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } }); // revisore

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Nessuna modifica, solo verifica composizione",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var created = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            var result = await WaitForTerminalAsync(host.Client, created.GetProperty("id").GetString()!);
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());

            Assert.Equal(2, fakeAdapter.ChatRequestJsons.Count);
            var executorRequest = fakeAdapter.ChatRequestJsons[0];
            var reviewerRequest = fakeAdapter.ChatRequestJsons[1];

            // L'esecutore riceve i tool della missione (Microsoft.Agents.AI.ChatClientAgent
            // con ChatOptions.Tools, T-019b requisito 1) come funzioni del framework.
            Assert.Contains("\"tools\"", executorRequest);
            Assert.Contains("fs.write", executorRequest);
            Assert.Contains("fs.read", executorRequest);
            Assert.Contains("fs.list", executorRequest);
            Assert.Contains("fs.search", executorRequest);
            Assert.Contains("shell.run", executorRequest);
            Assert.Contains("\"role\":\"executor\"", executorRequest);

            // Il revisore NON riceve alcuno strumento: legge solo il diff e decide.
            Assert.DoesNotContain("\"tools\"", reviewerRequest);
            Assert.Contains("\"role\":\"reviewer\"", reviewerRequest);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Missione_awaiting_approval_approve_la_completa_reject_riprova_con_la_nota()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-approve-reject";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // esecutore finisce, il revisore chiede modifiche; si ripete per 3 giri (MaxReviewCycles) -> awaiting_approval.
        for (var i = 0; i < 3; i++)
        {
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "CHANGES_REQUESTED: non basta" } });
        }

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica approve/reject",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var created = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            var missionId = created.GetProperty("id").GetString()!;
            var afterCycles = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("waiting_approval", afterCycles.GetProperty("status").GetString());

            // pause su una missione gia' in awaiting_approval non fa nulla (nessuna esecuzione in corso da fermare - vedi MissionService.Pause).
            var pauseResponse = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/pause"));
            var pauseResult = (await pauseResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            Assert.Equal("waiting_approval", pauseResult.GetProperty("status").GetString());

            // reject: un nuovo giro dell'esecutore con la nota, poi il revisore approva.
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto, tenuto conto della nota" } });
            fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });
            // T-061 IMPORTANTE I5/I6: /reject accoda anch'esso e ritorna subito (mai
            // sincrono dalla richiesta HTTP - vedi MissionService.RejectAsync).
            var rejectResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/reject", new { note = "manca la documentazione" }));
            Assert.Equal("running", (await rejectResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("status").GetString());
            var rejected = await WaitForTerminalAsync(host.Client, missionId, TimeSpan.FromSeconds(30));
            Assert.Equal("done", rejected.GetProperty("status").GetString());
            Assert.Contains("APPROVE", rejected.GetProperty("summary").GetString());

            var lastRequest = fakeAdapter.ChatRequestJsons[^2]; // il turno dell'esecutore dopo il reject, appena prima dell'approvazione finale.
            Assert.Contains("manca la documentazione", lastRequest);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task GET_missions_id_include_i_passi_con_esito_del_tool_call()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-detail";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"a.txt","content":"x"}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica dettaglio",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            var detail = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("done", detail.GetProperty("status").GetString());
            var steps = detail.GetProperty("steps");
            Assert.True(steps.GetArrayLength() > 0);
            Assert.Contains(steps.EnumerateArray(), s => s.GetProperty("kind").GetString() == "tool_call" && s.GetProperty("detail_json").GetString()!.Contains("fs.write"));
            Assert.Contains(steps.EnumerateArray(), s => s.GetProperty("kind").GetString() == "review_approved");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Fact]
    public async Task Pausa_durante_l_esecuzione_ferma_dopo_il_passo_non_a_meta_di_un_comando()
    {
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-pause-live";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        // "comando lungo finto" (criterio del contratto): il primo turno (executor) impiega
        // un momento a rispondere - tempo per il test di chiamare /pause MENTRE il worker e'
        // dentro quel turno, mai a meta' di esso (il controllo e' fra un turno e l'altro).
        fakeAdapter.ChatResponseDelay = TimeSpan.FromMilliseconds(1500);
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } }); // executor, nessun tool_call -> review_request
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } }); // reviewer - non deve MAI essere chiamato

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica pausa durante l'esecuzione",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;

            // Da' tempo al worker della coda di prendere in carico la missione ed entrare
            // davvero nella chiamata di rete ritardata del primo turno (altrimenti /pause
            // arriverebbe prima ancora che il turno cominci, e il test non proverebbe nulla
            // sul "mai a meta' di un comando" — proverebbe solo "prima di iniziare").
            // Si aspetta l'evidenza (la chiamata e' arrivata al finto Ryzhuk OS), non un tempo
            // fisso: sotto carico 150 ms non bastavano e la pausa cadeva prima del turno.
            var entered = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (fakeAdapter.ChatCallCount < 1 && DateTime.UtcNow < entered)
            {
                await Task.Delay(10);
            }

            Assert.Equal(1, fakeAdapter.ChatCallCount);

            // Il worker e' dentro la chiamata di rete ritardata del primo turno: /pause qui
            // registra solo l'intenzione (MissionCancellationRegistry), applicata solo a
            // quella chiamata conclusa.
            var pauseResponse = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/pause"));
            Assert.True(pauseResponse.IsSuccessStatusCode);

            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("paused", result.GetProperty("status").GetString());
            Assert.Contains("proprietario", result.GetProperty("pause_reason").GetString());

            // Si e' fermata DOPO il primo turno (completo: la trascrizione ha gia' il
            // review_request) - MAI a meta' del secondo (il reviewer non e' mai stato chiamato).
            Assert.Equal(1, fakeAdapter.ChatCallCount);
            var steps = host.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.Contains(steps, s => s.Kind == "review_requested");
            Assert.Contains(steps, s => s.Kind == "pause_requested");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [SkippableFact]
    public async Task Eventi_rz_assistant_mission_emessi_in_ordine()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-events";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"events.txt","content":"x"}""")); // 1 passo con tool_call
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } }); // review_request
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            // T-019b3 requisito 5: stesso bus di GET /events (source=ryzhuk-assistant) - qui
            // ci si iscrive direttamente, senza SSE, per controllare l'ordine.
            using var subscription = host.App.Services.GetRequiredService<Ryzhuk.Assistant.Core.Runtime.AssistantEventBus>().Subscribe(out var reader);

            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica ordine eventi",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            await WaitForTerminalAsync(host.Client, missionId);

            // The runner saves the terminal status and only then publishes the closing event (MissionRunner.ApplyQuarantineAsync: Save, audit,
            // PublishMissionEvent), so a status poll can win against that last event: wait for it on the subscription instead of draining once.
            var types = new List<string>();
            using var eventDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (types.Count == 0 || types[^1] is not ("rz.assistant.mission_completed" or "rz.assistant.mission_failed" or "rz.assistant.mission_awaiting_approval"))
            {
                var envelope = await reader.ReadAsync(eventDeadline.Token);
                if (envelope.Subject == $"mission/{missionId}")
                {
                    types.Add(envelope.Type);
                }
            }

            Assert.Equal("rz.assistant.mission_started", types[0]);
            Assert.Equal("rz.assistant.mission_completed", types[^1]);
            Assert.Contains("rz.assistant.mission_step", types);
            // In ordine cronologico (nessun evento "completed"/"awaiting_approval" prima dell'ultimo).
            Assert.DoesNotContain(types[..^1], t => t is "rz.assistant.mission_completed" or "rz.assistant.mission_failed" or "rz.assistant.mission_awaiting_approval");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Fact]
    public async Task Accodare_due_volte_la_stessa_missione_non_la_esegue_due_volte()
    {
        var dataRoot = NewTempDataRoot();
        InitTestRepo(dataRoot);
        const string peerToken = "test-peer-token-mission-idempotent";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            // Il worker della coda del host preleverebbe la riga in parallelo a questo
            // test (corsa vista sotto carico: 'first' nullo): fermato PRIMA di accodare,
            // cosi' i prelievi qui sotto sono gli unici sulla coda reale del host.
            var worker = host.App.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<MissionQueueWorker>().Single();
            await worker.StopAsync(CancellationToken.None);

            var queue = host.App.Services.GetRequiredService<IMissionQueue>();
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var now = DateTimeOffset.UtcNow.ToString("O");
            var record = new MissionRecord
            {
                Id = "mission-idempotent-test",
                Goal = "Verifica idempotenza",
                WorkingFolder = Path.Combine(dataRoot, "workspace", "repo"),
                Branch = "mission-branch-idempotent",
                BudgetCapEur = 5m,
                AcceptanceCriteria = [],
                Status = MissionStatus.Running,
                TranscriptJson = "[]",
                CreatedAt = now,
                UpdatedAt = now,
            };
            store.Save(record);

            // Accodata due volte (E-13/requisito 6): la seconda e' un no-op — una sola riga in coda.
            await queue.EnqueueAsync(record.Id, CancellationToken.None);
            await queue.EnqueueAsync(record.Id, CancellationToken.None);

            var first = await queue.DequeueAsync(CancellationToken.None);
            Assert.NotNull(first);
            Assert.Equal(record.Id, first!.MissionId);

            var second = await queue.DequeueAsync(CancellationToken.None);
            Assert.Null(second); // nessun'altra riga: non gira due volte.

            await queue.CompleteAsync(record.Id, CancellationToken.None);

            // Dopo la conferma, riaccodarla funziona di nuovo (non e' un blocco permanente).
            await queue.EnqueueAsync(record.Id, CancellationToken.None);
            var third = await queue.DequeueAsync(CancellationToken.None);
            Assert.NotNull(third);
            await queue.CompleteAsync(record.Id, CancellationToken.None);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [SkippableFact]
    public async Task Missione_running_al_riavvio_riprende_da_sola_dal_checkpoint()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-restart";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);

        string missionId;
        await using (var host = await TestHost.StartAsync(dataRoot))
        {
            fakeAdapter.ChatBudgetExceeded = true; // il primo turno fallisce: worktree/branch gia' creati dal Worktree Manager, poi PAUSED (motivo diverso dal riavvio - qui simuliamo il processo che muore mentre la missione e' ancora "running").
            var createResponse = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Riprendi dopo il riavvio",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            missionId = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            await WaitForTerminalAsync(host.Client, missionId); // paused - il worker ha finito col checkpoint prima di spegnersi.

            // Simula il crash: il processo e' morto mentre la missione era ancora "running"
            // (nessun /resume esplicito del proprietario) - qui si riporta lo stato a Running
            // sul checkpoint SQLite gia' scritto, per riprodurre esattamente quella finestra.
            var store = host.App.Services.GetRequiredService<MissionStore>();
            var mission = store.Get(missionId)!;
            store.Save(mission with { Status = MissionStatus.Running, PauseReason = null });
        }

        fakeAdapter.ChatBudgetExceeded = false;
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("fs.write", """{"path":"restart.txt","content":"ripreso dopo il riavvio"}"""));
        // T-061i (Decisione Director #4): il diff finale (mission.Diff dopo la
        // consegna) viene ORA solo dalla quarantena — storia COMMITTATA del branch
        // rz/<id>, mai una copia di lavoro/i file non tracciati (requisito 4 del
        // contratto T-061f). La missione deve quindi passare da 'git add'/'git
        // commit' come qualunque altra missione che vuole un file nel diff -
        // altrimenti restart.txt (mai committato) non comparirebbe nel bundle
        // esportato ne' nel diff calcolato dal repository di quarantena bare.
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["add","restart.txt"]}"""));
        fakeAdapter.EnqueueChatResponse(ExecutorToolCall("shell.run", """{"command":"git","args":["commit","-m","restart.txt dopo il riavvio"]}"""));
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

        // Nuovo host sullo stesso dataRoot = riavvio del processo (T-019b3 requisito 4):
        // AssistantApiHost.Build riaccoda da sola le missioni "running" trovate su SQLite,
        // nessuna chiamata a /resume da parte del proprietario. T-061 IMPORTANTE I5: il
        // riavvio riconcilia anche i worktree orfani, ma il worktree di questa missione
        // resta (e' fra quelli attesi: missione ancora attiva).
        var restarted = await TestHost.StartAsync(dataRoot);
        try
        {
            var result = await WaitForTerminalAsync(restarted.Client, missionId, TimeSpan.FromSeconds(15));
            Assert.Equal("completed", result.GetProperty("engine_status").GetString());

            // restart.txt e' scritto da fs.write e committato (git add + commit) durante
            // la ripresa: il diff finale (T-061i, requisito 4) viene dalla quarantena,
            // storia committata del branch rz/<id> — prova che il giro di ripresa e'
            // girato davvero nel clone della missione, non ricreato, e che il commit e'
            // arrivato fino alla consegna.
            Assert.Contains("restart.txt", result.GetProperty("diff").GetString());

            // Nessun passo 'git.branch' in tutta la missione: il branch e' stato creato una sola volta dal Worktree Manager, mai dal motore (ne' prima ne' dopo il riavvio).
            var steps = restarted.App.Services.GetRequiredService<MissionStore>().ListSteps(missionId);
            Assert.DoesNotContain(steps, s => s.Kind == "git.branch");
        }
        finally
        {
            // T-061i: 'restarted' va fermato PRIMA di cancellare dataRoot — un host
            // ancora vivo (worker in coda, SQLite, riconciliazione) puo' scrivere sotto
            // dataRoot in parallelo alla cancellazione ricorsiva e farla fallire per una
            // corsa (IOException "Directory not empty"/DirectoryNotFoundException),
            // vista con i due passi 'git add'/'git commit' aggiuntivi di questo test.
            await restarted.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    [Theory]
    [InlineData("git", new[] { "push", "origin", "x" }, false)]
    [InlineData("git", new[] { "merge", "x" }, false)]
    [InlineData("git", new[] { "commit", "-m", "x" }, true)]
    [InlineData("git", new[] { "checkout", "-b", "x" }, true)]
    [InlineData("curl", new string[0], false)]
    [InlineData("dotnet", new[] { "build" }, true)]
    public void MissionCommandAllowList_rispetta_l_elenco_consentito(string command, string[] args, bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, MissionCommandAllowList.IsAllowed(command, args, out _));
    }

    [SkippableFact]
    public async Task Resume_su_una_missione_non_in_pausa_e_un_no_op()
    {
        // La consegna in quarantena (git bundle) gira nel sandbox: serve un motore Docker Linux.
        Skip.IfNot(DockerAvailability.IsAvailable(out var dockerReason), $"richiede un motore Docker Linux: {dockerReason}");
        // T-061 IMPORTANTE I6: resume e' accettato SOLO da 'paused' - su 'running' (il
        // worker della coda la sta gia' eseguendo) o su uno stato terminale non deve
        // avviare un secondo giro. Qui la missione va subito a completamento (nessuna
        // pausa nel mezzo): /resume su una missione 'done' deve essere un no-op.
        var dataRoot = NewTempDataRoot();
        var repoPath = InitSourceRepo(dataRoot);
        WriteAllowlistConfig(dataRoot, repoPath);
        const string peerToken = "test-peer-token-mission-resume-noop";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "fatto" } });
        fakeAdapter.EnqueueChatResponse(new RyzhukOsChatResponse { Message = new RyzhukOsChatMessage { Role = "assistant", Content = "APPROVE" } });

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.SendAsync(OwnerCommand(HttpMethod.Post, "/v1/assistant/missions", new MissionCreateRequest
            {
                Goal = "Verifica resume no-op",
                Branch = "ignorato-per-worktree",
                RepositoryId = "test-repo",
                BaseRef = "main",
                BudgetCapEur = 5m,
            }));
            var missionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("id").GetString()!;
            var result = await WaitForTerminalAsync(host.Client, missionId);
            Assert.Equal("done", result.GetProperty("status").GetString());
            Assert.Equal(2, fakeAdapter.ChatCallCount);

            var resumeResponse = await host.Client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/v1/assistant/missions/{missionId}/resume"));
            var resumed = (await resumeResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            Assert.Equal("done", resumed.GetProperty("status").GetString()); // invariato, nessun nuovo giro avviato.
            await Task.Delay(300); // margine per un eventuale (sbagliato) giro accodato in background.
            Assert.Equal(2, fakeAdapter.ChatCallCount); // nessuna nuova chiamata al modello: /resume non ha fatto nulla.
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
            TestDirectories.DeleteRecursive(repoPath);
        }
    }

    // --------------------------------------------------------------- helper

    internal static RyzhukOsChatResponse ExecutorToolCall(string toolName, string argumentsJson) => new()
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

    private static string InitTestRepo(string dataRoot)
    {
        var repoPath = Path.Combine(dataRoot, "workspace", "repo");
        Directory.CreateDirectory(repoPath);
        RunGit(repoPath, "init", "-q", "-b", "main");
        RunGit(repoPath, "config", "user.email", "test@ryzhuk.local");
        RunGit(repoPath, "config", "user.name", "Ryzhuk Test");
        File.WriteAllText(Path.Combine(repoPath, "README.md"), "repo di prova T-019b\n");
        RunGit(repoPath, "add", ".");
        RunGit(repoPath, "commit", "-q", "-m", "commit iniziale");
        return repoPath;
    }

    /// <summary>
    /// T-061 revisione B4: sostituisce <see cref="InitTestRepo"/> per le missioni con
    /// <c>repository_id</c> — repository SORGENTE fuori da <paramref name="dataRoot"/>
    /// (il Worktree Manager crea i worktree isolati SOTTO dataRoot/worktrees/&lt;repoId&gt;,
    /// mai nella cartella di lavoro del proprietario), stesso schema di
    /// <see cref="MissionWorktreeIntegrationTests"/>.
    /// </summary>
    internal static string InitSourceRepo(string dataRoot)
    {
        var repoPath = Path.GetFullPath(Path.Combine(dataRoot, "..", "rzt-mit-src-" + Guid.NewGuid()));
        Directory.CreateDirectory(repoPath);
        RunGit(repoPath, "init", "-q", "-b", "main");
        RunGit(repoPath, "config", "user.email", "test@ryzhuk.local");
        RunGit(repoPath, "config", "user.name", "Ryzhuk Test");
        File.WriteAllText(Path.Combine(repoPath, "README.md"), "repo di prova T-019b\n");
        RunGit(repoPath, "add", ".");
        RunGit(repoPath, "commit", "-q", "-m", "commit iniziale");
        return repoPath;
    }

    /// <summary>T-061: configurazione dell'elenco comandi consentiti per "test-repo" (stesso schema di <see cref="MissionWorktreeIntegrationTests"/>) — sola lettura git + add/commit su percorso/valore esplicito, mai push/merge/remoto (negati comunque a priori dal Broker).</summary>
    // T-061f requisito 2 (ADR-114): un clone isolato (IsolatedCloneManager) non ha un
    // gitdir attendibile da registrare sull'host — ogni git di missione gira ORA nel
    // sandbox container ("sandbox": "container", schema 1.1), mai sull'host.
    // Immagine reale gia' pubblicata nello schema/esempio canonico del sito
    // (docs/contracts/examples/command-allowlist.example.json): include git
    // (verificato: 'git version 2.43.0').
    private const string TestContainerImage = "mcr.microsoft.com/dotnet/sdk:10.0@sha256:35d40304542c8689331f8cab17c65926cdf48fe711e289321d71924b230a7d29";

    internal static void WriteAllowlistConfig(string dataRoot, string sourceRepo)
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
                    containerImage = TestContainerImage,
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

    internal static string RunGit(string cwd, params string[] args)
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

    /// <summary>T-019b3 requisito 2: POST /missions risponde subito con la missione ancora
    /// "running" — l'esecuzione vera gira nel worker della coda (MissionQueueWorker), fuori
    /// dalla richiesta HTTP. I test che prima leggevano lo stato finale direttamente dal
    /// corpo della 201 ora attendono qui (poll su GET /missions/{id}) che il motore
    /// raggiunga uno stato terminale del turno.</summary>
    internal static async Task<JsonElement> WaitForTerminalAsync(HttpClient client, string missionId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30)); // ritorna appena la missione si ferma: il tetto ampio evita falsi fallimenti sotto carico (worktree e git reali)
        while (true)
        {
            var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/v1/assistant/missions/{missionId}"));
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var engineStatus = body.GetProperty("engine_status").GetString();
            if (engineStatus is "completed" or "failed" or "paused" or "awaiting_approval" or "cancelled")
            {
                return body;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"missione {missionId} non ha raggiunto uno stato terminale del turno in tempo (ultimo stato: {engineStatus})");
            }

            await Task.Delay(30);
        }
    }

    internal static HttpRequestMessage OwnerCommand(HttpMethod method, string path, object? body = null)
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

    internal static string NewTempDataRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-mission-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(path);
        return path;
    }

    internal sealed class TestHost : IAsyncDisposable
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

    internal sealed class EnvVarGuard : IDisposable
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
