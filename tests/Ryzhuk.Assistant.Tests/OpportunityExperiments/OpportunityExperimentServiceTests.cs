using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>TASK-047a3: experiment entity, owner approval, per-action gate with owner rules, deadline decision and lessons. Real SQLite/audit/rules, fake mode/goals/opportunities/lessons.</summary>
public sealed class OpportunityExperimentServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private const string Opp = "opp-000000000001";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-experiments-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly TestClock _clock = new(T0);
    private readonly OwnerRuleService _rules;
    private readonly OpportunityExperimentStore _store;
    private readonly FakeMode _mode = new();
    private readonly FakeOpps _opps = new();
    private readonly FakeLessons _lessons = new();
    private readonly OpportunityExperimentService _service;

    public OpportunityExperimentServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        var ruleStore = new OwnerRuleStore(_paths);
        _rules = new OwnerRuleService(ruleStore, _audit, _clock);
        _store = new OpportunityExperimentStore(_paths);
        _opps.Statuses[Opp] = "shortlisted";
        _service = new OpportunityExperimentService(_store, _audit, _clock, new OwnerRuleEvaluator(ruleStore), _mode, new FakeGoals(), _opps, _lessons);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private ExperimentInput Input(string opportunity = Opp, double budget = 100, double target = 500, DateTimeOffset? deadline = null) => new(
        "gol-000000000001", opportunity, "Un mini-template si vende", "EUR incassati", target, budget, deadline ?? T0.AddDays(30), ["Nessuna risposta dopo 10 contatti"],
        [
            new ExperimentStep(0, "Preparare il template", "coding_cli", 0, "Il template compila", "none"),
            new ExperimentStep(1, "Pagare l'inserzione", "manual", 40, "Inserzione online", "spend"),
            new ExperimentStep(2, "Scrivere al primo cliente", "gateway", 0, "Risposta ricevuta", "contact"),
        ]);

    private OpportunityExperiment Approved(double budget = 100, DateTimeOffset? deadline = null)
    {
        var proposed = _service.Propose(Input(budget: budget, deadline: deadline), ExperimentActors.Assistant);
        return _service.Approve(proposed.Id, ExperimentActors.Owner);
    }

    private OwnerRule ActiveRule(string scope, string effect, double? max = null)
    {
        var rule = _rules.Propose(new OwnerRuleInput("Regola di prova", scope, effect, max), OwnerRuleActors.Owner);
        return _rules.Activate(rule.Id, OwnerRuleActors.Owner);
    }

    [Fact]
    public void Proposal_stores_the_full_plan_and_needs_the_owner_to_approve_it()
    {
        var proposed = _service.Propose(Input(), ExperimentActors.Assistant);
        Assert.Equal("proposed", proposed.Status);
        Assert.Equal(3, proposed.Plan.Count);
        Assert.Equal("Pagare l'inserzione", proposed.Plan[1].Description);
        Assert.Empty(_opps.Experimenting);
        Assert.Equal("kill", OpportunityExperimentService.Decide(proposed with { ActualValue = null }));

        foreach (var actor in new[] { "assistant", "system", "untrusted" })
        {
            Assert.Throws<ExperimentException>(() => _service.Approve(proposed.Id, actor));
            Assert.Throws<ExperimentException>(() => _service.Reject(proposed.Id, actor));
        }

        Assert.Equal("proposed", _service.Get(proposed.Id)!.Status);

        var approved = _service.Approve(proposed.Id, ExperimentActors.Owner);
        Assert.Equal("approved", approved.Status);
        Assert.Equal([Opp], _opps.Experimenting);
        Assert.Equal(["proposed", "approved"], _service.History(proposed.Id).Select(h => h.Event).ToArray());
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.Approve(proposed.Id, ExperimentActors.Owner)).Code);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.Reject(proposed.Id, ExperimentActors.Owner)).Code);
    }

    [Fact]
    public void Rejected_experiment_is_final_and_frees_the_opportunity_for_a_new_proposal()
    {
        var first = _service.Propose(Input(), ExperimentActors.Assistant);
        Assert.Equal(ExperimentCodes.AlreadyActive, Assert.Throws<ExperimentException>(() => _service.Propose(Input(), ExperimentActors.Assistant)).Code);
        Assert.Equal("rejected", _service.Reject(first.Id, ExperimentActors.Owner).Status);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.Approve(first.Id, ExperimentActors.Owner)).Code);
        Assert.Equal("proposed", _service.Propose(Input(), ExperimentActors.Assistant).Status);
    }

    [Fact]
    public void Proposal_needs_a_known_goal_an_eligible_opportunity_and_no_deny_rule()
    {
        Assert.Equal(ExperimentCodes.UnknownOpportunity, Assert.Throws<ExperimentException>(() => _service.Propose(Input("opp-ffffffffffff"), ExperimentActors.Assistant)).Code);
        _opps.Statuses["opp-000000000002"] = "rejected";
        Assert.Equal(ExperimentCodes.OpportunityNotEligible, Assert.Throws<ExperimentException>(() => _service.Propose(Input("opp-000000000002"), ExperimentActors.Assistant)).Code);
        _opps.Statuses["opp-000000000003"] = "experimenting";
        Assert.Equal(ExperimentCodes.OpportunityNotEligible, Assert.Throws<ExperimentException>(() => _service.Propose(Input("opp-000000000003"), ExperimentActors.Assistant)).Code);

        var deny = ActiveRule("experiment", "deny");
        Assert.Equal(ExperimentCodes.OwnerRuleDenied, Assert.Throws<ExperimentException>(() => _service.Propose(Input(), ExperimentActors.Assistant)).Code);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "experiment.refused" && r.Detail.Contains(deny.Id, StringComparison.Ordinal));
        Assert.Empty(_service.List(null, 10));

        // An unconfirmed deny rule does nothing; a revoked one stops applying.
        _rules.Revoke(deny.Id, OwnerRuleActors.Owner);
        Assert.Equal("proposed", _service.Propose(Input(), ExperimentActors.Assistant).Status);
    }

    [Fact]
    public void Action_without_a_rule_is_pending_and_needs_the_owner_one_by_one()
    {
        var exp = Approved();
        var action = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Un possibile incasso", ExperimentActors.Assistant);
        Assert.Equal("pending", action.Status);
        Assert.Null(action.RuleId);
        Assert.False(_service.IsAuthorised(action.Id));

        // The same ask while pending returns the same action instead of piling up.
        Assert.Equal(action.Id, _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Un possibile incasso", ExperimentActors.Assistant).Id);
        Assert.Single(_service.Actions(exp.Id));

        Assert.Throws<ExperimentException>(() => _service.DecideAction(action.Id, true, ExperimentActors.Assistant));
        Assert.False(_service.IsAuthorised(action.Id));

        var approved = _service.DecideAction(action.Id, true, ExperimentActors.Owner);
        Assert.Equal("approved", approved.Status);
        Assert.True(_service.IsAuthorised(action.Id));
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.DecideAction(action.Id, false, ExperimentActors.Owner)).Code);
        Assert.True(_service.IsAuthorised(action.Id));
    }

    [Fact]
    public void Denied_action_is_never_authorised()
    {
        var exp = Approved();
        var action = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Beneficio", ExperimentActors.Assistant);
        Assert.Equal("denied", _service.DecideAction(action.Id, false, ExperimentActors.Owner).Status);
        Assert.False(_service.IsAuthorised(action.Id));
    }

    [Fact]
    public void Active_allow_rule_auto_approves_citing_its_id_in_supervised_and_mission_only()
    {
        var exp = Approved();
        var rule = ActiveRule("action:contact", "allow");

        var auto = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Beneficio", ExperimentActors.Assistant);
        Assert.Equal("auto_approved", auto.Status);
        Assert.Equal(rule.Id, auto.RuleId);
        Assert.True(_service.IsAuthorised(auto.Id));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "experiment.action_auto_approved" && r.Detail.Contains(rule.Id, StringComparison.Ordinal));

        _mode.Current = AutonomyMode.Mission;
        Assert.Equal("auto_approved", _service.RequestAction(exp.Id, 2, "contact", 0, "Secondo cliente", "Beneficio", ExperimentActors.Assistant).Status);

        _mode.Current = AutonomyMode.Manual;
        var manual = _service.RequestAction(exp.Id, 2, "contact", 0, "Terzo cliente", "Beneficio", ExperimentActors.Assistant);
        Assert.Equal("pending", manual.Status);
        Assert.False(_service.IsAuthorised(manual.Id));
    }

    [Fact]
    public void Actions_per_experiment_are_capped_so_an_injected_assistant_cannot_flood_the_owner()
    {
        var exp = Approved();
        for (var i = 0; i < OpportunityExperimentStore.MaxActionsPerExperiment; i++)
        {
            // The assistant's share first, then the runner fills the slots reserved to the plan steps.
            var actor = i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment ? ExperimentActors.Assistant : ExperimentActors.System;
            Assert.Equal("pending", _service.RequestAction(exp.Id, 2, "contact", 0, "Cliente " + i, "Beneficio", actor).Status);
        }

        Assert.Equal(ExperimentCodes.TooManyActions, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 2, "contact", 0, "Un altro cliente", "Beneficio", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.TooManyActions, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 2, "contact", 0, "Un altro cliente", "Beneficio", ExperimentActors.System)).Code);
        Assert.Equal(OpportunityExperimentStore.MaxActionsPerExperiment, _service.Actions(exp.Id).Count);

        // A repeat of a pending ask still returns the stored one, and another experiment has its own budget of asks.
        Assert.Equal("pending", _service.RequestAction(exp.Id, 2, "contact", 0, "Cliente 0", "Beneficio", ExperimentActors.Assistant).Status);
        _opps.Statuses["opp-000000000002"] = "shortlisted";
        var other = _service.Approve(_service.Propose(Input("opp-000000000002"), ExperimentActors.Assistant).Id, ExperimentActors.Owner);
        Assert.Equal("pending", _service.RequestAction(other.Id, 2, "contact", 0, "Primo", "Beneficio", ExperimentActors.Assistant).Status);
    }

    private OpportunityExperiment ApprovedWithFullPlan()
    {
        var steps = Enumerable.Range(0, OpportunityExperimentService.MaxSteps)
            .Select(i => new ExperimentStep(i, "Scrivere al cliente " + i, "gateway", 0, "Risposta " + i, "contact")).ToList();
        var proposed = _service.Propose(Input() with { Plan = steps }, ExperimentActors.Assistant);
        return _service.Approve(proposed.Id, ExperimentActors.Owner);
    }

    [Fact]
    public void Assistant_requests_stop_at_requester_cap_and_runner_keeps_room()
    {
        var exp = ApprovedWithFullPlan();
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            Assert.Equal("pending", _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta segreta " + i, "Beneficio", ExperimentActors.Assistant).Status);
        }

        // The next ask of the assistant, and of the owner, is refused and audited with the code only (no free text).
        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 0, "contact", 0, "Richiesta segreta in piu", "Beneficio", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 0, "contact", 0, "Richiesta segreta del proprietario", "Beneficio", ExperimentActors.Owner)).Code);
        var refusals = _audit.ReadAll().Where(r => r.Action == "experiment.action_refused" && r.Detail.Contains("code=requester_action_limit", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, refusals.Count);
        Assert.All(refusals, r => Assert.Contains($"id={exp.Id}", r.Detail, StringComparison.Ordinal));
        Assert.All(refusals, r => Assert.DoesNotContain("segreta", r.Detail, StringComparison.Ordinal));
        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment, _service.Actions(exp.Id).Count);

        // The runner still asks for every step of the plan, as it does (reason = description, benefit = success check).
        foreach (var step in exp.Plan)
        {
            var own = _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.System);
            Assert.Equal(ExperimentActors.System, own.RequestedBy);
            Assert.Equal("pending", own.Status);
        }

        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment + OpportunityExperimentService.MaxSteps, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Concurrent_requesters_at_the_cap_get_exactly_the_last_slot()
    {
        var exp = ApprovedWithFullPlan();
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment - 1; i++)
        {
            _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta " + i, "Beneficio", ExperimentActors.Assistant);
        }

        const int Workers = 16;
        using var start = new Barrier(Workers);
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, Workers, new ParallelOptions { MaxDegreeOfParallelism = Workers }, w =>
        {
            start.SignalAndWait();
            try
            {
                _service.RequestAction(exp.Id, 0, "contact", 0, "Concorrente " + w, "Beneficio", w % 2 == 0 ? ExperimentActors.Assistant : ExperimentActors.Owner);
                outcomes.Add("ok");
            }
            catch (ExperimentException ex)
            {
                outcomes.Add(ex.Code);
            }
        });

        Assert.Equal(1, outcomes.Count(o => o == "ok"));
        Assert.Equal(Workers - 1, outcomes.Count(o => o == ExperimentCodes.RequesterActionLimit));
        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Requester_cap_refusal_still_denies_when_the_audit_write_fails()
    {
        var exp = ApprovedWithFullPlan();
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta " + i, "Beneficio", ExperimentActors.Assistant);
        }

        var failing = new OpportunityExperimentService(_store, new ThrowingAudit(_paths), _clock, new OwnerRuleEvaluator(new OwnerRuleStore(_paths)), _mode, new FakeGoals(), _opps, _lessons);

        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() => failing.RequestAction(exp.Id, 0, "contact", 0, "Ancora", "Beneficio", ExperimentActors.Assistant)).Code);
        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Runner_retries_after_a_rejection_still_fit_after_the_requester_cap()
    {
        var exp = ApprovedWithFullPlan();
        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta " + i, "Beneficio", ExperimentActors.Assistant);
        }

        // The owner rejects the runner's first ask for step 0; the runner asks again, as it does after a rejection or a revoked rule.
        var first = exp.Plan[0];
        var rejected = _service.RequestAction(exp.Id, first.Index, first.ActionKind, 0, first.Description, first.SuccessCheck, ExperimentActors.System);
        _service.DecideAction(rejected.Id, false, ExperimentActors.Owner);
        Assert.NotEqual(rejected.Id, _service.RequestAction(exp.Id, first.Index, first.ActionKind, 0, first.Description, first.SuccessCheck, ExperimentActors.System).Id);

        foreach (var step in exp.Plan.Skip(1))
        {
            Assert.Equal(ExperimentActors.System, _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.System).RequestedBy);
        }

        Assert.Equal(OpportunityExperimentStore.MaxRequesterActionsPerExperiment + OpportunityExperimentService.MaxSteps + 1, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Runner_asks_made_first_do_not_count_toward_the_requester_cap()
    {
        var exp = ApprovedWithFullPlan();
        foreach (var step in exp.Plan)
        {
            _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.System);
        }

        for (var i = 0; i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment; i++)
        {
            Assert.Equal("pending", _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta " + i, "Beneficio", ExperimentActors.Assistant).Status);
        }

        Assert.Equal(ExperimentCodes.RequesterActionLimit, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 0, "contact", 0, "In piu", "Beneficio", ExperimentActors.Assistant)).Code);
    }

    [Fact]
    public void Total_cap_refusal_is_audited_with_its_code()
    {
        var exp = ApprovedWithFullPlan();
        for (var i = 0; i < OpportunityExperimentStore.MaxActionsPerExperiment; i++)
        {
            var actor = i < OpportunityExperimentStore.MaxRequesterActionsPerExperiment ? ExperimentActors.Assistant : ExperimentActors.System;
            _service.RequestAction(exp.Id, i % OpportunityExperimentService.MaxSteps, "contact", 0, "Richiesta segreta " + i, "Beneficio", actor);
        }

        Assert.Equal(ExperimentCodes.TooManyActions, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 0, "contact", 0, "Richiesta segreta in piu", "Beneficio", ExperimentActors.System)).Code);
        var refusal = Assert.Single(_audit.ReadAll(), r => r.Action == "experiment.action_refused" && r.Detail.Contains("code=too_many_actions", StringComparison.Ordinal));
        Assert.Contains($"id={exp.Id}", refusal.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("segreta", refusal.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Action_budgets_leave_room_for_every_plan_step()
    {
        Assert.True(Ryzhuk.Assistant.Core.Commercial.CommercialService.MaxApprovalRequestsPerExperiment <= OpportunityExperimentStore.MaxRequesterActionsPerExperiment);
        Assert.True(OpportunityExperimentStore.MaxActionsPerExperiment - OpportunityExperimentStore.MaxRequesterActionsPerExperiment >= OpportunityExperimentService.MaxSteps);
    }

    [Fact]
    public void Duplicate_request_of_another_requester_is_not_merged()
    {
        var exp = Approved();
        var step = exp.Plan[2];
        var planted = _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.Assistant);

        var own = _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.System);

        Assert.NotEqual(planted.Id, own.Id);
        Assert.Equal(ExperimentActors.System, own.RequestedBy);
        Assert.Equal(ExperimentActors.Assistant, _service.GetAction(planted.Id)!.RequestedBy);
        Assert.NotEqual(own.Id, _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, ExperimentActors.Owner).Id);
        Assert.Equal(3, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Duplicate_request_of_the_same_requester_is_merged()
    {
        var exp = Approved();
        var step = exp.Plan[2];
        foreach (var actor in new[] { ExperimentActors.Assistant, ExperimentActors.System })
        {
            var first = _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, actor);
            Assert.Equal(first.Id, _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, step.SuccessCheck, actor).Id);
        }

        // Another expected benefit is another request.
        var assistantFirst = _service.Actions(exp.Id).Single(a => a.RequestedBy == ExperimentActors.Assistant);
        Assert.NotEqual(assistantFirst.Id, _service.RequestAction(exp.Id, step.Index, step.ActionKind, 0, step.Description, "Un altro beneficio", ExperimentActors.Assistant).Id);
        Assert.Equal(3, _service.Actions(exp.Id).Count);
    }

    [Fact]
    public void Revoking_an_allow_rule_stops_the_actions_it_already_auto_approved()
    {
        var exp = Approved();
        var rule = ActiveRule("action:contact", "allow");
        var auto = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Beneficio", ExperimentActors.Assistant);
        Assert.True(_service.IsAuthorised(auto.Id));

        _rules.Revoke(rule.Id, OwnerRuleActors.Owner);

        Assert.False(_service.IsAuthorised(auto.Id));
        Assert.Equal("auto_approved", _service.GetAction(auto.Id)!.Status);
    }

    [Fact]
    public void An_amended_or_denied_or_capped_rule_also_stops_an_auto_approved_action()
    {
        var exp = Approved();
        var capped = ActiveRule("action:spend", "allow", 50);
        var spend = _service.RequestAction(exp.Id, 1, "spend", 40, "Inserzione", "Beneficio", ExperimentActors.Assistant);
        Assert.Equal("auto_approved", spend.Status);
        Assert.True(_service.IsAuthorised(spend.Id));

        // Amended: back to proposed, so no longer active.
        _rules.Amend(capped.Id, new OwnerRuleInput("Tetto piu basso", "action:spend", "allow", 10), OwnerRuleActors.Owner);
        Assert.False(_service.IsAuthorised(spend.Id));

        // Re-activated with a cap below the granted amount: still no.
        _rules.Activate(capped.Id, OwnerRuleActors.Owner);
        Assert.False(_service.IsAuthorised(spend.Id));

        var contact = ActiveRule("action:contact", "allow");
        var auto = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Beneficio", ExperimentActors.Assistant);
        Assert.True(_service.IsAuthorised(auto.Id));
        ActiveRule("action:contact", "deny");
        Assert.False(_service.IsAuthorised(auto.Id));
        Assert.NotNull(contact);
    }

    [Fact]
    public void An_owner_approved_action_does_not_depend_on_any_rule()
    {
        var exp = Approved();
        var pending = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo cliente", "Beneficio", ExperimentActors.Assistant);
        _service.DecideAction(pending.Id, true, ExperimentActors.Owner);
        ActiveRule("action:contact", "allow");
        Assert.True(_service.IsAuthorised(pending.Id));
    }

    [Theory]
    [InlineData(AutonomyMode.EmergencyStop)]
    [InlineData(AutonomyMode.Locked)]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.Sandbox)]
    public void Emergency_stop_and_the_read_only_modes_refuse_and_revoke_every_authorisation(AutonomyMode blocked)
    {
        var exp = Approved();
        ActiveRule("action:contact", "allow");
        var auto = _service.RequestAction(exp.Id, 2, "contact", 0, "Primo", "Beneficio", ExperimentActors.Assistant);
        var pending = _service.RequestAction(exp.Id, 1, "spend", 10, "Inserzione", "Beneficio", ExperimentActors.Assistant);
        Assert.True(_service.IsAuthorised(auto.Id));

        _mode.Current = blocked;
        Assert.False(_service.IsAuthorised(auto.Id));
        Assert.Equal(ExperimentCodes.ModeBlocked, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 2, "contact", 0, "Altro", "Beneficio", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.ModeBlocked, Assert.Throws<ExperimentException>(() => _service.DecideAction(pending.Id, true, ExperimentActors.Owner)).Code);
        Assert.Equal("pending", _service.GetAction(pending.Id)!.Status);
        Assert.Equal(0, _service.Get(exp.Id)!.SpentEur);

        _mode.Current = AutonomyMode.Supervised;
        Assert.True(_service.IsAuthorised(auto.Id));
    }

    [Fact]
    public void Deny_rule_denies_the_action_citing_it_and_a_proposed_or_revoked_allow_rule_is_ignored()
    {
        var exp = Approved();
        var proposed = _rules.Propose(new OwnerRuleInput("Posso scrivere", "action:contact", "allow", null), OwnerRuleActors.Assistant);
        Assert.Equal("pending", _service.RequestAction(exp.Id, 2, "contact", 0, "Uno", "B", ExperimentActors.Assistant).Status);

        var allow = _rules.Activate(proposed.Id, OwnerRuleActors.Owner);
        Assert.Equal("auto_approved", _service.RequestAction(exp.Id, 2, "contact", 0, "Due", "B", ExperimentActors.Assistant).Status);

        var deny = ActiveRule("action:contact", "deny");
        var denied = _service.RequestAction(exp.Id, 2, "contact", 0, "Tre", "B", ExperimentActors.Assistant);
        Assert.Equal("denied", denied.Status);
        Assert.Equal(deny.Id, denied.RuleId);
        Assert.False(_service.IsAuthorised(denied.Id));

        _rules.Revoke(deny.Id, OwnerRuleActors.Owner);
        _rules.Revoke(allow.Id, OwnerRuleActors.Owner);
        Assert.Equal("pending", _service.RequestAction(exp.Id, 2, "contact", 0, "Quattro", "B", ExperimentActors.Assistant).Status);
    }

    [Fact]
    public void Spend_is_capped_by_step_and_experiment_budget_and_an_allow_cap_asks_above_it()
    {
        var exp = Approved(budget: 100);
        Assert.Equal(ExperimentCodes.BudgetExceeded, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 1, "spend", 40.01, "Troppo", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 1, "spend", -1, "Negativo", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 1, "spend", double.NaN, "NaN", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 2, "contact", 5, "Importo su contatto", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 0, "contact", 0, "Passo senza azione", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 2, "spend", 1, "Tipo sbagliato", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.InvalidStep, Assert.Throws<ExperimentException>(() => _service.RequestAction(exp.Id, 9, "spend", 1, "Passo inesistente", "B", ExperimentActors.Assistant)).Code);

        ActiveRule("action:spend", "allow", 25);
        var auto = _service.RequestAction(exp.Id, 1, "spend", 25, "Sotto il tetto", "B", ExperimentActors.Assistant);
        Assert.Equal("auto_approved", auto.Status);
        Assert.Equal(25, _service.Get(exp.Id)!.SpentEur);

        var above = _service.RequestAction(exp.Id, 1, "spend", 30, "Sopra il tetto", "B", ExperimentActors.Assistant);
        Assert.Equal("pending", above.Status);
        Assert.Equal(25, _service.Get(exp.Id)!.SpentEur);
        Assert.Equal("approved", _service.DecideAction(above.Id, true, ExperimentActors.Owner).Status);
        Assert.Equal(55, _service.Get(exp.Id)!.SpentEur);
    }

    [Fact]
    public void Approved_spend_can_never_exceed_the_experiment_budget_even_with_concurrent_approvals()
    {
        var exp = _service.Approve(_service.Propose(Input(budget: 40), ExperimentActors.Assistant).Id, ExperimentActors.Owner);
        var pending = Enumerable.Range(0, 4).Select(i => _service.RequestAction(exp.Id, 1, "spend", 25, "Spesa " + i, "B", ExperimentActors.Assistant)).ToList();

        var outcomes = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(pending, a =>
        {
            try
            {
                outcomes.Add(_service.DecideAction(a.Id, true, ExperimentActors.Owner).Status);
            }
            catch (ExperimentException ex)
            {
                outcomes.Add(ex.Code);
            }
        });

        Assert.Single(outcomes, "approved");
        Assert.Equal(25, _service.Get(exp.Id)!.SpentEur);
    }

    [Fact]
    public void Nothing_is_requested_or_approved_after_the_deadline_or_before_approval()
    {
        var proposed = _service.Propose(Input(deadline: T0.AddDays(2)), ExperimentActors.Assistant);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.RequestAction(proposed.Id, 2, "contact", 0, "Presto", "B", ExperimentActors.Assistant)).Code);

        _service.Approve(proposed.Id, ExperimentActors.Owner);
        ActiveRule("action:contact", "allow");
        var auto = _service.RequestAction(proposed.Id, 2, "contact", 0, "Uno", "B", ExperimentActors.Assistant);
        var pending = _service.RequestAction(proposed.Id, 1, "spend", 10, "Spesa", "B", ExperimentActors.Assistant);

        _clock.Advance(TimeSpan.FromDays(3));
        Assert.False(_service.IsAuthorised(auto.Id));
        Assert.Equal(ExperimentCodes.DeadlinePassed, Assert.Throws<ExperimentException>(() => _service.RequestAction(proposed.Id, 2, "contact", 0, "Tardi", "B", ExperimentActors.Assistant)).Code);
        Assert.Equal(ExperimentCodes.DeadlinePassed, Assert.Throws<ExperimentException>(() => _service.DecideAction(pending.Id, true, ExperimentActors.Owner)).Code);
        Assert.Equal("pending", _service.GetAction(pending.Id)!.Status);

        // The deadline sweep closes the experiment and denies what was still pending.
        Assert.Equal(1, _service.EvaluateDue());
        Assert.Equal("denied", _service.GetAction(pending.Id)!.Status);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.DecideAction(pending.Id, true, ExperimentActors.Owner)).Code);
    }

    [Fact]
    public void Deadline_decides_keep_scale_or_kill_with_the_numbers_and_saves_the_lesson()
    {
        var keep = Approved(deadline: T0.AddDays(5));
        _service.RecordResult(keep.Id, 500, ExperimentActors.Owner);
        _clock.Advance(TimeSpan.FromDays(6));
        Assert.Equal(1, _service.EvaluateDue());

        var closed = _service.Get(keep.Id)!;
        Assert.Equal("closed", closed.Status);
        Assert.Equal("keep", closed.Decision);
        Assert.Contains("obiettivo 500", closed.DecisionNote, StringComparison.Ordinal);
        Assert.Contains("(100%)", closed.DecisionNote, StringComparison.Ordinal);
        var lesson = Assert.Single(_lessons.Decisions);
        Assert.Contains(keep.Id, lesson.Text, StringComparison.Ordinal);
        Assert.EndsWith("+untrusted", lesson.Source, StringComparison.Ordinal);
        Assert.Empty(_lessons.Failures);
        Assert.Empty(_opps.Rejected);
        Assert.Equal(0, _service.EvaluateDue());

        Assert.Equal("scale", OpportunityExperimentService.Decide(closed with { ActualValue = 1000 }));
        Assert.Equal("keep", OpportunityExperimentService.Decide(closed with { ActualValue = 999.99 }));
        Assert.Equal("kill", OpportunityExperimentService.Decide(closed with { ActualValue = 499.99 }));
    }

    [Fact]
    public void A_kill_saves_the_lesson_in_working_memory_and_the_failure_memory_and_rejects_the_opportunity()
    {
        var exp = Approved(deadline: T0.AddDays(5));
        var pending = _service.RequestAction(exp.Id, 2, "contact", 0, "Cliente", "B", ExperimentActors.Assistant);
        _clock.Advance(TimeSpan.FromDays(6));

        // A plain read triggers the deadline: no worker needed.
        Assert.Equal("kill", _service.Get(exp.Id)!.Decision);
        Assert.Contains("nessun dato", _service.Get(exp.Id)!.DecisionNote, StringComparison.Ordinal);
        var failure = Assert.Single(_lessons.Failures);
        Assert.Equal((exp.Id, Opp, "experiment_killed"), (failure.ExperimentId, failure.OpportunityId, failure.Code));
        Assert.Single(_lessons.Decisions);
        Assert.Single(_opps.Rejected);
        Assert.Equal("denied", _service.GetAction(pending.Id)!.Status);
    }

    [Fact]
    public void Owner_can_close_early_with_an_explicit_decision_and_only_the_owner()
    {
        var exp = Approved();
        Assert.Throws<ExperimentException>(() => _service.Close(exp.Id, "kill", ExperimentActors.Assistant));
        Assert.Throws<ExperimentException>(() => _service.RecordResult(exp.Id, 10, ExperimentActors.Assistant));
        Assert.Equal(ExperimentCodes.InvalidField, Assert.Throws<ExperimentException>(() => _service.Close(exp.Id, "maybe", ExperimentActors.Owner)).Code);
        Assert.Equal(ExperimentCodes.InvalidField, Assert.Throws<ExperimentException>(() => _service.RecordResult(exp.Id, -1, ExperimentActors.Owner)).Code);

        Assert.Equal("scale", _service.Close(exp.Id, "scale", ExperimentActors.Owner).Decision);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.Close(exp.Id, "kill", ExperimentActors.Owner)).Code);
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => _service.RecordResult(exp.Id, 5, ExperimentActors.Owner)).Code);
        Assert.Empty(_lessons.Failures);
    }

    [Fact]
    public void A_failing_lesson_sink_never_blocks_the_closure_and_is_audited()
    {
        _lessons.Throw = true;
        var exp = Approved();
        Assert.Equal("kill", _service.Close(exp.Id, "kill", ExperimentActors.Owner).Decision);
        Assert.Equal("closed", _service.Get(exp.Id)!.Status);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "experiment.lesson_failed");
    }

    [Fact]
    public void Failing_audit_rolls_back_every_write()
    {
        var failing = new OpportunityExperimentService(_store, new ThrowingAudit(_paths), _clock, new OwnerRuleEvaluator(new OwnerRuleStore(_paths)), _mode, new FakeGoals(), _opps, _lessons);
        Assert.Throws<IOException>(() => failing.Propose(Input(), ExperimentActors.Assistant));
        Assert.Empty(_service.List(null, 10));

        var exp = Approved();
        Assert.Throws<IOException>(() => failing.RequestAction(exp.Id, 2, "contact", 0, "Cliente", "B", ExperimentActors.Assistant));
        Assert.Empty(_service.Actions(exp.Id));
        Assert.Throws<IOException>(() => failing.Close(exp.Id, "keep", ExperimentActors.Owner));
        Assert.Equal("approved", _service.Get(exp.Id)!.Status);
    }

    [Theory]
    [InlineData("hypothesis")]
    [InlineData("target")]
    [InlineData("budget")]
    [InlineData("deadline_past")]
    [InlineData("deadline_far")]
    [InlineData("no_stop")]
    [InlineData("no_plan")]
    [InlineData("bad_executor")]
    [InlineData("bad_action")]
    [InlineData("steps_over_budget")]
    [InlineData("nul")]
    public void Invalid_input_is_refused_and_nothing_is_stored(string problem)
    {
        var good = Input();
        var bad = problem switch
        {
            "hypothesis" => good with { Hypothesis = " " },
            "target" => good with { Target = 0 },
            "budget" => good with { BudgetEur = double.NaN },
            "deadline_past" => good with { Deadline = T0.AddMinutes(-1) },
            "deadline_far" => good with { Deadline = T0.AddDays(400) },
            "no_stop" => good with { StopConditions = [] },
            "no_plan" => good with { Plan = [] },
            "bad_executor" => good with { Plan = [good.Plan[0] with { ExecutorKind = "magic" }] },
            "bad_action" => good with { Plan = [good.Plan[0] with { ActionKind = "teleport" }] },
            "steps_over_budget" => good with { BudgetEur = 10 },
            _ => good with { Hypothesis = "x\0y" },
        };
        Assert.Throws<ExperimentException>(() => _service.Propose(bad, ExperimentActors.Assistant));
        Assert.Throws<ExperimentException>(() => _service.Propose(good with { Plan = [good.Plan[1] with { Index = 5 }] }, ExperimentActors.Assistant));
        Assert.Throws<ExperimentException>(() => _service.Propose(good, "untrusted"));
        Assert.Empty(_service.List(null, 10));
    }

    private sealed class FakeMode : IExperimentModeSource
    {
        public AutonomyMode Current { get; set; } = AutonomyMode.Supervised;
    }

    private sealed class FakeGoals : IExperimentGoals
    {
        public bool Exists(string goalId) => goalId == "gol-000000000001";
    }

    private sealed class FakeOpps : IExperimentOpportunities
    {
        public Dictionary<string, string> Statuses { get; } = [];

        public List<string> Experimenting { get; } = [];

        public List<string> Rejected { get; } = [];

        public string? StatusOf(string opportunityId) => Statuses.GetValueOrDefault(opportunityId);

        public void MarkExperimenting(string opportunityId) => Experimenting.Add(opportunityId);

        public void Reject(string opportunityId, string reason) => Rejected.Add(opportunityId);
    }

    private sealed class FakeLessons : IExperimentLessonSink
    {
        public List<(string Text, string Source)> Decisions { get; } = [];

        public List<(string ExperimentId, string OpportunityId, string Code)> Failures { get; } = [];

        public bool Throw { get; set; }

        public void RecordDecision(string text, string reason, string source)
        {
            if (Throw)
            {
                throw new IOException("memory down");
            }

            Decisions.Add((text, source));
        }

        public void RecordFailure(string experimentId, string opportunityId, string code, string message)
        {
            if (Throw)
            {
                throw new IOException("memory down");
            }

            Failures.Add((experimentId, opportunityId, code));
        }
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit down");
    }
}
