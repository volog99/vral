namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

public static class NodeEvents
{
    public const string PlanApproved = "plan_approved";
    public const string Assign = "assign";
    public const string NotStarted = "not_started";
    public const string StepSucceeded = "step_succeeded";
    public const string StepFailed = "step_failed";
    public const string StatusUnknown = "status_unknown";
    public const string NeedsOwner = "needs_owner";
    public const string VerdictPass = "verdict_pass";
    public const string VerdictFail = "verdict_fail";
    public const string Close = "close";
    public const string Cancel = "cancel";

    public static IReadOnlyList<string> All { get; } =
        [PlanApproved, Assign, NotStarted, StepSucceeded, StepFailed, StatusUnknown, NeedsOwner, VerdictPass, VerdictFail, Close, Cancel];
}

public static class RunEvents
{
    public const string PlanRequested = "plan_requested";
    public const string PlanApproved = "plan_approved";
    public const string PlanRejected = "plan_rejected";
    public const string Pause = "pause";
    public const string Resume = "resume";
    public const string Cancel = "cancel";
    public const string AllClosed = "all_closed";
    public const string NodeBlocked = "node_blocked";
    public const string LimitReached = "limit_reached";
    public const string JournalBroken = "journal_broken";
}

public static class CoordinatorSteps
{
    public const string Delegate = "delegate";
    public const string RequestVerification = "request_verification";
    public const string CardApprovePlan = "card_approve_plan";
    public const string CardUnknownState = "card_unknown_state";
    public const string CardParked = "card_parked";
    public const string CardLimitReached = "card_limit_reached";
    public const string CardJournalBroken = "card_journal_broken";
}

public static class TransitionRefusals
{
    public const string EmergencyStop = "emergency_stop";
    public const string Invalid = "invalid_transition";
    public const string JournalBroken = "journal_broken";
}

public sealed record TransitionPolicy(bool EmergencyStopActive, bool JournalOk = true, int FixRound = 0, int MaxFixRounds = 2);

public sealed record Transition(string State, IReadOnlyList<string> Steps, string? Refusal);

/// <summary>
/// Pure state machine of the coordinator: a lookup table keyed by (state, event) plus the emergency-stop filter.
/// No I/O, no clock. Anything outside the table keeps the state and is refused as invalid_transition.
/// </summary>
public static class CoordinatorTransitions
{
    private static readonly string[] None = [];

    // (to state, steps, forward). Forward transitions are refused under the emergency stop.
    private readonly record struct Row(string To, string[] Steps, bool Forward);

    private static readonly Dictionary<(string State, string Event), Row> NodeTable = BuildNodeTable();
    private static readonly Dictionary<(string State, string Event), Row> RunTable = BuildRunTable();

    private static Dictionary<(string, string), Row> BuildNodeTable()
    {
        var t = new Dictionary<(string, string), Row>
        {
            [(NodeStates.Proposed, NodeEvents.PlanApproved)] = new(NodeStates.Ready, None, true),
            [(NodeStates.Ready, NodeEvents.Assign)] = new(NodeStates.Running, [CoordinatorSteps.Delegate], true),
            [(NodeStates.NeedsFix, NodeEvents.Assign)] = new(NodeStates.Running, [CoordinatorSteps.Delegate], true),
            [(NodeStates.Running, NodeEvents.NotStarted)] = new(NodeStates.Ready, None, false),
            [(NodeStates.Running, NodeEvents.StepSucceeded)] = new(NodeStates.ToVerify, [CoordinatorSteps.RequestVerification], false),
            [(NodeStates.AwaitingOwner, NodeEvents.StepSucceeded)] = new(NodeStates.ToVerify, [CoordinatorSteps.RequestVerification], false),
            [(NodeStates.Running, NodeEvents.NeedsOwner)] = new(NodeStates.AwaitingOwner, None, false),
            [(NodeStates.Running, NodeEvents.StepFailed)] = new(NodeStates.Parked, [CoordinatorSteps.CardParked], false),
            [(NodeStates.AwaitingOwner, NodeEvents.StepFailed)] = new(NodeStates.Parked, [CoordinatorSteps.CardParked], false),
            [(NodeStates.Running, NodeEvents.StatusUnknown)] = new(NodeStates.UnknownState, [CoordinatorSteps.CardUnknownState], false),
            [(NodeStates.AwaitingOwner, NodeEvents.StatusUnknown)] = new(NodeStates.UnknownState, [CoordinatorSteps.CardUnknownState], false),
            [(NodeStates.ToVerify, NodeEvents.VerdictPass)] = new(NodeStates.Verified, None, true),
            [(NodeStates.Verified, NodeEvents.Close)] = new(NodeStates.Closed, None, true),
        };
        AddCancel(t, NodeStates.All, NodeStates.IsTerminal, NodeStates.Cancelled, NodeEvents.Cancel);
        return t;
    }

