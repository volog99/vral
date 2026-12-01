using Microsoft.Extensions.DependencyInjection;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.FailureMemory;
using Ryzhuk.Assistant.Core.Goals;
using Ryzhuk.Assistant.Core.Memory;
using Ryzhuk.Assistant.Core.Opportunities;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>Production <see cref="IExperimentModeSource"/>: the autonomy mode the assistant service holds right now (an emergency stop included).</summary>
public sealed class AssistantExperimentModeSource(AssistantService assistant) : IExperimentModeSource
{
    public AutonomyMode Current => assistant.GetConfig().AutonomyMode;
}

public sealed class GoalStoreExperimentGoals(GoalStore goals) : IExperimentGoals
{
    public bool Exists(string goalId) => goals.GetGoal(goalId) is not null;
}

/// <summary>Production <see cref="IExperimentOpportunities"/> on the register service: status moves go through its own validation and audit.</summary>
public sealed class OpportunityServiceExperimentOpportunities(OpportunityService opportunities) : IExperimentOpportunities
{
    public string? StatusOf(string opportunityId) => opportunities.Get(opportunityId)?.Status;

    public void MarkExperimenting(string opportunityId) => opportunities.SetStatus(opportunityId, OpportunityStatuses.Experimenting, allowExperimenting: true, actor: "experiments");

    public void Reject(string opportunityId, string reason) => opportunities.Reject(opportunityId, reason, "experiments");

    public void RecordOutcome(string opportunityId, bool success) => opportunities.RecordOutcome(opportunityId, success, "experiments");
}

/// <summary>
/// Production <see cref="IExperimentLessonSink"/>: a working-memory decision, and on a kill one row in the failure memory (repository id <c>experiments</c>).
/// PERMREAL1E: the decision goes through <see cref="MemoryService"/> (memory_write check, self-initiative origin); a denied write stores nothing and does not throw.
/// </summary>
public sealed class StoreExperimentLessonSink(IServiceProvider services, IFailureMemoryStore failures) : IExperimentLessonSink
{
    // Resolved on first use (no construction cycle); a composition without a MemoryService writes nothing (fail closed).
    private readonly Lazy<MemoryService?> _memory = new(services.GetService<MemoryService>, LazyThreadSafetyMode.ExecutionAndPublication);

    public void RecordDecision(string text, string reason, string source) => _memory.Value?.RecordDecisionFromSink(text, reason, source);

    public void RecordFailure(string experimentId, string opportunityId, string code, string message) =>
        failures.Record(new FailureMemoryInput(FailureMemorySources.Experiment, experimentId, "experiments", "opportunity_experiment", code, message, false));
}
