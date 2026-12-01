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
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// T-018a2 (RFC-009 §3.3/§3.4): POST /v1/assistant/models/route e
/// POST /v1/assistant/context/build, sul server reale (stesso AssistantApiHost.Build
/// di produzione), con un Ryzhuk OS Adapter finto (raggiungibile/irraggiungibile/in
/// emergenza) e il registro modelli reale dell'assistente.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
[Trait("Category", "Slow")]
public sealed class ModelRoutingAndContextBuildIntegrationTests
{
    private const string PeerTokenFileName = "ryzhuk_os_peer.token";

    [Fact]
    public async Task Route_con_ryzhuk_os_raggiungibile_sceglie_source_ryzhuk_os()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-route-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        var fakeResponse = new RyzhukOsModelRouteResult
        {
            SelectedModel = "deepseek-coder-v3",
            FallbackModel = "qwen3.5-coder",
            Reason = "alias coding-strong: il migliore idoneo",
            Confidence = 0.9,
            Provider = "deepseek_api",
            CostTier = "standard",
            Free = false,
        };

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ModelRouteResponse = fakeResponse;
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/models/route");
            request.Content = JsonContent.Create(new ModelRouteApiRequest { Role = ModelRole.Coder }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = body.GetProperty("result");
            Assert.Equal("ryzhuk_os", result.GetProperty("source").GetString());
            Assert.Equal("deepseek-coder-v3", result.GetProperty("selected_model").GetString());

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll();
            Assert.Contains(audit, r => r.Action == "model.route" && r.Outcome == "allow");
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Route_con_ryzhuk_os_irraggiungibile_usa_il_fallback_locale_coerente_col_registro()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var models = host.App.Services.GetRequiredService<ModelRegistry>();
            var primary = models.ApplyCreate(new ModelCreateRequest { Id = "local-coder-primary", Provider = ModelProvider.Ollama, Role = ModelRole.Coder });
            models.ApplyPatch(primary.Id, new ModelPatchRequest { IsPrimaryForRole = true });

            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/models/route");
            request.Content = JsonContent.Create(new ModelRouteApiRequest { Role = ModelRole.Coder }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = body.GetProperty("result");
            Assert.Equal("local_fallback", result.GetProperty("source").GetString());
            Assert.Equal("local-coder-primary", result.GetProperty("selected_model").GetString());
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Theory]
    [InlineData(ModelRouteDataClassification.Internal, ModelProvider.OpenRouter, true, HttpStatusCode.OK, "local-coder-fallback")]
    [InlineData(ModelRouteDataClassification.Confidential, ModelProvider.OpenRouter, true, HttpStatusCode.OK, "local-coder-fallback")]
    [InlineData(ModelRouteDataClassification.Restricted, ModelProvider.DeepSeekApi, true, HttpStatusCode.OK, "local-coder-fallback")]
    [InlineData(ModelRouteDataClassification.Internal, ModelProvider.OpenRouter, false, HttpStatusCode.Conflict, null)]
    [InlineData(ModelRouteDataClassification.Restricted, ModelProvider.DeepSeekApi, false, HttpStatusCode.Conflict, null)]
    [InlineData(ModelRouteDataClassification.Public, ModelProvider.OpenRouter, true, HttpStatusCode.OK, "api-coder-primary")]
    public async Task Route_con_ryzhuk_os_irraggiungibile_e_primario_api_rispetta_la_classificazione_dei_dati(
        ModelRouteDataClassification classification, ModelProvider apiProvider, bool withLocalFallback, HttpStatusCode expectedStatus, string? expectedModel)
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var models = host.App.Services.GetRequiredService<ModelRegistry>();
            var primary = models.ApplyCreate(new ModelCreateRequest { Id = "api-coder-primary", Provider = apiProvider, Role = ModelRole.Researcher });
            models.ApplyPatch(primary.Id, new ModelPatchRequest { IsPrimaryForRole = true });
            if (withLocalFallback)
            {
                var fallback = models.ApplyCreate(new ModelCreateRequest { Id = "local-coder-fallback", Provider = ModelProvider.Ollama, Role = ModelRole.Researcher });
                models.ApplyPatch(fallback.Id, new ModelPatchRequest { IsFallbackForRole = true });
            }

            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/models/route");
            request.Content = JsonContent.Create(
                new ModelRouteApiRequest { Role = ModelRole.Researcher, DataClassification = classification }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();

            Assert.Equal(expectedStatus, response.StatusCode);
            if (classification != ModelRouteDataClassification.Public)
            {
                // Non-public data never sees an API model, neither as selected nor as fallback.
                Assert.DoesNotContain("api-coder-primary", raw, StringComparison.Ordinal);
            }

            if (expectedModel is not null)
            {
                var result = JsonDocument.Parse(raw).RootElement.GetProperty("result");
                Assert.Equal("local_fallback", result.GetProperty("source").GetString());
                Assert.Equal(expectedModel, result.GetProperty("selected_model").GetString());
            }
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Theory]
    [InlineData(false, ModelRouteDataClassification.Internal, false, HttpStatusCode.Conflict, null)]
    [InlineData(false, ModelRouteDataClassification.Restricted, true, HttpStatusCode.OK, "ollama-coder-local")]
    [InlineData(false, ModelRouteDataClassification.Public, false, HttpStatusCode.OK, "vllm-coder-remote")]
    [InlineData(true, ModelRouteDataClassification.Internal, false, HttpStatusCode.Conflict, null)]
    [InlineData(true, ModelRouteDataClassification.Confidential, true, HttpStatusCode.OK, "ollama-coder-local")]
    [InlineData(true, ModelRouteDataClassification.Public, false, HttpStatusCode.OK, "vllm-coder-remote")]
    public async Task Route_con_ryzhuk_os_irraggiungibile_o_bloccato_e_vllm_remoto_non_conta_come_locale(
        bool osBlocked, ModelRouteDataClassification classification, bool withLoopbackFallback, HttpStatusCode expectedStatus, string? expectedModel)
    {
        // AUDITFIX1D: a local provider kind on a non-loopback BaseUrl is external; non-public data needs a truly local service.
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-route-remote-vllm";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = osBlocked
            ? FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] })
            : null;
        if (fakeAdapter is not null)
        {
            fakeAdapter.EmergencyBlocked = true;
        }

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter?.BaseUrl ?? $"http://127.0.0.1:{FindFreeEphemeralPort()}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var models = host.App.Services.GetRequiredService<ModelRegistry>();
            var primary = models.ApplyCreate(new ModelCreateRequest
            {
                Id = "vllm-coder-remote", Provider = ModelProvider.Vllm, Role = ModelRole.Researcher, BaseUrl = "http://10.0.0.5:8000",
            });
            models.ApplyPatch(primary.Id, new ModelPatchRequest { IsPrimaryForRole = true });
            if (withLoopbackFallback)
            {
                var fallback = models.ApplyCreate(new ModelCreateRequest
                {
                    Id = "ollama-coder-local", Provider = ModelProvider.Ollama, Role = ModelRole.Researcher, BaseUrl = "http://127.0.0.1:11434",
                });
                models.ApplyPatch(fallback.Id, new ModelPatchRequest { IsFallbackForRole = true });
            }

            // APIROLE1: a decision role refuses a non-local primary, so the external-primary case uses Researcher.
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/models/route");
            request.Content = JsonContent.Create(
                new ModelRouteApiRequest { Role = ModelRole.Researcher, DataClassification = classification }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();

            Assert.Equal(expectedStatus, response.StatusCode);
            if (classification != ModelRouteDataClassification.Public)
            {
                Assert.DoesNotContain("vllm-coder-remote", raw, StringComparison.Ordinal);
            }

            if (expectedModel is not null)
            {
                var result = JsonDocument.Parse(raw).RootElement.GetProperty("result");
                Assert.Equal("local_fallback", result.GetProperty("source").GetString());
                Assert.Equal(expectedModel, result.GetProperty("selected_model").GetString());
            }
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Route_senza_modello_idoneo_ne_da_ryzhuk_os_ne_nel_registro_locale_risponde_409()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/models/route");
            request.Content = JsonContent.Create(new ModelRouteApiRequest { Role = ModelRole.Researcher }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Route_senza_intestazioni_di_origine_e_400()
    {
        var dataRoot = NewTempDataRoot();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/models/route")
            {
                Content = JsonContent.Create(new ModelRouteApiRequest { Role = ModelRole.Coder }, options: RyzhukJson.Options),
            };
            var response = await host.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Context_build_con_ryzhuk_os_raggiungibile_restituisce_i_campi_del_context_builder()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-context-online";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.ContextBuildResponse = new RyzhukOsContextBuildResult
        {
            Run = new Dictionary<string, object?>
            {
                ["id"] = "run-1",
                ["system_context"] = "prova",
                ["token_budget"] = new Dictionary<string, object?> { ["max"] = 4000, ["used_estimate"] = 120 },
            },
        };
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/context/build");
            request.Content = JsonContent.Create(new ContextBuildApiRequest { Query = "come funziona il routing?" }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var run = body.GetProperty("result").GetProperty("run");
            Assert.Equal("run-1", run.GetProperty("id").GetString());
            Assert.True(run.TryGetProperty("token_budget", out _));

            var audit = host.App.Services.GetRequiredService<AuditLedger>().ReadAll();
            Assert.Contains(audit, r => r.Action == "context.build" && r.Outcome == "allow");
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Context_build_con_ryzhuk_os_irraggiungibile_risponde_503_senza_contesto_finto()
    {
        var dataRoot = NewTempDataRoot();
        var unusedPort = FindFreeEphemeralPort();
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), "token-non-usato-nessuno-ascolta");

        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", $"http://127.0.0.1:{unusedPort}");
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/context/build");
            request.Content = JsonContent.Create(new ContextBuildApiRequest { Query = "prova" }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
            TestDirectories.DeleteRecursive(dataRoot);
        }
    }

    [Fact]
    public async Task Context_build_con_emergenza_attiva_su_ryzhuk_os_risponde_503()
    {
        var dataRoot = NewTempDataRoot();
        const string peerToken = "test-peer-token-context-emergency";
        TestPeerToken.Write(Path.Combine(dataRoot, PeerTokenFileName), peerToken);

        using var fakeAdapter = FakeRyzhukOsAdapterServer.Start(peerToken, new NeuralCoreGraphDto { Nodes = [], Edges = [] });
        fakeAdapter.EmergencyBlocked = true;
        using var envGuard = EnvVarGuard.Set("RYZHUK_OS_ADAPTER_URL", fakeAdapter.BaseUrl);
        await using var host = await TestHost.StartAsync(dataRoot);
        try
        {
            var request = OwnerCommand(HttpMethod.Post, "/v1/assistant/context/build");
            request.Content = JsonContent.Create(new ContextBuildApiRequest { Query = "prova" }, options: RyzhukJson.Options);
            var response = await host.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await host.DisposeAsync(); // vedi MemoryEndpointsIntegrationTests: chiudere l'host prima di cancellare dataRoot, non alla fine del metodo.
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
        var path = Path.Combine(Path.GetTempPath(), "rz-assistant-routing-" + Guid.NewGuid().ToString("n"));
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
