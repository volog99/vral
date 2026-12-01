using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>TASK-047a3: <c>/v1/assistant/opportunity-experiments*</c> on an in-process Kestrel host built like production (real goals, opportunities, memory, failure memory, owner rules).</summary>
[Trait("Category", "Slow")]
public sealed class OpportunityExperimentsEndpointsTests : IDisposable
{
    private const string Route = "/v1/assistant/opportunity-experiments";
    private const string Rules = "/v1/assistant/owner-rules";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-experiments-api-" + Guid.NewGuid().ToString("n"));

    public OpportunityExperimentsEndpointsTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        TestDirectories.DeleteRecursive(_dataRoot);
        TestDirectories.DeleteRecursive(_dataRoot + "-work");
    }

    private static (string GoalId, string OppId) Seed(OwnerApiHost host)
    {
        var goal = host.Services.GetRequiredService<GoalService>().CreateGoal(new NewGoal("Mac Studio", 4000, 0, "EUR", "EUR"));
        var opp = host.Services.GetRequiredService<OpportunityService>().Create(new OpportunityInput(
            "digital_products", "Template di prova", ["https://a.example.com/x", "https://b.example.org/y"], 0, 500, 0.5, 1, 30, 0.5, 0.5));
        return (goal.Id, opp.Id);
    }

    private static object Proposal(string goalId, string oppId, double budget = 100, DateTimeOffset? deadline = null) => new
    {
        goal_id = goalId,
        opportunity_id = oppId,
        hypothesis = "Il template si vende",
        metric = "EUR incassati",
        target = 500,
        budget_eur = budget,
        deadline = deadline ?? DateTimeOffset.UtcNow.AddDays(20),
        stop_conditions = new[] { "Nessuna vendita dopo 10 contatti" },
        plan = new object[]
        {
            new { description = "Preparare il template", executor_kind = "coding_cli", budget_eur = 0, success_check = "Compila", action_kind = "none" },
            new { description = "Pagare l'inserzione", executor_kind = "manual", budget_eur = 40, success_check = "Online", action_kind = "spend" },
            new { description = "Scrivere al primo cliente", executor_kind = "gateway", budget_eur = 0, success_check = "Risposta", action_kind = "contact" },
        },
    };

    private static object Act(int step, string kind, double amount, string reason = "Motivo") => new { step_index = step, action_kind = kind, amount_eur = amount, reason, expected_benefit = "Beneficio" };

    [Fact]
    public async Task Origins_and_auth_gate_every_route_and_nothing_changes()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (goal, opp) = Seed(host);
        var (status, created) = await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp), "self_initiative");
        Assert.Equal(201, status);
        var id = created.GetProperty("id").GetString();
        await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/approve");
        var (_, act) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(2, "contact", 0), "self_initiative");
        var actionId = act.GetProperty("id").GetString();

        var routes = new (HttpMethod Method, string Path, object? Body, bool AssistantAllowed)[]
        {
            (HttpMethod.Get, Route, null, false),
            (HttpMethod.Get, $"{Route}/{id}", null, false),
            (HttpMethod.Get, $"{Route}/{id}/history", null, false),
            (HttpMethod.Get, $"{Route}/{id}/actions", null, false),
            (HttpMethod.Get, $"{Route}/actions/pending", null, false),
            (HttpMethod.Post, Route, Proposal(goal, opp), true),
            (HttpMethod.Post, $"{Route}/{id}/approve", null, false),
            (HttpMethod.Post, $"{Route}/{id}/reject", null, false),
            (HttpMethod.Post, $"{Route}/{id}/actions", Act(2, "contact", 0, "Altro"), true),
            (HttpMethod.Post, $"{Route}/{id}/result", new { actual_value = 10 }, false),
            (HttpMethod.Post, $"{Route}/{id}/close", new { decision = "kill" }, false),
            (HttpMethod.Post, $"{Route}/actions/{actionId}/approve", null, false),
            (HttpMethod.Post, $"{Route}/actions/{actionId}/deny", null, false),
        };

        var expectedDenied = 0;
        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            foreach (var (method, path, body, assistantAllowed) in routes)
            {
                if (origin == "self_initiative" && assistantAllowed)
                {
                    continue;
                }

                var (code, _) = await host.CallAsync(method, path, body, origin);
                Assert.True(code == 403, $"{method} {path} as {origin}: {code}");
                expectedDenied++;
            }
        }

        foreach (var (method, path, body, _) in routes)
        {
            using var none = await host.SendAsync(host.Request(method, path, body, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        }

        Assert.Equal(expectedDenied, host.Audit("experiment.denied").Count);
        var (_, after) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}");
        Assert.Equal("approved", after.GetProperty("status").GetString());
        Assert.Equal("pending", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/actions")).Body[0].GetProperty("status").GetString());
        Assert.Empty(host.Audit("experiment.closed"));
    }

    [Fact]
    public async Task Full_flow_with_an_owner_rule_a_per_action_approval_and_a_kill_lesson()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (goal, opp) = Seed(host);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp), "self_initiative");
        var id = created.GetProperty("id").GetString();
        Assert.Equal("proposed", created.GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp), "self_initiative")).Status);

        // Nothing can be requested before the owner approves.
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(2, "contact", 0), "self_initiative")).Status);

        var (approveStatus, approved) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/approve");
        Assert.Equal(200, approveStatus);
        Assert.Equal("approved", approved.GetProperty("status").GetString());
        Assert.Equal(OpportunityStatuses.Experimenting, host.Services.GetRequiredService<OpportunityService>().Get(opp)!.Status);

        // No rule: the action is pending and appears in the owner's inbox.
        var (_, pending) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(1, "spend", 30, "Inserzione"), "self_initiative");
        Assert.Equal("pending", pending.GetProperty("status").GetString());
        Assert.Equal(1, (await host.CallAsync(HttpMethod.Get, $"{Route}/actions/pending")).Body.GetArrayLength());
        var (decideStatus, decided) = await host.CallAsync(HttpMethod.Post, $"{Route}/actions/{pending.GetProperty("id").GetString()}/approve");
        Assert.Equal(200, decideStatus);
        Assert.Equal("approved", decided.GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/actions/{pending.GetProperty("id").GetString()}/deny")).Status);
        Assert.Equal(30, (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}")).Body.GetProperty("spent_eur").GetDouble());

        // An active owner rule auto-approves a contact and the rule id is cited.
        var (_, rule) = await host.CallAsync(HttpMethod.Post, Rules, new { text = "Posso scrivere ai clienti", scope = "action:contact", effect = "allow" });
        var ruleId = rule.GetProperty("id").GetString();
        var (_, stillPending) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(2, "contact", 0, "Primo cliente"), "self_initiative");
        Assert.Equal("pending", stillPending.GetProperty("status").GetString());
        await host.CallAsync(HttpMethod.Post, $"{Rules}/{ruleId}/activate");
        var (_, auto) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(2, "contact", 0, "Secondo cliente"), "self_initiative");
        Assert.Equal("auto_approved", auto.GetProperty("status").GetString());
        Assert.Equal(ruleId, auto.GetProperty("rule_id").GetString());

        // Over-budget spend is refused with nothing stored.
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/actions", Act(1, "spend", 50, "Troppo"), "self_initiative")).Status);

        // The owner closes with a kill: lesson in working memory and failure memory, opportunity rejected, pending denied.
        var (closeStatus, closed) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/close", new { decision = "kill" });
        Assert.Equal(200, closeStatus);
        Assert.Equal("kill", closed.GetProperty("decision").GetString());
        Assert.Contains("nessun dato", closed.GetProperty("decision_note").GetString(), StringComparison.Ordinal);
        Assert.Contains(host.Services.GetRequiredService<MemoryStore>().List("decision"), m => m.Text.Contains(id!, StringComparison.Ordinal) && MemoryTrust.IsUntrusted(m.Source));
        var failure = Assert.Single(host.Services.GetRequiredService<IFailureMemoryStore>().Recent("experiments", 10));
        Assert.Equal("experiment_killed", failure.Code);
        Assert.Equal(OpportunityStatuses.Rejected, host.Services.GetRequiredService<OpportunityService>().Get(opp)!.Status);
        Assert.Equal("denied", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/actions")).Body.EnumerateArray().First(a => a.GetProperty("id").GetString() == stillPending.GetProperty("id").GetString()).GetProperty("status").GetString());
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/close", new { decision = "keep" })).Status);

        var (_, history) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/history");
        Assert.Contains("closed", history.EnumerateArray().Select(h => h.GetProperty("event").GetString()));
    }

    [Fact]
    public async Task Proposal_for_an_unknown_goal_or_opportunity_or_with_bad_numbers_is_refused()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (goal, opp) = Seed(host);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, Route, Proposal("gol-ffffffffffff", opp), "self_initiative")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, "opp-ffffffffffff"), "self_initiative")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp, budget: 10), "self_initiative")).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp, deadline: DateTimeOffset.UtcNow.AddDays(-1)), "self_initiative")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Get, $"{Route}/exp-ffffffffffff")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Route}/exp-ffffffffffff/approve")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Route}/actions/act-ffffffffffff/approve")).Status);
        Assert.Equal(0, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
    }

    [Fact]
    public async Task Malformed_and_oversize_bodies_are_400_or_413()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        foreach (var body in new[] { "{nope", "[]", "{\"goal_id\":\"x\"}", "{\"goal_id\":1}" })
        {
            var request = host.Request(HttpMethod.Post, Route);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await host.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain("nope", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var big = host.Request(HttpMethod.Post, Route);
        big.Content = new StringContent("{\"hypothesis\":\"" + new string('a', 70 * 1024) + "\"}", Encoding.UTF8, "application/json");
        using (var response = await host.SendAsync(big))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        var chunked = host.Request(HttpMethod.Post, Route);
        chunked.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("{\"hypothesis\":\"" + new string('a', 70 * 1024) + "\"}")));
        chunked.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        using (var response = await host.SendAsync(chunked))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }

        Assert.Equal(0, (await host.CallAsync(HttpMethod.Get, Route)).Body.GetArrayLength());
    }

    [Fact]
    public async Task Run_routes_are_owner_only_and_the_run_needs_an_approved_experiment()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (goal, opp) = Seed(host);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp), "self_initiative");
        var id = created.GetProperty("id").GetString();

        foreach (var origin in new[] { "untrusted_content", "self_initiative" })
        {
            Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/run", null, origin)).Status);
            Assert.Equal(403, (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/run", null, origin)).Status);
            Assert.Equal(403, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/steps/0/resolve", new { outcome = "done" }, origin)).Status);
        }

        foreach (var (method, path, body) in new[] { (HttpMethod.Post, $"{Route}/{id}/run", (object?)null), (HttpMethod.Get, $"{Route}/{id}/run", null), (HttpMethod.Post, $"{Route}/{id}/steps/0/resolve", new { outcome = "done" }) })
        {
            using var none = await host.SendAsync(host.Request(method, path, body, bearer: false));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        }

        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/run")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Post, $"{Route}/exp-ffffffffffff/run")).Status);
        Assert.Equal(404, (await host.CallAsync(HttpMethod.Get, $"{Route}/exp-ffffffffffff/run")).Status);
        Assert.Equal(409, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/steps/0/resolve", new { outcome = "done" })).Status);
        Assert.Equal(400, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/steps/0/resolve", new { outcome = "maybe" })).Status);
        Assert.Equal(0, (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/run")).Body.GetProperty("steps").GetArrayLength());
        Assert.Empty(host.Audit("experiment.run_"));
    }

    [Fact]
    public async Task Production_host_registers_the_experiment_supervisor_and_the_test_option_removes_it()
    {
        await using (var production = await OwnerApiHost.StartAsync(_dataRoot))
        {
            Assert.Single(production.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<ExperimentSupervisor>());
        }

        var optionRoot = _dataRoot + "-option";
        try
        {
            await using var withoutSupervisor = await OwnerApiHost.StartAsync(optionRoot, OwnerApiHost.WithoutExperimentSupervisor);
            Assert.Empty(withoutSupervisor.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<ExperimentSupervisor>());
        }
        finally
        {
            TestDirectories.DeleteRecursive(optionRoot);
        }
    }

    [Fact]
    public async Task A_run_with_a_manual_step_tells_the_owner_and_finishes_when_the_owner_resolves_it()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot, OwnerApiHost.WithoutExperimentSupervisor);
        var (goal, opp) = Seed(host);
        var manual = new
        {
            goal_id = goal,
            opportunity_id = opp,
            hypothesis = "Il template si vende",
            metric = "EUR incassati",
            target = 500,
            budget_eur = 0,
            deadline = DateTimeOffset.UtcNow.AddDays(20),
            stop_conditions = new[] { "Nessuna vendita" },
            plan = new object[] { new { description = "Aprire l'account sulla piattaforma", executor_kind = "manual", budget_eur = 0, success_check = "Account attivo", action_kind = "none" } },
        };
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, manual, "self_initiative");
        var id = created.GetProperty("id").GetString()!;
        await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/approve");

        var (startStatus, started) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/run");
        Assert.Equal(202, startStatus);
        Assert.True(started.GetProperty("started").GetBoolean());
        Assert.False((await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/run")).Body.GetProperty("started").GetBoolean());

        // The supervisor's tick, driven by hand: the manual step waits for the owner and an owner request appears.
        var runner = host.Services.GetRequiredService<ExperimentRunner>();
        Assert.Equal(RunTick.Waiting, await runner.AdvanceAsync(id));
        var (_, status) = await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/run");
        Assert.Equal("waiting_owner", status.GetProperty("steps")[0].GetProperty("state").GetString());
        var request = Assert.Single(host.Services.GetRequiredService<OwnerRequestService>().List("open", 10));
        Assert.Equal(id, request.SubjectId);

        var (resolveStatus, _) = await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/steps/0/resolve", new { outcome = "done" });
        Assert.Equal(200, resolveStatus);
        Assert.Equal(RunTick.Finished, await runner.AdvanceAsync(id));
        Assert.Equal("finished", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}/run")).Body.GetProperty("run").GetProperty("state").GetString());
        Assert.Single(host.Audit("experiment.step_resolved"));
    }

    [Fact]
    public async Task Failing_audit_is_503_and_nothing_changes()
    {
        await using var host = await OwnerApiHost.StartAsync(_dataRoot);
        var (goal, opp) = Seed(host);
        var (_, created) = await host.CallAsync(HttpMethod.Post, Route, Proposal(goal, opp), "self_initiative");
        var id = created.GetProperty("id").GetString();
        host.BreakAuditLedger();

        Assert.Equal(503, (await host.CallAsync(HttpMethod.Post, $"{Route}/{id}/approve")).Status);
        Assert.Equal("proposed", (await host.CallAsync(HttpMethod.Get, $"{Route}/{id}")).Body.GetProperty("status").GetString());
        Assert.Equal(OpportunityStatuses.Candidate, host.Services.GetRequiredService<OpportunityService>().Get(opp)!.Status);
    }
}
