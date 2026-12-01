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
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046c: <c>GET /v1/assistant/orchestrator/overview</c> on an in-process Kestrel host (ephemeral port, temp data root, no provider contacted).</summary>
[Trait("Category", "Slow")]
public sealed class OrchestratorEndpointTests : IDisposable
{
    private const string Route = "/v1/assistant/orchestrator/overview";
    private const string GoalTitle = "Primo cliente <b>\"pagante\"</b>";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-orch-" + Guid.NewGuid().ToString("n"));

    public OrchestratorEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<(WebApplication App, Uri Address, Goal Goal, Activity Activity)> StartAsync()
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
        var goals = app.Services.GetRequiredService<GoalService>();
        var goal = goals.CreateGoal(new NewGoal(GoalTitle, 1));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Scrivi l'offerta"));
        var now = DateTimeOffset.UtcNow;
        var messages = app.Services.GetRequiredService<AgentMessageStore>();
        messages.Append(new AgentMessage(AgentMessageStore.NewId(), now, AgentIds.Assistant, "anthropic-api", AgentMessageKinds.Request, goal.Id, activity.Id, "act:z", "run-0000000000a1", null, "richiesta", "obiettivo 5 car."));
        messages.Append(new AgentMessage(AgentMessageStore.NewId(), now.AddSeconds(1), "anthropic-api", AgentIds.Assistant, AgentMessageKinds.Result, goal.Id, activity.Id, "act:z", "run-0000000000a1", AgentCertainty.Alta, "risultato", "risposta 7 car."));
        app.Services.GetRequiredService<ExecutionStore>().Insert(new ExecutionResult("run-0000000000a1", "anthropic-api", ExecutionStatus.Completed, "ok", 0.042m, null, null, null, ExecutionVerdict.Accepted, now));
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()), goal, activity);
    }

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

    [Fact]
    public async Task The_owner_gets_goal_step_executor_status_cost_and_certainty_from_the_stores()
    {
        var (app, address, goal, activity) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("truncated").GetBoolean());
        var listed = Assert.Single(json.RootElement.GetProperty("goals").EnumerateArray());
        Assert.Equal((goal.Id, GoalTitle, GoalStatuses.Active), (listed.GetProperty("id").GetString(), listed.GetProperty("title").GetString(), listed.GetProperty("status").GetString()));
        var step = Assert.Single(listed.GetProperty("steps").EnumerateArray());
        Assert.Equal(activity.Id, step.GetProperty("activity_id").GetString());
        Assert.Equal("anthropic-api", step.GetProperty("executor_id").GetString());
        Assert.Equal("Completed", step.GetProperty("run_status").GetString());
        Assert.Equal(0.042m, step.GetProperty("cost_eur").GetDecimal());
        Assert.Equal(AgentCertainty.Alta, step.GetProperty("certainty").GetString());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "wrong-token")]
    public async Task Without_a_valid_bearer_the_route_is_401_and_shows_nothing(bool bearer, string? token)
    {
        var (app, address, _, _) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, bearer, token: token);

        var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("pagante", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("self_initiative")]
    [InlineData("untrusted_content")]
    public async Task A_non_owner_origin_is_403_and_shows_nothing(string origin)
    {
        var (app, address, _, _) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address, origin: origin);

        var response = await client.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("pagante", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task The_route_is_read_only(string method)
    {
        var (app, address, _, _) = await StartAsync();
        await using var stop = app;
        using var client = Client(app, address);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), Route));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}
