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
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Security;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-041b (RFC-011 §3.2 "una sola fonte, due pannelli"; RFC-008 D7): GET/PUT
/// /v1/assistant/models/local-profiles sul server reale, con un Ryzhuk OS Adapter
/// finto - fonte viva, fallback sulla copia con Ryzhuk OS spento, PUT che inoltra
/// (mai una scrittura diretta sulla copia), copia scritta atomicamente su disco.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class LocalModelProfilesEndpointsIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    private static RyzhukOsLocalModelProfile SampleProfile(int revision = 1, double temperature = 0.3) => new()
    {
        Id = "qwen3-5-9b",
        OllamaTag = "qwen3.5:9b",
        Revision = revision,
        Enabled = true,
        Generation = new RyzhukOsLocalModelProfileGeneration { Temperature = temperature, NumCtx = 32000, NumPredict = 512 },
        Limits = new RyzhukOsLocalModelProfileLimits { KeepAlive = "10m" },
        CreatedAt = "2026-09-28T00:00:00Z",
        UpdatedAt = "2026-09-28T00:00:00Z",
    };

    [Fact]
    public async Task Get_con_ryzhuk_os_raggiungibile_risponde_dalla_fonte_viva_e_scrive_la_copia()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-local-profiles-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.LocalModelProfilesResponse = new RyzhukOsLocalModelProfileListResult { Profiles = [SampleProfile()] };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.GetAsync("/v1/assistant/models/local-profiles");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(body.GetProperty("stale").GetBoolean());
            Assert.Equal(1, body.GetProperty("profiles").GetArrayLength());
            Assert.Equal("qwen3.5:9b", body.GetProperty("profiles")[0].GetProperty("ollama_tag").GetString());

            // La copia su disco e' stata scritta per davvero (requisito 2, scrittura atomica).
            var cachePath = Path.Combine(dataRoot, "local_model_profiles_cache.json");
            Assert.True(File.Exists(cachePath));
            Assert.Contains("qwen3.5:9b", await File.ReadAllTextAsync(cachePath));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Get_con_ryzhuk_os_spento_ricade_sulla_copia_con_stale_true_e_data_di_sincronizzazione()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-local-profiles-fallback";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        // Primo giro: Ryzhuk OS raggiungibile, la copia si scrive.
        using (var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] }))
        {
            fakeAdapter.LocalModelProfilesResponse = new RyzhukOsLocalModelProfileListResult { Profiles = [SampleProfile()] };
            using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
            await using var host = await TestHost.StartAsync(dataRoot);
            var response = await host.Client.GetAsync("/v1/assistant/models/local-profiles");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await host.DisposeAsync();
        }

        // Secondo giro: Ryzhuk OS spento (nessuno ascolta sulla porta) - deve rispondere dalla copia.
        var unusedPort = FindFreeEphemeralPort();
        using var offlineGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host2 = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host2.Client.GetAsync("/v1/assistant/models/local-profiles");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(body.GetProperty("stale").GetBoolean());
            Assert.False(string.IsNullOrEmpty(body.GetProperty("last_synced_at").GetString()));
            Assert.Equal(1, body.GetProperty("profiles").GetArrayLength());
            Assert.Equal("qwen3.5:9b", body.GetProperty("profiles")[0].GetProperty("ollama_tag").GetString());
        }
        finally
        {
            await host2.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Get_senza_mai_una_copia_e_con_ryzhuk_os_spento_risponde_stale_con_elenco_vuoto()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        var unusedPort = FindFreeEphemeralPort();
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var response = await host.Client.GetAsync("/v1/assistant/models/local-profiles");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(body.GetProperty("stale").GetBoolean());
            Assert.Equal(0, body.GetProperty("profiles").GetArrayLength());
            Assert.False(string.IsNullOrEmpty(body.GetProperty("unavailable_reason").GetString()));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Put_con_ryzhuk_os_raggiungibile_inoltra_e_passa_dal_gate()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-local-profiles-put";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.LocalModelProfilePutResponse = new RyzhukOsLocalModelProfilePutResult { Profile = SampleProfile(revision: 2, temperature: 0.9), CommandId = "cmd-1" };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Put, "/v1/assistant/models/local-profiles/qwen3-5-9b");
            request.Content = JsonContent.Create(new Dictionary<string, object?>
            {
                ["expectedRevision"] = 1,
                ["ollama_tag"] = "qwen3.5:9b",
                ["roles"] = new Dictionary<string, object?> { ["assigned"] = new[] { "general" } },
                ["generation"] = new Dictionary<string, object?> { ["temperature"] = 0.9 },
            });
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, body.GetProperty("result").GetProperty("profile").GetProperty("revision").GetInt32());
            Assert.Contains("\"expectedRevision\":1", fakeAdapter.LastLocalModelProfilePutBody);

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll();
            Assert.Contains(audit, r => r.Action == "local_model_profile.put" && r.Outcome == "allow");
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Put_con_revisione_superata_risponde_409()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-local-profiles-conflict";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.LocalModelProfilePutConflictError = "revisione superata: attuale 3";
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Put, "/v1/assistant/models/local-profiles/qwen3-5-9b");
            request.Content = JsonContent.Create(new Dictionary<string, object?> { ["expectedRevision"] = 1 });
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Put_con_ryzhuk_os_spento_risponde_503_chiaro_e_mai_scrive_la_copia()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        var unusedPort = FindFreeEphemeralPort();
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Put, "/v1/assistant/models/local-profiles/qwen3-5-9b");
            request.Content = JsonContent.Create(new Dictionary<string, object?> { ["expectedRevision"] = 0 });
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.False(File.Exists(Path.Combine(dataRoot, "local_model_profiles_cache.json")));
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Put_senza_expectedRevision_e_422()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Put, "/v1/assistant/models/local-profiles/qwen3-5-9b");
            request.Content = JsonContent.Create(new Dictionary<string, object?> { ["ollama_tag"] = "qwen3.5:9b" });
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync();
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task ModelRegistry_risolve_temperature_e_num_ctx_dal_profilo_per_un_modello_ollama()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-local-profiles-registry-link";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.LocalModelProfilesResponse = new RyzhukOsLocalModelProfileListResult { Profiles = [SampleProfile(temperature: 0.42)] };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var models = host.App.Services.GetRequiredService<ModelRegistry>();
            models.ApplyCreate(new ModelCreateRequest
            {
                Id = "qwen3.5:9b", // per un modello Ollama, Id E' il tag (nessun campo separato)
                Provider = ModelProvider.Ollama,
                Role = ModelRole.Planner,
                Temperature = 0.1, // valore locale del registro: il profilo di Ryzhuk OS deve vincere
            });

            var resolved = await models.ResolveGenerationParametersAsync("qwen3.5:9b", CancellationToken.None);

            Assert.NotNull(resolved);
            Assert.True(resolved!.FromProfile);
            Assert.Equal(0.42, resolved.Temperature);
            Assert.Equal(32000, resolved.NumCtx);
        }
        finally
        {
            await host.DisposeAsync();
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-local-profiles-" + Guid.NewGuid().ToString("n"));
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
