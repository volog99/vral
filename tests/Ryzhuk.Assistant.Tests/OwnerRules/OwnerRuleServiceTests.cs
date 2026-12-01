using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>TASK-047a1: register, service (who may write) and evaluator (what the rules say). Real SQLite in a temp root, real audit ledger.</summary>
public sealed class OwnerRuleServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-owner-rules-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly OwnerRuleStore _store;
    private readonly AuditLedger _audit;
    private readonly OwnerRuleService _service;
    private readonly OwnerRuleEvaluator _evaluator;

    public OwnerRuleServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _store = new OwnerRuleStore(_paths);
        _audit = new AuditLedger(_paths);
        _service = new OwnerRuleService(_store, _audit, TimeProvider.System);
        _evaluator = new OwnerRuleEvaluator(_store);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private static OwnerRuleInput Input(string scope = "action:spend", string effect = "allow", double? max = null, string text = "Posso spendere fino a un tetto") => new(text, scope, effect, max);

    private OwnerRule ActiveRule(string scope, string effect, double? max = null)
    {
        var rule = _service.Propose(Input(scope, effect, max), OwnerRuleActors.Owner);
        return _service.Activate(rule.Id, OwnerRuleActors.Owner);
    }

    [Theory]
    [InlineData("action:x\n")]
    [InlineData("scoring\n")]
    [InlineData("experiment\n")]
    public void Scope_with_a_trailing_newline_is_rejected(string scope)
    {
        Assert.False(OwnerRuleScopes.IsValid(scope));
        var ex = Assert.Throws<OwnerRuleException>(() => _service.Propose(Input(scope), OwnerRuleActors.Owner));
        Assert.Equal(OwnerRuleCodes.InvalidScope, ex.Code);
    }

    [Fact]
    public void Ids_are_sequential_and_new_rules_start_proposed()
    {
        var first = _service.Propose(Input(), OwnerRuleActors.Owner);
        var second = _service.Propose(Input(), OwnerRuleActors.Assistant);
        Assert.Equal("R-001", first.Id);
        Assert.Equal("R-002", second.Id);
        Assert.All(new[] { first, second }, r => Assert.Equal("proposed", r.Status));
        Assert.Equal("assistant", second.ProposedBy);
    }

    [Fact]
    public void Assistant_can_only_propose_never_activate_amend_or_revoke()
    {
        var proposed = _service.Propose(Input(), OwnerRuleActors.Assistant);

        foreach (var attempt in new Action[]
        {
            () => _service.Activate(proposed.Id, OwnerRuleActors.Assistant),
            () => _service.Amend(proposed.Id, Input(), OwnerRuleActors.Assistant),
            () => _service.Revoke(proposed.Id, OwnerRuleActors.Assistant),
            () => _service.Activate(proposed.Id, "untrusted"),
            () => _service.Propose(Input(), "untrusted"),
        })
        {
            Assert.Equal(OwnerRuleCodes.Forbidden, Assert.Throws<OwnerRuleException>(attempt).Code);
        }

        Assert.Equal("proposed", _service.Get(proposed.Id)!.Status);
        Assert.Single(_store.History(proposed.Id));
    }

    [Fact]
    public void Unconfirmed_rule_is_ignored_and_uncovered_situation_asks()
    {
        var deny = _service.Propose(Input("action:publish", "deny"), OwnerRuleActors.Owner);
        Assert.Equal(new OwnerRuleVerdict(OwnerRuleOutcome.Ask, null), _evaluator.Evaluate("action:publish"));

        var allow = _service.Propose(Input("action:spend", "allow"), OwnerRuleActors.Assistant);
        Assert.Equal(OwnerRuleVerdict.Uncovered, _evaluator.Evaluate("action:spend", 1));

        _service.Activate(deny.Id, OwnerRuleActors.Owner);
        Assert.Equal(new OwnerRuleVerdict(OwnerRuleOutcome.Deny, deny.Id), _evaluator.Evaluate("action:publish"));
        Assert.Equal(OwnerRuleVerdict.Uncovered, _evaluator.Evaluate("action:contact"));
        Assert.Equal("proposed", _service.Get(allow.Id)!.Status);
    }

    [Fact]
    public void Revoked_rule_stops_applying_and_cannot_come_back()
    {
        var rule = ActiveRule("action:spend", "allow");
        Assert.Equal(new OwnerRuleVerdict(OwnerRuleOutcome.Allow, rule.Id), _evaluator.Evaluate("action:spend"));

        var revoked = _service.Revoke(rule.Id, OwnerRuleActors.Owner);
        Assert.Equal("revoked", revoked.Status);
        Assert.NotNull(revoked.RevokedAt);
        Assert.Equal(OwnerRuleVerdict.Uncovered, _evaluator.Evaluate("action:spend"));

        Assert.Equal(OwnerRuleCodes.InvalidState, Assert.Throws<OwnerRuleException>(() => _service.Activate(rule.Id, OwnerRuleActors.Owner)).Code);
        Assert.Equal(OwnerRuleCodes.InvalidState, Assert.Throws<OwnerRuleException>(() => _service.Revoke(rule.Id, OwnerRuleActors.Owner)).Code);
        Assert.Equal(OwnerRuleCodes.InvalidState, Assert.Throws<OwnerRuleException>(() => _service.Amend(rule.Id, Input(), OwnerRuleActors.Owner)).Code);
    }

    [Fact]
    public void Deny_wins_over_allow_and_allow_cap_is_fail_closed()
    {
        var allow = ActiveRule("action:spend", "allow", 50);
        Assert.Equal(OwnerRuleOutcome.Allow, _evaluator.Evaluate("action:spend", 50).Outcome);
        Assert.Equal(new OwnerRuleVerdict(OwnerRuleOutcome.Ask, allow.Id), _evaluator.Evaluate("action:spend", 50.01));
        Assert.Equal(OwnerRuleOutcome.Ask, _evaluator.Evaluate("action:spend").Outcome);
        Assert.Equal(OwnerRuleOutcome.Ask, _evaluator.Evaluate("action:spend", double.NaN).Outcome);
        Assert.Equal(OwnerRuleOutcome.Ask, _evaluator.Evaluate("action:spend", -1).Outcome);

        var deny = ActiveRule("action:spend", "deny");
        Assert.Equal(new OwnerRuleVerdict(OwnerRuleOutcome.Deny, deny.Id), _evaluator.Evaluate("action:spend", 1));
    }

    [Fact]
    public void Amending_an_active_rule_sends_it_back_to_proposed_and_keeps_every_version()
    {
        var rule = ActiveRule("action:spend", "allow", 10);
        var amended = _service.Amend(rule.Id, Input("action:spend", "allow", 5000, "Tetto piu alto"), OwnerRuleActors.Owner);

        Assert.Equal("proposed", amended.Status);
        Assert.Null(amended.ActivatedAt);
        Assert.Equal(OwnerRuleVerdict.Uncovered, _evaluator.Evaluate("action:spend", 100));

        _service.Activate(rule.Id, OwnerRuleActors.Owner);
        Assert.Equal(OwnerRuleOutcome.Allow, _evaluator.Evaluate("action:spend", 100).Outcome);

        var history = _store.History(rule.Id);
        Assert.Equal(["proposed", "activated", "amended", "activated"], history.Select(h => h.Event).ToArray());
        Assert.Equal([1, 2, 3, 4], history.Select(h => h.Version).ToArray());
        Assert.Equal(10, history[0].MaxAmountEur);
        Assert.Equal(5000, history[3].MaxAmountEur);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Test: literal SQL.")]
    public void Version_history_is_append_only_in_the_database()
    {
        var rule = _service.Propose(Input(), OwnerRuleActors.Owner);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString());
        connection.Open();
        foreach (var sql in new[] { "UPDATE owner_rule_versions SET text = 'x'", "DELETE FROM owner_rule_versions" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        }

        Assert.Single(_store.History(rule.Id));
    }

    [Fact]
    public void Failing_audit_rolls_the_change_back()
    {
        var rule = _service.Propose(Input(), OwnerRuleActors.Owner);
        var failing = new OwnerRuleService(_store, new ThrowingAudit(_paths), TimeProvider.System);

        Assert.Throws<IOException>(() => failing.Activate(rule.Id, OwnerRuleActors.Owner));
        Assert.Throws<IOException>(() => failing.Propose(Input(), OwnerRuleActors.Owner));

        Assert.Equal("proposed", _service.Get(rule.Id)!.Status);
        Assert.Single(_store.History(rule.Id));
        Assert.Single(_service.List(null, 10));
    }

    [Fact]
    public void Concurrent_proposals_get_distinct_ids()
    {
        var ids = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 12, _ => ids.Add(_service.Propose(Input(), OwnerRuleActors.Owner).Id));
        Assert.Equal(12, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("", "action:spend", "allow", null)]
    [InlineData("   ", "action:spend", "allow", null)]
    [InlineData("ok", "everything", "allow", null)]
    [InlineData("ok", "action:", "allow", null)]
    [InlineData("ok", "action:Spend", "allow", null)]
    [InlineData("ok", "action:spend", "maybe", null)]
    [InlineData("ok", "action:spend", "deny", 10.0)]
    [InlineData("ok", "action:spend", "allow", -1.0)]
    [InlineData("ok", "action:spend", "allow", double.PositiveInfinity)]
    [InlineData("nul\0byte", "action:spend", "allow", null)]
    public void Invalid_input_is_refused_and_nothing_is_stored(string text, string scope, string effect, double? max)
    {
        Assert.Throws<OwnerRuleException>(() => _service.Propose(new OwnerRuleInput(text, scope, effect, max), OwnerRuleActors.Owner));
        Assert.Throws<OwnerRuleException>(() => _service.Propose(new OwnerRuleInput(new string('x', OwnerRuleService.MaxTextLength + 1), "scoring", "ask", null), OwnerRuleActors.Owner));
        Assert.Empty(_service.List(null, 10));
    }

    [Fact]
    public void Italian_text_round_trips_and_audit_never_carries_it()
    {
        var text = "Non spendere più di 20 € senza chiedermelo – già deciso\r\nsì";
        var rule = _service.Propose(Input("action:spend", "ask", null, text), OwnerRuleActors.Owner);
        Assert.Equal(text, _service.Get(rule.Id)!.Text);

        var records = _audit.ReadAll().Where(r => r.Action.StartsWith("owner_rule.", StringComparison.Ordinal)).ToList();
        Assert.Single(records);
        Assert.DoesNotContain("spendere", System.Text.Json.JsonSerializer.Serialize(records), StringComparison.Ordinal);
        Assert.Contains(rule.Id, records[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_failure_makes_the_evaluator_ask()
    {
        ActiveRule("action:spend", "allow");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE owner_rules RENAME TO owner_rules_gone";
            command.ExecuteNonQuery();
        }

        Assert.Equal(OwnerRuleVerdict.Uncovered, _evaluator.Evaluate("action:spend", 1));
    }

    private sealed class ThrowingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit down");
    }
}
