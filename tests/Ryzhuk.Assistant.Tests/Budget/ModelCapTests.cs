using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Chat;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;
using Ryzhuk.Assistant.Tests.Chat;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>SERVIZI1B: the owner-set daily EUR cap per model id: over the cap the spend check asks the owner, never denies or allows silently.</summary>
public sealed class ModelCapTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private static readonly ActionOrigin Assistant = new() { Type = ActionOriginType.SelfInitiative };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-modelcap-" + Guid.NewGuid().ToString("n"));
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly BudgetService _budget;
    private readonly UsageGuard _usage;

    public ModelCapTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _usage = new UsageGuard(_paths, _audit, _clock);
        _budget = new BudgetService(new BudgetStore(_paths), _audit, _clock, _usage);
        _budget.UpdateSettings(new BudgetSettingsUpdate(100m, "no_confirm", null, null, null, null, "Mac Studio", 0m), Owner, "c");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    private void Book(string model, decimal eur) => _budget.RecordModelSpend(model, eur, "p", "c", "corr");

    [Fact]
    public void Model_cap_asks_when_day_spend_would_exceed()
    {
        _usage.SetModelCap("m1", 100, Owner, "c");
        Book("m1", 0.80m);

        var capped = _budget.EvaluateSpend(0.30m, "p", origin: Owner, correlationId: "c", model: "m1");
        var free = _budget.EvaluateSpend(0.30m, "p", origin: Owner, correlationId: "c", model: "m2");

        Assert.Equal(SpendDecision.RequiresApproval, capped.Decision);
        Assert.Equal("usage_model_day_eur", capped.Limit);
        Assert.Equal(SpendDecision.Allowed, free.Decision);
    }

    [Fact]
    public void Model_cap_counts_only_today_and_same_model()
    {
        _usage.SetModelCap("m1", 100, Owner, "c");
        Book("m1", 0.90m); // yesterday
        _clock.Advance(TimeSpan.FromDays(1));
        Book("m2", 0.90m); // another model
        Book("m1", 0.80m);

        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(0.20m, "p", model: "m1").Decision);
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(0.21m, "p", model: "m1").Decision);
    }

    [Fact]
    public void Model_cap_matches_a_long_model_id_as_it_is_booked()
    {
        // The usage ledger keeps 60 characters of the source: a longer id is checked under the same key, never silently uncapped.
        var longId = new string('m', 60) + "-tail";
        _usage.SetModelCap(longId[..60], 100, Owner, "c");
        Book(longId, 0.80m);

        var evaluation = _budget.EvaluateSpend(0.30m, "p", model: longId);

        Assert.Equal(SpendDecision.RequiresApproval, evaluation.Decision);
        Assert.Equal("usage_model_day_eur", evaluation.Limit);
    }

    [Fact]
    public void Strong_call_over_model_cap_requires_approval()
    {
        var settings = new ChatSettings { Routing = new ModelRoutingSettings { StrongModel = "strong-1", EstimatedCostPerCallEur = 0.10m } };
        var client = new FakeStrongClient();
        var approvals = new ApprovalsService(new ApprovalStore(_paths), _audit, new AssistantEventBus());
        var gateway = new StrongModelGateway(client, _budget, approvals, _audit, settings);
        _usage.SetModelCap("strong-1", 50, Owner, "c");
        Book("strong-1", 0.50m);
        var entries = _budget.GetSummary(Owner, "c");
        var spends = _audit.ReadAll().Count(r => r.Action.StartsWith("budget.model_spend", StringComparison.Ordinal));

        var evaluation = gateway.Evaluate(Owner, "c");

        Assert.NotNull(evaluation);
        Assert.Equal(SpendDecision.RequiresApproval, evaluation.Decision);
        Assert.Equal("usage_model_day_eur", evaluation.Limit);
        Assert.Empty(client.Calls);
        Assert.Equal(spends, _audit.ReadAll().Count(r => r.Action.StartsWith("budget.model_spend", StringComparison.Ordinal)));
        Assert.Equal(entries.ExpensesOneOffCents, _budget.GetSummary(Owner, "c").ExpensesOneOffCents);
    }

    [Fact]
    public void Unreadable_model_caps_fail_closed()
    {
        _usage.SetModelCap("m1", 100, Owner, "c");
        using (var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString()))
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE budget_model_caps; CREATE TABLE budget_model_caps (broken INTEGER);";
            command.ExecuteNonQuery();
        }

        var evaluation = _budget.EvaluateSpend(0.01m, "p", model: "m1");

        Assert.Equal(SpendDecision.RequiresApproval, evaluation.Decision);
        Assert.Equal("usage_unavailable", evaluation.Limit);
        Assert.Contains(_audit.ReadAll(), r => r.Action == "budget.spend_check" && r.Outcome == "require_approval");
    }

    [Fact]
    public void Set_model_cap_owner_only_and_validated()
    {
        Assert.Throws<BudgetForbiddenException>(() => _usage.SetModelCap("m1", 100, Assistant, "c"));
        Assert.Contains(_audit.ReadAll(), r => r.Action == "budget.model_cap" && r.Outcome == "deny");
        Assert.Empty(_usage.GetModelCaps());

        _usage.SetModelCap("m1", 10, Owner, "c");
        Assert.Contains(_audit.ReadAll(), r => r.Action == "budget.model_cap" && r.Outcome == "allow");
        Assert.Equal(SpendDecision.RequiresApproval, _budget.EvaluateSpend(0.20m, "p", model: "m1").Decision);
        _usage.SetModelCap("m1", null, Owner, "c");
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(0.20m, "p", model: "m1").Decision);
        _usage.SetModelCap("m1", 10, Owner, "c");
        _usage.SetModelCap("m1", 0, Owner, "c");
        Assert.Equal(SpendDecision.Allowed, _budget.EvaluateSpend(0.20m, "p", model: "m1").Decision);
        Assert.Empty(_usage.GetModelCaps());

        Assert.Throws<BudgetValidationException>(() => _usage.SetModelCap("m1", -1, Owner, "c"));
        Assert.Throws<BudgetValidationException>(() => _usage.SetModelCap("m1", BudgetMoney.MaxCents + 1, Owner, "c"));
        foreach (var bad in new[] { "", " ", new string('a', 61), "m 1", "m\t1", "m\u00001", "m\u00071", "m\n1" })
        {
            Assert.Throws<BudgetValidationException>(() => _usage.SetModelCap(bad, 10, Owner, "c"));
        }

        Assert.Empty(_usage.GetModelCaps());
        _usage.SetModelCap(new string('a', 60), 10, Owner, "c");
        Assert.Equal(10, _usage.GetModelCaps()[new string('a', 60)]);
    }

    [Fact]
    public void No_model_cap_keeps_existing_decision()
    {
        // Production defaults: fresh data dir, the owner's default settings, no cap of any kind.
        var root = Path.Combine(Path.GetTempPath(), "rz-modelcap-default-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var paths = new AssistantDataPaths(root);
            var audit = new AuditLedger(paths);
            var budget = new BudgetService(new BudgetStore(paths), audit, _clock, new UsageGuard(paths, audit, _clock));
            var without = budget.EvaluateSpend(0.30m, "p");
            var withModel = budget.EvaluateSpend(0.30m, "p", model: "m1");

            Assert.Equal(without.Decision, withModel.Decision);
            Assert.Equal(without.Limit, withModel.Limit);
            Assert.NotEqual("usage_model_day_eur", withModel.Limit);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TestDirectories.DeleteRecursive(root);
        }
    }
}
