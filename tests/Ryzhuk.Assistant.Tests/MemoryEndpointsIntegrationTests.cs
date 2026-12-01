using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-018b3a (RFC-009 §3.2, decisione del Director): GET /v1/assistant/memory (ricerca
/// tramite l'Adapter) e POST /v1/assistant/memory/propose (SEMPRE tramite il Memory
/// Curator di Ryzhuk OS), sul server reale (stesso AssistantApiHost.Build di
/// produzione), con un Ryzhuk OS Adapter finto.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class MemoryEndpointsIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [Fact]
    public async Task Search_con_ryzhuk_os_raggiungibile_restituisce_i_risultati_dell_adapter()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-memory-search-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.MemorySearchResponse = new RyzhukOsMemorySearchResult
        {
            Results =
            [
                new RyzhukOsMemorySearchHit
                {
                    Id = "m1",
                    Level = "project",
                    ScopeId = "sito",
                    Title = "",
                    Text = "il progetto usa Postgres in produzione",
                    Status = "active",
                    Sensitivity = "internal",
                    Score = 0.9,
                },
            ],
        };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Get, "/v1/assistant/memory?q=Postgres");
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = body.GetProperty("result").GetProperty("results");
            Assert.Equal(1, results.GetArrayLength());
            Assert.Equal("project", results[0].GetProperty("level").GetString());

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll();
            Assert.Contains(audit, r => r.Action == "memory.search" && r.Outcome == "allow");
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Search_con_ryzhuk_os_irraggiungibile_risponde_503_senza_risultati_finti()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Get, "/v1/assistant/memory?q=prova");
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Search_senza_intestazioni_di_origine_e_400()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/v1/assistant/memory?q=prova");
            var response = await host.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Propose_passa_dal_gate_e_compare_nell_audit()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-memory-propose-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.MemoryProposeResponse = new RyzhukOsMemoryProposeResult
        {
            Result = new RyzhukOsMemoryProposeOutcome
            {
                Queued = [new Dictionary<string, object?> { ["status"] = "needs_review" }],
            },
        };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/memory/propose");
            request.Content = JsonContent.Create(
                new RyzhukOsMemoryProposeRequest
                {
                    Candidates = [new RyzhukOsMemoryCandidate { Level = "project", ScopeId = "sito", Text = "prova" }],
                },
                options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, body.GetProperty("result").GetProperty("result").GetProperty("queued").GetArrayLength());

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll();
            Assert.Contains(audit, r => r.Action == "memory.propose" && r.Outcome == "allow");

            // ADR-078: l'origine VERA della richiesta (owner_command, qui) arriva a
            // Ryzhuk OS cosi' com'e' - a differenza della ricerca, qui conta davvero.
            Assert.Equal("owner_command", fakeAdapter.LastProposeOriginType);
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Propose_senza_intestazioni_di_origine_e_400()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/memory/propose")
            {
                Content = JsonContent.Create(
                    new RyzhukOsMemoryProposeRequest
                    {
                        Candidates = [new RyzhukOsMemoryCandidate { Level = "project", ScopeId = "sito", Text = "prova" }],
                    },
                    options: RyzhukJson.Options),
            };
            var response = await host.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Patch_e_delete_memory_item_rispondono_sempre_403_riservato_al_proprietario(string method)
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(new HttpMethod(method), "/v1/assistant/memory/m1");
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("reserved_to_owner", body.GetProperty("error").GetString());
        }
        finally
        {
            await host.DisposeAsync(); // deve chiudere l'host (e con esso assistant.db) PRIMA di cancellare la cartella: Windows non permette la Directory.Delete di un file ancora aperto da un altro processo/handle (l'await using su host si risolverebbe solo alla fine del metodo, dopo questo finally).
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

    private static string NewTempDataRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-memory-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Una porta effimera libera IN QUESTO ISTANTE: usata per simulare "Ryzhuk OS spento", una connessione reale rifiutata, non un mock.</summary>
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

    /// <summary>Salva/ripristina una variabile d'ambiente di processo attorno a un test (RYZHUK_OS_ADAPTER_URL).</summary>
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
