using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;
using static Ryzhuk.Assistant.Tests.ModelProposalTestSupport;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// TASK-021: the REAL <see cref="RyzhukOsModelProfileGateway"/> over the real adapter client, with a fake HTTP handler. A profile is
/// forwarded (raw) only when the live answer is well formed; anything else degrades to the typed, raw-less copy, which is never written back.
/// </summary>
[Collection("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsModelProfileGatewayTests : IDisposable
{
    private const string BaseUrl = "http://127.0.0.1:8801/api/assistant-adapter/v1";
    private const string ModelId = "planner-model:latest";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-gateway-" + Guid.NewGuid().ToString("n"));
    private readonly RyzhukOsAdapterClient _client;
    private readonly RyzhukOsModelProfileGateway _gateway;
    private readonly LocalModelProfileCache _cache;
    private Func<HttpResponseMessage> _respond = () => throw new InvalidOperationException("no scripted answer");

    public RyzhukOsModelProfileGatewayTests()
    {
        Directory.CreateDirectory(_dataRoot);
        TestPeerToken.Write(Path.Combine(_dataRoot, "ryzhuk_os_peer.token"), "test-peer-token-021");
        var paths = new AssistantDataPaths(_dataRoot, Path.Combine(_dataRoot, "missions"));
        _client = new RyzhukOsAdapterClient(
            new RyzhukOsPeerTokenStore(paths),
            new RyzhukOsReachabilityTracker(new AssistantEventBus()),
            new HttpClient(new ScriptedHandler(() => _respond())) { Timeout = Timeout.InfiniteTimeSpan },
            timeProvider: null,
            baseUrl: BaseUrl);
        _cache = new LocalModelProfileCache(_client, paths);
        var approvals = new ApprovalsService(new ApprovalStore(paths), new AuditLedger(paths), new AssistantEventBus());
        var models = new ModelRegistry(new ModelStore(paths), new ModelProviderClient(), approvals, _cache);
        var model = models.ApplyCreate(new ModelCreateRequest { Id = ModelId, Provider = ModelProvider.Ollama, Role = ModelRole.Planner });
        models.ApplyPatch(model.Id, new ModelPatchRequest { IsPrimaryForRole = true });
        _gateway = new RyzhukOsModelProfileGateway(models, _cache, _client);
    }

    public void Dispose()
    {
        _client.Dispose();
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task A_well_formed_live_answer_gives_the_raw_profile_including_members_the_typed_record_does_not_model()
    {
        var profile = ProfileNode();
        profile["future_member"] = "kept";
        Answer(profile);

        var lookup = await LookupAsync();

        Assert.False(lookup.Stale);
        Assert.NotNull(lookup.Profile);
        Assert.NotNull(lookup.RawProfile);
        Assert.Equal("kept", lookup.RawProfile!["future_member"]!.GetValue<string>());
    }

    [Fact]
    public async Task More_than_the_allowed_number_of_profiles_is_not_forwarded_raw()
    {
        var profiles = Enumerable.Range(0, RyzhukOsModelProfileGateway.MaxProfiles + 1)
            .Select(i => (JsonNode?)(i == 0 ? ProfileNode() : ProfileNode("other-" + i)))
            .ToArray();
        Answer(profiles);

        var lookup = await LookupAsync();

        Assert.Null(lookup.RawProfile);
    }

    [Fact]
    public async Task A_profile_above_the_size_cap_is_not_forwarded_raw()
    {
        var profile = ProfileNode();
        profile["notes"] = new string('x', RyzhukOsModelProfileGateway.MaxProfileChars + 1);
        Answer(profile);

        var lookup = await LookupAsync();

        Assert.Null(lookup.RawProfile);
    }

    [Fact]
    public async Task A_reply_that_is_not_an_object_is_not_forwarded_raw()
    {
        _respond = () => Json("[]");

        var lookup = await LookupAsync();

        Assert.Null(lookup.RawProfile);
        Assert.Null(lookup.Profile);
    }

    [Fact]
    public async Task A_profile_that_is_not_an_object_is_not_forwarded_raw()
    {
        Answer(JsonValue.Create("not-a-profile"));

        var lookup = await LookupAsync();

        Assert.Null(lookup.RawProfile);
    }

    [Fact]
    public async Task A_profile_with_a_duplicate_member_is_not_forwarded_raw_and_does_not_throw()
    {
        var json = ProfileNode().ToJsonString();
        var duplicated = json.Replace("\"revision\":3", "\"revision\":3,\"revision\":4", StringComparison.Ordinal);
        Assert.NotEqual(json, duplicated);
        _respond = () => Json("{\"profiles\":[" + duplicated + "]}");

        var lookup = await LookupAsync();

        Assert.Null(lookup.RawProfile);
    }

    [Fact]
    public async Task When_Ryzhuk_OS_stops_answering_the_stale_copy_has_no_raw_profile()
    {
        Answer(ProfileNode());
        var warm = await _cache.GetAsync(CancellationToken.None);
        Assert.False(warm.Stale);
        _respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var lookup = await LookupAsync();

        Assert.True(lookup.Stale);
        Assert.NotNull(lookup.Profile);
        Assert.Null(lookup.RawProfile);
    }

    private async Task<ModelProfileLookup> LookupAsync() =>
        (await _gateway.LookupRolesAsync([ModelRole.Planner], CancellationToken.None))[0];

    private static JsonObject ProfileNode(string id = "planner-model") =>
        JsonSerializer.SerializeToNode(Profile(id, numCtx: 4096), RyzhukJson.Options)!.AsObject();

    private void Answer(params JsonNode?[] profiles)
    {
        var body = new JsonObject { ["profiles"] = new JsonArray(profiles) }.ToJsonString();
        _respond = () => Json(body);
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class ScriptedHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }
}
