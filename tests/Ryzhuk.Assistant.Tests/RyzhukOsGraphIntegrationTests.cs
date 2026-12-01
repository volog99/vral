using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-015 (AS-3, requisito B.6): grafo unificato con Ryzhuk OS irraggiungibile/
/// raggiungibile davvero (rete reale, non un mock in memoria), e coda di replica
/// dell'audit che sopravvive a un riavvio del processo e si svuota quando Ryzhuk OS
/// torna raggiungibile. Ogni test e' isolato: <see cref="RyzhukOsAdapterClient.SendAsync"/>
/// legge RYZHUK_OS_ADAPTER_URL (variabile di processo) solo DOPO aver trovato un token
/// peer nella cartella dati di QUESTO host (ognuno la propria, temporanea): un host di
/// un altro test, senza quel file, resta Unreachable prima ancora di guardare la
/// variabile d'ambiente — nessuna interferenza fra test paralleli.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class RyzhukOsGraphIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [Fact]
    public async Task Grafo_con_ryzhuk_os_irraggiungibile_espone_nodo_offline_reale()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var graph = await host.Client.GetFromJsonAsync<NeuralCoreGraphDto>("/v1/assistant/graph", RyzhukJson.Options);
            var osNode = Assert.Single(graph!.Nodes, n => n.Id == "os:ryzhuk_os");
            Assert.Equal("offline", osNode.Status);
            Assert.False(osNode.Mock);
            Assert.Equal("ryzhuk_os", osNode.Owner);
            Assert.Contains(graph.Edges, e => e.Type == "observes" && e.Source == "assistant_core" && e.Target == "os:ryzhuk_os");

            var status = await host.Client.GetFromJsonAsync<AssistantStatusDto>("/v1/assistant/status", RyzhukJson.Options);
            Assert.False(status!.RyzhukOsReachable);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Grafo_con_ryzhuk_os_raggiungibile_include_i_suoi_nodi_e_archi_reali()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        var fakeOsGraph = new NeuralCoreGraphDto
        {
            Nodes =
            [
                new GraphNodeDto { Id = "ryzhuk_os", Type = "ryzhuk_os", Label = "Ryzhuk OS", Owner = "ryzhuk_os", Status = "online", Mock = false },
                new GraphNodeDto { Id = "governor", Type = "governor", Label = "Governor", Owner = "ryzhuk_os", Status = "idle", Mock = false },
            ],
            Edges =
            [
                new GraphEdgeDto { Id = "e-controls", Type = "controls", Source = "ryzhuk_os", Target = "governor", Mock = false },
            ],
        };

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, fakeOsGraph);
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var graph = await host.Client.GetFromJsonAsync<NeuralCoreGraphDto>("/v1/assistant/graph", RyzhukJson.Options);

            var osRoot = Assert.Single(graph!.Nodes, n => n.Id == "os:ryzhuk_os");
            Assert.Equal("online", osRoot.Status);
            Assert.False(osRoot.Mock);
            Assert.Contains(graph.Nodes, n => n.Id == "os:governor" && n.Status == "idle");
            Assert.Contains(graph.Edges, e => e.Id == "os:e-controls" && e.Source == "os:ryzhuk_os" && e.Target == "os:governor" && e.Type == "controls");
            Assert.Contains(graph.Edges, e => e.Type == "observes" && e.Source == "assistant_core" && e.Target == "os:ryzhuk_os");

            var status = await host.Client.GetFromJsonAsync<AssistantStatusDto>("/v1/assistant/status", RyzhukJson.Options);
            Assert.True(status!.RyzhukOsReachable);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Coda_di_replica_audit_sopravvive_al_riavvio_e_si_svuota_al_ritorno_di_ryzhuk_os()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-restart";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);
        var unusedPort = FindFreeEphemeralPort();

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        // Dichiarato qui (non con "await using" dentro il try) perche' il finally deve poterlo
        // chiudere esplicitamente PRIMA di Directory.Delete: un "await using" dichiarato dentro
        // il try non e' visibile nel finally e si risolverebbe solo alla fine del metodo, dopo
        // il finally, lasciando assistant.db ancora aperto quando si cancella dataRoot (Windows).
        TestHost? host2 = null;
        try
        {
            // -- Host #1: genera un evento reale (audit-worthy) mentre Ryzhuk OS non risponde.
            await using (var host1 = await TestHost.StartAsync(dataRoot))
            {
                var startRequest = OwnerCommand(HttpMethod.Post, "/v1/assistant/start");
                var startResponse = await host1.Client.SendAsync(startRequest);
                Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

                var queued = await PollUntilAsync(
                    async () => (await host1.Client.GetFromJsonAsync<AssistantStatusDto>("/v1/assistant/status", RyzhukJson.Options))!.AuditReplica?.Queued ?? 0,
                    q => q >= 1,
                    TimeSpan.FromSeconds(15));
                Assert.True(queued >= 1, "l'evento di /start doveva finire in coda per la replica (Ryzhuk OS irraggiungibile)");
            }

            // -- Host #2: STESSA cartella dati (stesso file assistant.db) -> la coda deve essere ancora li'.
            host2 = await TestHost.StartAsync(dataRoot);
            var statusAfterRestart = await host2.Client.GetFromJsonAsync<AssistantStatusDto>("/v1/assistant/status", RyzhukJson.Options);
            Assert.True((statusAfterRestart!.AuditReplica?.Queued ?? 0) >= 1, "la coda persistita in SQLite doveva sopravvivere al riavvio del processo");

            // -- Ryzhuk OS "torna in linea": ora deve svuotarsi.
            var fakeOsGraph = new NeuralCoreGraphDto { Nodes = [], Edges = [] };
            using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, fakeOsGraph);
            envGuard.Update(fakeAdapter.BaseUrl);

            var drainedTo = await PollUntilAsync(
                async () => (await host2.Client.GetFromJsonAsync<AssistantStatusDto>("/v1/assistant/status", RyzhukJson.Options))!.AuditReplica?.Queued ?? -1,
                q => q == 0,
                TimeSpan.FromSeconds(40));
            Assert.Equal(0, drainedTo);
            Assert.True(fakeAdapter.AuditPostCount >= 1);
        }
        finally
        {
            if (host2 is not null)
            {
                await host2.DisposeAsync(); // host1 e' gia' chiuso dal suo blocco "await using" sopra.
            }

            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    private static HttpRequestMessage OwnerCommand(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return request;
    }

    private static async Task<T> PollUntilAsync<T>(Func<Task<T>> read, Func<T, bool> satisfied, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        T last = await read();
        while (!satisfied(last))
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(300), cts.Token);
            last = await read();
        }

        return last;
    }

    private static string NewTempDataRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-os-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Una porta effimera libera IN QUESTO ISTANTE (nessuno la occupa apposta): usata per simulare "Ryzhuk OS spento", una connessione reale rifiutata, non un mock.</summary>
    private static int FindFreeEphemeralPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Host in-process (stesso identico AssistantApiHost.Build di produzione) su porta effimera, con token del proprietario gia' pronto.</summary>
    private sealed class TestHost : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }

        public static async Task<TestHost> StartAsync(string dataRoot)
        {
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

    /// <summary>Salva/ripristina una variabile d'ambiente di processo attorno a un test (T-015: RYZHUK_OS_ADAPTER_URL).</summary>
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

        public void Update(string value) => Environment.SetEnvironmentVariable(_name, value);

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _original);
    }
}