    private static Dictionary<(string, string), Row> BuildRunTable()
    {
        // journal_broken also parks proposed/awaiting_plan runs in paused, and resume then reaches active without a
        // plan_approved: the COORD5A tick guard no_approval (no delegation without a plan approval row) is mandatory.
        var t = new Dictionary<(string, string), Row>
        {
            [(RunStates.Proposed, RunEvents.PlanRequested)] = new(RunStates.AwaitingPlan, [CoordinatorSteps.CardApprovePlan], false),
            [(RunStates.AwaitingPlan, RunEvents.PlanApproved)] = new(RunStates.Active, None, true),
            [(RunStates.AwaitingPlan, RunEvents.PlanRejected)] = new(RunStates.Cancelled, None, false),
            [(RunStates.Active, RunEvents.Pause)] = new(RunStates.Paused, None, false),
            [(RunStates.Paused, RunEvents.Pause)] = new(RunStates.Paused, None, false),
            [(RunStates.Paused, RunEvents.Resume)] = new(RunStates.Active, None, true),
            [(RunStates.Active, RunEvents.AllClosed)] = new(RunStates.Completed, None, true),
            [(RunStates.Active, RunEvents.NodeBlocked)] = new(RunStates.Paused, None, false),
            [(RunStates.Active, RunEvents.LimitReached)] = new(RunStates.Paused, [CoordinatorSteps.CardLimitReached], false),
        };
        foreach (var state in RunStates.All.Where(s => !RunStates.IsTerminal(s)))
        {
            t[(state, RunEvents.JournalBroken)] = new(RunStates.Paused, [CoordinatorSteps.CardJournalBroken], false);
            // Pause of any other non-terminal run is a no-op, not a refusal.
            t.TryAdd((state, RunEvents.Pause), new(state, None, false));
        }
        AddCancel(t, RunStates.All, RunStates.IsTerminal, RunStates.Cancelled, RunEvents.Cancel);
        return t;
    }

    private static void AddCancel(Dictionary<(string, string), Row> table, IReadOnlyList<string> states, Func<string?, bool> isTerminal, string cancelled, string evt)
    {
        foreach (var state in states.Where(s => !isTerminal(s)))
        {
            table[(state, evt)] = new(cancelled, None, false);
        }
    }

    public static Transition Node(string state, string evt, TransitionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (state is null || evt is null)
        {
            return Refuse(state, TransitionRefusals.Invalid);
        }

        Row row;
        if (state == NodeStates.ToVerify && evt == NodeEvents.VerdictFail)
        {
            // The one data-dependent row: another fix round, or park once the rounds are used up.
            row = policy.FixRound < policy.MaxFixRounds
                ? new Row(NodeStates.NeedsFix, None, false)
                : new Row(NodeStates.Parked, [CoordinatorSteps.CardParked], false);
        }
        else if (!NodeTable.TryGetValue((state, evt), out row))
        {
            return Refuse(state, TransitionRefusals.Invalid);
        }

        var result = Apply(state, row, policy);
        if (result.Refusal is null && row.Forward && !policy.JournalOk)
        {
            // Fail closed: nothing moves forward (no delegation, no verdict, no close) while the chain is broken.
            return Refuse(state, TransitionRefusals.JournalBroken);
        }

        return result;
    }

    public static Transition Run(string state, string evt, TransitionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (state is null || evt is null || !RunTable.TryGetValue((state, evt), out var row))
        {
            return Refuse(state, TransitionRefusals.Invalid);
        }

        var result = Apply(state, row, policy);
        if (result.Refusal is null && state == RunStates.Paused && evt == RunEvents.Resume && !policy.JournalOk)
        {
            // A broken journal never resumes: the run keeps waiting for the owner.
            return Refuse(state, TransitionRefusals.JournalBroken);
        }

        return result;
    }

    private static Transition Apply(string state, Row row, TransitionPolicy policy)
    {
        if (row.Forward && policy.EmergencyStopActive)
        {
            return Refuse(state, TransitionRefusals.EmergencyStop);
        }

        var steps = row.Steps;
        if (policy.EmergencyStopActive)
        {
            // Cards stay; effects (delegation, verification) never run under the stop.
            steps = steps.Where(s => s != CoordinatorSteps.Delegate && s != CoordinatorSteps.RequestVerification).ToArray();
        }

        return new Transition(row.To, steps, null);
    }

    private static Transition Refuse(string? state, string refusal) => new(state ?? string.Empty, None, refusal);
}
