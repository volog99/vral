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
/// RFC-008 §5, requisito 3: <see cref="Core.RyzhukOs.PermissionSyncService"/> sul
/// server reale (stesso <c>AssistantApiHost.Build</c> di produzione, come
/// <see cref="ModelRoutingAndContextBuildIntegrationTests"/>), con un Ryzhuk OS
/// Adapter finto. Il servizio parte da solo (singleton risolto in
/// <c>AssistantApiHost.Build</c>) e invia sul proprio ciclo (ogni 2s): questi test
/// attendono con un polling breve, non un evento sincrono.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class PermissionSyncIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task All_avvio_del_collegamento_la_matrice_viene_inviata_da_sola()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-permsync-start";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.PermissionsSyncResponse = new RyzhukOsPermissionSyncResult
        {
            Applied = new Dictionary<string, string> { ["comandi"] = "off" },
        };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var sent = await WaitUntilAsync(() => fakeAdapter.PermissionsPutCount >= 1);
            Assert.True(sent, "PUT /permissions non e' arrivata all'avvio del collegamento");

            // Solo i 19 permessi D8 (RFC-008 §5): model_route/context_build/memory_search/
            // memory_propose (T-018a2/T-018b3a, stesso motore di regole) non ci sono, anche
            // se condividono PermissionCatalog. governor_manage E' inviato (il client manda
            // la matrice cosi' com'e'): e' Ryzhuk OS a non concederlo mai, non il client a ometterlo.
            var payload = JsonSerializer.Deserialize<JsonElement>(fakeAdapter.LastPermissionsBody!);
            var permissions = payload.GetProperty("permissions");
            Assert.True(permissions.TryGetProperty("execute_commands", out _));
            Assert.True(permissions.TryGetProperty("governor_manage", out _));
            Assert.False(permissions.TryGetProperty("model_route", out _));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Ogni_modifica_della_matrice_invia_di_nuovo_spegnimento_con_effetto_immediato()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-permsync-change";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.PermissionsSyncResponse = new RyzhukOsPermissionSyncResult
        {
            Applied = new Dictionary<string, string> { ["comandi"] = "off" },
        };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            Assert.True(await WaitUntilAsync(() => fakeAdapter.PermissionsPutCount >= 1), "sincronizzazione iniziale mancata");
            var countBeforePatch = fakeAdapter.PermissionsPutCount;

            var request = OwnerCommand(HttpMethod.Patch, "/v1/assistant/config");
            request.Content = JsonContent.Create(
                new { permissions = new Dictionary<string, object> { ["execute_commands"] = new { state = "off" } } },
                options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var sentAgain = await WaitUntilAsync(() => fakeAdapter.PermissionsPutCount > countBeforePatch);
            Assert.True(sentAgain, "la modifica della matrice (PATCH /config) non ha innescato una nuova PUT /permissions");

            var payload = JsonSerializer.Deserialize<JsonElement>(fakeAdapter.LastPermissionsBody!);
            var executeCommands = payload.GetProperty("permissions").GetProperty("execute_commands");
            Assert.Equal("off", executeCommands.GetProperty("state").GetString());
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Un_errore_di_sincronizzazione_finisce_nell_audit_proprio_senza_far_cadere_il_processo()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var audit = host.App.Services.GetRequiredService<AuditLedger>();
            var recorded = await WaitUntilAsync(() => audit.ReadAll().Any(r => r.Action == "permission_sync" && r.Outcome == "error"));
            Assert.True(recorded, "l'errore di sincronizzazione (Ryzhuk OS irraggiungibile) non e' finito nell'audit proprio");

            // Il processo resta vivo e risponde normalmente ad altre rotte (D7: mai un'eccezione non gestita).
            var status = await host.Client.GetAsync("/v1/assistant/status");
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + PollTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        return condition();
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-permsync-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static int FindFreeEphemeralPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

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
