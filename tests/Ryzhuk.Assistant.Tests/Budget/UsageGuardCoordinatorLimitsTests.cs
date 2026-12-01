using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>COORD10: owner-set coordinator limits in <see cref="UsageGuard"/>: null = no limit, owner only, validated, and an unreadable row never reads as unlimited.</summary>
public sealed class UsageGuardCoordinatorLimitsTests : IDisposable
{
    private const string Action = "budget.coordinator_limits";
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coordlimits-" + Guid.NewGuid().ToString("n"));
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly UsageGuard _guard;

    public UsageGuardCoordinatorLimitsTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _guard = new UsageGuard(_paths, _audit, _clock);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    public static TheoryData<ActionOrigin> NonOwnerOrigins() => new()
    {
        new ActionOrigin { Type = ActionOriginType.SelfInitiative },
        new ActionOrigin { Type = ActionOriginType.UntrustedContent },
        new ActionOrigin { Type = ActionOriginType.OwnerCommand, Channel = OriginChannel.AssistantOwnerSession, BelowConfidenceThreshold = true },
    };

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; no external input reaches it.")]
    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private long RowCount()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM budget_coord_limits";
        return (long)command.ExecuteScalar()!;
    }

    private void AssertUnreadable(string reason)
    {
        var read = _guard.GetCoordinatorLimits();
        Assert.False(read.Readable, reason);
        Assert.Null(read.Limits);
    }

    [Fact]
    public void With_no_row_the_limits_are_null_explore_10_merge_off_and_readable()
    {
        var read = _guard.GetCoordinatorLimits();

        Assert.True(read.Readable);
        Assert.Equal(CoordinatorLimits.Default, read.Limits);
        Assert.Equal(new CoordinatorLimits(null, null, null, 10, false), read.Limits);
    }

    [Fact]
    public void An_explicit_null_limit_reads_back_as_unlimited_and_readable()
    {
        _guard.SetCoordinatorLimits(new CoordinatorLimits(null, null, null, 10, false), Owner, "c");

        var read = _guard.GetCoordinatorLimits();

        Assert.True(read.Readable);
        Assert.NotNull(read.Limits);
        Assert.Null(read.Limits.RunCents);
        Assert.Null(read.Limits.NodeCents);
        Assert.Null(read.Limits.DayCents);
        Assert.Equal(1, RowCount());
    }

    [Fact]
    public void Set_values_round_trip_and_a_second_set_replaces_the_first()
    {
        var first = new CoordinatorLimits(500, 100, BudgetMoney.MaxCents, 0, true);
        var second = new CoordinatorLimits(null, 7, 0, 100, false);

        _guard.SetCoordinatorLimits(first, Owner, "c1");
        Assert.Equal(first, _guard.GetCoordinatorLimits().Limits);

        _guard.SetCoordinatorLimits(second, Owner, "c2");
        var read = _guard.GetCoordinatorLimits();

        Assert.True(read.Readable);
        Assert.Equal(second, read.Limits);
        Assert.Equal(1, RowCount());
        Assert.Contains(_audit.ReadAll(), r => r.Action == Action && r.Outcome == "allow");
    }

    [Fact]
    public void A_corrupt_row_reads_as_unreadable_not_as_unlimited()
    {
        Exec("INSERT INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)");

        AssertUnreadable("a text run_cents");
    }

    [Theory]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, 'x', NULL, 10, 0)", "text node_cents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, 1.5, 10, 0)", "real day_cents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, X'01', NULL, NULL, 10, 0)", "blob run_cents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, -1, NULL, NULL, 10, 0)", "negative run_cents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, -5, NULL, 10, 0)", "negative node_cents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, 100000000001, 10, 0)", "day_cents above MaxCents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, 100000000001, NULL, NULL, 10, 0)", "run_cents above MaxCents")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, 101, 0)", "explore_pct above 100")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, -1, 0)", "explore_pct below 0")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, 10, 2)", "merge flag 2")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, 10, -1)", "merge flag -1")]
    [InlineData("INSERT INTO budget_coord_limits VALUES (1, NULL, NULL, NULL, 10, 'yes')", "text merge flag")]
    public void Every_malformed_stored_value_reads_as_unreadable(string insert, string reason)
    {
        Exec(insert);

        AssertUnreadable(reason);
    }

    [Fact]
    public void A_row_at_the_exact_bounds_is_readable()
    {
        Exec($"INSERT INTO budget_coord_limits VALUES (1, 0, {BudgetMoney.MaxCents}, NULL, 100, 1)");

        var read = _guard.GetCoordinatorLimits();

        Assert.True(read.Readable);
        Assert.Equal(new CoordinatorLimits(0, BudgetMoney.MaxCents, null, 100, true), read.Limits);
    }

    [Fact]
    public void A_read_exception_is_unreadable_not_unlimited()
    {
        Exec("DROP TABLE budget_coord_limits");

        AssertUnreadable("the table is gone, so the read throws");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Explore_percent_outside_0_100_is_a_validation_error(int pct)
    {
        Assert.Throws<BudgetValidationException>(() => _guard.SetCoordinatorLimits(new CoordinatorLimits(null, null, null, pct, false), Owner, "c"));

        Assert.Equal(0, RowCount());
    }

    [Fact]
    public void A_negative_or_too_large_cent_value_is_a_validation_error()
    {
        var bad = new[]
        {
            new CoordinatorLimits(-1, null, null, 10, false),
            new CoordinatorLimits(null, -1, null, 10, false),
            new CoordinatorLimits(null, null, -1, 10, false),
            new CoordinatorLimits(BudgetMoney.MaxCents + 1, null, null, 10, false),
            new CoordinatorLimits(null, BudgetMoney.MaxCents + 1, null, 10, false),
            new CoordinatorLimits(null, null, long.MaxValue, 10, false),
            new CoordinatorLimits(long.MinValue, null, null, 10, false),
        };

        foreach (var limits in bad)
        {
            Assert.Throws<BudgetValidationException>(() => _guard.SetCoordinatorLimits(limits, Owner, "c"));
        }

        Assert.Equal(0, RowCount());
        Assert.Equal(CoordinatorLimits.Default, _guard.GetCoordinatorLimits().Limits);
    }

    [Theory]
    [MemberData(nameof(NonOwnerOrigins))]
    public void A_non_owner_cannot_set_and_the_deny_is_audited(ActionOrigin origin)
    {
        _guard.SetCoordinatorLimits(new CoordinatorLimits(100, null, null, 10, false), Owner, "c0");

        Assert.Throws<BudgetForbiddenException>(() => _guard.SetCoordinatorLimits(new CoordinatorLimits(null, null, null, 50, true), origin, "c1"));

        Assert.Equal(new CoordinatorLimits(100, null, null, 10, false), _guard.GetCoordinatorLimits().Limits);
        Assert.Contains(_audit.ReadAll(), r => r.Action.StartsWith(Action, StringComparison.Ordinal) && r.Outcome == "deny");
    }

    [Fact]
    public void A_non_owner_with_an_invalid_value_is_forbidden_before_validation()
    {
        var assistant = new ActionOrigin { Type = ActionOriginType.SelfInitiative };

        Assert.Throws<BudgetForbiddenException>(() => _guard.SetCoordinatorLimits(new CoordinatorLimits(-1, null, null, 500, false), assistant, "c"));
    }

    [Fact]
    public void Setting_does_not_touch_usage_caps_or_model_caps()
    {
        _guard.SetCaps(new UsageCaps(100, 200, 300), Owner, "c");
        _guard.SetModelCap("m1", 50, Owner, "c");
        var caps = _guard.GetCaps();
        var modelCaps = _guard.GetModelCaps();

        _guard.SetCoordinatorLimits(new CoordinatorLimits(1, 2, 3, 40, true), Owner, "c");

        Assert.Equal(caps, _guard.GetCaps());
        Assert.Equal(modelCaps, _guard.GetModelCaps());
    }

    [Fact]
    public void The_audit_detail_carries_only_the_correlation_and_numbers()
    {
        _guard.SetCoordinatorLimits(new CoordinatorLimits(5, null, 9, 20, true), Owner, "corr-1");

        var record = Assert.Single(_audit.ReadAll(), r => r.Action == Action && r.Outcome == "allow");
        Assert.Equal("correlation=corr-1 run_cents=5 node_cents=unset day_cents=9 explore_pct=20 merge_requires_owner=true", record.Detail);
    }

    [Fact]
    public async Task Parallel_setters_leave_one_row_with_one_of_the_written_values()
    {
        var values = Enumerable.Range(1, 16).Select(i => new CoordinatorLimits(i, i * 2, null, i, i % 2 == 0)).ToArray();

        await Task.WhenAll(values.Select(v => Task.Run(() => _guard.SetCoordinatorLimits(v, Owner, "c"))));

        var read = _guard.GetCoordinatorLimits();
        Assert.True(read.Readable);
        Assert.Contains(read.Limits!, values);
        Assert.Equal(1, RowCount());
    }

    [Fact]
    public void A_new_guard_over_the_same_database_sees_the_stored_limits()
    {
        _guard.SetCoordinatorLimits(new CoordinatorLimits(10, null, null, 30, true), Owner, "c");

        var again = new UsageGuard(_paths, _audit, _clock);

        Assert.Equal(new CoordinatorLimits(10, null, null, 30, true), again.GetCoordinatorLimits().Limits);
    }

    [Fact]
    public void A_failing_allow_audit_leaves_the_coordinator_limits_and_the_usage_caps_unchanged()
    {
        var before = new CoordinatorLimits(10, 5, 20, 30, true);
        var capsBefore = new UsageCaps(100, 200, 300);
        _guard.SetCoordinatorLimits(before, Owner, "c");
        _guard.SetCaps(capsBefore, Owner, "c");
        var failing = new UsageGuard(_paths, new FailingAudit(_paths), _clock);

        Assert.Throws<IOException>(() => failing.SetCoordinatorLimits(new CoordinatorLimits(null, null, null, 90, false), Owner, "c"));
        Assert.Throws<IOException>(() => failing.SetCaps(new UsageCaps(null, null, null), Owner, "c"));

        Assert.Equal(before, _guard.GetCoordinatorLimits().Limits);
        Assert.Equal(capsBefore, _guard.GetCaps());
    }

    [Fact]
    public void A_failing_allow_audit_on_a_fresh_database_stores_no_row()
    {
        var failing = new UsageGuard(_paths, new FailingAudit(_paths), _clock);

        Assert.Throws<IOException>(() => failing.SetCoordinatorLimits(new CoordinatorLimits(1, 2, 3, 40, true), Owner, "c"));
        Assert.Throws<IOException>(() => failing.SetCaps(new UsageCaps(1, 2, 3), Owner, "c"));

        Assert.Equal(0, RowCount());
        Assert.Equal(CoordinatorLimits.Default, _guard.GetCoordinatorLimits().Limits);
        Assert.Equal(new UsageCaps(null, null, null), _guard.GetCaps());
    }

    [Fact]
    public void A_failing_allow_audit_leaves_the_model_caps_unchanged_on_the_insert_update_and_remove_paths()
    {
        var failing = new UsageGuard(_paths, new FailingAudit(_paths), _clock);

        // Insert path: a model with no cap yet stays without one.
        Assert.Throws<IOException>(() => failing.SetModelCap("model-new", 500, Owner, "c"));
        Assert.Empty(_guard.GetModelCaps());

        // Update and remove paths: the stored cap stays what it was.
        _guard.SetModelCap("model-a", 100, Owner, "c");
        Assert.Throws<IOException>(() => failing.SetModelCap("model-a", 900, Owner, "c"));
        Assert.Equal(100, _guard.GetModelCaps()["model-a"]);
        Assert.Throws<IOException>(() => failing.SetModelCap("model-a", null, Owner, "c"));
        Assert.Throws<IOException>(() => failing.SetModelCap("model-a", 0, Owner, "c"));
        Assert.Equal(new Dictionary<string, long> { ["model-a"] = 100 }, _guard.GetModelCaps());
    }

    [Fact]
    public void A_successful_model_cap_write_leaves_one_allow_audit_row()
    {
        _guard.SetModelCap("model-a", 100, Owner, "corr-1");

        var rows = _audit.ReadAll().Where(r => r.Action == "budget.model_cap").ToList();
        Assert.Single(rows);
        Assert.Equal("allow", rows[0].Outcome);
    }

    private sealed class FailingAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            outcome == "allow" && action is "budget.coordinator_limits" or "budget.usage_caps" or "budget.model_cap"
                ? throw new IOException("audit ledger unavailable (test)")
                : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
