using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>FIX-047a(3): the owner's active rules reach the policy at the single place every gate asks (missions, executors, tools): capability -> scope <c>action:&lt;capability&gt;</c>, tighten only.</summary>
public sealed class OwnerRulePolicyWiringTests : IDisposable
{
    private const string Capability = "write_files";

    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-owner-rule-wiring-" + Guid.NewGuid().ToString("n"));
    private readonly ServiceProvider _provider;

    public OwnerRulePolicyWiringTests()
    {
        Directory.CreateDirectory(_root);
        _provider = new ServiceCollection()
            .AddRyzhukAssistantCore(_root)
            .AddSingleton<IExecutionSandbox>(new DeniedSandbox("owner rule wiring test: no sandbox probe"))
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        TestDirectories.DeleteRecursive(_root);
    }

    private AssistantService Assistant => _provider.GetRequiredService<AssistantService>();

    private OwnerRuleService Rules => _provider.GetRequiredService<OwnerRuleService>();

    private OwnerRule Active(string scope, string effect, double? max = null)
    {
        var rule = Rules.Propose(new OwnerRuleInput("Regola di prova", scope, effect, max), OwnerRuleActors.Owner);
        return Rules.Activate(rule.Id, OwnerRuleActors.Owner);
    }

    private PolicyDecision Decide(ActionOrigin? origin = null) => Assistant.EvaluateForGate(origin ?? Owner, Capability, RiskClass.G1SafeOptimization, inScope: true);

    [Fact]
    public void The_gate_reads_only_the_active_rules_of_the_asked_scope()
    {
        var other = Active("action:read_files", "deny");
        var proposed = Rules.Propose(new OwnerRuleInput("Solo proposta", "action:" + Capability, "deny", null), OwnerRuleActors.Owner);
        var store = _provider.GetRequiredService<OwnerRuleStore>();
        Assert.Empty(store.ListActiveForScope("action:" + Capability));
        Assert.Equal(PolicyOutcome.Allow, Decide().Decision);

        var mine = Active("action:" + Capability, "allow", 5);
        Assert.Equal([mine.Id], store.ListActiveForScope("action:" + Capability).Select(r => r.Id));
        Assert.DoesNotContain(other.Id, store.ListActiveForScope("action:" + Capability).Select(r => r.Id));
        Assert.DoesNotContain(proposed.Id, store.ListActiveForScope("action:" + Capability).Select(r => r.Id));
    }

    [Fact]
    public void Active_deny_rule_denies_an_action_the_policy_allowed_and_cites_the_rule()
    {
        Assert.Equal(PolicyOutcome.Allow, Decide().Decision);

        var rule = Active("action:" + Capability, "deny");

        var decision = Decide();
        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains(rule.Id, decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Active_ask_rule_turns_an_allow_into_an_approval_request()
    {
        Assert.Equal(PolicyOutcome.Allow, Decide().Decision);
        Active("action:" + Capability, "ask");
        Assert.Equal(PolicyOutcome.RequireApproval, Decide().Decision);
    }

    [Fact]
    public void Rule_on_another_scope_proposed_or_revoked_rules_change_nothing()
    {
        Active("action:read_files", "deny");
        Rules.Propose(new OwnerRuleInput("Non confermata", "action:" + Capability, "deny", null), OwnerRuleActors.Owner);
        var revoked = Active("action:" + Capability, "deny");
        Assert.Equal(PolicyOutcome.Deny, Decide().Decision);

        Rules.Revoke(revoked.Id, OwnerRuleActors.Owner);
        Assert.Equal(PolicyOutcome.Allow, Decide().Decision);
    }

    [Fact]
    public void An_allow_rule_never_relaxes_a_decision()
    {
        var self = new ActionOrigin { Type = ActionOriginType.SelfInitiative };
        var before = Decide(self);
        Active("action:" + Capability, "allow");
        var after = Decide(self);

        Assert.Equal(before.Decision, after.Decision);
        Assert.Equal(before.Reason, after.Reason);
    }

    [Fact]
    public void Evaluator_for_policy_is_silent_without_a_rule_and_asks_when_the_store_cannot_be_read()
    {
        var evaluator = _provider.GetRequiredService<OwnerRuleEvaluator>();
        Assert.Null(evaluator.EvaluateForPolicy("action:" + Capability));

        Active("action:" + Capability, "deny");
        Assert.Equal(OwnerRuleOutcome.Deny, evaluator.EvaluateForPolicy("action:" + Capability)!.Outcome);

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = new AssistantDataPaths(_root).DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE owner_rules RENAME TO owner_rules_gone";
            command.ExecuteNonQuery();
        }

        Assert.Equal(OwnerRuleVerdict.Uncovered, evaluator.EvaluateForPolicy("action:" + Capability));
    }
}
