using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>The state a step needs to be undone, taken before it runs; opaque to the runner (PrivilegedBroker plan T3).</summary>
public sealed record StepSnapshot(string StepId, IReadOnlyDictionary<string, string> Data);

/// <summary>What the executor reports after running a step; <paramref name="ReasonCode"/> is a fixed code, never command output.</summary>
public sealed record StepOutcome(bool Succeeded, string ReasonCode);

/// <summary>
/// Runs one subsystem's steps (Broker, UI Automation). The <see cref="ActionPlanRunner"/> calls it only for a step the
/// <see cref="AutonomyGuard"/> allowed: snapshot, execute, verify, and rollback with the snapshot when the step did not hold.
/// </summary>
public interface IStepExecutor
{
    /// <summary>Captures what is needed to undo the step; null when the step cannot be undone.</summary>
    Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct);

    Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct);

    /// <summary>Checks the "after" state of the step; false means the step did not hold and is rolled back.</summary>
    Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct);

    Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct);
}

[JsonConverter(typeof(JsonStringEnumConverter<StepStatus>))]
public enum StepStatus
{
    [JsonStringEnumMemberName("done")]
    Done,

    [JsonStringEnumMemberName("rolled_back")]
    RolledBack,

    [JsonStringEnumMemberName("failed")]
    Failed,

    [JsonStringEnumMemberName("awaiting_approval")]
    AwaitingApproval,

    [JsonStringEnumMemberName("denied")]
    Denied,
}

/// <summary>The result of one step; <paramref name="Undoable"/> is true only for a step that is done and has a snapshot.</summary>
public sealed record StepReport(string StepId, StepStatus Status, bool Undoable);

/// <summary>The steps the runner reached, in order; <paramref name="Completed"/> is true only when every step of the plan is done.</summary>
public sealed record PlanRunReport(IReadOnlyList<StepReport> Steps, bool Completed);
