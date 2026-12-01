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
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Security;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration;

/// <summary>TASK-046d: <c>POST /v1/assistant/goals/{goalId}/activities/{activityId}/verdict</c> on an in-process Kestrel host (hostile pass; the verdict semantics are in <see cref="OrchestratorVerdictTests"/>).</summary>
[Trait("Category", "Slow")]
public sealed class GoalVerdictEndpointTests : IDisposable
{
    private const string Sentinel = "BODY-SENTINEL-8834";

    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-verdict-" + Guid.NewGuid().ToString("n"));

    public GoalVerdictEndpointTests() => Directory.CreateDirectory(_dataRoot);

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
                services.RemoveAll<IExecutorHttp>();
                services.AddSingleton<IExecutorHttp>(new FakeExecutorHttp());
            });
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication app, bool bearer = true, string origin = "owner_command", string? token = null)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        if (bearer)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken());
        }

        client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginTypeHeader, origin);
        client.DefaultRequestHeaders.Add(ActionOriginHeaderParser.OriginChannelHeader, "local_cli");
        return client;
    }

    private static (string GoalId, string ActivityId) Seed(WebApplication app, string status = ActivityStatuses.Doing)
    {
        var goals = app.Services.GetRequiredService<GoalService>();
        var goal = goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pz", ["contratto firmato"]));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato"));
        goals.UpdateActivity(activity.Id, new ActivityUpdate(Status: status));
        return (goal.Id, activity.Id);
    }

    private static string Verdict(string goalId, string activityId) => $"/v1/assistant/goals/{goalId}/activities/{activityId}/verdict";

    private static StringContent Json(string json, string mediaType = "application/json") => new(json, Encoding.UTF8, mediaType);

    private static string ActivityStatus(WebApplication app, string goalId, string activityId) =>
        app.Services.GetRequiredService<GoalService>().ListActivities(goalId).Single(a => a.Id == activityId).Status;

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("error").GetString()!;
    }

    [Fact]
    public async Task UnknownRun_Is404_AndReplayStays404_ActivityStaysDoing()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);
        const string body = "{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"accepted\"}";

        using var first = await client.PostAsync(Verdict(goalId, activityId), Json(body));
        using var replay = await client.PostAsync(Verdict(goalId, activityId), Json(body));

        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, replay.StatusCode);
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
        Assert.Contains(app.Services.GetRequiredService<AuditLedger>().ReadAll(), r => r.Action.StartsWith("orchestrator.verdict", StringComparison.Ordinal) && r.Outcome == "deny");
    }

    [Fact]
    public async Task NotDoingActivity_Is409()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app, ActivityStatuses.Todo);

        using var response = await client.PostAsync(Verdict(goalId, activityId), Json("{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"rejected\"}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("conflict", await ErrorAsync(response));
        Assert.Equal(ActivityStatuses.Todo, ActivityStatus(app, goalId, activityId));
    }

    [Theory]
    [InlineData("{\"run_id\":\"run-ffffffffffff\",\"verdict\":", "application/json")] // broken JSON
    [InlineData("{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"maybe\"}", "application/json")] // not one of ours
    [InlineData("{\"run_id\":\"run-ffffffffffff\\u0000\",\"verdict\":\"accepted\"}", "application/json")] // NUL
    [InlineData("{\"run_id\":\"../" + Sentinel + "\",\"verdict\":\"accepted\"}", "application/json")]
    [InlineData("{\"verdict\":\"accepted\"}", "application/json")] // missing run id
    [InlineData("{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"accepted\"}", "application/json; charset=bogus")]
    [InlineData("null", "application/json")]
    public async Task HostileBodies_Are400_NeverEchoed_AndChangeNothing(string json, string mediaType)
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(json));
        content.Headers.TryAddWithoutValidation("Content-Type", mediaType);

        using var response = await client.PostAsync(Verdict(goalId, activityId), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(Sentinel, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }

    [Fact]
    public async Task TextPlainBody_Is415_AndChangesNothing()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);

        using var response = await client.PostAsync(Verdict(goalId, activityId), Json("{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"accepted\"}", "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }

    [Fact]
    public async Task OversizeBody_Is413()
    {
        await using var app = await StartAsync();
        using var client = Client(app);
        var (goalId, activityId) = Seed(app);

        using var response = await client.PostAsync(Verdict(goalId, activityId), Json("{\"run_id\":\"" + new string('a', 70 * 1024) + "\",\"verdict\":\"accepted\"}"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "wrong-token")]
    public async Task WithoutOrWithWrongToken_Is401_AndNoTokenInTheAnswer(bool bearer, string? token)
    {
        await using var app = await StartAsync();
        var (goalId, activityId) = Seed(app);
        var real = app.Services.GetRequiredService<OwnerTokenStore>().EnsureToken();
        using var client = Client(app, bearer: bearer, token: token);

        using var response = await client.PostAsync(Verdict(goalId, activityId), Json("{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"accepted\"}"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(real, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }

    [Fact]
    public async Task NonOwner_Is403_AndEmergencyStop_Is409()
    {
        await using var app = await StartAsync();
        var (goalId, activityId) = Seed(app);
        using var stranger = Client(app, origin: "untrusted_content");
        using var owner = Client(app);
        const string body = "{\"run_id\":\"run-ffffffffffff\",\"verdict\":\"accepted\"}";

        using var forbidden = await stranger.PostAsync(Verdict(goalId, activityId), Json(body));
        using var engaged = await owner.PostAsync("/v1/assistant/emergency-stop", null);
        using var stopped = await owner.PostAsync(Verdict(goalId, activityId), Json(body));

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.OK, engaged.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stopped.StatusCode);
        Assert.Equal("emergency_stop_active", await ErrorAsync(stopped));
        Assert.Equal(ActivityStatuses.Doing, ActivityStatus(app, goalId, activityId));
    }
}
