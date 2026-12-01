using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Security;

namespace Ryzhuk.Assistant.Tests.Executors;

/// <summary>
/// EXEC1a: <c>GET /v1/assistant/executors</c> and the "Esecutori" panel section on an in-process Kestrel host (ephemeral port, temp data
/// root). Real registry and credential store; no provider is ever contacted (the list only reads availability and the run ledger).
/// </summary>
[Trait("Category", "Slow")]
public sealed class ExecutorsEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/executors";
    private const string Sentinel = "sk-ant-ENDPOINT-SENTINEL-93ac1e77";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-executors-" + Guid.NewGuid().ToString("n"));

    public ExecutorsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private readonly FakeExecutorHttp _http = new();

    /// <summary>
    /// The host with the two coding-agent adapters and the provider HTTP replaced by fakes, so no claude/codex probe starts and no
    /// request leaves the machine; everything else (registry, policy gate, budget, approvals) is the real production wiring.
    /// </summary>
    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = BuildHost();
        await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private WebApplication BuildHost() => AssistantApiHost.Build(
        args: [],
        dataRootOverride: _dataRoot,
        portOverride: 0,
        configureServices: services =>
        {
            services.RemoveAll<ICodingAgentProviderAdapter>();
            services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available));
            services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Missing));
            services.RemoveAll<IExecutorHttp>();
            services.AddSingleton<IExecutorHttp>(_http);
        });

    private static HttpClient Client(WebApplication app, Uri address, bool bearer = true, string? origin = "owner_command")
    {
        var client = new HttpClient { BaseAddress = address };
        if (bearer)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    [Fact]
    public async Task The_owner_lists_every_executor_with_availability_reason_and_cost_and_no_secret()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        app.Services.GetRequiredService<InfrastructureCredentialStore>().Set("anthropic.token", Sentinel);
        using var client = Client(app, address);

        var response = await client.GetAsync(Route);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Sentinel, text, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(text);
        var executors = json.RootElement.GetProperty("executors").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!);
        Assert.Equal(["ryzhuk-os", "claude-code", "codex-cli", "anthropic-api", "openai-api"], executors.Keys);
        Assert.True(executors["anthropic-api"].GetProperty("is_available").GetBoolean());
        var openAi = executors["openai-api"];
        Assert.False(openAi.GetProperty("is_available").GetBoolean());
        Assert.Equal("chiave mancante", openAi.GetProperty("reason").GetString());
        Assert.Equal(0m, openAi.GetProperty("cost_to_date_eur").GetDecimal());
        Assert.Equal("per_use", openAi.GetProperty("cost_model").GetString());
        Assert.Equal("subscription", executors["claude-code"].GetProperty("cost_model").GetString());
        Assert.Contains("code", executors["claude-code"].GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task The_owner_pins_an_order_and_excludes_an_executor_and_the_list_shows_both()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var pin = await client.PutAsync(Route + "/rules", new StringContent("""{"capability":"research","order":["anthropic-api","ryzhuk-os"]}""", System.Text.Encoding.UTF8, "application/json"));
        var exclude = await client.PutAsync(Route + "/rules", new StringContent("""{"exclude":{"id":"openai-api","excluded":true}}""", System.Text.Encoding.UTF8, "application/json"));
        using var json = JsonDocument.Parse(await client.GetStringAsync(Route));

        Assert.Equal(HttpStatusCode.NoContent, pin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, exclude.StatusCode);
        var rules = json.RootElement.GetProperty("rules");
        Assert.Equal(["anthropic-api", "ryzhuk-os"], rules.GetProperty("pinned").GetProperty("research").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["openai-api"], rules.GetProperty("excluded").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("stats").ValueKind);
        Assert.Equal(2, app.Services.GetRequiredService<AuditLedger>().ReadAll().Count(r => r.Action == "executor.rules"));
    }

    [Theory]
    [InlineData("""{"capability":"research","order":["not-an-executor"]}""")]
    [InlineData("""{"order":["ryzhuk-os"]}""")]
    [InlineData("""{"exclude":{"id":"../etc","excluded":true}}""")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task Hostile_rules_bodies_are_400_and_change_nothing(string body)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var response = await client.PutAsync(Route + "/rules", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<ExecutionStore>().ExcludedExecutors());
        Assert.Empty(app.Services.GetRequiredService<ExecutionStore>().PinnedOrder(ExecutorCapabilities.Research));
    }

    [Fact]
    public async Task Rules_need_the_bearer_the_owner_origin_and_a_bounded_json_body()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var anonymous = Client(app, address, bearer: false);
        using var foreign = Client(app, address, origin: "self_initiative");
        using var owner = Client(app, address);
        const string Body = """{"exclude":{"id":"openai-api","excluded":true}}""";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync(Route + "/rules", new StringContent(Body, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await foreign.PutAsync(Route + "/rules", new StringContent(Body, System.Text.Encoding.UTF8, "application/json"))).StatusCode);
        Assert.True((await owner.PutAsync(Route + "/rules", new StringContent(Body, System.Text.Encoding.UTF8, "text/plain"))).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType);
        Assert.True((await owner.PutAsync(Route + "/rules", new StringContent(new string('x', 20_000), System.Text.Encoding.UTF8, "application/json"))).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge);
        Assert.Empty(app.Services.GetRequiredService<ExecutionStore>().ExcludedExecutors());
    }

    [Fact]
    public async Task A_request_without_the_bearer_token_is_unauthorized()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, bearer: false);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Route)).StatusCode);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task A_non_owner_origin_is_forbidden_and_sees_nothing(string origin)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        app.Services.GetRequiredService<InfrastructureCredentialStore>().Set("anthropic.token", Sentinel);
        using var client = Client(app, address, origin: origin);

        var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("anthropic-api", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_origin_header_is_refused()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, origin: null);

        Assert.True((await client.GetAsync(Route)).StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task The_endpoint_is_read_only(string method)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), Route) { Content = new StringContent("{}") });

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task The_registry_in_the_host_wires_the_five_executors_and_the_service()
    {
        var (app, _) = await StartAsync();
        await using var stop = app;

        var registry = app.Services.GetRequiredService<ExecutorRegistry>();

        Assert.Equal(["ryzhuk-os", "claude-code", "codex-cli", "anthropic-api", "openai-api"], registry.All.Select(e => e.Id));
        Assert.NotNull(app.Services.GetRequiredService<ExecutionService>());
        // Codex has no sandboxed runner yet: never offered, whatever is on the PATH.
        Assert.False((await registry.Find("codex-cli")!.GetAvailabilityAsync(CancellationToken.None)).IsAvailable);
    }

    [Fact]
    public async Task The_executors_are_not_probed_for_real_and_claude_code_comes_from_the_fake_adapter()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        using var json = JsonDocument.Parse(await client.GetStringAsync(Route));

        var claude = json.RootElement.GetProperty("executors").EnumerateArray().Single(e => e.GetProperty("id").GetString() == "claude-code");
        Assert.True(claude.GetProperty("is_available").GetBoolean());
        Assert.Equal(["code"], claude.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task The_real_policy_gate_with_the_default_configuration_decides_each_executor_the_documented_way()
    {
        var (app, _) = await StartAsync();
        await using var stop = app;
        var gate = app.Services.GetRequiredService<IExecutorPolicyGate>();
        var registry = app.Services.GetRequiredService<ExecutorRegistry>();
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

        var outcomes = registry.All.ToDictionary(e => e.Id, e => gate.Evaluate(owner, e).Decision);

        // Default configuration, owner order: the policy engine lets every executor through (model_route, network_access, repo_write); what
        // asks the owner before the first paid call is the spend limit (next test), not the policy. Pinned so a change of the default matrix is seen.
        Assert.All(outcomes, pair => Assert.True(pair.Value == PolicyOutcome.Allow, $"{pair.Key}: {pair.Value}"));
        Assert.Equal(["ryzhuk-os", "claude-code", "codex-cli", "anthropic-api", "openai-api"], outcomes.Keys);

        // An order that is not the owner's never gets a plain Allow for any executor.
        var initiative = new ActionOrigin { Type = ActionOriginType.SelfInitiative };
        var untrusted = new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "test" };
        Assert.All(registry.All, e => Assert.NotEqual(PolicyOutcome.Allow, gate.Evaluate(initiative, e).Decision));
        Assert.All(registry.All, e => Assert.NotEqual(PolicyOutcome.Allow, gate.Evaluate(untrusted, e).Decision));
    }

    [Fact]
    public async Task A_paid_run_through_the_real_host_asks_the_owner_before_any_provider_call_and_runs_once_when_approved()
    {
        var (app, _) = await StartAsync();
        await using var stop = app;
        app.Services.GetRequiredService<InfrastructureCredentialStore>().Set("anthropic.token", Sentinel);
        var service = app.Services.GetRequiredService<ExecutionService>();
        var owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        var package = new TaskPackage(ExecutorCapabilities.Writing, "scrivi una nota", "", "breve", TaskBudget.Default, "testo");

        var first = await service.RunAsync("anthropic-api", package, owner, "corr-host", CancellationToken.None);

        Assert.Equal(ExecutionStatus.ApprovalRequired, first.Status);
        Assert.Empty(_http.Requests);
        var approvals = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Approvals.ApprovalsService>();
        await approvals.ApproveAsync(first.ApprovalId!, null, null, CancellationToken.None);
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task The_executor_run_approval_handler_exists_right_after_the_host_is_built_without_any_request()
    {
        // Nothing resolves ExecutionService here: only the host's own startup can have registered the handler (a restart with a pending approval).
        await using var app = BuildHost();
        var approvals = app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Approvals.ApprovalsService>();
        var pending = approvals.Enqueue(ApprovalKind.Cost, "executor-restart-probe", "", "owner", "probe", ExecutionService.ApprovalActionKind, "{}", snapshotRequired: false);

        await approvals.ApproveAsync(pending.Id, null, null, CancellationToken.None);

        Assert.Contains(
            app.Services.GetRequiredService<AuditLedger>().ReadAll(),
            r => r.Action == "executor.run" && r.Reason == "invalid_request" && r.Detail.Contains(pending.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_panel_page_has_the_Esecutori_section_and_no_secret()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        app.Services.GetRequiredService<InfrastructureCredentialStore>().Set("anthropic.token", Sentinel);
        using var client = Client(app, address, bearer: false, origin: null);

        var html = await client.GetStringAsync("/assistant");

        Assert.Contains("id=\"executors\"", html, StringComparison.Ordinal);
        Assert.Contains("Esecutori", html, StringComparison.Ordinal);
        Assert.Contains("/v1/assistant/executors", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, html, StringComparison.Ordinal);
        Assert.DoesNotContain("/*EXECUTORS_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!--EXECUTORS_", html, StringComparison.Ordinal);
    }
}
