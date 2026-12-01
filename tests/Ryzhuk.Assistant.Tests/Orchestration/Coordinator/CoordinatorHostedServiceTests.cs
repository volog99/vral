using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Api;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD6B: the hosted loop (recover once, then tick active runs every 5 s) on the real store and journal, with a manual clock.</summary>
public sealed class CoordinatorHostedServiceTests : IDisposable
{
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(30);

    private readonly ReconcilerRig _rig = new();
    private readonly CoordinatorClock _clock = new(ReconcilerRig.T0);
    private readonly ListLogger _log = new();
    private readonly ProbeRunner _runner;
    private readonly UsageGuard _usage;
    private CoordinatorHostedService? _service;

    public CoordinatorHostedServiceTests()
    {
        _runner = new ProbeRunner(_rig.Runner);
        _usage = new UsageGuard(_rig.Paths, new AuditLedger(_rig.Paths), _rig.Clock);
    }

    public void Dispose()
    {
        // A test that failed halfway must not hang the stop on a gate it never opened.
        _runner.QueryGate?.TrySetResult();
        _runner.RunGate?.TrySetResult();
        _service?.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        _service?.Dispose();
        SqliteConnection.ClearAllPools();
        _rig.Dispose();
    }

    private async Task StartAsync()
    {
        var reconciler = new CoordinatorReconciler(_rig.Store, _rig.Journal, _runner, _rig.Cards, _rig.Stop, _rig.Clock, _rig.Ledger, _rig.Escrow);
        _service = new CoordinatorHostedService(reconciler, _rig.Store, _usage, _rig.Journal, _clock, _log);
        await _service.StartAsync(CancellationToken.None);
        await WaitFor(() => _clock.TimerCount == 1, "the loop creates its timer", () => "timers=" + _clock.TimerCount);
    }

    private static async Task WaitFor(Func<bool> condition, string what, Func<string> observed)
    {
        var deadline = DateTime.UtcNow + Ceiling;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for: {what}. Observed: {observed()}");
            }

            await Task.Delay(5);
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is written in the calling test; no external input reaches it.")]
    private void Exec(string sql)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _rig.Paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>The state a crash right after the step_started row leaves: journal row, node running (the activity must be a node of the run).</summary>
    private void LeaveStepOpen(CoordinatorRun run, string activity)
    {
        var node = _rig.Node(run.Id, activity);
        var key = node.Id + ":1";
        _rig.Journal.Append(run.Id, node.Id, JournalEvents.StepStarted, new JournalData(Ref: key, Attempt: 1));
        Assert.True(_rig.Store.TrySetNodeState(node.Id, NodeStates.Ready, NodeStates.Running, key, incrementAttempt: true));
    }

    private int Rows(string runId, string evt) => _rig.Journal.All(runId).Count(e => e.Event == evt);

    [Fact]
    public async Task The_hosted_service_recovers_then_ticks_active_runs()
    {
        // run1 left a step open and has a second ready node: a tick before recovery would delegate it; recovery must pause the run first.
        var run1 = _rig.ApprovedRun("a1", "a2");
        LeaveStepOpen(run1, "a1");
        var run2 = _rig.ApprovedRun("b1");

        await StartAsync();
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls >= 1, "the first tick", () => $"calls={_rig.Runner.Calls}");
        await WaitFor(() => _rig.Store.Nodes(run2.Id).All(n => n.State is not (NodeStates.Ready or NodeStates.Running)), "run2 node settled", () => string.Join(",", _rig.Store.Nodes(run2.Id).Select(n => n.State)));

