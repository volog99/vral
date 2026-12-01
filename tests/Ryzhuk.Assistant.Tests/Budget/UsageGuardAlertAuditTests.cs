using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.Autonomy;

namespace Ryzhuk.Assistant.Tests.Budget;

/// <summary>BUDGETALERT1: the 80% alert row and its audit are one unit (a failing audit stores no row, so the next call retries), Record never fails because of it, and the live event follows the commit.</summary>
public sealed class UsageGuardAlertAuditTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
    private const string ModelSpend = "budget.model_spend";
    private const string UsageAlert = "budget.usage_alert";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-alertaudit-" + Guid.NewGuid().ToString("n"));
    private readonly MissionLimitsTestSupport.MutableClock _clock = new(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly FailableAudit _audit;
    private readonly AssistantEventBus _bus = new();
    private readonly UsageGuard _usage;

    public UsageGuardAlertAuditTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new FailableAudit(_paths);
        _usage = new UsageGuard(_paths, _audit, _clock, _bus);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        TestDirectories.DeleteRecursive(_root);
    }

    private IReadOnlyList<AuditRecord> AuditOf(string action) => _audit.ReadAll().Where(r => r.Action == action).ToList();

    private int Events() => _bus.GetRecent().Count(e => e.Type == UsageGuard.AlertEventType);

    [Fact]
    public void A_failing_alert_audit_stores_no_row_and_Record_still_succeeds_and_the_next_call_writes_row_audit_and_event_once()
    {
        _usage.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");
        _audit.FailAction = UsageAlert;

        var crossing = Record.Exception(() => _usage.Record("m", 850, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0)); // 85% of 1000

        Assert.Null(crossing); // the caller's booking never fails because of the alert audit
        Assert.Empty(_usage.Alerts(50)); // no row: the next call must retry
        Assert.Empty(AuditOf(UsageAlert));
        Assert.Equal(0, Events()); // no live event for an alert that has no audit

        _audit.FailAction = null;
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 2, 0);
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 3, 0); // a third call adds nothing

        var alert = Assert.Single(_usage.Alerts(50), a => a.Metric == "mission_tokens");
        Assert.Equal("mis-1", alert.Subject);
        Assert.Single(AuditOf(UsageAlert));
        Assert.Equal(1, Events());
    }

    [Fact]
    public async Task Concurrent_Record_calls_crossing_80_percent_on_two_guards_raise_one_row_one_audit_and_one_event()
    {
        var second = new UsageGuard(_paths, _audit, _clock, _bus); // a second instance on the same database: a per-instance lock must not be the only guard
        _usage.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");

        var workers = Enumerable.Range(0, 16)
            .Select(i => Task.Run(() => (i % 2 == 0 ? _usage : second).Record("m", 100, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0)))
            .ToArray();
        await Task.WhenAll(workers); // a worker's exception fails the test here with its own message

        Assert.Single(_usage.Alerts(50), a => a.Metric == "mission_tokens");
        Assert.Single(AuditOf(UsageAlert));
        Assert.Equal(1, Events());
    }

    [Fact]
    public void A_failing_audit_for_one_metric_does_not_stop_the_alert_of_the_next_metric()
    {
        _usage.SetCaps(new UsageCaps(null, 1000, 1000), Owner, "c");
        _audit.FailMatch = "metric=mission_tokens";

        _usage.Record("m", 900, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0);

        Assert.Equal(["day_tokens"], _usage.Alerts(50).Select(a => a.Metric).ToArray());
        Assert.Single(AuditOf(UsageAlert));
        Assert.Equal(1, Events());
    }

    [Fact]
    public void A_retried_deferred_booking_writes_model_spend_once_when_the_first_pass_had_none()
    {
        var budget = new BudgetService(new BudgetStore(_paths), _audit, _clock, _usage);
        const string EntryId = "entry-deferred-1";
        _audit.FailAction = ModelSpend;

        Assert.Throws<IOException>(() => budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: EntryId)); // the ledger row exists, the audit does not
        Assert.Empty(AuditOf(ModelSpend));

        _audit.FailAction = null;
        var retried = budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: EntryId);
        budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: EntryId); // and a further retry adds nothing

        Assert.Equal(EntryId, retried.Id);
        var record = Assert.Single(AuditOf(ModelSpend));
        Assert.Equal("ok", record.Outcome);
        Assert.Contains($"id={EntryId}", record.Detail, StringComparison.Ordinal);
        Assert.Equal(1, budget.GetSummary(Owner, "c").Entries.Count(e => e.Id == EntryId));
    }

    [Fact]
    public void A_retried_deferred_booking_after_an_ok_record_writes_no_second_model_spend()
    {
        var budget = new BudgetService(new BudgetStore(_paths), _audit, _clock, _usage);
        budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: "entry-deferred-2");

        budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: "entry-deferred-2");

        Assert.Single(AuditOf(ModelSpend));
    }

    private const string AlertError = "budget.usage_alert_error";

    private void BreakAlertStore()
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE budget_usage_alerts";
        command.ExecuteNonQuery();
    }

    [Fact]
    public void A_failing_alert_store_leaves_one_error_audit_per_key_and_cause_and_Record_still_succeeds()
    {
        _usage.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");
        BreakAlertStore();

        var first = Record.Exception(() => _usage.Record("m", 850, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0));
        var second = Record.Exception(() => _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 2, 0));
        var third = Record.Exception(() => _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 3, 0));

        Assert.Null(first);
        Assert.Null(second);
        Assert.Null(third);
        var error = Assert.Single(AuditOf(AlertError)); // three failing calls, one record: no flood
        Assert.Equal("error", error.Outcome);
        Assert.Contains("key=", error.Detail, StringComparison.Ordinal);
        Assert.Contains("mission_tokens", error.Detail, StringComparison.Ordinal);
        Assert.Contains("cause=SqliteException", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("no such table", error.Detail + error.Reason, StringComparison.OrdinalIgnoreCase); // the exception message is never written
        Assert.Empty(AuditOf(UsageAlert));
        Assert.Equal(0, Events());
    }

    [Fact]
    public void A_new_cause_for_the_same_key_writes_a_second_error_record_and_a_failing_error_audit_never_fails_Record()
    {
        _usage.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");
        _audit.FailAction = UsageAlert;
        _usage.Record("m", 850, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0);
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 2, 0);
        Assert.Contains("cause=IOException", Assert.Single(AuditOf(AlertError)).Detail, StringComparison.Ordinal);

        _audit.FailAction = null;
        BreakAlertStore();
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 3, 0);
        Assert.Equal(2, AuditOf(AlertError).Count); // IOException, then SqliteException

        _audit.FailAction = AlertError; // the error audit itself fails
        _usage.SetCaps(new UsageCaps(null, 1000, 1000), Owner, "c");
        var failing = Record.Exception(() => _usage.Record("m", 900, 0, 1, new DateOnly(2026, 10, 19), "mis-2", 1, 0));
        Assert.Null(failing);
    }

    [Fact]
    public void A_failing_first_error_audit_write_does_not_suppress_the_next_one_for_the_same_key_and_cause()
    {
        _usage.SetCaps(new UsageCaps(null, 1000, null), Owner, "c");
        BreakAlertStore();
        _audit.FailAction = AlertError; // the first error record cannot be written

        var first = Record.Exception(() => _usage.Record("m", 850, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 1, 0));
        Assert.Null(first);
        Assert.Empty(AuditOf(AlertError));

        _audit.FailAction = null;
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 2, 0);
        _usage.Record("m", 10, 0, 1, new DateOnly(2026, 10, 19), "mis-1", 3, 0); // the same cause again, now recorded: no flood

        Assert.Contains("cause=SqliteException", Assert.Single(AuditOf(AlertError)).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_retried_deferred_booking_with_an_unparsable_ledger_line_still_writes_model_spend()
    {
        var budget = new BudgetService(new BudgetStore(_paths), _audit, _clock, _usage);
        const string EntryId = "entry-deferred-3";
        _audit.FailAction = ModelSpend;
        Assert.Throws<IOException>(() => budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: EntryId));

        // One unreadable line in the middle of the ledger, followed by a readable one (so the ledger itself can still append).
        File.AppendAllText(_paths.AuditLogPath, "this is not json\n" + System.Text.Json.JsonSerializer.Serialize(new AuditRecord { Seq = 9999, At = "2026-10-19T10:00:00.0000000+00:00", Actor = "test", Action = "test.filler", Outcome = "ok", Prev = "0" }) + "\n");
        _audit.FailAction = null;

        var retried = Record.Exception(() => budget.RecordModelSpend("m", 0.05m, "p", "c", "corr-1", entryId: EntryId));

        Assert.Null(retried); // a throwing retry would keep the deferred marker for ever
        var lines = TestDirectories.ReadSharedLines(_paths.AuditLogPath);
        Assert.Single(lines, l => l.Contains(ModelSpend, StringComparison.Ordinal) && l.Contains($"id={EntryId}", StringComparison.Ordinal));
    }

    private sealed class FailableAudit(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public string? FailAction { get; set; }

        public string? FailMatch { get; set; }

        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            (FailAction is not null && action == FailAction) || (FailMatch is not null && detail.Contains(FailMatch, StringComparison.Ordinal))
                ? throw new IOException("audit ledger unavailable (test)")
                : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }
}
