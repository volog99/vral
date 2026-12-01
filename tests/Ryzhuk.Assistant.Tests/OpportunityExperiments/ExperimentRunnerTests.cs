using System.Collections.Concurrent;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OpportunityExperiments;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Tests.Executors;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.OpportunityExperiments;

/// <summary>
/// TASK-047a4: durability of experiment runs. A "restart" is a second stack (new store/service/runner objects) over the same database files, after the first one was
/// cancelled mid-step: that is exactly what a killed process leaves behind. Real SQLite/audit/rules, fake executor/notifier/mode.
/// </summary>
public sealed class ExperimentRunnerTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);
    private const string Opp = "opp-000000000001";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-exp-runner-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly TestClock _clock = new(T0);
    private readonly FakeMode _mode = new();
    private readonly FakeNotifier _notifier = new();

    public ExperimentRunnerTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    /// <summary>One process worth of objects over the shared database.</summary>
    private sealed class Stack(OpportunityExperimentService service, ExperimentRunner runner, ExperimentRunStore store, OwnerRuleService rules, AuditLedger audit)
    {
        public OpportunityExperimentService Service { get; } = service;

        public ExperimentRunner Runner { get; } = runner;

        public ExperimentRunStore Store { get; } = store;

        public OwnerRuleService Rules { get; } = rules;

        public AuditLedger Audit { get; } = audit;
    }

    private Stack Build(IExperimentStepExecutor executor, int maxCalls = 3, ExperimentRunnerOptions? options = null)
    {
        var audit = new AuditLedger(_paths);
        var ruleStore = new OwnerRuleStore(_paths);
        var opps = new FakeOpps();
        var service = new OpportunityExperimentService(
            new OpportunityExperimentStore(_paths), audit, _clock, new OwnerRuleEvaluator(ruleStore), _mode, new FakeGoals(), opps, new FakeLessons());
        var store = new ExperimentRunStore(_paths);
        var runner = new ExperimentRunner(service, store, executor, _notifier, new FakeCaps(maxCalls), audit, _clock, options ?? new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromSeconds(30), HeartbeatInterval = TimeSpan.FromSeconds(1) });
        return new Stack(service, runner, store, new OwnerRuleService(ruleStore, audit, _clock), audit);
    }

    private static ExperimentInput Plan(params (string Executor, string Action, double Budget)[] steps) => new(
        "gol-000000000001", Opp, "Un mini-template si vende", "EUR incassati", 500, 100, T0.AddDays(30), ["Nessuna risposta"],
        steps.Select((s, i) => new ExperimentStep(i, "Passo " + i, s.Executor, s.Budget, "Fatto", s.Action)).ToList());

    private static ExperimentInput ThreeSteps() => Plan(("gateway", "none", 0), ("api", "spend", 40), ("gateway", "none", 0));

    private static OpportunityExperiment Approve(Stack stack, ExperimentInput input)
    {
        var proposed = stack.Service.Propose(input, ExperimentActors.Assistant);
        return stack.Service.Approve(proposed.Id, ExperimentActors.Owner);
    }

    private static void AllowSpend(Stack stack)
    {
        var rule = stack.Rules.Propose(new OwnerRuleInput("Spese entro il tetto", "action:spend", "allow", 100), OwnerRuleActors.Owner);
        stack.Rules.Activate(rule.Id, OwnerRuleActors.Owner);
    }

    [Fact]
    public async Task Steps_run_in_order_checkpointed_and_the_run_finishes()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        AllowSpend(stack);
        var exp = Approve(stack, ThreeSteps());
        Assert.True(stack.Runner.Start(exp.Id, ExperimentActors.Owner));
        Assert.False(stack.Runner.Start(exp.Id, ExperimentActors.Owner));

        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));

        Assert.Equal([0, 1, 2], executor.Executed);
        Assert.All(stack.Runner.Steps(exp.Id), s => Assert.Equal("succeeded", s.State));
        Assert.Equal("finished", stack.Runner.GetRun(exp.Id)!.State);
        Assert.Equal(40, stack.Service.Get(exp.Id)!.SpentEur);
        Assert.Equal(RunTick.Idle, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal(3, executor.Executed.Count);
    }

    [Fact]
    public async Task Only_the_owner_starts_a_run_and_only_an_approved_experiment_in_an_allowing_mode()
    {
        var stack = Build(new ScriptedExecutor());
        var proposed = stack.Service.Propose(ThreeSteps(), ExperimentActors.Assistant);
        foreach (var actor in new[] { "assistant", "system", "untrusted" })
        {
            Assert.Equal(ExperimentCodes.Forbidden, Assert.Throws<ExperimentException>(() => stack.Runner.Start(proposed.Id, actor)).Code);
            Assert.Throws<ExperimentException>(() => stack.Runner.ResolveStep(proposed.Id, 0, "done", actor));
        }

        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => stack.Runner.Start(proposed.Id, ExperimentActors.Owner)).Code);
        Assert.Equal(ExperimentCodes.NotFound, Assert.Throws<ExperimentException>(() => stack.Runner.Start("exp-ffffffffffff", ExperimentActors.Owner)).Code);
        stack.Service.Approve(proposed.Id, ExperimentActors.Owner);
        _mode.Current = AutonomyMode.EmergencyStop;
        Assert.Equal(ExperimentCodes.ModeBlocked, Assert.Throws<ExperimentException>(() => stack.Runner.Start(proposed.Id, ExperimentActors.Owner)).Code);
        Assert.Null(stack.Runner.GetRun(proposed.Id));
    }

    [Fact]
    public async Task Kill_during_a_step_labelled_none_is_never_repeated_after_restart_either()
    {
        var first = new ScriptedExecutor { Block = step => step.Index == 1 };
        var stack = Build(first);
        var exp = Approve(stack, Plan(("gateway", "none", 0), ("gateway", "none", 0), ("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        using var kill = new CancellationTokenSource();
        var running = stack.Runner.AdvanceAsync(exp.Id, kill.Token);
        await first.WaitForStart(2);
        kill.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        // What the killed process left behind: step 0 done, step 1 'running' (its key reserved, whatever its label says).
        var left = stack.Runner.Steps(exp.Id);
        Assert.Equal(["succeeded", "running"], left.Select(s => s.State).ToArray());
        Assert.NotNull(left[1].IdempotencyKey);

        // The restarted process: new objects, same files. The label is self-declared, so the step may have had an effect: owner decides.
        var second = new ScriptedExecutor();
        var restarted = Build(second);
        Assert.Equal(1, restarted.Runner.RecoverAfterRestart());
        Assert.Equal(["succeeded", "unknown"], restarted.Runner.Steps(exp.Id).Select(s => s.State).Take(2).ToArray());
        Assert.Equal("side_effect_outcome_unknown", restarted.Runner.GetRun(exp.Id)!.PauseReason);

        Assert.Equal(RunTick.Idle, await restarted.Runner.AdvanceAsync(exp.Id));
        Assert.Empty(second.Executed);

        restarted.Runner.ResolveStep(exp.Id, 1, "retry", ExperimentActors.Owner);
        Assert.Equal(RunTick.Finished, await restarted.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([1, 2], second.Executed);
    }

    [Fact]
    public async Task Kill_during_a_side_effect_step_never_repeats_it_pauses_and_tells_the_owner()
    {
        var first = new ScriptedExecutor { Block = step => step.Index == 1 };
        var stack = Build(first);
        AllowSpend(stack);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        using var kill = new CancellationTokenSource();
        var running = stack.Runner.AdvanceAsync(exp.Id, kill.Token);
        await first.WaitForStart(2);
        kill.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        var second = new ScriptedExecutor();
        var restarted = Build(second);
        restarted.Runner.RecoverAfterRestart();

        var run = restarted.Runner.GetRun(exp.Id)!;
        Assert.Equal("paused", run.State);
        Assert.Equal("side_effect_outcome_unknown", run.PauseReason);
        Assert.Equal("unknown", restarted.Runner.Steps(exp.Id).Single(s => s.StepIndex == 1).State);
        Assert.Contains((exp.Id, "side_effect_outcome_unknown"), _notifier.Notices);

        // Neither a tick nor a manual start repeats the side effect while the owner has not decided.
        Assert.Equal(RunTick.Idle, await restarted.Runner.AdvanceAsync(exp.Id));
        restarted.Runner.Start(exp.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Paused, await restarted.Runner.AdvanceAsync(exp.Id));
        Assert.Empty(second.Executed);

        // The owner confirms it happened: the run resumes and finishes without ever executing step 1 again.
        restarted.Runner.ResolveStep(exp.Id, 1, "done", ExperimentActors.Owner);
        Assert.Equal("running", restarted.Runner.GetRun(exp.Id)!.State);
        Assert.Equal(RunTick.Finished, await restarted.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([2], second.Executed);
        Assert.Equal(40, restarted.Service.Get(exp.Id)!.SpentEur);
    }

    [Fact]
    public async Task Owner_retry_of_an_unknown_step_is_the_only_way_to_repeat_it_and_it_runs_once()
    {
        var first = new ScriptedExecutor { Block = step => step.Index == 1 };
        var stack = Build(first);
        AllowSpend(stack);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        using var kill = new CancellationTokenSource();
        var running = stack.Runner.AdvanceAsync(exp.Id, kill.Token);
        await first.WaitForStart(2);
        kill.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        var second = new ScriptedExecutor();
        var restarted = Build(second);
        restarted.Runner.RecoverAfterRestart();
        restarted.Runner.ResolveStep(exp.Id, 1, "retry", ExperimentActors.Owner);

        Assert.Equal(RunTick.Finished, await restarted.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([1, 2], second.Executed);
        Assert.Contains(restarted.Audit.ReadAll(), r => r.Action == "experiment.step_resolved" && r.Detail.Contains("outcome=retry", StringComparison.Ordinal));
        Assert.Equal(ExperimentCodes.InvalidState, Assert.Throws<ExperimentException>(() => restarted.Runner.ResolveStep(exp.Id, 1, "retry", ExperimentActors.Owner)).Code);
        Assert.Equal(ExperimentCodes.InvalidField, Assert.Throws<ExperimentException>(() => restarted.Runner.ResolveStep(exp.Id, 1, "maybe", ExperimentActors.Owner)).Code);
    }

    [Fact]
    public async Task A_completed_key_replays_instead_of_executing_again_even_if_the_step_checkpoint_was_lost()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        AllowSpend(stack);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        await stack.Runner.AdvanceAsync(exp.Id);
        Assert.Equal(3, executor.Executed.Count);

        // Lose the checkpoint of the spend step and run the experiment again.
        stack.Store.SaveStep(exp.Id, 1, StepStates.Pending, T0);
        stack.Store.SaveStep(exp.Id, 2, StepStates.Pending, T0);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE experiment_runs SET state = 'running'";
            command.ExecuteNonQuery();
        }

        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
        // Both steps replay from their completed key: the one labelled none too, since every executor step reserves one.
        Assert.Equal([0, 1, 2], executor.Executed);
        Assert.Equal(2, stack.Audit.ReadAll().Count(r => r.Action == "experiment.step_replayed"));
        Assert.Equal(40, stack.Service.Get(exp.Id)!.SpentEur);
    }

    [Fact]
    public async Task Same_logical_action_gets_the_same_key_and_any_change_changes_it()
    {
        var key = ExperimentRunStore.IdempotencyKey("exp-1", 1, "spend", 40, "Pagare");
        Assert.Equal(key, ExperimentRunStore.IdempotencyKey("exp-1", 1, "spend", 40, "Pagare"));
        Assert.NotEqual(key, ExperimentRunStore.IdempotencyKey("exp-2", 1, "spend", 40, "Pagare"));
        Assert.NotEqual(key, ExperimentRunStore.IdempotencyKey("exp-1", 2, "spend", 40, "Pagare"));
        Assert.NotEqual(key, ExperimentRunStore.IdempotencyKey("exp-1", 1, "contact", 40, "Pagare"));
        Assert.NotEqual(key, ExperimentRunStore.IdempotencyKey("exp-1", 1, "spend", 41, "Pagare"));
        Assert.NotEqual(key, ExperimentRunStore.IdempotencyKey("exp-1", 1, "spend", 40, "Pagare."));

        var store = new ExperimentRunStore(_paths);
        var wins = new ConcurrentBag<bool>();
        Parallel.For(0, 8, _ => wins.Add(store.TryReserveKey(key, "exp-1", 1, T0)));
        Assert.Single(wins, true);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_side_effect_step_waits_for_the_owner_approval_then_runs_once()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Waiting, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([0], executor.Executed);
        Assert.Equal("waiting_approval", stack.Runner.Steps(exp.Id).Single(s => s.StepIndex == 1).State);
        var pending = Assert.Single(stack.Service.PendingActions(10));

        // Asking again does not pile up requests.
        Assert.Equal(RunTick.Waiting, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Single(stack.Service.PendingActions(10));

        stack.Service.DecideAction(pending.Id, true, ExperimentActors.Owner);
        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([0, 1, 2], executor.Executed);
    }

    [Fact]
    public async Task A_denied_action_pauses_the_run_and_nothing_runs()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        var deny = stack.Rules.Propose(new OwnerRuleInput("Mai spese", "action:spend", "deny", null), OwnerRuleActors.Owner);
        stack.Rules.Activate(deny.Id, OwnerRuleActors.Owner);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([0], executor.Executed);
        Assert.Equal("action_denied", stack.Runner.GetRun(exp.Id)!.PauseReason);
    }

    [Fact]
    public async Task Timeout_goes_unknown_at_once_and_is_never_retried_whatever_the_action_label()
    {
        var hang = new ScriptedExecutor { Block = _ => true };
        var stack = Build(hang, maxCalls: 10, options: new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromMilliseconds(80), HeartbeatInterval = TimeSpan.FromMilliseconds(20) });
        var plain = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(plain.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(plain.Id));
        Assert.Single(hang.Executed);
        Assert.Equal("unknown", stack.Runner.Steps(plain.Id).Single().State);
        Assert.Equal(1, stack.Runner.Steps(plain.Id).Single().Attempts);
        Assert.Equal("side_effect_outcome_unknown", stack.Runner.GetRun(plain.Id)!.PauseReason);

        var other = Build(new ScriptedExecutor { Block = _ => true }, maxCalls: 10, options: new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromMilliseconds(80), HeartbeatInterval = TimeSpan.FromMilliseconds(20) });
        AllowSpend(other);
        var spend = stack.Service.Propose(Plan(("api", "spend", 40)) with { OpportunityId = "opp-000000000009" }, ExperimentActors.Assistant);
        other.Service.Approve(spend.Id, ExperimentActors.Owner);
        other.Runner.Start(spend.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Paused, await other.Runner.AdvanceAsync(spend.Id));
        Assert.Equal("unknown", other.Runner.Steps(spend.Id).Single().State);
        Assert.Equal("side_effect_outcome_unknown", other.Runner.GetRun(spend.Id)!.PauseReason);
    }

    [Fact]
    public async Task A_refused_step_labelled_none_pauses_the_run_and_is_not_retried()
    {
        var refusing = new ScriptedExecutor { Outcome = _ => new StepOutcome(StepOutcomeKind.Refused, "no_executor") };
        var stack = Build(refusing, maxCalls: 10);
        var exp = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Single(refusing.Executed);
        Assert.Equal("failed", stack.Runner.Steps(exp.Id).Single().State);
        Assert.Equal(RunTick.Idle, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Single(refusing.Executed);
    }

    [Fact]
    public async Task Loop_detector_pauses_the_run_when_the_same_call_repeats_more_than_the_owner_cap_and_tells_the_owner()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor, maxCalls: 2);
        var same = Plan(("gateway", "none", 0), ("gateway", "none", 0), ("gateway", "none", 0));
        var exp = Approve(stack, same with { Plan = same.Plan.Select(s => s with { Description = "Stessa chiamata" }).ToList() });
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal(2, executor.Executed.Count);
        Assert.Equal("loop_detected", stack.Runner.GetRun(exp.Id)!.PauseReason);
        Assert.Contains((exp.Id, "loop_detected"), _notifier.Notices);
        Assert.Contains(stack.Audit.ReadAll(), r => r.Action == "experiment.run_paused" && r.Detail.Contains("loop_detected", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Different_calls_do_not_trip_the_loop_detector()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor, maxCalls: 1);
        var exp = Approve(stack, Plan(("gateway", "none", 0), ("gateway", "none", 0), ("coding_cli", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
    }

    [Fact]
    public async Task A_stalled_run_is_recovered_by_the_heartbeat_check_but_an_active_one_is_left_alone()
    {
        var hang = new ScriptedExecutor { Block = step => step.Index == 0 };
        var stack = Build(hang, options: new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromMinutes(5), HeartbeatInterval = TimeSpan.FromMinutes(1), StaleAfter = TimeSpan.FromMinutes(2) });
        var exp = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        using var kill = new CancellationTokenSource();
        var running = stack.Runner.AdvanceAsync(exp.Id, kill.Token);
        await hang.WaitForStart(1);

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(0, stack.Runner.CheckStalls());
        Assert.Equal("running", stack.Runner.Steps(exp.Id).Single().State);

        kill.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        // Another process sees a running run, a stale heartbeat and no execution of its own.
        var other = Build(new ScriptedExecutor());
        Assert.Equal(1, other.Runner.CheckStalls());
        Assert.Equal("unknown", other.Runner.Steps(exp.Id).Single().State);
        Assert.Equal("paused", other.Runner.GetRun(exp.Id)!.State);
        Assert.Equal(0, other.Runner.CheckStalls());
        other.Runner.ResolveStep(exp.Id, 0, "retry", ExperimentActors.Owner);
        Assert.Equal(RunTick.Finished, await other.Runner.AdvanceAsync(exp.Id));
    }

    [Fact]
    public async Task Heartbeat_is_written_while_a_step_runs()
    {
        var slow = new ScriptedExecutor { Block = _ => true };
        var stack = Build(slow, options: new ExperimentRunnerOptions { StepTimeout = TimeSpan.FromSeconds(30), HeartbeatInterval = TimeSpan.FromMilliseconds(30) });
        var exp = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        var before = stack.Runner.GetRun(exp.Id)!.HeartbeatAt;

        using var kill = new CancellationTokenSource();
        var running = stack.Runner.AdvanceAsync(exp.Id, kill.Token);
        await slow.WaitForStart(1);
        _clock.Advance(TimeSpan.FromMinutes(5));
        await WaitUntil(() => stack.Runner.GetRun(exp.Id)!.HeartbeatAt > before);
        kill.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    [Fact]
    public async Task Stopping_the_mode_mid_run_pauses_it_before_any_further_step()
    {
        var executor = new ScriptedExecutor { OnExecuted = i => { if (i == 0) { _mode.Current = AutonomyMode.EmergencyStop; } } };
        var stack = Build(executor);
        var exp = Approve(stack, Plan(("gateway", "none", 0), ("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([0], executor.Executed);
        Assert.Equal("mode_blocked", stack.Runner.GetRun(exp.Id)!.PauseReason);

        _mode.Current = AutonomyMode.Supervised;
        Assert.True(stack.Runner.Start(exp.Id, ExperimentActors.Owner));
        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([0, 1], executor.Executed);
    }

    [Fact]
    public async Task Executor_exception_and_failure_are_contained_and_a_side_effect_failure_is_unknown()
    {
        var boom = new ScriptedExecutor { Outcome = _ => throw new InvalidOperationException("secret detail") };
        var stack = Build(boom, maxCalls: 10);
        AllowSpend(stack);
        var exp = Approve(stack, ThreeSteps());
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        // Step 0 (labelled none) fails once, is not retried and pauses the run.
        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Single(boom.Executed);
        Assert.DoesNotContain("secret detail", string.Join(' ', stack.Audit.ReadAll().Select(r => r.Detail)), StringComparison.Ordinal);

        var spendOnly = Approve(stack, Plan(("api", "spend", 40)) with { OpportunityId = "opp-000000000008" });
        var failed = Build(new ScriptedExecutor { Outcome = _ => new StepOutcome(StepOutcomeKind.Failed, "provider_error") }, maxCalls: 10);
        failed.Runner.Start(spendOnly.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Paused, await failed.Runner.AdvanceAsync(spendOnly.Id));
        Assert.Equal("unknown", failed.Runner.Steps(spendOnly.Id).Single().State);
    }

    [Fact]
    public async Task Concurrent_ticks_execute_each_step_once()
    {
        var executor = new ScriptedExecutor { Delay = TimeSpan.FromMilliseconds(50) };
        var stack = Build(executor);
        var exp = Approve(stack, Plan(("gateway", "none", 0), ("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        var ticks = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => stack.Runner.AdvanceAsync(exp.Id)));
        Assert.Single(ticks, RunTick.Finished);
        Assert.Equal([0, 1], executor.Executed.OrderBy(i => i).ToArray());
    }

    [Fact]
    public async Task Manual_step_waits_for_the_owner_who_marks_it_done()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        var exp = Approve(stack, Plan(("manual", "none", 0), ("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Waiting, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Empty(executor.Executed);
        Assert.Contains((exp.Id, "manual_step"), _notifier.Notices);

        stack.Runner.ResolveStep(exp.Id, 0, "done", ExperimentActors.Owner);
        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal([1], executor.Executed);
    }

    [Fact]
    public async Task A_failing_notifier_or_audit_never_stops_the_pause()
    {
        _notifier.Throw = true;
        var executor = new ScriptedExecutor { Outcome = _ => new StepOutcome(StepOutcomeKind.Refused, "no_executor") };
        var stack = Build(executor, maxCalls: 1);
        var exp = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal("step_needs_owner", stack.Runner.GetRun(exp.Id)!.PauseReason);
    }

    [Fact]
    public async Task Deadline_during_a_run_finishes_it_and_the_supervisor_tick_drives_everything()
    {
        var executor = new ScriptedExecutor();
        var stack = Build(executor);
        var exp = Approve(stack, Plan(("manual", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        var supervisor = new ExperimentSupervisor(stack.Runner, stack.Service);

        await supervisor.TickAsync(CancellationToken.None);
        Assert.Equal("waiting_owner", stack.Runner.Steps(exp.Id).Single().State);

        _clock.Advance(TimeSpan.FromDays(31));
        await supervisor.TickAsync(CancellationToken.None);
        Assert.Equal("closed", stack.Service.Get(exp.Id)!.Status);
        Assert.Equal("finished", stack.Runner.GetRun(exp.Id)!.State);
    }

    [Fact]
    public async Task Executor_outcome_codes_are_sanitised_before_they_are_stored()
    {
        var executor = new ScriptedExecutor { Outcome = _ => new StepOutcome(StepOutcomeKind.Succeeded, "OK <script>alert(1)</script> " + new string('x', 200)) };
        var stack = Build(executor);
        var exp = Approve(stack, Plan(("gateway", "none", 0)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        await stack.Runner.AdvanceAsync(exp.Id);

        var code = stack.Runner.Steps(exp.Id).Single().OutcomeCode!;
        Assert.Matches("^[a-z0-9_.]{1,64}$", code);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not reached in time");
            await Task.Delay(10);
        }
    }

    /// <summary>The REAL ExecutionService/ApprovalsService with the production Rule of Two: every executor step carries untrusted input, so each one asks the owner.</summary>
    private static ExecutionService RealService(ExecutorRig rig)
    {
        rig.Credentials.Set("anthropic.token", ExecutorRig.Key);
        rig.AllowSpend();
        return new ExecutionService(rig.Registry, rig.Store, rig.Gateway, rig.Budget, rig.Approvals, rig.Audit, new EngineGate(), rig.Credentials, rig.OwnerToken);
    }

    private static int Executions(ExecutorRig rig) => rig.Http.Requests.Count + rig.StrongClient.Calls.Count;

    [Fact]
    public async Task Ticks_while_the_executor_approval_is_pending_queue_exactly_one_approval_and_approving_runs_the_step_once()
    {
        using var rig = new ExecutorRig();
        var stack = Build(new ExecutionServiceStepExecutor(RealService(rig)));
        var exp = Approve(stack, Plan(("gateway", "none", 1)));
        Assert.True(stack.Runner.Start(exp.Id, ExperimentActors.Owner));

        
        for (var tick = 0; tick < 6; tick++)
        {
            Assert.Equal(RunTick.Waiting, await stack.Runner.AdvanceAsync(exp.Id));
        }

        var pending = Assert.Single(rig.Approvals.ListPending(), a => a.ActionKind == ExecutionService.ApprovalActionKind);
        Assert.Equal(0, Executions(rig));
        var waiting = Assert.Single(stack.Runner.Steps(exp.Id));
        Assert.Equal(StepStates.WaitingApproval, waiting.State);
        Assert.Equal(pending.Id, waiting.ApprovalId);
        // The key stays reserved while the approval is pending: the approved run is covered by it.
        Assert.Equal(IdempotencyStates.Reserved, stack.Store.GetKey(waiting.IdempotencyKey!)!.State);

        var approved = await rig.Approvals.ApproveAsync(pending.Id, null, null, CancellationToken.None);
        Assert.Equal(ApprovalActionOutcome.Approved, approved.Outcome);
        Assert.Equal(1, Executions(rig));

        Assert.Equal(RunTick.Finished, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal(StepStates.Succeeded, Assert.Single(stack.Runner.Steps(exp.Id)).State);
        Assert.Equal(IdempotencyStates.Completed, stack.Store.GetKey(waiting.IdempotencyKey!)!.State);
        Assert.Equal(1, Executions(rig));
        Assert.Empty(rig.Approvals.ListPending());
    }

    [Fact]
    public async Task A_denied_executor_approval_fails_the_step_for_the_owner_and_runs_nothing()
    {
        using var rig = new ExecutorRig();
        var stack = Build(new ExecutionServiceStepExecutor(RealService(rig)));
        var exp = Approve(stack, Plan(("gateway", "none", 1)));
        stack.Runner.Start(exp.Id, ExperimentActors.Owner);
        Assert.Equal(RunTick.Waiting, await stack.Runner.AdvanceAsync(exp.Id));
        var pending = Assert.Single(rig.Approvals.ListPending());

        rig.Approvals.Deny(pending.Id);

        Assert.Equal(RunTick.Paused, await stack.Runner.AdvanceAsync(exp.Id));
        Assert.Equal(StepStates.Failed, Assert.Single(stack.Runner.Steps(exp.Id)).State);
        Assert.Equal(0, Executions(rig));
        Assert.Empty(rig.Approvals.ListPending());
    }

    private sealed class EngineGate : IExecutorPolicyGate
    {
        public PolicyDecision Evaluate(ActionOrigin origin, IExecutor executor, StepFacts? facts = null) => PolicyEngine.Decide(new PolicyEvaluationRequest
        {
            Origin = origin,
            Mode = AutonomyMode.Supervised,
            RiskClass = executor.Risk,
            Permission = PermissionState.On(),
            Capability = executor.PolicyCapability,
            Taint = facts?.Taint ?? StepTaint.None,
            Arguments = facts?.Arguments ?? [],
        });
    }

    private sealed class ScriptedExecutor : IExperimentStepExecutor
    {
        private readonly ConcurrentQueue<int> _executed = [];
        private readonly SemaphoreSlim _started = new(0);

        public IReadOnlyList<int> Executed => [.. _executed];

        public Func<ExperimentStep, bool>? Block { get; set; }

        public Func<ExperimentStep, StepOutcome>? Outcome { get; set; }

        public Action<int>? OnExecuted { get; set; }

        public TimeSpan Delay { get; set; }

        public async Task WaitForStart(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10)), "the executor did not start");
            }
        }

        public async Task<StepOutcome> ExecuteAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct)
        {
            _executed.Enqueue(step.Index);
            _started.Release();
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, ct);
            }

            if (Block?.Invoke(step) == true)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            var outcome = Outcome?.Invoke(step) ?? new StepOutcome(StepOutcomeKind.Succeeded, "ok");
            OnExecuted?.Invoke(step.Index);
            return outcome;
        }
    }

    private sealed class FakeNotifier : IExperimentNotifier
    {
        public ConcurrentBag<(string ExperimentId, string Reason)> Notices { get; } = [];

        public bool Throw { get; set; }

        public void Notify(string experimentId, string reasonCode)
        {
            Notices.Add((experimentId, reasonCode));
            if (Throw)
            {
                throw new InvalidOperationException("notifier down");
            }
        }
    }

    private sealed class FakeCaps(int max) : IExperimentCaps
    {
        public int MaxIdenticalCalls => max;
    }

    private sealed class FakeMode : IExperimentModeSource
    {
        public AutonomyMode Current { get; set; } = AutonomyMode.Supervised;
    }

    private sealed class FakeGoals : IExperimentGoals
    {
        public bool Exists(string goalId) => true;
    }

    private sealed class FakeOpps : IExperimentOpportunities
    {
        public string? StatusOf(string opportunityId) => "shortlisted";

        public void MarkExperimenting(string opportunityId)
        {
        }

        public void Reject(string opportunityId, string reason)
        {
        }
    }

    private sealed class FakeLessons : IExperimentLessonSink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }

        public void RecordFailure(string experimentId, string opportunityId, string code, string message)
        {
        }
    }
}
