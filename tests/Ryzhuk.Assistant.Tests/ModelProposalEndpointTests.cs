using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.ModelProposals;
using Ryzhuk.Assistant.Core.Security;
using static Ryzhuk.Assistant.Tests.ModelProposalTestSupport;

namespace Ryzhuk.Assistant.Tests;

/// <summary>TASK-021: <c>/v1/assistant/model-proposals</c> on an in-process Kestrel host (ephemeral port, temp data root, fake gateway and probe).</summary>
[Trait("Category", "Slow")]
public sealed class ModelProposalEndpointTests : IDisposable
{
    private const string Root = "/v1/assistant/model-proposals";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-modelproposal-api-" + Guid.NewGuid().ToString("n"));
    private readonly FakeGateway _gateway = new();
    private readonly SwitchGate _gate = new();

    public ModelProposalEndpointTests()
    {
        Directory.CreateDirectory(_dataRoot);
        _gateway.Set(ModelRole.Planner, Profile("planner-model", numCtx: 4096));
        _gateway.Set(ModelRole.Coder, Profile("coder-model", numCtx: 8192));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("GET", Root, null)]
    [InlineData("GET", Root, "wrong-token")]
    [InlineData("POST", Root + "/planner/apply", null)]
    [InlineData("POST", Root + "/planner/apply", "wrong-token")]
    public async Task Without_a_valid_bearer_the_routes_are_401_and_nothing_is_stored_or_written(string method, string route, string? token)
    {
        await using var host = await StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, "owner_command");
        request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_gateway.Puts);
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
    }

    [Fact]
    public async Task Get_lists_every_role_and_changes_nothing()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.GetAsync(Root);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.StartsWith("sha256:", root.GetProperty("hardware_fingerprint").GetString(), StringComparison.Ordinal);
        var proposals = root.GetProperty("proposals");
        Assert.Equal(8, proposals.GetArrayLength());
        var planner = proposals.EnumerateArray().Single(p => p.GetProperty("role").GetString() == "planner");
        Assert.True(planner.GetProperty("applicable").GetBoolean());
        Assert.Equal("planner-model", planner.GetProperty("profile_id").GetString());
        Assert.Equal("4096", planner.GetProperty("current").GetProperty("num_ctx").GetString());
        var numCtx = planner.GetProperty("proposed").GetProperty("num_ctx");
        Assert.Equal(8192, numCtx.GetProperty("value").GetInt32());
        Assert.Equal("vram_8_to_16gib", numCtx.GetProperty("reason_code").GetString());
        Assert.False(numCtx.GetProperty("advisory").GetBoolean());
        Assert.True(planner.GetProperty("proposed").GetProperty("quantization").GetProperty("advisory").GetBoolean());
        Assert.True(planner.GetProperty("proposed").GetProperty("num_thread").GetProperty("advisory").GetBoolean());
        var coder = proposals.EnumerateArray().Single(p => p.GetProperty("role").GetString() == "coder");
        Assert.False(coder.GetProperty("applicable").GetBoolean());
        Assert.Equal("no_carried_change", coder.GetProperty("not_applicable_reason").GetString());
        Assert.Empty(_gateway.Puts);
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
    }

    [Fact]
    public async Task Nothing_is_applied_at_host_start_or_by_reading()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var first = await client.GetAsync(Root);
        using var second = await client.GetAsync(Root);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Empty(_gateway.Puts);
        Assert.False(Directory.Exists(Path.Combine(_dataRoot, "model_proposals")));
    }

    [Fact]
    public async Task Apply_answers_202_with_an_approval_and_writes_nothing_until_the_owner_approves()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Apply("planner", "owner_command"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var approvalId = document.RootElement.GetProperty("approval_id").GetString()!;
        var approvals = host.App.Services.GetRequiredService<ApprovalsService>();
        Assert.Equal(ApprovalState.Pending, approvals.Get(approvalId)!.State);
        Assert.Empty(_gateway.Puts);

        var result = await approvals.ApproveAsync(approvalId, null, null, CancellationToken.None);

        Assert.Equal(ApprovalActionOutcome.Approved, result.Outcome);
        var put = Assert.Single(_gateway.Puts);
        Assert.Equal("planner-model", put.ProfileId);
        Assert.Equal(8192, put.Body.GetProperty("generation").GetProperty("num_ctx").GetInt32());
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task Only_an_owner_command_may_request_an_application(string origin)
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Apply("planner", origin));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
        Assert.Empty(_gateway.Puts);
    }

    [Fact]
    public async Task An_unknown_role_is_404()
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Apply("Planner", "owner_command"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ModelProposalErrors.RoleUnknown, await ErrorOf(response));
    }

    [Theory]
    [InlineData("coder")]
    [InlineData("reviewer")]
    public async Task A_role_with_nothing_to_change_is_409_not_applicable(string role)
    {
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Apply(role, "owner_command"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ModelProposalErrors.NotApplicable, await ErrorOf(response));
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
    }

    [Fact]
    public async Task An_emergency_stop_makes_the_request_409_with_its_code()
    {
        _gate.Closed = "emergency_stop_active";
        await using var host = await StartAsync();
        using var client = host.Client();

        using var response = await client.SendAsync(host.Apply("planner", "owner_command"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("emergency_stop_active", await ErrorOf(response));
        Assert.Empty(host.App.Services.GetRequiredService<ApprovalsService>().ListAll());
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("error").GetString();
    }

    private async Task<TestHost> StartAsync()
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.AddSingleton<IModelProfileGateway>(_gateway);
                services.AddSingleton<ICodingTaskGate>(_gate);
                services.AddSingleton<IHardwareProbe>(new FakeProbe());
                services.AddSingleton<IHardwareProfileHost>(new FakeHost());
            });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var token = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        return new TestHost(app, new Uri(address), token);
    }

    private sealed class TestHost(WebApplication app, Uri baseAddress, string token) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;

        public Uri BaseAddress { get; } = baseAddress;

        public HttpClient Client()
        {
            var client = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        public HttpRequestMessage Apply(string role, string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{Root}/{role}/apply");
            request.Headers.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            request.Headers.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
            return request;
        }

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }
}
