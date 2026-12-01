using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Registries;

/// <summary>SERVIZI1A: <c>GET /v1/assistant/services</c> on an in-process Kestrel host built like production, with a temp data dir.</summary>
[Trait("Category", "Slow")]
public sealed class ServicesEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/services";
    private const string FakeApiKey = "sk-fake-servizi1a-key-0123456789";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-services-api-" + Guid.NewGuid().ToString("n"));

    public ServicesEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static void Register(OwnerApiHost host, string id, ModelProvider provider, string? apiKey = null) =>
        host.Services.GetRequiredService<ModelRegistry>().ApplyCreate(new ModelCreateRequest { Id = id, Provider = provider, Role = ModelRole.Coder, ApiKey = apiKey });

    private static string PriceListPath(OwnerApiHost host) => host.Services.GetRequiredService<AgentActivityOptions>().PriceListPath;

    private static async Task<(HttpStatusCode Status, string Body)> RawAsync(OwnerApiHost host, HttpRequestMessage request)
    {
        using var response = await host.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Services_lists_local_free_and_external_priced()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "deepseek-chat", ModelProvider.DeepSeekApi, FakeApiKey);
        Register(host, "qwen3:8b", ModelProvider.Ollama);
        File.WriteAllText(PriceListPath(host), ServiceCatalogTests.PriceFile("deepseek-chat", 0.27m, 1.10m));

        var (status, body) = await host.CallAsync(HttpMethod.Get, Route);

        Assert.Equal(200, status);
        Assert.Equal("owner-1", body.GetProperty("price_list_version").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("price_list_error").ValueKind);
        var items = body.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var local = items[0];
        Assert.Equal("qwen3:8b", local.GetProperty("model_id").GetString());
        Assert.Equal("local", local.GetProperty("locality").GetString());
        Assert.Equal("ollama", local.GetProperty("provider").GetString());
        Assert.Equal(0m, local.GetProperty("price_input_usd_per_mtok").GetDecimal());
        Assert.Equal(0m, local.GetProperty("price_output_usd_per_mtok").GetDecimal());
        Assert.True(local.GetProperty("cost_known").GetBoolean());
        var external = items[1];
        Assert.Equal("deepseek-chat", external.GetProperty("model_id").GetString());
        Assert.Equal("external", external.GetProperty("locality").GetString());
        Assert.Equal(0.27m, external.GetProperty("price_input_usd_per_mtok").GetDecimal());
        Assert.Equal(1.10m, external.GetProperty("price_output_usd_per_mtok").GetDecimal());
        Assert.True(external.GetProperty("cost_known").GetBoolean());
        Assert.True(external.GetProperty("has_key").GetBoolean());
    }

    [Fact]
    public async Task Services_requires_bearer()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "deepseek-chat", ModelProvider.DeepSeekApi, FakeApiKey);

        var (none, noneBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route, bearer: false));
        var wrong = host.Request(HttpMethod.Get, Route, bearer: false);
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-" + Guid.NewGuid().ToString("n"));
        var (bad, badBody) = await RawAsync(host, wrong);
        var (ok, okBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.Unauthorized, none);
        Assert.Equal(HttpStatusCode.Unauthorized, bad);
        Assert.Equal(HttpStatusCode.OK, ok);
        foreach (var body in new[] { noneBody, badBody, okBody })
        {
            Assert.DoesNotContain(host.Token, body, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeApiKey, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Services_never_returns_api_key()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "or-model", ModelProvider.OpenRouter, FakeApiKey);

        var (status, body) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("\"has_key\":true", body, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeApiKey, body, StringComparison.Ordinal);
        Assert.DoesNotContain("api_key", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Services_ignores_unknown_query_and_rejects_oversize_query()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "qwen3:8b", ModelProvider.Ollama);

        var (unknown, unknownBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?x=%00%01&locality=external&locality=local"));
        var (oversize, _) = await RawAsync(host, host.Request(HttpMethod.Get, Route + "?q=" + new string('a', 20_000)));

        Assert.Equal(HttpStatusCode.OK, unknown);
        Assert.Equal(1, JsonDocument.Parse(unknownBody).RootElement.GetProperty("items").GetArrayLength());
        Assert.InRange((int)oversize, 400, 499);
    }

    [Fact]
    public async Task Services_rejects_non_get_methods()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Delete, HttpMethod.Put, HttpMethod.Patch })
        {
            var (status, _) = await RawAsync(host, host.Request(method, Route, new { model_id = "x" }));
            Assert.True(status == HttpStatusCode.MethodNotAllowed, $"{method}: {status}");
        }
    }

    [Fact]
    public async Task Services_is_read_only_on_repeat()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "deepseek-chat", ModelProvider.DeepSeekApi, FakeApiKey);
        Register(host, "qwen3:8b", ModelProvider.Ollama);
        File.WriteAllText(PriceListPath(host), ServiceCatalogTests.PriceFile("deepseek-chat", 0.27m, 1.10m));
        var registry = host.Services.GetRequiredService<ModelRegistry>();
        var modelsBefore = JsonSerializer.Serialize(registry.List(), RyzhukJson.Options);
        var priceBefore = File.ReadAllBytes(PriceListPath(host));

        var (first, firstBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route));
        var (second, secondBody) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

        Assert.Equal(HttpStatusCode.OK, first);
        Assert.Equal(HttpStatusCode.OK, second);
        Assert.Equal(firstBody, secondBody);
        Assert.Equal(modelsBefore, JsonSerializer.Serialize(registry.List(), RyzhukJson.Options));
        Assert.Equal(priceBefore, File.ReadAllBytes(PriceListPath(host)));
    }

    [Fact]
    public async Task Services_renders_hostile_price_file_as_data()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        Register(host, "deepseek-chat", ModelProvider.DeepSeekApi);
        var path = PriceListPath(host);

        foreach (var hostile in new[]
        {
            ServiceCatalogTests.PriceFile("deepseek-chat", -1m, 2m),
            ServiceCatalogTests.PriceFile("deepseek-chat", 1m, 99_000_000m),
            "\u0000\u0001<script>" + ServiceCatalogTests.PriceFile("deepseek-chat", 1m, 2m),
            ServiceCatalogTests.PriceFile(new string('k', 10_000), 1m, 2m) + new string(' ', AgentPriceList.MaxFileBytes),
        })
        {
            File.WriteAllText(path, hostile, new UTF8Encoding(false));

            var (status, body) = await RawAsync(host, host.Request(HttpMethod.Get, Route));

            Assert.Equal(HttpStatusCode.OK, status);
            var root = JsonDocument.Parse(body).RootElement;
            var error = root.GetProperty("price_list_error").GetString();
            Assert.False(string.IsNullOrEmpty(error));
            Assert.DoesNotContain(_dataRoot, body, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", body, StringComparison.Ordinal);
            Assert.False(root.GetProperty("items")[0].GetProperty("cost_known").GetBoolean());
        }
    }
}
