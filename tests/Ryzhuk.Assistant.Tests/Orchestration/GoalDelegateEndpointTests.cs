using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046b: <c>POST /v1/assistant/goals/{goalId}/activities/{activityId}/delegate</c> on an in-process Kestrel host (ephemeral port, temp data root, fake providers: nothing is paid or contacted).</summary>
[Trait("Category", "Slow")]
public sealed class GoalDelegateEndpointTests : IDisposable
{
    private const string Goals = "/v1/assistant/goals";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-delegate-" + Guid.NewGuid().ToString("n"));

    public GoalDelegateEndpointTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private async Task<WebApplication> StartAsync()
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
                services.RemoveAll<ICodingTaskSubmitter>();
                services.AddSingleton<ICodingTaskSubmitter>(new FakeCodingTaskSubmitter());
                services.RemoveAll<IExecutorHttp>();
                services.AddSingleton<IExecutorHttp>(new FakeExecutorHttp());
            });
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication app, bool bearer = true, string? origin = "owner_command", string? token = null)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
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

    private static (string GoalId, string ActivityId) Seed(WebApplication app, string status = ActivityStatuses.Todo)
    {
        var goals = app.Services.GetRequiredService<GoalService>();
        var goal = goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pz", ["contratto firmato"]));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", NextAction: "Elenca tre fonti"));
        if (status != ActivityStatuses.Todo)
        {
            goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: status));
        }

        return (goal.Id, activity.Id);
    }

    private static string Delegate(string goalId, string activityId) => $"{Goals}/{goalId}/activities/{activityId}/delegate";

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string ActivityStatus(WebApplication app, string goalId, string activityId) =>
        app.Services.GetRequiredService<GoalService>().ListActivities(goalId).Single(a => a.Id == activityId).Status;

    private static int RegistryCount(WebApplication app, string goalId) =>
        app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Orchestration.AgentMessageStore>().Query(new(ProjectId: goalId)).Count;

    private static IReadOnlyList<AuditRecord> DelegateAudit(WebApplication app) =>
        app.Services.GetRequiredService<AuditLedger>().ReadAll().Where(r => r.Action.StartsWith("orchestrator.delegate", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task Owner_DelegatesATodoActivity_Returns200_AndAFreshInstallRefusesHonestly()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        foreach (var key in new[] { "outcome", "run_id", "executor_id", "status", "reason" })
        {
            Assert.True(body.TryGetProperty(key, out _), key);
        }

        Assert.Equal("ran", body.GetProperty("outcome").GetString());
        Assert.StartsWith("run-", body.GetProperty("run_id").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(body.GetProperty("status").GetString()!);
        // A fresh install has no executor ready (no key, no budget mode): the honest answer is an owner request (EXEC2a), and the activity stays todo.
        Assert.Equal(("ApprovalRequired", "owner_request"), (body.GetProperty("status").GetString(), body.GetProperty("reason").GetString()));
        Assert.Equal(ActivityStatuses.Todo, ActivityStatus(app, goalId, activityId));
        Assert.Equal("deny", DelegateAudit(app)[0].Outcome);
        Assert.Single(DelegateAudit(app));
    }

    [Fact]
    public async Task Replay_OfADoingActivity_Is409_AndRunsNothingMore()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app, ActivityStatuses.Doing);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("conflict", (await JsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(0, RegistryCount(app, goalId));
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }

    [Fact]
    public async Task DoneActivity_Is409()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app, ActivityStatuses.Done);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, RegistryCount(app, goalId));
    }

    [Theory]
    [InlineData("gol-xyz", "act-0123456789ab")]
    [InlineData("gol-0123456789ab", "act-XYZ")]
    [InlineData("gol-0123456789AB", "act-0123456789ab")]
    [InlineData("gol-0123456789ab", "act-0123456789ab%0A")]
    [InlineData("gol-0123456789ab", "..%2F..%2Fgoals")]
    [InlineData("gol-0123456789ab", "act-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public async Task MalformedIds_Are400_AndNothingRuns(string goalId, string activityId)
    {
        await using var app = await StartAsync();
        using var client = Client(app);

        using var response = await client.PostAsync($"{Goals}/{goalId}/activities/{activityId}/delegate", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<Ryzhuk.Assistant.Core.Orchestration.AgentMessageStore>().Query(new(Limit: 200)));
    }

    [Fact]
    public async Task UnknownGoal_UnknownActivity_AndActivityOfAnotherGoal_Are404()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);
        var (otherGoal, _) = Seed(app);

        using var unknownGoal = await client.PostAsync(Delegate("gol-ffffffffffff", activityId), null);
        using var unknownActivity = await client.PostAsync(Delegate(goalId, "act-ffffffffffff"), null);
        using var foreign = await client.PostAsync(Delegate(otherGoal, activityId), null);

        Assert.Equal(HttpStatusCode.NotFound, unknownGoal.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownActivity.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(ActivityStatuses.Todo, ActivityStatus(app, goalId, activityId));
        Assert.Equal(0, RegistryCount(app, goalId) + RegistryCount(app, otherGoal));
    }

    [Theory]
    [InlineData("untrusted_content")]
    [InlineData("self_initiative")]
    public async Task NonOwnerOrigin_Is403_AndNothingRuns(string origin)
    {
        await using var app = await StartAsync();
        var (goalId, activityId) = Seed(app);
        using var client = Client(app, origin: origin);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ActivityStatuses.Todo, ActivityStatus(app, goalId, activityId));
        Assert.Equal(0, RegistryCount(app, goalId));
        Assert.Contains(app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action == "goal.denied");
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "wrong-token")]
    public async Task WithoutOrWithWrongToken_Is401(bool bearer, string? token)
    {
        await using var app = await StartAsync();
        var (goalId, activityId) = Seed(app);
        using var client = Client(app, bearer: bearer, token: token);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, RegistryCount(app, goalId));
    }

    [Fact]
    public async Task EmergencyStop_RefusesTheDelegation_WithoutRunningAnything()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);
        using var engaged = await client.PostAsync("/v1/assistant/emergency-stop", null);
        Assert.Equal(HttpStatusCode.OK, engaged.StatusCode);

        using var response = await client.PostAsync(Delegate(goalId, activityId), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("emergency_stop_active", (await JsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(ActivityStatuses.Todo, ActivityStatus(app, goalId, activityId));
        Assert.Equal(0, RegistryCount(app, goalId));
        Assert.Equal("deny", Assert.Single(DelegateAudit(app)).Outcome);
    }

    [Fact]
    public async Task AGarbageBody_IsIgnored_NeverReadAndNeverEchoed()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app, ActivityStatuses.Done);
        using var content = new StringContent("{\"status\":\"BODY-SENTINEL-5521\"\0", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(Delegate(goalId, activityId), content);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain("BODY-SENTINEL-5521", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
