using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>proposed -> approved | rejected; approved -> closed. Rejected and closed are final.</summary>
public static class ExperimentStatuses
{
    public const string Proposed = "proposed";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Closed = "closed";

    public static bool IsKnown(string? status) => status is Proposed or Approved or Rejected or Closed;
}

/// <summary>Decision at the deadline (or early, by the owner).</summary>
public static class ExperimentDecisions
{
    public const string Keep = "keep";
    public const string Scale = "scale";
    public const string Kill = "kill";

    public static bool IsKnown(string? decision) => decision is Keep or Scale or Kill;
}

/// <summary>What a plan step does on the owner's behalf. Anything but <see cref="None"/> needs a per-action approval unless an active owner rule allows it.</summary>
public static class ExperimentActionKinds
{
    public const string None = "none";
    public const string Spend = "spend";
    public const string Contact = "contact";
    public const string Publish = "publish";
    public const string SignUp = "signup";
    public const string Commitment = "commitment";

    public static bool IsKnown(string? kind) => kind is None or Spend or Contact or Publish or SignUp or Commitment;
}

/// <summary>Who runs a step: the existing executors (IExecutor kinds) or the owner by hand.</summary>
public static class ExperimentExecutorKinds
{
    public const string Gateway = "gateway";
    public const string CodingCli = "coding_cli";
    public const string Api = "api";
    public const string Manual = "manual";

    public static bool IsKnown(string? kind) => kind is Gateway or CodingCli or Api or Manual;
}

public static class ExperimentActionStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string AutoApproved = "auto_approved";
    public const string Denied = "denied";

    public static bool IsAuthorised(string status) => status is Approved or AutoApproved;
}

public static class ExperimentCodes
{
    public const string InvalidField = "invalid_field";
    public const string UnknownGoal = "unknown_goal";
    public const string UnknownOpportunity = "unknown_opportunity";
    public const string OpportunityNotEligible = "opportunity_not_eligible";
    public const string AlreadyActive = "already_active";
    public const string OwnerRuleDenied = "owner_rule_denied";
    public const string InvalidState = "invalid_state";
    public const string InvalidStep = "invalid_step";
    public const string BudgetExceeded = "budget_exceeded";
    public const string DeadlinePassed = "deadline_passed";
    public const string ModeBlocked = "mode_blocked";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string TooManyActions = "too_many_actions";
    public const string RequesterActionLimit = "requester_action_limit";
}

public sealed class ExperimentException(string code, string message) : ArgumentException(message)
{
    public string Code { get; } = code;
}

public static class ExperimentActors
{
    public const string Owner = "owner";
    public const string Assistant = "assistant";
    public const string System = "system";
}

public sealed record ExperimentStep(int Index, string Description, string ExecutorKind, double BudgetEur, string SuccessCheck, string ActionKind);

public sealed record ExperimentInput(
    string GoalId,
    string OpportunityId,
    string Hypothesis,
    string Metric,
    double Target,
    double BudgetEur,
    DateTimeOffset Deadline,
    IReadOnlyList<string> StopConditions,
    IReadOnlyList<ExperimentStep> Plan);

public sealed record OpportunityExperiment(
    string Id,
    string GoalId,
    string OpportunityId,
    string Hypothesis,
    string Metric,
    double Target,
    double BudgetEur,
    DateTimeOffset Deadline,
    IReadOnlyList<string> StopConditions,
    IReadOnlyList<ExperimentStep> Plan,
    string Status,
    double SpentEur,
    double? ActualValue,
    string? Decision,
    string? DecisionNote,
    string ProposedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt);

/// <summary>An action on the owner's behalf: asked, then approved/denied by the owner, or auto-approved by an ACTIVE owner rule (cited).</summary>
public sealed record ExperimentAction(
    string Id,
    string ExperimentId,
    int StepIndex,
    string ActionKind,
    double AmountEur,
    string Reason,
    string ExpectedBenefit,
    string Status,
    string? RuleId,
    string RequestedBy,
    string? DecidedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ExperimentEvent(long Id, string ExperimentId, DateTimeOffset At, string Event, string Detail, string Actor);

/// <summary>The current autonomy mode (the assistant service in production); a fake in tests.</summary>
public interface IExperimentModeSource
{
    AutonomyMode Current { get; }
}

/// <summary>Where the lesson of a closed experiment goes: working memory always, the failure memory too on a kill.</summary>
public interface IExperimentLessonSink
{
    void RecordDecision(string text, string reason, string source);

    void RecordFailure(string experimentId, string opportunityId, string code, string message);
}

/// <summary>The opportunity register as the experiments need it (the opportunity service in production).</summary>
public interface IExperimentOpportunities
{
    /// <summary>Null when unknown; otherwise the current status.</summary>
    string? StatusOf(string opportunityId);

    void MarkExperimenting(string opportunityId);

    void Reject(string opportunityId, string reason);

    /// <summary>SCORE1: how the experiment of this opportunity ended (keep/scale = success, kill = failure); feeds the reliability of its category. A register without outcomes ignores it.</summary>
    void RecordOutcome(string opportunityId, bool success)
    {
    }
}

/// <summary>Whether a goal exists (the goal store in production).</summary>
public interface IExperimentGoals
{
    bool Exists(string goalId);
}