        Assert.Equal(NodeStates.UnknownState, _rig.Node(run1.Id, "a1").State);
        Assert.Equal(RunStates.Paused, _rig.Store.GetRun(run1.Id)!.State);
        Assert.Equal(NodeStates.Ready, _rig.Node(run1.Id, "a2").State);
        Assert.Equal(1, _rig.Runner.Calls);
        Assert.Equal(run2.Id, _rig.Runner.Requests.Single().RunId);
        Assert.Equal(["query", "run"], _runner.Events.Where(e => e is "query" or "run").ToArray());
    }

    [Fact]
    public async Task A_tick_exception_is_logged_with_run_id_and_type_name_only_and_the_loop_continues()
    {
        var bad = _rig.ApprovedRun("a1");
        var good = _rig.ApprovedRun("b1");
        Exec($"CREATE TRIGGER fail_start BEFORE INSERT ON coord_journal WHEN NEW.run_id = '{bad.Id}' AND NEW.event = 'step_started' BEGIN SELECT RAISE(ABORT, 'SECRET-SENTINEL-9'); END;");

        await StartAsync(); // the loop ticks once at start; a second pass before the assertions would log the still-failing run twice
        await WaitFor(() => _rig.Runner.Calls == 1 && _log.Entries.Any(e => e.Level == LogLevel.Error), "one good tick and one logged failure", () => $"calls={_rig.Runner.Calls} logs={_log.Entries.Count}");

        var failure = _log.Entries.Single(e => e.Level == LogLevel.Error);
        Assert.Contains(bad.Id, failure.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(SqliteException), failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.Exception);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("SECRET-SENTINEL", StringComparison.Ordinal));

        // The loop continues: the next period ticks the failed run once its fault is gone.
        Exec("DROP TRIGGER fail_start");
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls == 2, "the next period ticks the previously failing run", () => $"calls={_rig.Runner.Calls}");
        Assert.Equal(new[] { bad.Id, good.Id }.Order(StringComparer.Ordinal), _rig.Runner.Requests.Select(r => r.RunId).Order(StringComparer.Ordinal));
        Assert.True(_rig.Journal.Verify(bad.Id).Ok);
    }

    [Fact]
    public async Task The_loop_uses_the_production_period_of_five_seconds()
    {
        _rig.ApprovedRun("a1");
        await StartAsync();

        Assert.Equal([TimeSpan.FromSeconds(5)], _clock.CreatedPeriods);
        _clock.Advance(TimeSpan.FromSeconds(5));
        await WaitFor(() => _rig.Runner.Calls == 1, "the tick at 5 s", () => $"calls={_rig.Runner.Calls}");
    }

    [Fact]
    public async Task Unreadable_limits_assign_nothing_and_are_journaled_once_then_the_loop_resumes()
    {
        var run = _rig.ApprovedRun("a1");
        Exec("INSERT INTO budget_coord_limits VALUES (1, 'abc', NULL, NULL, 10, 0)");

        await StartAsync();
        _clock.Advance(Period);
        await WaitFor(() => Rows(run.Id, JournalEvents.SettingsUnreadable) == 1, "settings_unreadable row", () => $"rows={Rows(run.Id, JournalEvents.SettingsUnreadable)}");
        _clock.Advance(Period);
        _clock.Advance(Period);
        await WaitFor(() => _clock.TimerCount == 1, "loop alive", () => "n/a");

        Assert.Equal(0, _rig.Runner.Calls);
        Assert.Equal(NodeStates.Ready, _rig.Node(run.Id, "a1").State);
        Assert.Equal(0, Rows(run.Id, JournalEvents.StepStarted));

        Exec("DELETE FROM budget_coord_limits");
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls == 1, "assignment once the limits are readable", () => $"calls={_rig.Runner.Calls}");
        Assert.Equal(1, Rows(run.Id, JournalEvents.SettingsUnreadable));
        Assert.True(_rig.Journal.Verify(run.Id).Ok);
    }

    [Fact]
    public async Task Recovery_finishes_before_the_first_tick_and_ticks_of_one_run_never_overlap()
    {
        var run1 = _rig.ApprovedRun("a1");
        LeaveStepOpen(run1, "a1");
        var run2 = _rig.ApprovedRun("b1", "b2");
        _runner.QueryGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.RunGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await StartAsync();
        await WaitFor(() => _runner.Events.Contains("query-wait"), "recovery waiting on its query", () => string.Join(",", _runner.Events));
        _clock.Advance(Period);
        _clock.Advance(Period);
        _runner.QueryGate.SetResult();
        await WaitFor(() => _runner.Events.Contains("run"), "the first tick reaches the runner", () => string.Join(",", _runner.Events));
        _clock.Advance(Period);
        _clock.Advance(Period);
        _runner.RunGate.SetResult();
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls >= 2, "the second node runs in a later period", () => $"calls={_rig.Runner.Calls}");

        var events = _runner.Events.ToArray();
        Assert.True(Array.IndexOf(events, "query-end") < Array.IndexOf(events, "run"), "recovery ended before the first tick: " + string.Join(",", events));
        Assert.Equal(1, _runner.MaxInFlight);
        Assert.Equal(1, events.Count(e => e == "query-end"));
    }

    [Fact]
    public async Task Stopping_during_a_tick_ends_the_loop_without_an_error_and_leaves_the_step_to_recovery()
    {
        var run = _rig.ApprovedRun("a1");
        _runner.BlockUntilCancelled = true;
        await StartAsync();
        _clock.Advance(Period);
        await WaitFor(() => _runner.Events.Contains("run"), "tick inside the runner", () => string.Join(",", _runner.Events));

        await _service!.StopAsync(CancellationToken.None);

        Assert.DoesNotContain(_log.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(1, Rows(run.Id, JournalEvents.StepStarted));
        Assert.Equal(0, Rows(run.Id, JournalEvents.StepFinished));
        Assert.Equal(1, _runner.Events.Count(e => e == "run"));
    }

    [Fact]
    public async Task At_most_fifty_active_runs_are_ticked_in_one_period()
    {
        var runs = Enumerable.Range(0, 51).Select(i => _rig.ApprovedRun("n" + i)).ToList();

        await StartAsync(); // the loop ticks once at start; no later period has begun
        await WaitFor(() => _rig.Runner.Calls == 50, "fifty ticks", () => $"calls={_rig.Runner.Calls}");

        // Runs are listed newest first: the oldest run is the one left for a later period.
        Assert.Equal(NodeStates.Ready, _rig.Store.Nodes(runs[0].Id).Single().State);
    }

    [Fact]
    public async Task With_fifty_one_active_runs_the_oldest_is_ticked_in_the_second_period()
    {
        // Two nodes per run: after one tick every run is still active, so a newest-first list without a cursor would pick the same fifty again.
        var runs = Enumerable.Range(0, 51).Select(i => _rig.ApprovedRun("n" + i, "m" + i)).ToList();

        await StartAsync();
        await WaitFor(() => _rig.Runner.Calls == 50, "fifty ticks in the first pass", () => $"calls={_rig.Runner.Calls}");
        Assert.DoesNotContain(_rig.Runner.Requests, r => r.RunId == runs[0].Id);

        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls >= 51, "the second pass", () => $"calls={_rig.Runner.Calls}");

        Assert.Contains(_rig.Runner.Requests, r => r.RunId == runs[0].Id);
        Assert.Equal(51, _rig.Runner.Calls);

        // The cursor wraps around: the next period starts again from the newest runs.
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls >= 52, "the third pass", () => $"calls={_rig.Runner.Calls}");
        string thirdPassFirst;
        lock (_rig.Runner.Requests)
        {
            thirdPassFirst = _rig.Runner.Requests[51].RunId;
        }

        Assert.Equal(runs[50].Id, thirdPassFirst);
    }

    [Fact]
    public async Task A_cancellation_not_caused_by_the_stopping_token_is_logged_by_type_name_and_recovery_retries()
    {
        var run = _rig.ApprovedRun("a1", "a2");
        LeaveStepOpen(run, "a1");
        _runner.QueryFailure = new OperationCanceledException("SECRET-SENTINEL-5");

        await StartAsync();
        await WaitFor(() => _log.Entries.Any(e => e.Level == LogLevel.Error) || _service!.ExecuteTask is { IsCompleted: true }, "recovery failure logged or loop ended", () => $"logs={_log.Entries.Count} ended={_service!.ExecuteTask?.IsCompleted}");

        Assert.False(_service!.ExecuteTask!.IsCompleted, "a timeout inside the runner must not stop the host loop");
        var failure = _log.Entries.Single(e => e.Level == LogLevel.Error);
        Assert.Contains(nameof(OperationCanceledException), failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.Exception);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("SECRET-SENTINEL", StringComparison.Ordinal));
        Assert.Equal(0, _rig.Runner.Calls);

        // The next period retries recovery (the fault was one-shot), settles the open step and then ticks.
        _clock.Advance(Period);
        await WaitFor(() => _rig.Node(run.Id, "a1").State == NodeStates.UnknownState, "recovery settles the open step", () => _rig.Node(run.Id, "a1").State);
        Assert.False(_service.ExecuteTask.IsCompleted);
    }

    [Fact]
    public async Task A_failing_recovery_blocks_every_tick_until_it_succeeds()
    {
        var stuck = _rig.ApprovedRun("a1");
        LeaveStepOpen(stuck, "a1");
        _rig.ApprovedRun("b1");
        Exec($"CREATE TRIGGER fail_finish BEFORE INSERT ON coord_journal WHEN NEW.run_id = '{stuck.Id}' AND NEW.event = 'step_finished' BEGIN SELECT RAISE(ABORT, 'SECRET-SENTINEL-7'); END;");

        await StartAsync();
        await WaitFor(() => _log.Entries.Any(e => e.Level == LogLevel.Error), "recovery failure logged", () => $"logs={_log.Entries.Count}");
        _clock.Advance(Period);
        await WaitFor(() => _log.Entries.Count(e => e.Level == LogLevel.Error) >= 2, "second recovery attempt logged", () => $"logs={_log.Entries.Count}");
        Assert.Equal(0, _rig.Runner.Calls);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("SECRET-SENTINEL", StringComparison.Ordinal));

        Exec("DROP TRIGGER fail_finish");
        _clock.Advance(Period);
        await WaitFor(() => _rig.Runner.Calls == 1, "tick after a successful recovery", () => $"calls={_rig.Runner.Calls}");
        Assert.Equal(NodeStates.UnknownState, _rig.Node(stuck.Id, "a1").State);
    }

    [Fact]
    public async Task The_container_resolves_the_coordinator_services_and_one_hosted_service()
    {
        var root = Path.Combine(Path.GetTempPath(), "rz-coord6b-di-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        WebApplication? app = null;
        try
        {
            app = AssistantApiHost.Build(args: [], dataRootOverride: root, portOverride: 0);

            Assert.NotNull(app.Services.GetRequiredService<CoordinatorRunService>());
            Assert.NotNull(app.Services.GetRequiredService<CoordinatorReconciler>());
            Assert.NotNull(app.Services.GetRequiredService<ICoordinatorStepRunner>());
            Assert.Single(app.Services.GetServices<IHostedService>().OfType<CoordinatorHostedService>());
        }
        finally
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            SqliteConnection.ClearAllPools();
            TestDirectories.DeleteRecursive(root);
        }
    }

    /// <summary>Wraps the counting runner: orders events, counts calls in flight and can hold or abort a call deterministically.</summary>
    private sealed class ProbeRunner(CountingStepRunner inner) : ICoordinatorStepRunner
    {
        private int _inFlight;
        private int _max;
        private Exception? _queryFailure;

        public List<string> EventLog { get; } = [];

        public string[] Events
        {
            get
            {
                lock (EventLog)
                {
                    return [.. EventLog];
                }
            }
        }

        public TaskCompletionSource? QueryGate { get; set; }

        public TaskCompletionSource? RunGate { get; set; }

        public bool BlockUntilCancelled { get; set; }

        /// <summary>Thrown by the next QueryAsync only (one-shot): the fault a runner-side timeout raises.</summary>
        public Exception? QueryFailure
        {
            get => Volatile.Read(ref _queryFailure);
            set => Volatile.Write(ref _queryFailure, value);
        }

        public int MaxInFlight => Volatile.Read(ref _max);

        private void Note(string evt)
        {
            lock (EventLog)
            {
                EventLog.Add(evt);
            }
        }

        public async Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct)
        {
            var now = Interlocked.Increment(ref _inFlight);
            int seen;
            while (now > (seen = Volatile.Read(ref _max)) && Interlocked.CompareExchange(ref _max, now, seen) != seen)
            {
            }

            Note("run");
            try
            {
                if (BlockUntilCancelled)
                {
                    await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                }

                if (RunGate is { } gate)
                {
                    await gate.Task.ConfigureAwait(false);
                }

                return await inner.RunAsync(request, ct).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        public async Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct)
        {
            Note("query");
            if (Interlocked.Exchange(ref _queryFailure, null) is { } failure)
            {
                throw failure;
            }

            if (QueryGate is { } gate)
            {
                Note("query-wait");
                await gate.Task.ConfigureAwait(false);
            }

            var answer = await inner.QueryAsync(idemKey, ct).ConfigureAwait(false);
            Note("query-end");
            return answer;
        }

        public Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct) => inner.ResultAsync(runRef, ct);
    }

    private sealed class ListLogger : ILogger<CoordinatorHostedService>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }
}
