using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Json.Schema;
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
/// T-015 (AS-3, requisito B.6): l'uscita REALE di GET /graph valida contro gli schema
/// canonici rz.data.neural_core_node/edge 1.0 (copiati in tests/contracts/, stesso
/// pattern di <see cref="ContractSchemaTests"/>) — ogni nodo e ogni arco prodotti da
/// GraphService per un host vero, con registri popolati davvero (non un fixture), non
/// solo un'istanza di esempio scritta a mano.
/// </summary>
public sealed class GraphSchemaConformanceTests : IAsyncLifetime
{
    private static readonly Dictionary<string, JsonSchema> Cache = [];

    private string _dataRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-graph-schema-" + Guid.NewGuid().ToString("n"));
        _app = AssistantApiHost.Build(args: [], dataRootOverride: _dataRoot, portOverride: 0);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var token = _app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        _client = new HttpClient { BaseAddress = new Uri(addresses.First()) };
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Popola davvero i registri (non solo i default): un modello, un tool acceso,
        // un'approvazione in coda -> il grafo copre "model"/"provider"/"tool"/"task",
        // non solo assistant_core/permission/mcp_server dei default di fabbrica.
        var createModel = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/models")
        {
            Content = JsonContent.Create(new ModelCreateRequest { Id = "test-model", Provider = ModelProvider.Ollama, Role = ModelRole.Coder, BaseUrl = "http://127.0.0.1:1" }, options: RyzhukJson.Options),
        };
        AddOwnerHeaders(createModel);
        var createModelResponse = await _client.SendAsync(createModel);
        Assert.True(createModelResponse.IsSuccessStatusCode, await createModelResponse.Content.ReadAsStringAsync());

        // shell.run e' High risk -> accenderlo e' G3 (require_approval), utile per
        // popolare anche un nodo "task" (approvazione in coda) oltre al "tool".
        var enableShellRun = new HttpRequestMessage(HttpMethod.Post, "/v1/assistant/nodes/tool:shell.run/actions/enable");
        AddOwnerHeaders(enableShellRun);
        var enableResponse = await _client.SendAsync(enableShellRun);
        Assert.True(enableResponse.IsSuccessStatusCode, await enableResponse.Content.ReadAsStringAsync());
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        if (Directory.Exists(_dataRoot))
        {
            TestDirectories.DeleteRecursive(_dataRoot);
        }
    }

    private void AddOwnerHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("X-Ryzhuk-Origin-Type", "owner_command");
        request.Headers.Add("X-Ryzhuk-Origin-Channel", "local_cli");
    }

    private static string DescribeErrors(EvaluationResults result) =>
        string.Join("; ", (result.Details ?? [])
            .Where(d => !d.IsValid)
            .SelectMany(d => d.Errors is { } errors ? errors.Values : Enumerable.Empty<string>()));

    private static JsonSchema Load(string fileName)
    {
        if (Cache.TryGetValue(fileName, out var cached))
        {
            return cached;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "contracts", fileName);
        var schema = JsonSchema.FromText(File.ReadAllText(path));
        Cache[fileName] = schema;
        return schema;
    }

    [Fact]
    public async Task Grafo_reale_ogni_nodo_e_ogni_arco_validano_contro_lo_schema_canonico()
    {
        var nodeSchema = Load("graph-node.schema.json");
        var edgeSchema = Load("graph-edge.schema.json");

        var response = await _client.GetAsync("/v1/assistant/graph");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;

        var nodes = root.GetProperty("nodes");
        Assert.True(nodes.GetArrayLength() > 0, "il grafo reale deve avere almeno un nodo (assistant_core)");
        foreach (var node in nodes.EnumerateArray())
        {
            var result = nodeSchema.Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.True(result.IsValid, $"nodo non conforme allo schema: {node.GetRawText()}\n{DescribeErrors(result)}");
        }

        var edges = root.GetProperty("edges");
        foreach (var edge in edges.EnumerateArray())
        {
            var result = edgeSchema.Evaluate(edge, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.True(result.IsValid, $"arco non conforme allo schema: {edge.GetRawText()}\n{DescribeErrors(result)}");
        }

        // Nodi attesi davvero prodotti da questo host popolato (non solo i default).
        var nodeIds = nodes.EnumerateArray().Select(n => n.GetProperty("id").GetString()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("assistant_core", nodeIds);
        Assert.Contains("model:test-model", nodeIds);
        Assert.Contains("tool:shell.run", nodeIds);
        Assert.Contains("os:ryzhuk_os", nodeIds); // Ryzhuk OS non in ascolto in questo test: fatto vero, mai inventato.

        // mock e' sempre false su questo endpoint (D9): anche il nodo Ryzhuk-OS-offline
        // e' un fatto vero, non un dato di prova.
        Assert.True(nodes.EnumerateArray().All(n => n.GetProperty("mock").GetBoolean() == false));
    }
}
