using Ryzhuk.Assistant.Core.Orchestration.Coordinator;
using Xunit;

namespace Ryzhuk.Assistant.Tests.Orchestration.Coordinator;

/// <summary>COORD2: the pure node and run transition tables and the emergency-stop filter.</summary>
public sealed class CoordinatorTransitionsTests
{
    private static readonly TransitionPolicy Free = new(false);
    private static readonly TransitionPolicy Stopped = new(true);

    public static TheoryData<string, string, string, string[]> NodeRows => new()
    {
        { NodeStates.Proposed, NodeEvents.PlanApproved, NodeStates.Ready, [] },
        { NodeStates.Ready, NodeEvents.Assign, NodeStates.Running, [CoordinatorSteps.Delegate] },
        { NodeStates.NeedsFix, NodeEvents.Assign, NodeStates.Running, [CoordinatorSteps.Delegate] },
        { NodeStates.Running, NodeEvents.NotStarted, NodeStates.Ready, [] },
        { NodeStates.Running, NodeEvents.StepSucceeded, NodeStates.ToVerify, [CoordinatorSteps.RequestVerification] },
        { NodeStates.AwaitingOwner, NodeEvents.StepSucceeded, NodeStates.ToVerify, [CoordinatorSteps.RequestVerification] },
        { NodeStates.Running, NodeEvents.NeedsOwner, NodeStates.AwaitingOwner, [] },
        { NodeStates.Running, NodeEvents.StepFailed, NodeStates.Parked, [CoordinatorSteps.CardParked] },
        { NodeStates.AwaitingOwner, NodeEvents.StepFailed, NodeStates.Parked, [CoordinatorSteps.CardParked] },
        { NodeStates.Running, NodeEvents.StatusUnknown, NodeStates.UnknownState, [CoordinatorSteps.CardUnknownState] },
        { NodeStates.AwaitingOwner, NodeEvents.StatusUnknown, NodeStates.UnknownState, [CoordinatorSteps.CardUnknownState] },
        { NodeStates.ToVerify, NodeEvents.VerdictPass, NodeStates.Verified, [] },
        { NodeStates.ToVerify, NodeEvents.VerdictFail, NodeStates.NeedsFix, [] },
        { NodeStates.Verified, NodeEvents.Close, NodeStates.Closed, [] },
        { NodeStates.Proposed, NodeEvents.Cancel, NodeStates.Cancelled, [] },
        { NodeStates.Running, NodeEvents.Cancel, NodeStates.Cancelled, [] },
        { NodeStates.UnknownState, NodeEvents.Cancel, NodeStates.Cancelled, [] },
        { NodeStates.Parked, NodeEvents.Cancel, NodeStates.Cancelled, [] },
    };

    [Theory, MemberData(nameof(NodeRows))]
    public void Node_table(string from, string evt, string to, string[] steps)
    {
        var t = CoordinatorTransitions.Node(from, evt, Free);
        Assert.Null(t.Refusal);
        Assert.Equal(to, t.State);
        Assert.Equal(steps, t.Steps);
    }

    [Theory]
    [InlineData(NodeStates.Proposed, NodeEvents.PlanApproved)]
    [InlineData(NodeStates.Ready, NodeEvents.Assign)]
    [InlineData(NodeStates.NeedsFix, NodeEvents.Assign)]
    [InlineData(NodeStates.ToVerify, NodeEvents.VerdictPass)]
    [InlineData(NodeStates.Verified, NodeEvents.Close)]
    public void Emergency_stop_refuses_every_forward_node_event(string from, string evt)
    {
        var t = CoordinatorTransitions.Node(from, evt, Stopped);
        Assert.Equal(TransitionRefusals.EmergencyStop, t.Refusal);
        Assert.Equal(from, t.State);
        Assert.Empty(t.Steps);
    }

    [Fact]
    public void Under_stop_a_finished_step_is_recorded_but_verification_is_not_requested()
    {
        var t = CoordinatorTransitions.Node(NodeStates.Running, NodeEvents.StepSucceeded, Stopped);
        Assert.Null(t.Refusal);
        Assert.Equal(NodeStates.ToVerify, t.State);
        Assert.Empty(t.Steps);
    }

