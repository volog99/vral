using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Budget;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Tests.OwnerRules;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD6A: run creation, plan approval and owner commands of the coordinator. Real SQLite stores, goals, journal, audit and owner requests; production default options.</summary>
public sealed class CoordinatorRunServiceTests : IDisposable
{
    private static readonly ActionOrigin Owner = ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-coord-run-" + Guid.NewGuid().ToString("n"));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly CapabilityEmergencyStop _stop = new();
    private readonly CoordinatorStore _store;
    private readonly CoordinatorJournal _journal;
    private readonly OwnerRequestService _requests;
    private readonly GoalService _goals;
    private readonly CoordinatorEscrow _escrow;
    private readonly CoordinatorRunService _svc;

    public CoordinatorRunServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _store = new CoordinatorStore(_paths);
        _escrow = new CoordinatorEscrow(_paths, new UsageGuard(_paths, _audit, _clock), _clock);
        _journal = new CoordinatorJournal(_paths, _clock);
        _requests = new OwnerRequestService(new OwnerRequestStore(_paths), _audit, _clock, new NoMissions(), new NoMemory());
        _goals = new GoalService(new GoalStore(_paths), _audit, _clock);
        _svc = new CoordinatorRunService(_store, _journal, _goals, new CoordinatorCards(_requests, null), _stop, _audit, _clock, _escrow);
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

