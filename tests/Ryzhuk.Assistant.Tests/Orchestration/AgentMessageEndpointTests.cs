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
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046a: <c>GET /v1/assistant/agent-messages</c> on an in-process Kestrel host (ephemeral port, temp data root, no provider contacted).</summary>
[Trait("Category", "Slow")]
public sealed class AgentMessageEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/agent-messages";
    private static readonly DateTimeOffset Now = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-agentmsg-" + Guid.NewGuid().ToString("n"));

    public AgentMessageEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<(WebApplication App, Uri Address)> StartAsync()
    {
        var app = AssistantApiHost.Build(
            args: [],
            dataRootOverride: _dataRoot,
            portOverride: 0,
            configureServices: services =>
            {
                services.RemoveAll<ICodingAgentProviderAdapter>();
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available));
                services.AddSingleton<ICodingAgentProviderAdapter>(new FakeProviderAdapter(CodingAgentProvider.OpenAiCodex, CodingAgentAvailability.Missing));
                services.RemoveAll<IExecutorHttp>();
                services.AddSingleton<IExecutorHttp>(new FakeExecutorHttp());
            });
        await app.StartAsync();
        var store = app.Services.GetRequiredService<AgentMessageStore>();
        store.Append(Message("c1", "claude-code", "gol-aaaaaaaaaaaa", Now.AddMinutes(-2)));
        store.Append(Message("c2", "anthropic-api", "gol-bbbbbbbbbbbb", Now.AddMinutes(-1)));
        store.Append(Message("c3", "claude-code", "gol-bbbbbbbbbbbb", Now));
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()));
    }

    private static AgentMessage Message(string correlation, string recipient, string project, DateTimeOffset at) =>
        new(AgentMessageStore.NewId(), at, "assistant", recipient, AgentMessageKinds.Request, project, "act-aaaaaaaaaaaa", correlation, "run-000000000001", null, "riassumi", "obiettivo 8 car.");

    private static HttpClient Client(WebApplication app, Uri address, bool bearer = true, string? origin = "owner_command", string? token = null)
    {
        var client = new HttpClient { BaseAddress = address };
        if (bearer)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        }

        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
            client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        }

        return client;
    }

    private static async Task<List<JsonElement>> ItemsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return [.. json.RootElement.GetProperty("items").EnumerateArray().Select(e => e.Clone())];
    }

    [Fact]
    public async Task The_owner_gets_filtered_items_newest_first_in_snake_case()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var all = await ItemsAsync(await client.GetAsync(Route));
        var byProject = await ItemsAsync(await client.GetAsync(Route + "?project=gol-bbbbbbbbbbbb"));
        var byAgent = await ItemsAsync(await client.GetAsync(Route + "?agent=claude-code&limit=1"));
        var byCorrelation = await ItemsAsync(await client.GetAsync(Route + "?correlation=c1&activity=act-aaaaaaaaaaaa"));

        Assert.Equal(["c3", "c2", "c1"], all.Select(i => i.GetProperty("correlation_id").GetString()));
        Assert.Equal(["c3", "c2"], byProject.Select(i => i.GetProperty("correlation_id").GetString()));
        Assert.Equal(["c3"], byAgent.Select(i => i.GetProperty("correlation_id").GetString()));
        Assert.Equal(["c1"], byCorrelation.Select(i => i.GetProperty("correlation_id").GetString()));
        var first = all[0];
        Assert.Equal(["id", "created_at", "sender", "recipient", "kind", "project_id", "activity_id", "correlation_id", "run_id", "summary", "visibility"], first.EnumerateObject().Select(p => p.Name));
        Assert.StartsWith("amsg-", first.GetProperty("id").GetString(), StringComparison.Ordinal);
        // The host omits null fields: a request has no certainty.
        Assert.False(first.TryGetProperty("certainty", out _));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("201")]
    [InlineData("-1")]
    [InlineData("abc")]
    public async Task An_invalid_limit_is_400_with_a_code(string limit)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        using var response = await client.GetAsync(Route + "?limit=" + limit);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid_limit", json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_limit_boundaries_1_and_200_are_accepted()
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        Assert.Single(await ItemsAsync(await client.GetAsync(Route + "?limit=1")));
        Assert.Equal(3, (await ItemsAsync(await client.GetAsync(Route + "?limit=200"))).Count);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task A_non_owner_origin_is_403_and_sees_nothing(string origin)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, origin: origin);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("riassumi", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "wrong-token")]
    public async Task Without_a_valid_bearer_the_route_is_401(bool bearer, string? token)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, bearer: bearer, token: token);

        using var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task The_route_is_read_only(string method)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), Route) { Content = new StringContent("{}") });

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(3, app.Services.GetRequiredService<AgentMessageStore>().Query(new AgentMessageFilter()).Count);
    }

    [Theory]
    [InlineData("?project=%00")]
    [InlineData("?agent=%27%3B%20DROP%20TABLE%20agent_messages%3B--")]
    [InlineData("?correlation=%E6%97%A5%E6%9C%AC%E8%AA%9E")]
    public async Task Hostile_filter_values_give_an_empty_list_never_a_500(string query)
    {
        var (app, address) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        Assert.Empty(await ItemsAsync(await client.GetAsync(Route + query)));
        Assert.Equal(3, app.Services.GetRequiredService<AgentMessageStore>().Query(new AgentMessageFilter()).Count);
    }

    [Fact]
    public async Task The_host_wires_the_store_and_the_redactor_into_the_execution_service()
    {
        var (app, _) = await StartAsync();
        await using var stop = app;
        const string Goal = "Riassumi le novità del progetto";
        var package = new TaskPackage(ExecutorCapabilities.Research, Goal, "contesto", "un paragrafo", TaskBudget.Default, "testo libero");

        // No key is stored, so the executor is unavailable: a refused run, which still registers its request through the production wiring.
        var result = await app.Services.GetRequiredService<ExecutionService>().RunAsync(
            "anthropic-api", package, ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession), "corr-wiring", CancellationToken.None);

        Assert.Equal(ExecutionStatus.Refused, result.Status);
        var messages = app.Services.GetRequiredService<AgentMessageStore>().Query(new AgentMessageFilter(CorrelationId: "corr-wiring"));
        Assert.Equal(2, messages.Count);
        var request = messages.Single(m => m.Kind == AgentMessageKinds.Request);
        Assert.Equal(Goal, request.Summary);
    }
}
