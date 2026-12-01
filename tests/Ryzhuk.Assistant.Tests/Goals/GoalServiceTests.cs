using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Core;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Storage;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Goals;

/// <summary>TASK-041a: goals, sub-goals, progress roll-up and activities with dependencies, on a real SQLite file with a fixed clock.</summary>
public sealed class GoalServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-goals-" + Guid.NewGuid().ToString("n"));
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 10, 16, 9, 0, 0, TimeSpan.Zero));
    private readonly AssistantDataPaths _paths;
    private readonly AuditLedger _audit;
    private readonly GoalService _goals;

    public GoalServiceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _audit = new AuditLedger(_paths);
        _goals = new GoalService(new GoalStore(_paths), _audit, _clock);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    [Fact]
    public void CreateGoal_ComputesProgressFromCurrentAndTarget()
    {
        var goal = _goals.CreateGoal(new NewGoal("Mac Studio", Target: 100, Current: 25));
        Assert.StartsWith("gol-", goal.Id, StringComparison.Ordinal);
        Assert.Equal(25, _goals.GetGoal(goal.Id)!.ProgressPercent);

        _goals.UpdateGoal(goal.Id, new GoalUpdate(Current: 250));
        Assert.Equal(100, _goals.GetGoal(goal.Id)!.ProgressPercent);

        _goals.UpdateGoal(goal.Id, new GoalUpdate(Current: 10, Status: GoalStatuses.Done));
        Assert.Equal(100, _goals.GetGoal(goal.Id)!.ProgressPercent); // done forces 100
    }

    [Fact]
    public void SubGoals_RollUpAsMeanOfNonCancelledChildren()
    {
        var parent = _goals.CreateGoal(new NewGoal("Parent", Target: 1, Current: 1)); // own value is ignored once there are children
        var full = _goals.CreateGoal(new NewGoal("Full", Target: 10, Current: 10, ParentId: parent.Id));
        var half = _goals.CreateGoal(new NewGoal("Half", Target: 10, Current: 5, ParentId: parent.Id));
        var dropped = _goals.CreateGoal(new NewGoal("Dropped", Target: 10, Current: 0, ParentId: parent.Id, Status: GoalStatuses.Cancelled));

        var view = _goals.GetGoal(parent.Id)!;

        Assert.Equal(75, view.ProgressPercent);
        Assert.Equal([full.Id, half.Id, dropped.Id], view.ChildIds);

        // Every child cancelled: the parent is a leaf again and uses its own value.
        _goals.UpdateGoal(full.Id, new GoalUpdate(Status: GoalStatuses.Cancelled));
        _goals.UpdateGoal(half.Id, new GoalUpdate(Status: GoalStatuses.Cancelled));
        Assert.Equal(100, _goals.GetGoal(parent.Id)!.ProgressPercent);
    }

    [Fact]
    public void SubGoals_DepthOverThreeRejected()
    {
        var one = _goals.CreateGoal(new NewGoal("L1", Target: 1));
        var two = _goals.CreateGoal(new NewGoal("L2", Target: 1, ParentId: one.Id));
        var three = _goals.CreateGoal(new NewGoal("L3", Target: 1, ParentId: two.Id));

        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("L4", Target: 1, ParentId: three.Id)));
        Assert.Equal(3, _goals.ListGoals().Count);
    }

    [Fact]
    public void Validation_RejectsBadInput()
    {
        var parent = _goals.CreateGoal(new NewGoal("ok", Target: 1));

        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("  ", Target: 1)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 0)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: -5)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: double.NaN)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: double.PositiveInfinity)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, Current: -1)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, Current: double.NaN)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, Status: "bogus")));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, ParentId: "gol-ffffffffffff")));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal(new string('x', GoalService.MaxTitleLength + 1), Target: 1)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("line\nbreak", Target: 1)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("nul\0", Target: 1)));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, Criteria: Enumerable.Repeat("c", GoalService.MaxCriteria + 1).ToList())));
        Assert.Throws<GoalValidationException>(() => _goals.CreateGoal(new NewGoal("t", Target: 1, Criteria: [" "])));

        Assert.Throws<GoalValidationException>(() => _goals.UpdateGoal(parent.Id, new GoalUpdate(Title: "")));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateGoal(parent.Id, new GoalUpdate(Target: 0)));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateGoal(parent.Id, new GoalUpdate(Current: -0.1)));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateGoal(parent.Id, new GoalUpdate(Status: "finished")));
        Assert.Throws<GoalNotFoundException>(() => _goals.UpdateGoal("gol-ffffffffffff", new GoalUpdate(Title: "x")));

        Assert.Single(_goals.ListGoals()); // nothing partial was stored
        Assert.Equal("ok", _goals.GetGoal(parent.Id)!.Goal.Title);
    }

    [Fact]
    public void Validation_SqlLookingAndNonAsciiTextIsStoredLiterally()
    {
        const string title = "x'); DROP TABLE goals;-- èà 日本 \U0001F680";
        var goal = _goals.CreateGoal(new NewGoal(title, Target: 1, Criteria: ["è ok'; --"]));

        var stored = _goals.GetGoal(goal.Id)!.Goal;

        Assert.Equal(title, stored.Title);
        Assert.Equal(["è ok'; --"], stored.Criteria);
        Assert.Single(_goals.ListGoals());
    }

    [Fact]
    public void Activity_DependsOn_MustBeSameGoalAndAcyclic()
    {
        var g1 = _goals.CreateGoal(new NewGoal("g1", Target: 1));
        var g2 = _goals.CreateGoal(new NewGoal("g2", Target: 1));
        var other = _goals.AddActivity(new NewActivity(g2.Id, "other"));
        var a = _goals.AddActivity(new NewActivity(g1.Id, "a"));
        var b = _goals.AddActivity(new NewActivity(g1.Id, "b", DependsOn: [a.Id]));
        var c = _goals.AddActivity(new NewActivity(g1.Id, "c", DependsOn: [b.Id]));

        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity(g1.Id, "x", DependsOn: [other.Id])));
        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity(g1.Id, "x", DependsOn: ["act-ffffffffffff"])));
        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity("gol-ffffffffffff", "x")));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(a.Id, new ActivityUpdate(DependsOn: [a.Id]))); // self
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(a.Id, new ActivityUpdate(DependsOn: [b.Id]))); // a -> b -> a
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(a.Id, new ActivityUpdate(DependsOn: [c.Id]))); // a -> c -> b -> a
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(b.Id, new ActivityUpdate(DependsOn: [other.Id])));

        Assert.Empty(_goals.ListActivities(g1.Id).Single(x => x.Id == a.Id).DependsOn);
        Assert.Equal([a.Id], _goals.ListActivities(g1.Id).Single(x => x.Id == b.Id).DependsOn);
    }

    [Fact]
    public void Activity_CannotStartOrFinishWhileDependenciesOpen()
    {
        var goal = _goals.CreateGoal(new NewGoal("g", Target: 1));
        var first = _goals.AddActivity(new NewActivity(goal.Id, "first"));
        var second = _goals.AddActivity(new NewActivity(goal.Id, "second", DependsOn: [first.Id]));

        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: ActivityStatuses.Doing)));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: ActivityStatuses.Done)));
        Assert.Equal(ActivityStatuses.Todo, _goals.ListActivities(goal.Id).Single(x => x.Id == second.Id).Status);
        Assert.Equal(2, AuditAssert.CountByAction(_audit.ReadAll().Where(r => r.Outcome == "deny"), "goal.activity.update"));

        _goals.UpdateActivity(first.Id, new ActivityUpdate(Status: ActivityStatuses.Doing));
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: ActivityStatuses.Doing))); // doing is not done
        _goals.UpdateActivity(first.Id, new ActivityUpdate(Status: ActivityStatuses.Done));

        Assert.Equal(ActivityStatuses.Doing, _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: ActivityStatuses.Doing)).Status);
        Assert.Equal(ActivityStatuses.Done, _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: ActivityStatuses.Done)).Status);
        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(second.Id, new ActivityUpdate(Status: "started")));
    }

    [Fact]
    public void NextActions_ReturnsOnlyUnblockedOrderedByDeadline()
    {
        var goal = _goals.CreateGoal(new NewGoal("g", Target: 1));
        var open = _goals.AddActivity(new NewActivity(goal.Id, "open, no deadline"));
        var late = _goals.AddActivity(new NewActivity(goal.Id, "late", Deadline: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)));
        _clock.Advance(TimeSpan.FromMinutes(1));
        var soon = _goals.AddActivity(new NewActivity(goal.Id, "soon", Deadline: new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero)));
        var finished = _goals.AddActivity(new NewActivity(goal.Id, "finished"));
        _goals.UpdateActivity(finished.Id, new ActivityUpdate(Status: ActivityStatuses.Done));
        var blocked = _goals.AddActivity(new NewActivity(goal.Id, "needs open", DependsOn: [open.Id]));
        var unblocked = _goals.AddActivity(new NewActivity(goal.Id, "needs finished", DependsOn: [finished.Id]));

        var next = _goals.NextActions().Select(a => a.Id).ToList();

        Assert.Equal([soon.Id, late.Id, open.Id, unblocked.Id], next); // deadline first (nulls last), then creation order
        Assert.DoesNotContain(blocked.Id, next);
        Assert.DoesNotContain(finished.Id, next);
    }

    [Fact]
    public void DeleteGoal_CascadesToChildrenAndActivities()
    {
        var root = _goals.CreateGoal(new NewGoal("root", Target: 1));
        var child = _goals.CreateGoal(new NewGoal("child", Target: 1, ParentId: root.Id));
        var grandChild = _goals.CreateGoal(new NewGoal("grandchild", Target: 1, ParentId: child.Id));
        var keep = _goals.CreateGoal(new NewGoal("keep", Target: 1));
        _goals.AddActivity(new NewActivity(root.Id, "a1"));
        _goals.AddActivity(new NewActivity(grandChild.Id, "a2"));
        var kept = _goals.AddActivity(new NewActivity(keep.Id, "a3"));

        Assert.True(_goals.DeleteGoal(root.Id));
        Assert.False(_goals.DeleteGoal(root.Id));

        Assert.Equal([keep.Id], _goals.ListGoals().Select(g => g.Goal.Id));
        Assert.Null(_goals.GetGoal(grandChild.Id));
        Assert.Empty(_goals.ListActivities(root.Id));
        Assert.Empty(_goals.ListActivities(grandChild.Id));
        Assert.Equal([kept.Id], _goals.NextActions().Select(a => a.Id));
    }

    [Fact]
    public void Persistence_SurvivesNewStoreInstance()
    {
        var deadline = new DateTimeOffset(2026, 12, 31, 23, 59, 0, TimeSpan.FromHours(2));
        var goal = _goals.CreateGoal(new NewGoal("persist", Target: 12.5, Current: 3, Metric: "sales", Unit: "pcs", Criteria: ["first", "secondo è", "terzo, \"quoted\""], Deadline: deadline));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "act", Deadline: deadline, NextAction: "call", MissionId: "msn-123"));

        var reopened = new GoalService(new GoalStore(new AssistantDataPaths(_root)), new AuditLedger(_paths), _clock);

        var view = reopened.GetGoal(goal.Id)!;
        Assert.Equal((goal.Id, "persist", 12.5, 3d, "sales", "pcs", _clock.GetUtcNow()), (view.Goal.Id, view.Goal.Title, view.Goal.Target, view.Goal.Current, view.Goal.Metric, view.Goal.Unit, view.Goal.CreatedAt));
        Assert.Equal(["first", "secondo è", "terzo, \"quoted\""], view.Goal.Criteria);
        Assert.Equal(deadline, view.Goal.Deadline);
        var stored = reopened.ListActivities(goal.Id).Single();
        Assert.Equal((activity.Id, "act", "call", "msn-123", deadline), (stored.Id, stored.Title, stored.NextAction, stored.MissionId, stored.Deadline));
    }

    [Fact]
    public void Audit_WritesGoalActionsWithoutFreeText()
    {
        var goal = _goals.CreateGoal(new NewGoal("Titolo obiettivo", Target: 1, Criteria: ["SECRET-CRITERION"]));
        var activity = _goals.AddActivity(new NewActivity(goal.Id, "Attivita", NextAction: "SECRET-NEXT-ACTION", MissionId: "msn-1"));
        _goals.UpdateGoal(goal.Id, new GoalUpdate(Current: 1, Criteria: ["SECRET-CRITERION-2"]));
        _goals.UpdateActivity(activity.Id, new ActivityUpdate(NextAction: "SECRET-NEXT-ACTION-2"));
        _goals.DeleteGoal(goal.Id);

        var rows = _audit.ReadAll().Where(r => r.Action.StartsWith("goal.", StringComparison.Ordinal)).ToList();

        Assert.Equal(5, AuditAssert.CountByAction(rows, "goal."));
        Assert.Equal(
            ["goal.create", "goal.activity.add", "goal.update", "goal.activity.update", "goal.delete"],
            rows.Select(r => r.Action));
        Assert.All(rows, r => Assert.Equal("ok", r.Outcome));
        Assert.Contains(goal.Id, rows[0].Detail, StringComparison.Ordinal);
        Assert.Contains("Titolo obiettivo", rows[0].Detail, StringComparison.Ordinal);
        Assert.All(rows, r =>
        {
            Assert.DoesNotContain("SECRET", r.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET", r.Reason, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ConcurrentWrites_AreSerializedAndEveryOneIsAudited()
    {
        var goal = _goals.CreateGoal(new NewGoal("shared", Target: 1));

        Parallel.For(0, 24, i =>
        {
            _goals.CreateGoal(new NewGoal("g" + i, Target: 1));
            _goals.AddActivity(new NewActivity(goal.Id, "a" + i));
        });

        Assert.Equal(25, _goals.ListGoals().Count);
        Assert.Equal(24, _goals.ListActivities(goal.Id).Count);
        Assert.Equal(1 + 24 + 24, AuditAssert.CountByAction(_audit.ReadAll(), "goal."));
    }

    [Fact]
    public void ConcurrentAddActivity_NeverExceedsMaxActivitiesPerGoal()
    {
        const int free = 8;
        const int attempts = 40;
        var goal = _goals.CreateGoal(new NewGoal("full", Target: 1));
        for (var i = 0; i < GoalService.MaxActivitiesPerGoal - free; i++)
        {
            _goals.AddActivity(new NewActivity(goal.Id, "a" + i));
        }

        var accepted = 0;
        var rejected = 0;
        Parallel.For(0, attempts, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            try
            {
                _goals.AddActivity(new NewActivity(goal.Id, "p" + i));
                Interlocked.Increment(ref accepted);
            }
            catch (GoalValidationException)
            {
                Interlocked.Increment(ref rejected);
            }
        });

        Assert.Equal(free, accepted);
        Assert.Equal(attempts - free, rejected);
        Assert.Equal(GoalService.MaxActivitiesPerGoal, _goals.ListActivities(goal.Id).Count);
        Assert.Equal(GoalService.MaxActivitiesPerGoal, AuditAssert.CountByAction(_audit.ReadAll(), "goal.activity.add"));
    }

    [Fact]
    public void ConcurrentCreateGoal_NeverExceedsMaxGoals()
    {
        const int free = 8;
        const int attempts = 40;
        for (var i = 0; i < GoalService.MaxGoals - free; i++)
        {
            _goals.CreateGoal(new NewGoal("g" + i, Target: 1));
        }

        var accepted = 0;
        var rejected = 0;
        Parallel.For(0, attempts, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            try
            {
                _goals.CreateGoal(new NewGoal("p" + i, Target: 1));
                Interlocked.Increment(ref accepted);
            }
            catch (GoalValidationException)
            {
                Interlocked.Increment(ref rejected);
            }
        });

        Assert.Equal(free, accepted);
        Assert.Equal(attempts - free, rejected);
        Assert.Equal(GoalService.MaxGoals, _goals.ListGoals().Count);
        Assert.Equal(GoalService.MaxGoals, AuditAssert.CountByAction(_audit.ReadAll(), "goal.create"));
    }

    [Fact]
    public void NextActions_ExcludesActivitiesOfNonActiveGoalsOrAncestors()
    {
        var parent = _goals.CreateGoal(new NewGoal("parent", Target: 1));
        var child = _goals.CreateGoal(new NewGoal("child", Target: 1, ParentId: parent.Id));
        var grand = _goals.CreateGoal(new NewGoal("grand", Target: 1, ParentId: child.Id));
        var onParent = _goals.AddActivity(new NewActivity(parent.Id, "on parent"));
        var onChild = _goals.AddActivity(new NewActivity(child.Id, "on child"));
        var onGrand = _goals.AddActivity(new NewActivity(grand.Id, "on grand"));
        Assert.Equal([onParent.Id, onChild.Id, onGrand.Id], _goals.NextActions().Select(a => a.Id));

        _goals.UpdateGoal(parent.Id, new GoalUpdate(Status: GoalStatuses.Paused));
        Assert.Empty(_goals.NextActions());

        _goals.UpdateGoal(parent.Id, new GoalUpdate(Status: GoalStatuses.Active));
        _goals.UpdateGoal(child.Id, new GoalUpdate(Status: GoalStatuses.Cancelled));
        Assert.Equal([onParent.Id], _goals.NextActions().Select(a => a.Id)); // child and grandchild gone

        _goals.UpdateGoal(child.Id, new GoalUpdate(Status: GoalStatuses.Done));
        Assert.Equal([onParent.Id], _goals.NextActions().Select(a => a.Id));

        _goals.UpdateGoal(child.Id, new GoalUpdate(Status: GoalStatuses.Active));
        Assert.Equal([onParent.Id, onChild.Id, onGrand.Id], _goals.NextActions().Select(a => a.Id));
    }

    [Fact]
    public void NextActions_ExcludesBlockedActivityEvenWithFinishedDependencies()
    {
        var goal = _goals.CreateGoal(new NewGoal("g", Target: 1));
        var first = _goals.AddActivity(new NewActivity(goal.Id, "first"));
        var stuck = _goals.AddActivity(new NewActivity(goal.Id, "stuck", DependsOn: [first.Id]));
        _goals.UpdateActivity(first.Id, new ActivityUpdate(Status: ActivityStatuses.Done));
        _goals.UpdateActivity(stuck.Id, new ActivityUpdate(Status: ActivityStatuses.Blocked));

        Assert.Empty(_goals.NextActions());

        _goals.UpdateActivity(stuck.Id, new ActivityUpdate(Status: ActivityStatuses.Todo));
        Assert.Equal([stuck.Id], _goals.NextActions().Select(a => a.Id));
    }

    [Theory]
    [InlineData(ActivityStatuses.Done)]
    [InlineData(ActivityStatuses.Doing)]
    public void Activity_StartedOrFinishedCannotBePatchedToDependOnOpenActivity(string status)
    {
        var goal = _goals.CreateGoal(new NewGoal("g", Target: 1));
        var open = _goals.AddActivity(new NewActivity(goal.Id, "open"));
        var started = _goals.AddActivity(new NewActivity(goal.Id, "started"));
        _goals.UpdateActivity(started.Id, new ActivityUpdate(Status: status));

        Assert.Throws<GoalValidationException>(() => _goals.UpdateActivity(started.Id, new ActivityUpdate(DependsOn: [open.Id])));

        Assert.Empty(_goals.ListActivities(goal.Id).Single(x => x.Id == started.Id).DependsOn);
        Assert.Equal(1, AuditAssert.CountByAction(_audit.ReadAll().Where(r => r.Outcome == "deny"), "goal.activity.update"));
    }

    [Fact]
    public void Activity_DuplicateDependenciesAreCollapsedAndOversizedListRejected()
    {
        var goal = _goals.CreateGoal(new NewGoal("g", Target: 1));
        var a = _goals.AddActivity(new NewActivity(goal.Id, "a"));

        Assert.Equal([a.Id], _goals.AddActivity(new NewActivity(goal.Id, "b", DependsOn: [a.Id, a.Id])).DependsOn);

        var many = Enumerable.Range(0, GoalService.MaxDependencies + 1).Select(i => _goals.AddActivity(new NewActivity(goal.Id, "d" + i)).Id).ToList();
        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity(goal.Id, "x", DependsOn: many)));
        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity(goal.Id, new string('t', GoalService.MaxTitleLength + 1))));
        Assert.Throws<GoalValidationException>(() => _goals.AddActivity(new NewActivity(goal.Id, "x", NextAction: new string('n', GoalService.MaxNextActionLength + 1))));
    }

    [Fact]
    public void DefaultOptions_Production()
    {
        using var provider = new ServiceCollection().AddRyzhukAssistantCore(_root).BuildServiceProvider();

        var service = provider.GetRequiredService<GoalService>();
        var goal = service.CreateGoal(new NewGoal("production defaults", Target: 4, Current: 1));

        Assert.Same(service, provider.GetRequiredService<GoalService>());
        Assert.Equal(25, service.GetGoal(goal.Id)!.ProgressPercent);
        Assert.Equal(1, AuditAssert.CountByAction(provider.GetRequiredService<AuditLedger>().ReadAll(), "goal.create"));
    }

    private sealed class FixedClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
