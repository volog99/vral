using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// AUDITFIX1A (GAP-S1): the local fallback route with Ryzhuk OS unreachable honours the data classification.
/// Only Public may select an API provider; every other value (including an unknown one) selects local providers only.
/// </summary>
public sealed class ModelRegistryLocalRouteClassificationTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-localroute-" + Guid.NewGuid().ToString("n"));
    private readonly ModelRegistry _models;
    private readonly RyzhukOsAdapterClient _adapter;

    public ModelRegistryLocalRouteClassificationTests()
    {
        Directory.CreateDirectory(_dataRoot);
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        _adapter = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(new NoNetworkHandler()) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: "http://127.0.0.1:8801/api/assistant-adapter/v1");
        var approvals = new ApprovalsService(new ApprovalStore(paths), new AuditLedger(paths), new AssistantEventBus());
        _models = new ModelRegistry(new ModelStore(paths), new ModelProviderClient(), approvals, new LocalModelProfileCache(_adapter, paths));
    }

    public void Dispose()
    {
        _adapter.Dispose();
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("LocalRoute must not call Ryzhuk OS");
    }

    public static TheoryData<ModelRouteDataClassification> NonPublic() => new()
    {
        ModelRouteDataClassification.Internal,
        ModelRouteDataClassification.Confidential,
        ModelRouteDataClassification.Restricted,
        (ModelRouteDataClassification)99,
    };

    [Theory]
    [MemberData(nameof(NonPublic))]
    public void Non_public_with_api_primary_and_local_fallback_selects_the_local_fallback(ModelRouteDataClassification classification)
    {
        AddModel("api-primary", ModelProvider.OpenRouter, primary: true);
        AddModel("local-fallback", ModelProvider.Ollama, fallback: true);

        var decision = _models.LocalRoute(ModelRole.Researcher, classification);

        Assert.NotNull(decision);
        Assert.Equal("local-fallback", decision.SelectedModelId);
        Assert.Null(decision.FallbackModelId);
    }

    [Theory]
    [MemberData(nameof(NonPublic))]
    public void Non_public_with_only_api_models_has_no_route(ModelRouteDataClassification classification)
    {
        AddModel("api-primary", ModelProvider.DeepSeekApi, primary: true);
        AddModel("api-fallback", ModelProvider.OpenRouter, fallback: true);

        Assert.Null(_models.LocalRoute(ModelRole.Researcher, classification));
    }

    [Fact]
    public void Non_public_with_local_primary_never_offers_an_api_fallback()
    {
        AddModel("local-primary", ModelProvider.LlamaCpp, primary: true, baseUrl: "http://127.0.0.1:8080");
        AddModel("api-fallback", ModelProvider.OpenRouter, fallback: true);

        var decision = _models.LocalRoute(ModelRole.Researcher, ModelRouteDataClassification.Confidential);

        Assert.NotNull(decision);
        Assert.Equal("local-primary", decision.SelectedModelId);
        Assert.Null(decision.FallbackModelId);
    }

    [Fact]
    public void Public_keeps_the_api_primary_and_fallback()
    {
        AddModel("api-primary", ModelProvider.OpenRouter, primary: true);
        AddModel("local-fallback", ModelProvider.Ollama, fallback: true);

        var decision = _models.LocalRoute(ModelRole.Researcher, ModelRouteDataClassification.Public);

        Assert.NotNull(decision);
        Assert.Equal("api-primary", decision.SelectedModelId);
        Assert.Equal("local-fallback", decision.FallbackModelId);
    }

    [Fact]
    public void Unknown_classification_is_treated_as_restricted()
    {
        Assert.False(ModelProviderLocality.IsAllowedFor(ModelProvider.OpenRouter, "https://openrouter.ai/api", (ModelRouteDataClassification)99));
        Assert.False(ModelProviderLocality.IsAllowedFor(ModelProvider.DeepSeekApi, "https://api.deepseek.com", (ModelRouteDataClassification)99));
        Assert.True(ModelProviderLocality.IsAllowedFor(ModelProvider.Ollama, "http://127.0.0.1:11434", (ModelRouteDataClassification)99));
        Assert.False(ModelProviderLocality.IsAllowedFor(ModelProvider.Ollama, "http://10.0.0.5:11434", (ModelRouteDataClassification)99));
        Assert.True(ModelProviderLocality.IsAllowedFor(ModelProvider.OpenRouter, "https://openrouter.ai/api", ModelRouteDataClassification.Public));
        Assert.True(ModelProviderLocality.IsAllowedFor(ModelProvider.Vllm, "http://10.0.0.5:8000", ModelRouteDataClassification.Public));
    }

    [Fact]
    public void Unknown_provider_is_never_allowed_for_non_public_data()
    {
        Assert.False(ModelProviderLocality.IsLocalProvider((ModelProvider)99));
        Assert.False(ModelProviderLocality.IsAllowedFor((ModelProvider)99, "http://127.0.0.1:8000", ModelRouteDataClassification.Internal));
    }

    [Fact]
    public void Every_model_provider_is_classified_exactly_once()
    {
        foreach (var provider in Enum.GetValues<ModelProvider>())
        {
            var local = ModelProviderLocality.LocalProviders.Contains(provider);
            var api = ModelProviderLocality.ApiProviders.Contains(provider);
            Assert.True(local ^ api, $"provider {provider} must be listed in exactly one of LocalProviders/ApiProviders");
        }

        Assert.Equal(
            [ModelProvider.Ollama, ModelProvider.LlamaCpp, ModelProvider.LmStudio, ModelProvider.Vllm],
            ModelProviderLocality.LocalProviders.Order());
    }

    [Theory]
    [MemberData(nameof(NonPublic))]
    public void Non_public_with_only_a_remote_vllm_primary_has_no_route(ModelRouteDataClassification classification)
    {
        AddModel("vllm-remote", ModelProvider.Vllm, primary: true, baseUrl: "http://10.0.0.5:8000");

        Assert.Null(_models.LocalRoute(ModelRole.Researcher, classification));
    }

    [Theory]
    [MemberData(nameof(NonPublic))]
    public void Non_public_with_remote_vllm_primary_and_loopback_ollama_fallback_selects_ollama(ModelRouteDataClassification classification)
    {
        AddModel("vllm-remote", ModelProvider.Vllm, primary: true, baseUrl: "http://10.0.0.5:8000");
        AddModel("ollama-local", ModelProvider.Ollama, fallback: true, baseUrl: "http://127.0.0.1:11434");

        var decision = _models.LocalRoute(ModelRole.Researcher, classification);

        Assert.NotNull(decision);
        Assert.Equal("ollama-local", decision.SelectedModelId);
        Assert.Null(decision.FallbackModelId);
    }

    [Fact]
    public void Public_keeps_a_remote_vllm_primary_and_its_fallback()
    {
        AddModel("vllm-remote", ModelProvider.Vllm, primary: true, baseUrl: "http://10.0.0.5:8000");
        AddModel("ollama-local", ModelProvider.Ollama, fallback: true, baseUrl: "http://127.0.0.1:11434");

        var decision = _models.LocalRoute(ModelRole.Researcher, ModelRouteDataClassification.Public);

        Assert.NotNull(decision);
        Assert.Equal("vllm-remote", decision.SelectedModelId);
        Assert.Equal("ollama-local", decision.FallbackModelId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("127.0.0.1:8000")]
    [InlineData("/v1/chat")]
    [InlineData("ftp://127.0.0.1/")]
    [InlineData("file:///tmp/model")]
    [InlineData("http://10.0.0.5:8000")]
    [InlineData("https://gpu.example.com")]
    [InlineData("http://localhost.example.com:8000")]
    [InlineData("http://127.0.0.1.nip.io:8000")]
    [InlineData("http://[::ffff:127.0.0.1]:8000")]
    [InlineData("http://0.0.0.0:8000")]
    [InlineData("http://127.0.0.1@evil.example:8000")]
    [InlineData("http://localhost.:8000")]
    [InlineData("http://[fe80::1%25lo]:8000")]
    public void A_local_provider_with_a_doubtful_or_remote_url_is_external(string? baseUrl)
    {
        foreach (var provider in ModelProviderLocality.LocalProviders)
        {
            Assert.False(ModelProviderLocality.IsLocalService(provider, baseUrl), $"{provider} at '{baseUrl}' must be external");
        }
    }

    [Theory]
    [InlineData("http://127.0.0.1:8000")]
    [InlineData("http://127.5.6.7:8000/v1")]
    [InlineData("https://localhost:8443")]
    [InlineData("http://LOCALHOST:11434")]
    [InlineData("http://[::1]:8000")]
    public void A_local_provider_on_a_loopback_url_is_a_local_service(string baseUrl)
    {
        foreach (var provider in ModelProviderLocality.LocalProviders)
        {
            Assert.True(ModelProviderLocality.IsLocalService(provider, baseUrl), $"{provider} at '{baseUrl}' must be local");
        }

        Assert.False(ModelProviderLocality.IsLocalService(ModelProvider.OpenRouter, baseUrl));
        Assert.False(ModelProviderLocality.IsLocalService(ModelProvider.DeepSeekApi, baseUrl));
        Assert.False(ModelProviderLocality.IsLocalService((ModelProvider)99, baseUrl));
    }

    [Fact]
    public void Service_catalog_delegates_to_the_single_locality_rule()
    {
        Assert.True(ServiceCatalog.IsLocal(Config(ModelProvider.Vllm, "http://127.0.0.1:8000")));
        Assert.False(ServiceCatalog.IsLocal(Config(ModelProvider.Vllm, "http://10.0.0.5:8000")));
        Assert.False(ServiceCatalog.IsLocal(Config(ModelProvider.OpenRouter, "http://127.0.0.1:8000")));
    }

    private static ModelConfig Config(ModelProvider provider, string baseUrl) => new()
    {
        Id = "m",
        Provider = provider,
        Role = ModelRole.Coder,
        BaseUrl = baseUrl,
        CreatedAt = "2026-01-01T00:00:00Z",
        UpdatedAt = "2026-01-01T00:00:00Z",
    };

    private void AddModel(string id, ModelProvider provider, bool primary = false, bool fallback = false, string? baseUrl = null)
    {
        var created = _models.ApplyCreate(new ModelCreateRequest { Id = id, Provider = provider, Role = ModelRole.Researcher, BaseUrl = baseUrl });
        if (primary || fallback)
        {
            _models.ApplyPatch(created.Id, new ModelPatchRequest { IsPrimaryForRole = primary ? true : null, IsFallbackForRole = fallback ? true : null });
        }
    }
}