    [Fact]
    public void Under_stop_cards_stay_and_non_forward_events_apply()
    {
        var unknown = CoordinatorTransitions.Node(NodeStates.Running, NodeEvents.StatusUnknown, Stopped);
        Assert.Equal(NodeStates.UnknownState, unknown.State);
        Assert.Equal([CoordinatorSteps.CardUnknownState], unknown.Steps);
        var cancel = CoordinatorTransitions.Node(NodeStates.Ready, NodeEvents.Cancel, Stopped);
        Assert.Equal(NodeStates.Cancelled, cancel.State);
        Assert.Null(cancel.Refusal);
    }

    [Fact]
    public void Under_stop_pause_and_cancel_still_apply_to_a_run()
    {
        Assert.Equal(RunStates.Paused, CoordinatorTransitions.Run(RunStates.Active, RunEvents.Pause, Stopped).State);
        Assert.Equal(RunStates.Cancelled, CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Cancel, Stopped).State);
    }

    [Fact]
    public void Under_stop_forward_run_events_are_refused()
    {
        foreach (var (from, evt) in new[] { (RunStates.AwaitingPlan, RunEvents.PlanApproved), (RunStates.Active, RunEvents.AllClosed), (RunStates.Paused, RunEvents.Resume) })
        {
            var t = CoordinatorTransitions.Run(from, evt, Stopped);
            Assert.Equal(TransitionRefusals.EmergencyStop, t.Refusal);
            Assert.Equal(from, t.State);
        }
    }

    [Fact]
    public void Resume_is_refused_under_stop_and_with_a_broken_journal()
    {
        var stopped = CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Resume, new(true));
        Assert.Equal(TransitionRefusals.EmergencyStop, stopped.Refusal);
        Assert.Equal(RunStates.Paused, stopped.State);
        var broken = CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Resume, new(false, JournalOk: false));
        Assert.Equal(TransitionRefusals.JournalBroken, broken.Refusal);
        Assert.Equal(RunStates.Paused, broken.State);
        var both = CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Resume, new(true, JournalOk: false));
        Assert.Equal(TransitionRefusals.EmergencyStop, both.Refusal);
        var ok = CoordinatorTransitions.Run(RunStates.Paused, RunEvents.Resume, new(false));
        Assert.Null(ok.Refusal);
        Assert.Equal(RunStates.Active, ok.State);
    }

    [Fact]
    public void Third_failed_verdict_parks()
    {
        var last = CoordinatorTransitions.Node(NodeStates.ToVerify, NodeEvents.VerdictFail, new(false, FixRound: 2));
        Assert.Equal(NodeStates.Parked, last.State);
        Assert.Equal([CoordinatorSteps.CardParked], last.Steps);
        var second = CoordinatorTransitions.Node(NodeStates.ToVerify, NodeEvents.VerdictFail, new(false, FixRound: 1));
        Assert.Equal(NodeStates.NeedsFix, second.State);
        Assert.Empty(second.Steps);
        var beyond = CoordinatorTransitions.Node(NodeStates.ToVerify, NodeEvents.VerdictFail, new(false, FixRound: 7));
        Assert.Equal(NodeStates.Parked, beyond.State);
    }

    [Fact]
    public void Unknown_state_accepts_only_cancel()
    {
        foreach (var evt in NodeEvents.All.Where(e => e != NodeEvents.Cancel))
        {
            var t = CoordinatorTransitions.Node(NodeStates.UnknownState, evt, Free);
            Assert.True(t.Refusal == TransitionRefusals.Invalid, $"event {evt} gave refusal {t.Refusal}");
            Assert.Equal(NodeStates.UnknownState, t.State);
            Assert.Empty(t.Steps);
        }

        Assert.Equal(NodeStates.Cancelled, CoordinatorTransitions.Node(NodeStates.UnknownState, NodeEvents.Cancel, Free).State);
    }

    [Fact]
    public void Terminal_nodes_and_runs_accept_nothing()
    {
        foreach (var state in new[] { NodeStates.Closed, NodeStates.Cancelled, NodeStates.Failed, NodeStates.Rejected })
        {
            foreach (var evt in NodeEvents.All)
            {
                Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Node(state, evt, Free).Refusal);
            }
        }

        foreach (var state in new[] { RunStates.Completed, RunStates.Cancelled, RunStates.Failed })
        {
            Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(state, RunEvents.Cancel, Free).Refusal);
            Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(state, RunEvents.JournalBroken, Free).Refusal);
        }
    }

    [Fact]
    public void Unknown_event_or_state_is_invalid_not_an_exception()
    {
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Node("bogus", NodeEvents.Assign, Free).Refusal);
        var t = CoordinatorTransitions.Node(NodeStates.Ready, "bogus", Free);
        Assert.Equal(TransitionRefusals.Invalid, t.Refusal);
        Assert.Equal(NodeStates.Ready, t.State);
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run("bogus", RunEvents.Pause, Free).Refusal);
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(RunStates.Active, "bogus", Free).Refusal);
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Node(null!, null!, Free).Refusal);
    }

    public static TheoryData<string, string, string, string[]> RunRows => new()
    {
        { RunStates.Proposed, RunEvents.PlanRequested, RunStates.AwaitingPlan, [CoordinatorSteps.CardApprovePlan] },
        { RunStates.AwaitingPlan, RunEvents.PlanApproved, RunStates.Active, [] },
        { RunStates.AwaitingPlan, RunEvents.PlanRejected, RunStates.Cancelled, [] },
        { RunStates.Active, RunEvents.Pause, RunStates.Paused, [] },
        { RunStates.Paused, RunEvents.Pause, RunStates.Paused, [] },
        { RunStates.Proposed, RunEvents.Pause, RunStates.Proposed, [] },
        { RunStates.AwaitingPlan, RunEvents.Pause, RunStates.AwaitingPlan, [] },
        { RunStates.Paused, RunEvents.Resume, RunStates.Active, [] },
        { RunStates.Active, RunEvents.AllClosed, RunStates.Completed, [] },
        { RunStates.Active, RunEvents.NodeBlocked, RunStates.Paused, [] },
        { RunStates.Active, RunEvents.LimitReached, RunStates.Paused, [CoordinatorSteps.CardLimitReached] },
        { RunStates.Active, RunEvents.JournalBroken, RunStates.Paused, [CoordinatorSteps.CardJournalBroken] },
        { RunStates.AwaitingPlan, RunEvents.JournalBroken, RunStates.Paused, [CoordinatorSteps.CardJournalBroken] },
        { RunStates.Active, RunEvents.Cancel, RunStates.Cancelled, [] },
        { RunStates.Proposed, RunEvents.Cancel, RunStates.Cancelled, [] },
    };

    [Theory, MemberData(nameof(RunRows))]
    public void Run_table(string from, string evt, string to, string[] steps)
    {
        var t = CoordinatorTransitions.Run(from, evt, Free);
        Assert.Null(t.Refusal);
        Assert.Equal(to, t.State);
        Assert.Equal(steps, t.Steps);
    }

    [Fact]
    public void Run_rows_outside_the_table_are_invalid()
    {
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(RunStates.Active, RunEvents.Resume, Free).Refusal);
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(RunStates.Proposed, RunEvents.PlanApproved, Free).Refusal);
        Assert.Equal(TransitionRefusals.Invalid, CoordinatorTransitions.Run(RunStates.Paused, RunEvents.AllClosed, Free).Refusal);
    }

    private static readonly HashSet<(string, string)> ForwardNodeRows =
    [
        (NodeStates.Proposed, NodeEvents.PlanApproved),
        (NodeStates.Ready, NodeEvents.Assign),
        (NodeStates.NeedsFix, NodeEvents.Assign),
        (NodeStates.ToVerify, NodeEvents.VerdictPass),
        (NodeStates.Verified, NodeEvents.Close),
    ];

    private static readonly HashSet<(string, string)> ForwardRunRows =
    [
        (RunStates.AwaitingPlan, RunEvents.PlanApproved),
        (RunStates.Paused, RunEvents.Resume),
        (RunStates.Active, RunEvents.AllClosed),
    ];

    private static readonly string[] Effects = [CoordinatorSteps.Delegate, CoordinatorSteps.RequestVerification];

    public static TheoryData<string, string, string, string[]> NonForwardNodeRows =>
        Without(NodeRows, ForwardNodeRows);

    public static TheoryData<string, string, string, string[]> NonForwardRunRows =>
        Without(RunRows, ForwardRunRows);

    private static TheoryData<string, string, string, string[]> Without(TheoryData<string, string, string, string[]> rows, HashSet<(string, string)> forward)
    {
        var data = new TheoryData<string, string, string, string[]>();
        foreach (var row in rows)
        {
            var values = row.ToArray();
            if (!forward.Contains(((string)values[0]!, (string)values[1]!)))
            {
                data.Add((string)values[0]!, (string)values[1]!, (string)values[2]!, (string[])values[3]!);
            }
        }

        return data;
    }

    [Theory, MemberData(nameof(NonForwardNodeRows))]
    public void Under_stop_every_non_forward_node_row_gives_the_same_state_without_effects(string from, string evt, string to, string[] steps)
    {
        var t = CoordinatorTransitions.Node(from, evt, Stopped);
        Assert.True(t.Refusal is null, $"{from}+{evt} refused with {t.Refusal}");
        Assert.Equal(to, t.State);
        Assert.Equal(steps.Where(s => !Effects.Contains(s)).ToArray(), t.Steps);
    }

    [Theory, MemberData(nameof(NonForwardRunRows))]
    public void Under_stop_every_non_forward_run_row_gives_the_same_state_without_effects(string from, string evt, string to, string[] steps)
    {
        var t = CoordinatorTransitions.Run(from, evt, Stopped);
        Assert.True(t.Refusal is null, $"{from}+{evt} refused with {t.Refusal}");
        Assert.Equal(to, t.State);
        Assert.Equal(steps.Where(s => !Effects.Contains(s)).ToArray(), t.Steps);
    }

    [Fact]
    public void Under_stop_a_broken_journal_still_pauses_the_run_with_a_card()
    {
        var t = CoordinatorTransitions.Run(RunStates.Active, RunEvents.JournalBroken, Stopped);
        Assert.Null(t.Refusal);
        Assert.Equal(RunStates.Paused, t.State);
        Assert.Equal([CoordinatorSteps.CardJournalBroken], t.Steps);
    }

    [Theory]
    [InlineData(NodeStates.Proposed, NodeEvents.PlanApproved)]
    [InlineData(NodeStates.Ready, NodeEvents.Assign)]
    [InlineData(NodeStates.NeedsFix, NodeEvents.Assign)]
    [InlineData(NodeStates.ToVerify, NodeEvents.VerdictPass)]
    [InlineData(NodeStates.Verified, NodeEvents.Close)]
    public void A_broken_journal_refuses_every_forward_node_event(string from, string evt)
    {
        var t = CoordinatorTransitions.Node(from, evt, new(false, JournalOk: false));
        Assert.Equal(TransitionRefusals.JournalBroken, t.Refusal);
        Assert.Equal(from, t.State);
        Assert.Empty(t.Steps);
        var stopped = CoordinatorTransitions.Node(from, evt, new(true, JournalOk: false));
        Assert.Equal(TransitionRefusals.EmergencyStop, stopped.Refusal);
    }

    [Theory, MemberData(nameof(NonForwardNodeRows))]
    public void A_broken_journal_does_not_block_non_forward_node_events(string from, string evt, string to, string[] steps)
    {
        var t = CoordinatorTransitions.Node(from, evt, new(false, JournalOk: false));
        Assert.True(t.Refusal is null, $"{from}+{evt} refused with {t.Refusal}");
        Assert.Equal(to, t.State);
        Assert.Equal(steps, t.Steps);
    }
}
