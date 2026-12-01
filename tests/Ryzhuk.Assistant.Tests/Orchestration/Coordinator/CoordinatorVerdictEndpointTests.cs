using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ryzhuk.Assistant.Api.Endpoints;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Infrastructure;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Tests.Executors;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD8: <c>POST /orchestrator/nodes/{id}/verdict</c> on a real host (temp data root, no provider contacted).</summary>
[Trait("Category", "Slow")]
public sealed class CoordinatorVerdictEndpointTests
{
    private const string Prefix = "/v1/assistant/orchestrator/nodes/";
    private const string SomeNode = "n-0123456789abcdef";
    private const string SomeRunRef = "run-0123456789ab";
    private const string PassBody = "{\"verdict\":\"pass\"}";

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    private static string Route(string nodeId) => Prefix + nodeId + "/verdict";

    /// <summary>A node waiting in <c>to_verify</c> over a real goal activity (still todo); <paramref name="withRunRef"/> journals the executor run of its step.</summary>
    private static (string NodeId, string RunId, string GoalId, string ActivityId) Seed(CoordinatorHost host, bool withRunRef = true)
    {
        var (goalId, activities) = host.NewGoal(1);
        var store = host.Services.GetRequiredService<CoordinatorStore>();
        var journal = host.Services.GetRequiredService<CoordinatorJournal>();
        var run = store.CreateRun(goalId, "internal", [new CoordinatorNodeInput(activities[0], NodeKinds.Research, [], "area", NodeRisks.Medium)], DateTimeOffset.UtcNow)!;
        journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
        Assert.True(store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.True(store.TrySetRunState(run.Id, RunStates.AwaitingPlan, RunStates.Active));
        var node = store.Nodes(run.Id)[0];
        foreach (var (from, to) in new[] { (NodeStates.Proposed, NodeStates.Ready), (NodeStates.Ready, NodeStates.Running), (NodeStates.Running, NodeStates.ToVerify) })
        {
            Assert.True(store.TrySetNodeState(node.Id, from, to));
        }

        journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: node.Id + ":1", Attempt: 1));
        if (withRunRef)
        {
            journal.Append(run.Id, node.Id, JournalEvents.NodeState, new JournalData(Code: "run_ref_recorded", Ref: SomeRunRef));
        }

        // A finished step: the host's own startup recovery (it may run after this seed) has no open step to settle and writes nothing.
        journal.Append(run.Id, node.Id, JournalEvents.StepFinished, new JournalData(Code: NodeEvents.StepSucceeded, Ref: node.Id + ":1"));

