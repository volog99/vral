using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Registries;

/// <summary>
/// APIROLE1 (DEC-040 p.5): API models do research, the local model decides. A decision role (every role but Researcher,
/// an unknown role included) accepts as primary only a local service (<see cref="ServiceCatalog.IsLocal"/>).
/// </summary>
public sealed class ModelPrimaryLocalityTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-primary-locality-" + Guid.NewGuid().ToString("n"));
    private readonly ModelRegistry _models;
    private readonly ModelStore _store;
    private readonly RyzhukOsAdapterClient _adapter;

    public ModelPrimaryLocalityTests()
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
        _store = new ModelStore(paths);
        _models = new ModelRegistry(_store, new ModelProviderClient(), approvals, new LocalModelProfileCache(_adapter, paths));
    }

    public void Dispose()
    {
        _adapter.Dispose();
        TestDirectories.DeleteRecursive(_dataRoot);
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no network in this test");
    }

    public static TheoryData<ModelRole> DecisionRoles()
    {
        var data = new TheoryData<ModelRole>();
        foreach (var role in Enum.GetValues<ModelRole>().Where(r => r != ModelRole.Researcher))
        {
            data.Add(role);
        }

        data.Add((ModelRole)99); // unknown role = decision role (fail closed)
        return data;
    }

    private ModelConfig Create(string id, ModelProvider provider, ModelRole role, string? baseUrl = null) =>
        _models.ApplyCreate(new ModelCreateRequest { Id = id, Provider = provider, Role = role, BaseUrl = baseUrl });

    private static readonly ModelPatchRequest MakePrimary = new() { IsPrimaryForRole = true };

    [Theory]
    [InlineData(ModelProvider.OpenRouter)]
    [InlineData(ModelProvider.DeepSeekApi)]
    [InlineData((ModelProvider)99)]
    public void Api_or_unknown_provider_cannot_become_planner_primary(ModelProvider provider)
    {
        Create("api", provider, ModelRole.Planner, "https://example.invalid/api");

        Assert.NotNull(_models.ValidatePatch("api", MakePrimary));
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("api", MakePrimary));
        Assert.False(_models.Get("api")!.IsPrimaryForRole);
    }

    [Theory]
    [MemberData(nameof(DecisionRoles))]
    public void Api_provider_cannot_become_primary_of_any_decision_role(ModelRole role)
    {
        Create("api", ModelProvider.OpenRouter, role);

        Assert.NotNull(_models.ValidatePatch("api", MakePrimary));
    }

    [Fact]
    public void Refused_primary_patch_keeps_the_existing_local_primary()
    {
        Create("local", ModelProvider.Ollama, ModelRole.Planner);
        _models.ApplyPatch("local", MakePrimary);
        Create("api", ModelProvider.DeepSeekApi, ModelRole.Planner);

        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("api", MakePrimary));

        Assert.True(_models.Get("local")!.IsPrimaryForRole);
        Assert.False(_models.Get("api")!.IsPrimaryForRole);
    }

    [Theory]
    [InlineData("http://10.0.0.5:8000")]
    [InlineData("https://gpu.example.com")]
    [InlineData("not a url")]
    public void Vllm_on_a_remote_host_cannot_become_planner_primary(string baseUrl)
    {
        Create("vllm", ModelProvider.Vllm, ModelRole.Planner, baseUrl);

        Assert.NotNull(_models.ValidatePatch("vllm", MakePrimary));
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("vllm", MakePrimary));
    }

    [Fact]
    public void Vllm_without_base_url_is_not_local()
    {
        Create("vllm", ModelProvider.Vllm, ModelRole.Planner);

        Assert.NotNull(_models.ValidatePatch("vllm", MakePrimary));
    }

    [Theory]
    [InlineData(ModelProvider.Ollama, "http://127.0.0.1:11434")]
    [InlineData(ModelProvider.Vllm, "http://localhost:8000")]
    public void Loopback_local_provider_becomes_planner_primary(ModelProvider provider, string baseUrl)
    {
        Create("local", provider, ModelRole.Planner, baseUrl);

        Assert.Null(_models.ValidatePatch("local", MakePrimary));
        Assert.True(_models.ApplyPatch("local", MakePrimary)!.IsPrimaryForRole);
    }

    [Fact]
    public void Remote_base_url_on_a_decision_primary_is_refused()
    {
        Create("local", ModelProvider.Ollama, ModelRole.Coder);
        _models.ApplyPatch("local", MakePrimary);
        var remote = new ModelPatchRequest { BaseUrl = "http://192.168.1.20:11434" };

        Assert.NotNull(_models.ValidatePatch("local", remote));
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("local", remote));
        Assert.Equal("http://127.0.0.1:11434", _models.Get("local")!.BaseUrl);
    }

    [Fact]
    public void Remote_base_url_on_a_non_primary_is_allowed()
    {
        Create("local", ModelProvider.Ollama, ModelRole.Coder);

        Assert.Null(_models.ValidatePatch("local", new ModelPatchRequest { BaseUrl = "http://192.168.1.20:11434" }));
    }

    [Fact]
    public void Researcher_accepts_an_api_primary()
    {
        Create("api", ModelProvider.OpenRouter, ModelRole.Researcher);

        Assert.Null(_models.ValidatePatch("api", MakePrimary));
        Assert.True(_models.ApplyPatch("api", MakePrimary)!.IsPrimaryForRole);
    }

    [Fact]
    public void Api_is_allowed_as_decision_fallback()
    {
        Create("api", ModelProvider.OpenRouter, ModelRole.Planner);

        Assert.Null(_models.ValidatePatch("api", new ModelPatchRequest { IsFallbackForRole = true }));
        Assert.True(_models.ApplyPatch("api", new ModelPatchRequest { IsFallbackForRole = true })!.IsFallbackForRole);
    }

    [Fact]
    public void Demoting_a_legacy_api_primary_is_allowed()
    {
        Create("api", ModelProvider.OpenRouter, ModelRole.Planner);
        _store.Upsert(_store.Get("api")! with { IsPrimaryForRole = true }); // row written before DEC-040 p.5

        var demote = new ModelPatchRequest { IsPrimaryForRole = false };
        Assert.Null(_models.ValidatePatch("api", demote));
        Assert.False(_models.ApplyPatch("api", demote)!.IsPrimaryForRole);
    }

    [Fact]
    public void Disabling_a_legacy_api_primary_is_allowed_and_enabling_it_again_is_refused()
    {
        Create("api", ModelProvider.OpenRouter, ModelRole.Planner);
        _store.Upsert(_store.Get("api")! with { IsPrimaryForRole = true }); // row written before DEC-040 p.5

        var disable = new ModelPatchRequest { Status = ModelStatus.Disabled };
        Assert.Null(_models.ValidatePatch("api", disable));
        Assert.Equal(ModelStatus.Disabled, _models.ApplyPatch("api", disable)!.Status);

        var enable = new ModelPatchRequest { Status = ModelStatus.Experimental };
        Assert.NotNull(_models.ValidatePatch("api", enable));
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("api", enable));
        Assert.Equal(ModelStatus.Disabled, _models.Get("api")!.Status);
    }

    [Fact]
    public void Disabled_api_model_cannot_be_made_planner_primary()
    {
        Create("local", ModelProvider.Ollama, ModelRole.Planner);
        _models.ApplyPatch("local", MakePrimary);
        Create("api", ModelProvider.DeepSeekApi, ModelRole.Planner);
        _models.ApplyPatch("api", new ModelPatchRequest { Status = ModelStatus.Disabled });

        Assert.NotNull(_models.ValidatePatch("api", MakePrimary));
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("api", MakePrimary));
        var both = new ModelPatchRequest { Status = ModelStatus.Disabled, IsPrimaryForRole = true };
        Assert.Throws<InvalidOperationException>(() => _models.ApplyPatch("api", both));

        Assert.False(_models.Get("api")!.IsPrimaryForRole);
        Assert.True(_models.Get("local")!.IsPrimaryForRole);
    }

    [Fact]
    public void Restore_demotes_a_disabled_api_decision_primary_too()
    {
        var api = Create("api", ModelProvider.OpenRouter, ModelRole.Planner) with { IsPrimaryForRole = true, Status = ModelStatus.Disabled };

        _models.RestoreFrom([api]);

        Assert.False(_models.Get("api")!.IsPrimaryForRole);
    }

    [Fact]
    public void Restore_never_makes_an_api_decision_model_primary()
    {
        var api = Create("api", ModelProvider.DeepSeekApi, ModelRole.Planner) with { IsPrimaryForRole = true };
        var researcher = Create("research", ModelProvider.OpenRouter, ModelRole.Researcher) with { IsPrimaryForRole = true };
        var local = Create("local", ModelProvider.Ollama, ModelRole.Coder) with { IsPrimaryForRole = true };

        _models.RestoreFrom([api, researcher, local]);

        Assert.False(_models.Get("api")!.IsPrimaryForRole);
        Assert.True(_models.Get("research")!.IsPrimaryForRole);
        Assert.True(_models.Get("local")!.IsPrimaryForRole);
    }

    [Fact]
    public void Unknown_model_has_no_refusal_and_patch_returns_null()
    {
        Assert.Null(_models.ValidatePatch("missing", MakePrimary));
        Assert.Null(_models.ApplyPatch("missing", MakePrimary));
    }
}
