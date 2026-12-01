using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;

namespace Ryzhuk.Assistant.Core.Orchestration;

/// <summary>One step of a goal as the owner sees it: the activity, who took it, how the run went, what it cost and how certain it is.</summary>
/// <param name="RunStatus">The <see cref="ExecutionStatus"/> name of the latest delegated run, <see cref="OrchestratorOverview.NotDelegated"/> or <see cref="OrchestratorOverview.Unknown"/>.</param>
/// <param name="CostEur">The run's cost from <see cref="ExecutionStore"/>; null when there is no readable run.</param>
public sealed record OrchestratorStep(
    string ActivityId,
    string Title,
    string ActivityStatus,
    string? ExecutorId,
    string? RunId,
    string RunStatus,
    decimal? CostEur,
    string? Certainty);

/// <summary>A goal with its steps; a goal that is not active carries no steps (it is listed so the owner can resume it).</summary>
public sealed record OrchestratorGoal(string Id, string Title, string Status, IReadOnlyList<OrchestratorStep> Steps);

public sealed record OrchestratorOverviewResult(IReadOnlyList<OrchestratorGoal> Goals, bool Truncated);

/// <summary>
/// TASK-046c: the owner's read-only view of what runs for which goal. Built from the goals, the agent-message registry (the latest
/// request of an activity names the executor and the run; a later result or verdict line of that run gives the certainty) and the
/// execution store (run status and cost). No storage of its own and no write. A run that cannot be read shows <see cref="Unknown"/>
/// and never fails the whole overview. Capped at <see cref="MaxGoals"/> goals and <see cref="MaxStepsPerGoal"/> steps per goal.
/// </summary>
public sealed class OrchestratorOverview
{
    public const int MaxGoals = 50;
    public const int MaxStepsPerGoal = 20;
    public const string NotDelegated = "non delegata";
    public const string Unknown = "sconosciuto";

    // Enough lines for one activity's latest request and the result/verdict lines of that run.
    private const int MessagesPerActivity = 20;

    private readonly GoalService _goals;
    private readonly AgentMessageStore _messages;
    private readonly Func<string, ExecutionResult?> _getRun;

    public OrchestratorOverview(GoalService goals, AgentMessageStore messages, ExecutionStore runs)
        : this(goals, messages, runs.Get)
    {
    }

    internal OrchestratorOverview(GoalService goals, AgentMessageStore messages, Func<string, ExecutionResult?> getRun)
    {
        _goals = goals;
        _messages = messages;
        _getRun = getRun;
    }

    public OrchestratorOverviewResult Build()
    {
        var all = _goals.ListGoals();
        var truncated = all.Count > MaxGoals;
        var goals = new List<OrchestratorGoal>(Math.Min(all.Count, MaxGoals));
        foreach (var view in all.Take(MaxGoals))
        {
            var goal = view.Goal;
            if (goal.Status != GoalStatuses.Active)
            {
                goals.Add(new OrchestratorGoal(goal.Id, goal.Title, goal.Status, []));
                continue;
            }

            var activities = _goals.ListActivities(goal.Id);
            truncated |= activities.Count > MaxStepsPerGoal;
            goals.Add(new OrchestratorGoal(goal.Id, goal.Title, goal.Status, [.. activities.Take(MaxStepsPerGoal).Select(a => Step(goal.Id, a))]));
        }

        return new OrchestratorOverviewResult(goals, truncated);
    }

    private OrchestratorStep Step(string goalId, Activity activity)
    {
        IReadOnlyList<AgentMessage> messages;
        try
        {
            messages = _messages.Query(new AgentMessageFilter(ProjectId: goalId, ActivityId: activity.Id, Limit: MessagesPerActivity));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OrchestratorStep(activity.Id, activity.Title, activity.Status, null, null, Unknown, null, null);
        }

        // Newest first: the first request is the latest delegation of this activity.
        var request = messages.FirstOrDefault(m => m.Kind == AgentMessageKinds.Request);
        if (request is null)
        {
            return new OrchestratorStep(activity.Id, activity.Title, activity.Status, null, null, NotDelegated, null, null);
        }

        var certainty = messages.FirstOrDefault(m => m.RunId == request.RunId && m.Kind != AgentMessageKinds.Request && m.Certainty is not null)?.Certainty;
        ExecutionResult? run;
        try
        {
            run = _getRun(request.RunId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run = null;
        }

        return run is null
            ? new OrchestratorStep(activity.Id, activity.Title, activity.Status, request.Recipient, request.RunId, Unknown, null, certainty)
            : new OrchestratorStep(activity.Id, activity.Title, activity.Status, request.Recipient, request.RunId, run.Status.ToString(), run.CostEur, certainty);
    }
}