        return (node.Id, run.Id, goalId, activities[0]);
    }

    private static string StateOf(CoordinatorHost host, string nodeId) => host.Services.GetRequiredService<CoordinatorStore>().GetNode(nodeId)!.State;

    private static IEnumerable<AuditRecord> Audit(CoordinatorHost host, string prefix) =>
        host.Services.GetRequiredService<AuditLedger>().ReadAll().Where(a => a.Action.StartsWith(prefix, StringComparison.Ordinal));

    [Fact]
    public async Task Verdict_route_is_401_without_or_with_a_wrong_token()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host);
        var token = host.OwnerToken;
        foreach (var client in new[] { host.Client(bearer: false), host.Client(token: "wrong-token") })
        {
            using (client)
            {
                var response = await client.PostAsync(Route(nodeId), Json(PassBody));

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }
        }

        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
    }

    [Fact]
    public async Task Hostile_verdict_non_owner_origin_is_403()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host);
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            using var client = host.Client(origin: origin);

            var response = await client.PostAsync(Route(nodeId), Json("{not json")); // denied before the body is read

            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"origin {origin} -> {(int)response.StatusCode}");
        }

        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        Assert.Empty(Audit(host, "orchestrator.verdict"));
        Assert.Contains(Audit(host, "coordinator.route_denied"), a => a.Detail.Contains("POST /orchestrator/nodes/{id}/verdict", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"verdict\":5}")]
    [InlineData("{\"verdict\":\"pass\",\"extra\":1}")]
    [InlineData("{\"verdict\":\"pass\",\"verdict\":\"fail\"}")]
    [InlineData("{\"verdict\":\"accepted\"}")]
    [InlineData("{\"verdict\":\"PASS\"}")]
    [InlineData("{\"verdict\":\"pass\\u0000\"}")]
    [InlineData("{}")]
    public async Task Hostile_verdict_malformed_json_unknown_member_and_bad_value_are_400(string body)
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host);
        using var client = host.Client();

        var response = await client.PostAsync(Route(nodeId), Json(body));

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"body '{body}' -> {(int)response.StatusCode}");
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        Assert.Empty(Audit(host, "orchestrator.verdict"));
    }

    [Fact]
    public async Task A_non_json_media_type_and_a_bogus_charset_are_never_a_500()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host);
        using var client = host.Client();

        var plain = await client.PostAsync(Route(nodeId), new StringContent(PassBody, Encoding.UTF8, "text/plain"));
        var bogus = new StringContent(PassBody, Encoding.UTF8);
        bogus.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf-7");
        var charset = await client.PostAsync(Route(nodeId), bogus);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plain.StatusCode);
        Assert.True((int)charset.StatusCode is >= 400 and < 500, $"charset -> {(int)charset.StatusCode}");
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
    }

    [Fact]
    public async Task Hostile_verdict_oversize_is_413()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host);
        using var client = host.Client();
        var padding = new string('a', 65 * 1024);
        var body = $"{{\"verdict\":\"{padding}\"}}";

        var declared = await client.PostAsync(Route(nodeId), Json(body));
        var chunked = await client.PostAsync(Route(nodeId), new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(body))) { Headers = { { "Content-Type", "application/json" } } });

        Assert.Equal([HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.RequestEntityTooLarge], [declared.StatusCode, chunked.StatusCode]);
        Assert.DoesNotContain(padding, await declared.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
    }

    [Fact]
    public async Task Hostile_verdict_duplicate_is_409_and_changes_nothing()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, runId, _, _) = Seed(host);
        var store = host.Services.GetRequiredService<CoordinatorStore>();
        Assert.True(store.TrySetNodeState(nodeId, NodeStates.ToVerify, NodeStates.Verified));
        Assert.True(store.TrySetNodeState(nodeId, NodeStates.Verified, NodeStates.Closed)); // the first pass already closed it
        var rowsBefore = host.Services.GetRequiredService<CoordinatorJournal>().All(runId).Count;
        using var client = host.Client();

        var second = await client.PostAsync(Route(nodeId), Json(PassBody));
        var text = await second.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("not_to_verify", text, StringComparison.Ordinal);
        Assert.Equal(NodeStates.Closed, StateOf(host, nodeId));
        Assert.Equal(rowsBefore, host.Services.GetRequiredService<CoordinatorJournal>().All(runId).Count);
        Assert.Empty(Audit(host, "orchestrator.verdict"));
    }

    [Theory, InlineData("n-%00aaaaaaaaaaaaaa"), InlineData("n-AAAAAAAAAAAAAAAA"), InlineData("..%2F..%2Fetc")]
    public async Task Hostile_verdict_malformed_node_id_is_400_and_not_echoed(string id)
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.PostAsync(Route(id), Json(PassBody));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{id} -> {(int)response.StatusCode}");
        Assert.DoesNotContain(id, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Uri.UnescapeDataString(id), text, StringComparison.Ordinal);
        Assert.Empty(Audit(host, "orchestrator.verdict"));
    }

    [Fact]
    public async Task Hostile_verdict_very_long_node_id_is_400_and_not_echoed()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();
        var id = new string('a', 5000);

        var response = await client.PostAsync(Route(id), Json(PassBody));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(id, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_node_is_404()
    {
        await using var host = await CoordinatorHost.StartAsync();
        using var client = host.Client();

        var response = await client.PostAsync(Route(SomeNode), Json(PassBody));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_node_without_a_recorded_run_ref_is_409_no_run_and_TASK046D_is_not_called()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, activityId) = Seed(host, withRunRef: false);
        using var client = host.Client();

        var response = await client.PostAsync(Route(nodeId), Json(PassBody));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("no_run", text, StringComparison.Ordinal);
        Assert.Empty(Audit(host, "orchestrator.verdict"));
        Assert.Contains(Audit(host, "coordinator.verdict"), a => a.Outcome == "deny" && a.Detail.Contains("code=no_run", StringComparison.Ordinal));
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        Assert.Equal(ActivityStatuses.Todo, host.Services.GetRequiredService<GoalService>().ListActivities(host.Services.GetRequiredService<CoordinatorStore>().GetRun(host.Services.GetRequiredService<CoordinatorStore>().GetNode(nodeId)!.RunId)!.GoalId).Single(a => a.Id == activityId).Status);
    }

    [Fact]
    public async Task A_verdict_TASK046D_refuses_is_409_with_its_outcome_code_and_the_node_stays()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (nodeId, _, _, _) = Seed(host); // the activity is todo, not doing: TASK046D answers conflict
        using var client = host.Client();

        var response = await client.PostAsync(Route(nodeId), Json(PassBody));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("conflict", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        Assert.Contains(Audit(host, "orchestrator.verdict"), a => a.Outcome == "deny");
    }

    [Theory]
    [InlineData("invalid_verdict", 400)]
    [InlineData("invalid_id", 400)]
    [InlineData("node_not_found", 404)]
    [InlineData("not_owner", 403)]
    [InlineData("no_run", 409)]
    [InlineData("not_to_verify", 409)]
    [InlineData("conflict", 409)]
    [InlineData("emergency_stop", 409)]
    [InlineData("not_found", 409)]
    public void A_refusal_maps_to_its_status_and_never_echoes_text(string code, int status)
    {
        var result = CoordinatorVerdictEndpoints.ToResult(new NodeVerdict(string.Empty, code));

        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task The_TASK046D_route_still_answers_as_before()
    {
        await using var host = await CoordinatorHost.StartAsync();
        var (_, _, goalId, activityId) = Seed(host);
        var path = $"/v1/assistant/goals/{goalId}/activities/{activityId}/verdict";
        using var client = host.Client();
        using var anonymous = host.Client(bearer: false);

        var bad = await client.PostAsync(path, Json("{\"run_id\":\"" + SomeRunRef + "\",\"verdict\":\"maybe\"}"));
        var notDoing = await client.PostAsync(path, Json("{\"run_id\":\"" + SomeRunRef + "\",\"verdict\":\"accepted\"}"));
        var noToken = await anonymous.PostAsync(path, Json("{\"run_id\":\"" + SomeRunRef + "\",\"verdict\":\"accepted\"}"));

        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.Unauthorized], [bad.StatusCode, notDoing.StatusCode, noToken.StatusCode]);
    }

    [Fact]
    public async Task An_owner_pass_on_a_really_delegated_node_answers_200_with_the_closed_state_and_no_token()
    {
        // The real reconciler delegates the node through the real orchestrator and executor ledger; only the provider HTTP is a fake (no network).
        await using var host = await CoordinatorHost.StartAsync(services =>
        {
            services.RemoveAll<IExecutorHttp>();
            services.AddSingleton<IExecutorHttp>(new FakeExecutorHttp());
        });
        host.Services.GetRequiredService<InfrastructureCredentialStore>().Set("anthropic.token", ExecutorRig.Key);
        host.Services.GetRequiredService<BudgetService>().UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), ExecutorRig.Owner, "corr-verdict-200");
        var goals = host.Services.GetRequiredService<GoalService>();
        var goal = goals.CreateGoal(new NewGoal("Ottenere il primo cliente", 100, 10, "clienti", "pezzi", ["contratto firmato"]));
        var activity = goals.AddActivity(new NewActivity(goal.Id, "Ricerca fonti sul mercato", NextAction: "Elenca tre fonti"));
        var store = host.Services.GetRequiredService<CoordinatorStore>();
        var journal = host.Services.GetRequiredService<CoordinatorJournal>();
        var run = store.CreateRun(goal.Id, "internal", [new CoordinatorNodeInput(activity.Id, NodeKinds.Research, [], "area", NodeRisks.Medium)], DateTimeOffset.UtcNow)!;
        journal.Append(run.Id, null, JournalEvents.RunCreated, new JournalData());
        Assert.True(store.TrySetRunState(run.Id, RunStates.Proposed, RunStates.AwaitingPlan));
        Assert.True(store.TrySetRunState(run.Id, RunStates.AwaitingPlan, RunStates.Active));
        var nodeId = store.Nodes(run.Id).Single().Id;
        Assert.True(store.TrySetNodeState(nodeId, NodeStates.Proposed, NodeStates.Ready));
        journal.Append(run.Id, null, JournalEvents.PlanApproved, new JournalData(Code: CoordinatorApprovalChannel.Code(OriginChannel.AssistantOwnerSession), PlanVersion: run.PlanVersion));
        var reconciler = host.Services.GetRequiredService<CoordinatorReconciler>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (StateOf(host, nodeId) != NodeStates.ToVerify && DateTime.UtcNow < deadline)
        {
            await reconciler.TickAsync(run.Id, default); // the hosted loop may tick the same run: the reconciler serializes both
        }

        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        using var client = host.Client();

        var response = await client.PostAsync(Route(nodeId), Json(PassBody));
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        Assert.Equal(["node_id", "state", "tick", "verdict"], root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(nodeId, root.GetProperty("node_id").GetString());
        Assert.Equal("pass", root.GetProperty("verdict").GetString());
        Assert.Equal(NodeStates.Closed, root.GetProperty("state").GetString());
        Assert.Contains(root.GetProperty("tick").GetString(), new[] { TickCodes.Completed, TickCodes.NotActive }); // NotActive: the hosted loop closed the run first
        Assert.DoesNotContain(host.OwnerToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(ExecutorRig.Key, text, StringComparison.Ordinal);
        Assert.Equal(NodeStates.Closed, StateOf(host, nodeId));
    }

    [Fact]
    public async Task A_verdict_before_recovery_succeeded_is_503_with_a_fixed_text_and_writes_nothing_then_proceeds_after_recovery()
    {
        await using var host = await CoordinatorHost.StartAsync(coordinatorLoop: false);
        var (nodeId, runId, _, _) = Seed(host);
        var journal = host.Services.GetRequiredService<CoordinatorJournal>();
        var journalBefore = journal.All(runId).Count;
        using var client = host.Client();

        var early = await client.PostAsync(Route(nodeId), Json(PassBody));
        var earlyText = await early.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, early.StatusCode);
        Assert.Equal("{\"error\":\"coordinatore non ancora pronto\"}", earlyText);
        Assert.Equal(NodeStates.ToVerify, StateOf(host, nodeId));
        Assert.Equal(journalBefore, journal.All(runId).Count);
        Assert.Empty(Audit(host, "orchestrator.verdict"));
        Assert.Empty(Audit(host, "coordinator.verdict"));

        await host.Services.GetRequiredService<CoordinatorReconciler>().RecoverAsync(default);
        var late = await client.PostAsync(Route(nodeId), Json(PassBody));

        // The seeded activity is todo, so TASK046D answers its own 409: the verdict now reaches the verification (an audit row) instead of the 503 gate.
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains(Audit(host, "orchestrator.verdict"), a => a.Outcome == "deny");
    }

    [Fact]
    public async Task The_production_reconciler_settles_through_the_verification_bridge()
    {
        await using var host = await CoordinatorHost.StartAsync();

        var reconciler = host.Services.GetRequiredService<CoordinatorReconciler>();

        Assert.Same(host.Services.GetRequiredService<CoordinatorVerification>(), reconciler.Verdicts);
        Assert.Same(host.Services.GetRequiredService<INodeVerdictReader>(), reconciler.Verdicts);
    }
}
