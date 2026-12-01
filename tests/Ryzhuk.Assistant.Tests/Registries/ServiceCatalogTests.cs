using System.Text;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Registries;

/// <summary>SERVIZI1A: the read-only service catalog (locality and price per registered model) over a temp price file.</summary>
public sealed class ServiceCatalogTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-service-catalog-" + Guid.NewGuid().ToString("n"));
    private readonly AgentActivityOptions _options;

    public ServiceCatalogTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _options = AgentActivityOptions.FromEnvironment(new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions")), _ => null);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_dataRoot);

    internal static ModelConfig Model(string id, ModelProvider provider, bool hasKey = false, string baseUrl = "http://127.0.0.1:1") => new()
    {
        Id = id,
        Provider = provider,
        Role = ModelRole.Coder,
        BaseUrl = baseUrl,
        HasKey = hasKey,
        CreatedAt = "2026-10-30T00:00:00Z",
        UpdatedAt = "2026-10-30T00:00:00Z",
    };

    internal static string PriceFile(string modelId, decimal input, decimal output) =>
        "{\"version\":\"owner-1\",\"valid_from\":\"2026-10-30\",\"models\":{\"" + modelId + "\":{\"input\":" + input.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"output\":" + output.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"cache_write_5m\":0,\"cache_write_1h\":0,\"cache_read\":0}}}";

    [Fact]
    public void Lists_local_free_first_and_external_with_file_price()
    {
        File.WriteAllText(_options.PriceListPath, PriceFile("deepseek-chat", 0.27m, 1.10m));

        var catalog = ServiceCatalog.Build([Model("deepseek-chat", ModelProvider.DeepSeekApi), Model("qwen3:8b", ModelProvider.Ollama)], _options);

        Assert.Equal("owner-1", catalog.PriceListVersion);
        Assert.Null(catalog.PriceListError);
        Assert.Collection(
            catalog.Items,
            local =>
            {
                Assert.Equal("qwen3:8b", local.ModelId);
                Assert.Equal(ServiceLocality.Local, local.Locality);
                Assert.Equal(0m, local.PriceInputUsdPerMtok);
                Assert.Equal(0m, local.PriceOutputUsdPerMtok);
                Assert.True(local.CostKnown);
            },
            external =>
            {
                Assert.Equal("deepseek-chat", external.ModelId);
                Assert.Equal(ServiceLocality.External, external.Locality);
                Assert.Equal(0.27m, external.PriceInputUsdPerMtok);
                Assert.Equal(1.10m, external.PriceOutputUsdPerMtok);
                Assert.True(external.CostKnown);
            });
    }

    [Theory]
    [InlineData(ModelProvider.Ollama)]
    [InlineData(ModelProvider.LlamaCpp)]
    [InlineData(ModelProvider.LmStudio)]
    [InlineData(ModelProvider.Vllm)]
    public void Local_providers_cost_zero(ModelProvider provider)
    {
        var item = Assert.Single(ServiceCatalog.Build([Model("m", provider)], _options).Items);

        Assert.Equal(ServiceLocality.Local, item.Locality);
        Assert.Equal(0m, item.PriceInputUsdPerMtok);
        Assert.True(item.CostKnown);
    }

    [Theory]
    [InlineData(ModelProvider.Vllm, "https://gpu-host.example/v1")]
    [InlineData(ModelProvider.Ollama, "http://10.0.0.5:11434")]
    [InlineData(ModelProvider.LmStudio, "http://127.0.0.1.example.com:1234")]
    [InlineData(ModelProvider.LlamaCpp, "")]
    [InlineData(ModelProvider.Ollama, "not a url")]
    public void Local_provider_on_non_loopback_url_is_external_and_cost_unknown(ModelProvider provider, string baseUrl)
    {
        var item = Assert.Single(ServiceCatalog.Build([Model("m", provider, baseUrl: baseUrl)], _options).Items);

        Assert.Equal(ServiceLocality.External, item.Locality);
        Assert.Null(item.PriceInputUsdPerMtok);
        Assert.False(item.CostKnown);
    }

    [Fact]
    public void External_model_without_price_is_cost_unknown()
    {
        File.WriteAllText(_options.PriceListPath, PriceFile("other-model", 1m, 2m));

        var item = Assert.Single(ServiceCatalog.Build([Model("deepseek-chat", ModelProvider.DeepSeekApi)], _options).Items);

        Assert.Equal(ServiceLocality.External, item.Locality);
        Assert.Null(item.PriceInputUsdPerMtok);
        Assert.Null(item.PriceOutputUsdPerMtok);
        Assert.False(item.CostKnown);
    }

    [Fact]
    public void Unknown_provider_value_is_external_and_cost_unknown()
    {
        var item = Assert.Single(ServiceCatalog.Build([Model("x", (ModelProvider)999)], _options).Items);

        Assert.Equal(ServiceLocality.External, item.Locality);
        Assert.Null(item.PriceInputUsdPerMtok);
        Assert.False(item.CostKnown);
    }

    [Fact]
    public void Price_key_match_is_exact_ordinal()
    {
        File.WriteAllText(_options.PriceListPath, PriceFile("DeepSeek-Chat", 1m, 2m));

        var item = Assert.Single(ServiceCatalog.Build([Model("deepseek-chat", ModelProvider.DeepSeekApi)], _options).Items);

        Assert.False(item.CostKnown);
    }

    [Fact]
    public void Invalid_price_file_falls_back_with_generic_error()
    {
        var missing = ServiceCatalog.Build([], _options);
        Assert.Null(missing.PriceListError);
        Assert.Equal(AgentPriceList.Default.Version, missing.PriceListVersion);

        File.WriteAllText(_options.PriceListPath, "{ not json SECRET-CONTENT");
        var invalid = ServiceCatalog.Build([Model("claude-opus-5-5", ModelProvider.OpenRouter)], _options);
        Assert.NotNull(invalid.PriceListError);
        Assert.DoesNotContain(_dataRoot, invalid.PriceListError, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-CONTENT", invalid.PriceListError, StringComparison.Ordinal);
        Assert.Equal(AgentPriceList.Default.Version, invalid.PriceListVersion);
        Assert.True(Assert.Single(invalid.Items).CostKnown);

        File.WriteAllBytes(_options.PriceListPath, new byte[AgentPriceList.MaxFileBytes + 1]);
        var oversized = ServiceCatalog.Build([], _options);
        Assert.NotNull(oversized.PriceListError);
        Assert.DoesNotContain(_dataRoot, oversized.PriceListError, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_defaults_mark_unlisted_external_unknown()
    {
        // Real production options on a temp data dir, no price file: the shipped default list applies.
        var production = AgentActivityOptions.FromEnvironment(new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions")));
        Assert.Equal(Path.Combine(_dataRoot, "agent-pricing.json"), production.PriceListPath);
        Assert.False(File.Exists(production.PriceListPath));

        var item = Assert.Single(ServiceCatalog.Build([Model("meta-llama/llama-4-maverick", ModelProvider.OpenRouter)], production).Items);

        Assert.Equal(ServiceLocality.External, item.Locality);
        Assert.Null(item.PriceInputUsdPerMtok);
        Assert.Null(item.PriceOutputUsdPerMtok);
        Assert.False(item.CostKnown);
    }

    [Fact]
    public void Hostile_price_file_is_rejected_and_falls_back()
    {
        // Rejected by AgentPriceList validation: the default list applies with a generic error.
        foreach (var hostile in new[]
        {
            PriceFile("deepseek-chat", -1m, 2m),
            PriceFile("deepseek-chat", 1m, 99_000_000m),
            PriceFile("deepseek-chat", 1m, 2m) + "\u0000",
            "\u0001\u0002" + PriceFile("deepseek-chat", 1m, 2m),
            PriceFile(new string('k', 10_000), 1m, 2m) + new string(' ', AgentPriceList.MaxFileBytes),
        })
        {
            File.WriteAllText(_options.PriceListPath, hostile, new UTF8Encoding(false));

            var catalog = ServiceCatalog.Build([Model("deepseek-chat", ModelProvider.DeepSeekApi)], _options);

            Assert.NotNull(catalog.PriceListError);
            Assert.Equal(AgentPriceList.Default.Version, catalog.PriceListVersion);
            Assert.False(Assert.Single(catalog.Items).CostKnown);
        }

        // Accepted as data (escaped NUL, a 10 000-char key): a key that is not the model id never prices it.
        foreach (var key in new[] { "deepseek-chat\\u0000", new string('k', 10_000) })
        {
            File.WriteAllText(_options.PriceListPath, PriceFile(key, 1m, 2m), new UTF8Encoding(false));

            var item = Assert.Single(ServiceCatalog.Build([Model("deepseek-chat", ModelProvider.DeepSeekApi)], _options).Items);

            Assert.False(item.CostKnown);
            Assert.Null(item.PriceInputUsdPerMtok);
        }
    }
}
