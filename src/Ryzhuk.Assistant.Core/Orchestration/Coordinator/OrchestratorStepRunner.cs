using System.Globalization;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Executors;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>What the coordinator asks for: one goal activity, run under the approved plan (<paramref name="PlanVersion"/>, <paramref name="ApprovedChannel"/>).</summary>
public sealed record CoordinatorStepRequest(string RunId, string NodeId, string GoalId, string ActivityId, string IdemKey, int PlanVersion, OriginChannel ApprovedChannel);

/// <summary>
/// One closed outcome of a step. <paramref name="Event"/> is one of the node events the coordinator journals
/// (<c>step_succeeded</c>, <c>step_failed</c>, <c>needs_owner</c>, <c>status_unknown</c>, <c>not_started</c>); <paramref name="EstimatedCents"/> is the executor's own estimate when it gave one (COORD9); ids, codes and numbers only, never provider text.
/// </summary>
public sealed record StepOutcome(string Event, string? RunRef, string? ExecutorId, string Family, string ModelId, long? ReportedCents, long InputTokens, long OutputTokens, string ReasonCode, long? EstimatedCents = null);

public interface ICoordinatorStepRunner
{
    Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct);

    /// <summary>Outcome of an earlier call looked up by its idempotency key; null = status unknown.</summary>
    Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct);

    /// <summary>Settle of a pending executor run; null = still pending.</summary>
    Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct);
}

/// <summary>COORD4: runs a step through the existing <see cref="Orchestrator"/> (every gate, budget and approval still applies) and maps the result to a <see cref="StepOutcome"/>.</summary>
public sealed class OrchestratorStepRunner(Orchestrator orchestrator, ExecutionService executions) : ICoordinatorStepRunner
{
    private const string Unknown = "unknown";

    private readonly Orchestrator _orchestrator = orchestrator;
    private readonly ExecutionService _executions = executions;

    /// <summary>Cents the run reported: null when the spend may exist but is unknown; the chain cost when positive, else the run cost; half rounds up.</summary>
    internal static long? CentsOf(ExecutionResult run)
    {
        if (run.SpendUnknown)
        {
            return null;
        }

        var eur = run.ChainCostEur > 0m ? run.ChainCostEur : run.CostEur;
        return (long)Math.Round(eur * 100m, MidpointRounding.AwayFromZero);
    }

    public async Task<StepOutcome> RunAsync(CoordinatorStepRequest request, CancellationToken ct)
    {
        var origin = CoordinatorOrigin.ForPlan(request.ApprovedChannel, request.RunId, request.PlanVersion);
        var result = await _orchestrator.DelegateActivityAsync(request.GoalId, request.ActivityId, origin, ct).ConfigureAwait(false);
        switch (result.Outcome)
        {
            case DelegationOutcomes.EmergencyStop:
                return Outcome(CoordinatorNodeEvents.NotStarted, null, DelegationOutcomes.EmergencyStop);
            case DelegationOutcomes.Ran when result.Run is { } run:
                return Map(run);
            default:
                // Conflict, not found, malformed id, not owner: nothing was asked of an executor. A failure parks the node once; "not_started" would loop back to ready.
                return Outcome(CoordinatorNodeEvents.StepFailed, null, result.Outcome);
        }
    }

    /// <summary>F1: no executor offers a lookup by idempotency key yet, so the status of an earlier call is always unknown (null).</summary>
    public Task<StepOutcome?> QueryAsync(string idemKey, CancellationToken ct) => Task.FromResult<StepOutcome?>(null);

    public Task<StepOutcome?> ResultAsync(string runRef, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var run = _executions.GetResult(runRef);
        StepOutcome? outcome = run switch
        {
            null => Outcome(CoordinatorNodeEvents.StatusUnknown, null, "run_not_found"),
            { Status: ExecutionStatus.Submitted or ExecutionStatus.ApprovalRequired } => null,
            { Status: ExecutionStatus.Completed } => From(run, CoordinatorNodeEvents.StepSucceeded),
            _ => From(run, CoordinatorNodeEvents.StepFailed),
        };
        return Task.FromResult(outcome);
    }

    private static StepOutcome Map(ExecutionResult run)
    {
        if (run.ReasonCode == "state_not_updated")
        {
            return From(run, CoordinatorNodeEvents.StatusUnknown);
        }

        return run.Status switch
        {
            ExecutionStatus.Completed => From(run, CoordinatorNodeEvents.StepSucceeded),
            ExecutionStatus.Submitted => From(run, CoordinatorNodeEvents.NeedsOwner),
            ExecutionStatus.ApprovalRequired when run.ReasonCode != "owner_request" => From(run, CoordinatorNodeEvents.NeedsOwner),
            _ => From(run, CoordinatorNodeEvents.StepFailed),
        };
    }

    private static StepOutcome From(ExecutionResult run, string nodeEvent) =>
        new(nodeEvent, run.RunId, run.ExecutorId, Unknown, Unknown, CentsOf(run), 0, 0, run.ReasonCode);

    private static StepOutcome Outcome(string nodeEvent, string? runRef, string reason) =>
        new(nodeEvent, runRef, null, Unknown, Unknown, null, 0, 0, reason);
}

/// <summary>The node events a <see cref="StepOutcome"/> can carry (the closed vocabulary of the coordinator journal).</summary>
internal static class CoordinatorNodeEvents
{
    public const string StepSucceeded = "step_succeeded";
    public const string StepFailed = "step_failed";
    public const string NeedsOwner = "needs_owner";
    public const string StatusUnknown = "status_unknown";
    public const string NotStarted = "not_started";
}

/// <summary>COORD4: the owner origin a coordinator step runs under; the plan it was approved in is the command id.</summary>
public static class CoordinatorOrigin
{
    public static ActionOrigin ForPlan(OriginChannel channel, string runId, int planVersion) =>
        ActionOrigin.OwnerCommandFrom(channel, "plan:" + runId + ":v" + planVersion.ToString(CultureInfo.InvariantCulture));
}
