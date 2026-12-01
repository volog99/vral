using Microsoft.Extensions.Hosting;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.OwnerRequests;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>
/// Production <see cref="IExperimentStepExecutor"/> on the existing executor machinery: the step becomes a <see cref="TaskPackage"/> and goes through
/// <see cref="ExecutionService.RunBestAsync"/> with a <c>self_initiative</c> origin, so every gate (policy, owner budget, executor approval, audit, artifact) still applies. The
/// model output never comes back here: only the status and a closed-set reason code.
/// </summary>
public sealed class ExecutionServiceStepExecutor(ExecutionService executions) : IExperimentStepExecutor
{
    public Task<StepOutcome?> PollApprovalAsync(string approvalId, CancellationToken ct) => Task.FromResult(executions.PollApproval(approvalId) switch
    {
        { State: ApprovalPollState.Pending } => null,
        { State: ApprovalPollState.Settled, Result: { } result } => Map(result),
        _ => new StepOutcome(StepOutcomeKind.Refused, "approval_not_granted"),
    });

    public async Task<StepOutcome> ExecuteAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct)
    {
        var package = new TaskPackage(
            Capability: step.ExecutorKind == ExperimentExecutorKinds.CodingCli ? ExecutorCapabilities.Code : ExecutorCapabilities.Planning,
            Goal: step.Description,
            MemoryContext: $"Esperimento {experiment.Id}: {experiment.Hypothesis}",
            SuccessCriteria: step.SuccessCheck,
            Budget: new TaskBudget((decimal)Math.Max(step.BudgetEur, 0.01), 20, TimeSpan.FromMinutes(10)),
            ResultSchema: string.Empty);
        var origin = new ActionOrigin { Type = ActionOriginType.SelfInitiative };
        // No executor owner request here: the runner polls only executor approvals (PollApproval), so an owner request would wait for nobody. The step gets a refusal.
        var result = await executions.RunBestAsync(package, origin, $"exp:{experiment.Id}:{step.Index}", ct, AssistantAuthoredFacts, ownerRequestOnOutage: false).ConfigureAwait(false);
        return Map(result);
    }

    /// <summary>
    /// The step text (goal, success check, action label) is written by the assistant, so it is untrusted input to every executor run, whatever the step declares
    /// about itself: together with the experiment memory and an external effect that makes the Rule of Two ask the owner. A label such as "none" never lowers it.
    /// </summary>
    public static StepFacts AssistantAuthoredFacts { get; } = new(StepTaint.UntrustedInput);

    /// <summary>Completed and Submitted (handed to a queue with its own approval and lifecycle) count as done; a refusal ran nothing; an approval request waits; anything else ran and failed.</summary>
    public static StepOutcome Map(ExecutionResult result) => result.Status switch
    {
        ExecutionStatus.Completed or ExecutionStatus.Submitted => new StepOutcome(StepOutcomeKind.Succeeded, result.ReasonCode),
        // An owner request (nothing ran, nothing to poll) is a refusal for a step, never a wait on an approval the runner cannot follow.
        ExecutionStatus.ApprovalRequired when result.ReasonCode == ExecutionService.OwnerRequestReason => new StepOutcome(StepOutcomeKind.Refused, result.ReasonCode),
        ExecutionStatus.ApprovalRequired => new StepOutcome(StepOutcomeKind.WaitingApproval, result.ReasonCode, result.ApprovalId),
        ExecutionStatus.Refused => new StepOutcome(StepOutcomeKind.Refused, result.ReasonCode),
        _ => new StepOutcome(StepOutcomeKind.Failed, result.ReasonCode),
    };
}

/// <summary>Used when no executor machinery is composed: every step is refused before anything runs, so nothing is spent or sent.</summary>
public sealed class UnavailableStepExecutor : IExperimentStepExecutor
{
    public Task<StepOutcome> ExecuteAsync(OpportunityExperiment experiment, ExperimentStep step, CancellationToken ct) =>
        Task.FromResult(new StepOutcome(StepOutcomeKind.Refused, "executor_unavailable"));
}

/// <summary>Production <see cref="IExperimentNotifier"/>: opens an owner request (kind other, no spend) so the pause shows in the owner's inbox; a request that is already open is left alone.</summary>
public sealed class OwnerRequestExperimentNotifier(OwnerRequestService requests, TimeProvider time) : IExperimentNotifier
{
    public void Notify(string experimentId, string reasonCode)
    {
        try
        {
            requests.Open(
                new OwnerRequestInput(
                    OwnerRequestKinds.Other,
                    $"Esperimento {experimentId} fermo: {reasonCode}",
                    "L'esperimento e in pausa o aspetta un passo manuale e non prosegue da solo.",
                    ["Apri l'esperimento e guarda i passi", "Decidi se il passo e fatto o se va ripetuto, poi riprendi"],
                    0,
                    "L'esperimento puo continuare",
                    time.GetUtcNow().AddDays(2),
                    "L'esperimento resta in pausa finche non decidi",
                    null,
                    null,
                    experimentId,
                    reasonCode),
                OwnerRequestActors.Assistant);
        }
        catch (OwnerRequestException)
        {
            // Already open, refused before, or too many open: the owner already has what they need to act, and the pause itself is audited.
        }
    }
}

/// <summary>
/// The owner's cap on identical calls: the stricter of 3 and the owner's global step cap (044b); when the caps cannot be read the default 3 applies (never looser).
/// </summary>
public sealed class MissionCapsExperimentCaps(MissionLimitsStore limits) : IExperimentCaps
{
    public const int DefaultMaxIdenticalCalls = 3;

    public int MaxIdenticalCalls
    {
        get
        {
            try
            {
                return limits.TryRead(out var caps) && caps.IsValid ? Math.Min(DefaultMaxIdenticalCalls, caps.MaxSteps) : DefaultMaxIdenticalCalls;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                return DefaultMaxIdenticalCalls;
            }
        }
    }
}

/// <summary>
/// Drives <see cref="ExperimentRunner"/>: on start it recovers every run left running by a restart, then each tick sweeps deadlines, recovers stalled runs and advances the running ones.
/// A failing tick is logged as an audit-free no-op and tried again: the loop must survive.
/// </summary>
public sealed class ExperimentSupervisor(ExperimentRunner runner, OpportunityExperimentService experiments) : BackgroundService
{
    public TimeSpan TickInterval { get; init; } = TimeSpan.FromSeconds(10);

    public async Task TickAsync(CancellationToken ct)
    {
        experiments.EvaluateDue(ct);
        runner.CheckStalls();
        await runner.TickAllAsync(ct).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            runner.RecoverAfterRestart();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Retried by the stall check on the next ticks.
        }

        using var timer = new PeriodicTimer(TickInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One bad tick never stops the loop.
            }
        }
    }
}