    [Fact]
    public void Create_from_a_goal_builds_an_awaiting_plan_run_and_one_approve_card()
    {
        var goal = NewGoal(out var acts, 3);
        _goals.UpdateActivity(acts[2].Id, new ActivityUpdate(Status: ActivityStatuses.Done));
        var dependent = _goals.AddActivity(new NewActivity(goal, "Dependent", [acts[0].Id, acts[2].Id]));

        var result = _svc.Create(goal, Owner);

        Assert.Equal(RunOutcomes.Ok, result.Outcome);
        var run = _store.GetRun(result.Run!.Id)!;
        Assert.Equal(RunStates.AwaitingPlan, run.State);
        Assert.Equal("internal", run.Classification);
        var nodes = _svc.Nodes(run.Id);
        Assert.Equal(3, nodes.Count); // the done activity is not a node
        Assert.All(nodes, n => Assert.Equal((NodeKinds.Research, NodeRisks.Medium, NodeStates.Proposed), (n.Kind, n.Risk, n.State)));
        Assert.All(nodes, n => Assert.Equal(n.ActivityId, n.Area));
        var dependentNode = nodes.Single(n => n.ActivityId == dependent.Id);
        Assert.Equal([CoordinatorIds.NodeId(run.Id, acts[0].Id)], dependentNode.DependsOn); // the dependency on the done activity is dropped
        Assert.Equal([JournalEvents.RunCreated, JournalEvents.PlanProposed], _journal.All(run.Id).Select(e => e.Event));
        Assert.Equal(1, _journal.All(run.Id)[1].Data.PlanVersion);
        var card = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.What == "Approva piano");
        Assert.Equal(run.Id, card.SubjectId);
    }

    [Fact]
    public void Create_refuses_bad_ids_unknown_goals_inactive_goals_and_empty_plans_without_echo()
    {
        var hostile = new[] { "gol-0123456789ab\n", "gol-0123456789a\0", "../gol-0123456789ab", new string('g', 5000), "", "GOL-0123456789AB" };
        foreach (var id in hostile)
        {
            var r = _svc.Create(id, Owner);
            Assert.Equal(RunOutcomes.InvalidId, r.Outcome);
            Assert.True(id.Length == 0 || !(r.Code ?? "").Contains(id, StringComparison.Ordinal), $"id echoed in code {r.Code}"); // the empty string is a substring of everything
        }

        Assert.Equal(RunOutcomes.NotFound, _svc.Create("gol-0123456789ab", Owner).Outcome);
        var empty = _goals.CreateGoal(new NewGoal("Empty", 1)).Id;
        var emptyResult = _svc.Create(empty, Owner);
        Assert.Equal((RunOutcomes.PlanInvalid, "empty"), (emptyResult.Outcome, emptyResult.Code));
        var paused = NewGoal(out _, 1);
        _goals.UpdateGoal(paused, new GoalUpdate(Status: GoalStatuses.Paused));
        Assert.Equal(RunOutcomes.Conflict, _svc.Create(paused, Owner).Outcome);
        Assert.Empty(_store.ListRuns(null, 10));
    }

    [Fact]
    public void A_dependency_cycle_written_straight_into_goal_activities_is_plan_invalid_cycle()
    {
        var goal = NewGoal(out var acts, 2);
        Exec("UPDATE goal_activities SET depends_on_json = $d WHERE id = $a", ("$d", $"[\"{acts[1].Id}\"]"), ("$a", acts[0].Id));
        Exec("UPDATE goal_activities SET depends_on_json = $d WHERE id = $a", ("$d", $"[\"{acts[0].Id}\"]"), ("$a", acts[1].Id));

        var result = _svc.Create(goal, Owner);

        Assert.Equal((RunOutcomes.PlanInvalid, "cycle"), (result.Outcome, result.Code));
        Assert.Empty(_store.ListRuns(null, 10));
        Assert.Contains(_audit.ReadAll(), a => a.Action.StartsWith("coordinator.", StringComparison.Ordinal) && a.Outcome == "deny");
    }

    [Fact]
    public void A_second_run_for_a_goal_with_a_live_run_is_a_conflict()   // Review Focus 2
    {
        var goal = NewGoal(out _, 1);
        Assert.Equal(RunOutcomes.Ok, _svc.Create(goal, Owner).Outcome);
        Assert.Equal(RunOutcomes.Conflict, _svc.Create(goal, Owner).Outcome);
        Assert.Single(_store.ListRuns(null, 10));
    }

    [Fact]
    public async Task Parallel_creates_for_one_goal_yield_one_ok_and_the_rest_conflict()   // Review Focus 2
    {
        var goal = NewGoal(out _, 2);
        var r = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _svc.Create(goal, Owner))));
        Assert.Single(r, x => x.Outcome == RunOutcomes.Ok);
        Assert.All(r.Where(x => x.Outcome != RunOutcomes.Ok), x => Assert.Equal(RunOutcomes.Conflict, x.Outcome));
        Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.What == "Approva piano");
        Assert.Single(_store.ListRuns(null, 10));
    }

    [Fact]
    public void Approve_with_a_stale_plan_version_is_stale_plan()
    {
        var run = CreateRun(out _);
        foreach (var version in new[] { 0, 2, -1, int.MaxValue })
        {
            Assert.Equal(RunOutcomes.StalePlan, _svc.DecidePlan(run, "approve", version, Owner).Outcome);
            Assert.Equal(RunOutcomes.StalePlan, _svc.DecidePlan(run, "reject", version, Owner).Outcome);
        }

        Assert.Equal(RunStates.AwaitingPlan, _store.GetRun(run)!.State);
        Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.What == "Approva piano");
    }

    [Fact]
    public void Approve_under_the_stop_is_refused_but_pause_and_cancel_work()
    {
        var awaiting = CreateRun(out _);
        var active = CreateRun(out _);
        Assert.Equal(RunOutcomes.Ok, _svc.DecidePlan(active, "approve", 1, Owner).Outcome);
        _stop.Engage();

        Assert.Equal(RunOutcomes.EmergencyStop, _svc.DecidePlan(awaiting, "approve", 1, Owner).Outcome);
        Assert.Equal(RunStates.AwaitingPlan, _store.GetRun(awaiting)!.State);
        Assert.Equal(RunOutcomes.Ok, _svc.Pause(active, Owner).Outcome);
        Assert.Equal(RunStates.Paused, _store.GetRun(active)!.State);
        Assert.Equal(RunOutcomes.Ok, _svc.Cancel(active, Owner).Outcome);
        Assert.Equal(RunOutcomes.Ok, _svc.Cancel(awaiting, Owner).Outcome);
        Assert.Equal(RunStates.Cancelled, _store.GetRun(awaiting)!.State);
        Assert.All(_store.Nodes(awaiting), n => Assert.Equal(NodeStates.Cancelled, n.State));
    }

    [Fact]
    public void Resume_under_the_stop_is_emergency_stop()
    {
        var run = CreateRun(out _);
        _svc.DecidePlan(run, "approve", 1, Owner);
        _svc.Pause(run, Owner);
        _stop.Engage();

        Assert.Equal(RunOutcomes.EmergencyStop, _svc.Resume(run, Owner).Outcome);
        Assert.Equal(RunStates.Paused, _store.GetRun(run)!.State);
    }

    [Fact]
    public void Resume_without_the_stop_activates_a_paused_run_and_refuses_other_states()
    {
        var run = CreateRun(out _);
        Assert.Equal(RunOutcomes.Conflict, _svc.Resume(run, Owner).Outcome); // awaiting_plan has no resume
        _svc.DecidePlan(run, "approve", 1, Owner);
        _svc.Pause(run, Owner);
        Assert.Equal(RunOutcomes.Ok, _svc.Resume(run, Owner).Outcome);
        Assert.Equal(RunStates.Active, _store.GetRun(run)!.State);
        Assert.Equal(RunOutcomes.Ok, _svc.Cancel(run, Owner).Outcome);
        Assert.Equal(RunOutcomes.Conflict, _svc.Cancel(run, Owner).Outcome); // terminal
        Assert.Equal(RunOutcomes.Conflict, _svc.Pause(run, Owner).Outcome);
    }

    [Fact]
    public void Resume_with_a_broken_chain_is_refused_journal_broken()
    {
        var run = CreateRun(out _);
        _svc.DecidePlan(run, "approve", 1, Owner);
        _svc.Pause(run, Owner);
        Exec("DROP TRIGGER IF EXISTS coord_journal_no_update");
        Exec("UPDATE coord_journal SET data_json = $d WHERE run_id = $r AND seq = 1", ("$d", "{\"code\":\"edited\"}"), ("$r", run));

        var result = _svc.Resume(run, Owner);

        Assert.Equal((RunOutcomes.Conflict, "journal_broken"), (result.Outcome, result.Code));
        Assert.Equal(RunStates.Paused, _store.GetRun(run)!.State);
        Assert.False(_svc.Journal(run, 0, 50).ChainOk);
    }

    [Theory, MemberData(nameof(NonOwnerOrigins))]
    public void Every_command_refuses_a_non_owner_and_audits(ActionOrigin origin)
    {
        var goal = NewGoal(out _, 1);
        var run = CreateRun(out _);

        var results = new[]
        {
            _svc.Create(goal, origin), _svc.DecidePlan(run, "approve", 1, origin), _svc.Pause(run, origin), _svc.Resume(run, origin), _svc.Cancel(run, origin),
        };

        Assert.All(results, r => Assert.Equal(RunOutcomes.NotOwner, r.Outcome));
        Assert.Equal(RunStates.AwaitingPlan, _store.GetRun(run)!.State);
        Assert.Single(_store.ListRuns(null, 10)); // Create under a non-owner origin made nothing
        var actions = _audit.ReadAll().Where(a => a.Action.StartsWith("coordinator.", StringComparison.Ordinal) && a.Outcome == "deny").Select(a => a.Action).Distinct().ToList();
        Assert.Equal(5, actions.Count);
    }

    [Fact]
    public void A_non_owner_deny_never_writes_a_raw_hostile_id_into_the_audit_detail()
    {
        var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };
        string[] hostile =
        [
            "r-0123456789abcdef\n", "r-0123456789abcdef\nactor=owner outcome=allow", "r-0123456789abcdeF", "<<<owner>>>", "../../etc/passwd", "r-\u0000", string.Empty,
            new string('r', 5000),
        ];

        foreach (var id in hostile)
        {
            var results = new[]
            {
                _svc.Create(id, origin), _svc.DecidePlan(id, "approve", 1, origin), _svc.Pause(id, origin), _svc.Resume(id, origin), _svc.Cancel(id, origin),
            };
            Assert.All(results, r => Assert.Equal(RunOutcomes.NotOwner, r.Outcome));
        }

        var denies = _audit.ReadAll().Where(a => a.Action.StartsWith("coordinator.", StringComparison.Ordinal) && a.Outcome == "deny").ToList();
        Assert.Equal(5, denies.Select(a => a.Action).Distinct().Count());
        Assert.True(denies.Count >= hostile.Length * 5, $"expected one deny per call, saw {denies.Count}");
        Assert.All(denies, a => Assert.True(a.Detail.Length == 0, $"{a.Action} wrote a detail of {a.Detail.Length} characters for a malformed id"));
        Assert.All(denies, a => Assert.Equal(RunOutcomes.NotOwner, a.Reason));
    }

    [Fact]
    public void A_non_owner_deny_names_only_a_well_formed_id_in_the_audit_detail()
    {
        var goal = NewGoal(out _, 1);
        var run = CreateRun(out _);
        var origin = new ActionOrigin { Type = ActionOriginType.UntrustedContent };

        _svc.Create(goal, origin);
        _svc.Pause(run, origin);

        var denies = _audit.ReadAll().Where(a => a.Action.StartsWith("coordinator.", StringComparison.Ordinal) && a.Outcome == "deny").ToList();
        Assert.Equal("goal=" + goal, Assert.Single(denies, a => a.Action == "coordinator.create").Detail);
        Assert.Equal("run=" + run, Assert.Single(denies, a => a.Action == "coordinator.pause").Detail);
    }

    [Fact]
    public void Approve_writes_plan_approved_with_the_origin_channel_and_nodes_become_ready()
    {
        var run = CreateRun(out _);

        var result = _svc.DecidePlan(run, "approve", 1, ActionOrigin.OwnerCommandFrom(OriginChannel.Telegram));

        Assert.Equal(RunOutcomes.Ok, result.Outcome);
        Assert.Equal(RunStates.Active, _store.GetRun(run)!.State);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Ready, n.State));
        var row = Assert.Single(_journal.All(run), e => e.Event == JournalEvents.PlanApproved);
        Assert.Equal(("telegram", 1), (row.Data.Code, row.Data.PlanVersion));
        Assert.Equal(RunOutcomes.Conflict, _svc.DecidePlan(run, "approve", 1, Owner).Outcome); // replay: no second approval
        Assert.Single(_journal.All(run), e => e.Event == JournalEvents.PlanApproved);
    }

    [Fact]
    public void Approve_and_reject_mark_the_approve_plan_card_done()
    {
        var approved = CreateRun(out _);
        var rejected = CreateRun(out _);
        var approveCard = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.SubjectId == approved).Id;
        var rejectCard = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.SubjectId == rejected).Id;

        Assert.Equal(RunOutcomes.Ok, _svc.DecidePlan(approved, "approve", 1, Owner).Outcome);
        Assert.Equal(RunOutcomes.Ok, _svc.DecidePlan(rejected, "reject", 1, Owner).Outcome);

        Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(approveCard)!.Status);
        Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(rejectCard)!.Status);
        Assert.Equal(RunStates.Cancelled, _store.GetRun(rejected)!.State);
        Assert.Contains(_journal.All(rejected), e => e.Event == JournalEvents.PlanRejected);
        Assert.All(_store.Nodes(rejected), n => Assert.Equal(NodeStates.Cancelled, n.State));
        Assert.Equal(RunOutcomes.InvalidId, _svc.DecidePlan(CreateRun(out _), "maybe", 1, Owner).Outcome);
    }

    [Fact]
    public void Cancel_resolves_the_open_card_of_the_run()
    {
        var run = CreateRun(out _);
        var card = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.SubjectId == run).Id;
        Assert.Equal(RunOutcomes.Ok, _svc.Cancel(run, Owner).Outcome);
        Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(card)!.Status);
        Assert.Equal(RunStates.Cancelled, _store.GetRun(run)!.State);
    }

    [Fact]
    public void A_card_that_cannot_be_raised_leaves_no_awaiting_run_and_a_failing_resolve_does_not_undo_a_decision()
    {
        var failingRaise = new CoordinatorRunService(_store, _journal, _goals, new FailingCards(failRaise: true), _stop, _audit, _clock, _escrow);
        var goal = NewGoal(out _, 1);
        var result = failingRaise.Create(goal, Owner);
        Assert.Equal((RunOutcomes.Conflict, "card_unavailable"), (result.Outcome, result.Code));
        Assert.DoesNotContain(_store.ListRuns(null, 10), r => !RunStates.IsTerminal(r.State)); // no live run without its card

        var run = CreateRun(out _);
        var failingResolve = new CoordinatorRunService(_store, _journal, _goals, new FailingCards(failRaise: false), _stop, _audit, _clock, _escrow);
        Assert.Equal(RunOutcomes.Ok, failingResolve.DecidePlan(run, "approve", 1, Owner).Outcome);
        Assert.Equal(RunStates.Active, _store.GetRun(run)!.State);
    }

    [Fact]
    public void A_journal_that_refuses_plan_approved_rolls_the_run_back_and_a_retry_succeeds()
    {
        var run = CreateRun(out _);
        var card = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.SubjectId == run).Id;
        Exec("CREATE TRIGGER coord_test_refuse BEFORE INSERT ON coord_journal WHEN NEW.event = 'plan_approved' BEGIN SELECT RAISE(ABORT, 'x'); END");

        var result = _svc.DecidePlan(run, "approve", 1, Owner);

        Assert.Equal((RunOutcomes.Conflict, "journal_unavailable"), (result.Outcome, result.Code));
        Assert.Equal(RunStates.AwaitingPlan, _store.GetRun(run)!.State);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Proposed, n.State));
        Assert.Equal(OwnerRequestStatuses.Open, _requests.Get(card)!.Status);
        Assert.DoesNotContain(_journal.All(run), e => e.Event == JournalEvents.PlanApproved);

        Exec("DROP TRIGGER coord_test_refuse");
        Assert.Equal(RunOutcomes.Ok, _svc.DecidePlan(run, "approve", 1, Owner).Outcome);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Ready, n.State));
    }

    [Fact]
    public void A_pause_that_lands_while_the_approval_is_not_journaled_leaves_a_run_that_can_never_delegate()
    {
        var run = CreateRun(out _);
        var card = Assert.Single(_requests.List(OwnerRequestStatuses.Open, 50), q => q.SubjectId == run).Id;
        var armed = 1;
        var clock = new HookClock(_clock, () =>
        {
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                Assert.Equal(RunOutcomes.Ok, _svc.Pause(run, Owner).Outcome); // the pause wins the window, then the journal write fails
                throw new InvalidOperationException("journal down");
            }
        });
        var svc = new CoordinatorRunService(_store, new CoordinatorJournal(_paths, clock), _goals, new CoordinatorCards(_requests, null), _stop, _audit, _clock, _escrow);

        var result = svc.DecidePlan(run, "approve", 1, Owner);

        Assert.Equal((RunOutcomes.Conflict, "journal_unavailable"), (result.Outcome, result.Code));
        Assert.Equal(RunStates.Cancelled, _store.GetRun(run)!.State);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Cancelled, n.State));
        Assert.DoesNotContain(_journal.All(run), e => e.Event == JournalEvents.PlanApproved);
        Assert.NotEqual(OwnerRequestStatuses.Open, _requests.Get(card)!.Status);
    }

    [Fact]
    public void A_cancel_that_lands_between_the_approval_and_the_node_step_leaves_no_ready_node()
    {
        var run = CreateRun(out _);
        Exec("CREATE TRIGGER coord_test_cancel AFTER INSERT ON coord_journal WHEN NEW.event = 'plan_approved' BEGIN UPDATE coord_run SET state = 'cancelled' WHERE id = NEW.run_id; END");

        _svc.DecidePlan(run, "approve", 1, Owner);

        Assert.Equal(RunStates.Cancelled, _store.GetRun(run)!.State);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Cancelled, n.State));
    }

    [Fact]
    public async Task Concurrent_approve_and_cancel_never_leave_a_live_node_in_a_cancelled_run()
    {
        var runs = Enumerable.Range(0, 24).Select(_ => CreateRun(out string _)).ToList();
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var tasks = runs.SelectMany(r => new[]
        {
            Task.Run(() => Guard(() => _svc.DecidePlan(r, "approve", 1, Owner))),
            Task.Run(() => Guard(() => _svc.Cancel(r, Owner))),
        }).ToArray();
        await Task.WhenAll(tasks);

        Assert.True(errors.IsEmpty, string.Join("; ", errors.Select(e => e.Message)));
        foreach (var r in runs)
        {
            var state = _store.GetRun(r)!.State;
            if (state == RunStates.Cancelled)
            {
                Assert.All(_store.Nodes(r), n => Assert.True(n.State == NodeStates.Cancelled, $"run {r} cancelled but node {n.Id} is {n.State}"));
            }
        }

        void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                errors.Enqueue(ex);
            }
        }
    }

    [Fact]
    public void An_emergency_stop_engaged_inside_the_approve_window_still_readies_every_node_of_the_approved_plan()
    {
        var run = CreateRun(out _);
        var armed = 1;
        var clock = new HookClock(_clock, () =>
        {
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                _stop.Engage(); // after the run-level check, before the node step
            }
        });
        var svc = new CoordinatorRunService(_store, new CoordinatorJournal(_paths, clock), _goals, new CoordinatorCards(_requests, null), _stop, _audit, _clock, _escrow);

        var result = svc.DecidePlan(run, "approve", 1, Owner);

        Assert.Equal(RunOutcomes.Ok, result.Outcome);
        Assert.Equal(RunStates.Active, _store.GetRun(run)!.State);
        Assert.All(_store.Nodes(run), n => Assert.Equal(NodeStates.Ready, n.State)); // never ok with nodes stuck proposed
    }

    [Fact]
    public void Hostile_run_ids_are_invalid_for_every_command_and_never_echoed()
    {
        foreach (var id in new[] { "r-0123456789abcdef\n", "r-0123456789abcde\0", "../r-0123456789abcdef", new string('r', 5000), "" })
        {
            var results = new[] { _svc.DecidePlan(id, "approve", 1, Owner), _svc.Pause(id, Owner), _svc.Resume(id, Owner), _svc.Cancel(id, Owner) };
            Assert.All(results, r => Assert.Equal((RunOutcomes.InvalidId, (CoordinatorRun?)null), (r.Outcome, r.Run)));
            Assert.All(results, r => Assert.True(id.Length == 0 || !(r.Code ?? "").Contains(id, StringComparison.Ordinal), $"id echoed in code {r.Code}"));
            Assert.Null(_svc.Get(id));
            Assert.Empty(_svc.Nodes(id));
            Assert.Empty(_svc.Journal(id, 0, 10).Entries);
        }

        Assert.Equal(RunOutcomes.NotFound, _svc.Pause("r-0123456789abcdef", Owner).Outcome);
    }

    [Fact]
    public void Journal_pages_are_clamped_and_report_the_chain()
    {
        var run = CreateRun(out _);
        _svc.DecidePlan(run, "approve", 1, Owner);

        var one = _svc.Journal(run, 0, 0);
        Assert.Single(one.Entries); // limit clamped up to 1
        Assert.True(one.ChainOk);
        Assert.Equal(3, _svc.Journal(run, 0, 100000).Entries.Count);
        Assert.Single(_svc.Journal(run, one.Entries[0].Seq, 1).Entries);
        Assert.Empty(_svc.Journal(run, long.MaxValue, 10).Entries);
        Assert.Equal(run, _svc.Get(run)!.Id);
        Assert.Contains(_svc.List(10), r => r.Id == run);
    }

    private string NewGoal(out IReadOnlyList<Activity> activities, int count)
    {
        var goal = _goals.CreateGoal(new NewGoal("Goal " + Guid.NewGuid().ToString("n")[..6], 10)).Id;
        activities = Enumerable.Range(0, count).Select(i => _goals.AddActivity(new NewActivity(goal, "Step " + i))).ToList();
        return goal;
    }

    private string CreateRun(out string goalId)
    {
        goalId = NewGoal(out _, 2);
        var result = _svc.Create(goalId, Owner);
        Assert.Equal(RunOutcomes.Ok, result.Outcome);
        return result.Run!.Id;
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test helper: the SQL text is a literal written in the calling test; values are parameters.")]
    private void Exec(string sql, params (string Name, string Value)[] parameters)
    {
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private sealed class FailingCards(bool failRaise) : ICoordinatorCards
    {
        public string Raise(string cardCode, string runId, string? nodeId, int attempt = 0) =>
            failRaise ? throw new OwnerRequestException(OwnerRequestCodes.TooManyOpen, "full") : "card-1";

        public bool Resolve(string cardCode, string runId, string? nodeId, string note) => throw new InvalidOperationException("store down");

        public void Notify(string noticeCode, string runId)
        {
        }
    }

    private sealed class HookClock(TimeProvider inner, Action onRead) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            onRead();
            return inner.GetUtcNow();
        }
    }

    private sealed class NoMissions : IMissionPauser
    {
        public bool Exists(string missionId) => false;

        public bool Pause(string missionId, string reason) => false;

        public bool IsPausedForRequest(string missionId) => false;

        public Task<bool> ResumeAsync(string missionId, CancellationToken ct) => Task.FromResult(false);
    }

    private sealed class NoMemory : IRequestMemorySink
    {
        public void RecordDecision(string text, string reason, string source)
        {
        }
    }
}
