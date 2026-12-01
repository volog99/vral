using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD9 fix round: no cost row is lost to a crash right after the step end, and a notice failure never reads as a missing cost.</summary>
public sealed class CoordinatorCostCrashTests : IDisposable
{
    private readonly ReconcilerRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private CoordinatorReconciler Restarted() =>
        new(new CoordinatorStore(_rig.Paths), new CoordinatorJournal(_rig.Paths, _rig.Clock), _rig.Runner, _rig.Cards, _rig.Stop, _rig.Clock, new CoordinatorCostLedger(_rig.Paths, _rig.Clock, _rig.Store), new CoordinatorEscrow(_rig.Paths, _rig.Usage, _rig.Clock));

    private int CostRows()
    {
        var count = Scalar("SELECT COUNT(*) FROM coord_cost");
        return count;
    }

    [SuppressMessage("Security", "CA2100", Justification = "Test-only: fixed SQL literals written in this file, no external input.")]
    private int Scalar(string sql)
    {
        using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Simulates the process dying at an append: any journal row matching <paramref name="when"/> aborts until <see cref="Heal"/>.</summary>
    private void CrashOnAppend(string when)
    {
        Exec("CREATE TRIGGER crash_sim BEFORE INSERT ON coord_journal WHEN " + when + " BEGIN SELECT RAISE(ABORT, 'simulated crash'); END;");
    }

    private void Heal() => Exec("DROP TRIGGER IF EXISTS crash_sim");

    [SuppressMessage("Security", "CA2100", Justification = "Test-only: fixed SQL literals written in this file, no external input.")]
    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open("Data Source=" + _rig.Paths.DatabasePath);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task A_crash_right_after_the_runner_answers_leaves_the_cost_row_and_recovery_books_it_once()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 7);
        CrashOnAppend("NEW.event = 'step_finished'");

        await Assert.ThrowsAnyAsync<Exception>(() => _rig.Reconciler.TickAsync(run.Id, default));

        Assert.Equal(1, CostRows());
        Heal();
        _rig.Runner.QueryOutcome = CountingStepRunner.Ok(cents: 7);
        await Restarted().RecoverAsync(default);
        Assert.Equal(1, CostRows());
        Assert.Equal(7L, _rig.Ledger.RunCents(run.Id));
        Assert.Equal(1, _rig.Runner.Calls);
    }

    [Fact]
    public async Task A_crash_in_recovery_right_after_the_query_answer_leaves_the_cost_row_and_a_second_recovery_keeps_one()
    {
        var run = _rig.ApprovedRun("a1");
        var node = _rig.Node(run.Id, "a1");
        var key = node.Id + ":1";
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: key, Attempt: 1));
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, key, incrementAttempt: true));
        _rig.Runner.QueryOutcome = CountingStepRunner.Ok(cents: 9);
        CrashOnAppend("NEW.event = 'step_finished'");

        await Assert.ThrowsAnyAsync<Exception>(() => Restarted().RecoverAsync(default));

        Assert.Equal(1, CostRows());
        Heal();
        await Restarted().RecoverAsync(default);
        Assert.Equal(1, CostRows());
        Assert.Equal(9L, _rig.Ledger.RunCents(run.Id));
    }

    [Fact]
    public async Task A_crash_right_after_the_settle_transition_still_leaves_exactly_one_cost_row()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok("needs_owner", "exec:run-9", cents: null);
        await _rig.Reconciler.TickAsync(run.Id, default);
        Assert.Equal(0, CostRows());
        _rig.Runner.ResultOutcomes.Enqueue(CountingStepRunner.Ok("step_succeeded", "exec:run-9", cents: 31));
        CrashOnAppend("NEW.event = 'node_state' AND NEW.data_json LIKE '%to_verify%'");

        await Assert.ThrowsAnyAsync<Exception>(() => _rig.Reconciler.TickAsync(run.Id, default));

        Assert.Equal(1, CostRows());
        Heal();
        Assert.Equal(31L, _rig.Ledger.RunCents(run.Id));
    }

    [Fact]
    public async Task A_failing_notice_never_journals_cost_not_recorded_for_a_recorded_step()
    {
        var run = _rig.ApprovedRun("a1");
        _rig.Runner.Outcome = CountingStepRunner.Ok(cents: 500) with { EstimatedCents = 100 };
        CrashOnAppend("NEW.event = 'notice' AND NEW.data_json LIKE '%spend_over_estimate%'");

        await _rig.Reconciler.TickAsync(run.Id, default);

        Assert.Equal(1, CostRows());
        Assert.DoesNotContain(_rig.Journal.All(run.Id), e => e.Event == JournalEvents.Notice && e.Data.Code == "cost_not_recorded");
    }
}
