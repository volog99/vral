using System.Text.Json;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.OpportunityExperiments;

/// <summary>
/// The ONE definition of what an owner approves for an experiment or one of its actions (TRUST10B3): the public projection the API returns, as JSON with fixed options.
/// The zone text, the approve compare-and-swap and the API responses all use the same projection, so they cannot drift apart.
/// </summary>
public static class ExperimentApprovalContent
{
    // One fixed option set: the same row always gives the same text, so the same hash. Not RyzhukJson.Options, which may change for other reasons.
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>The public shape of an experiment (field names are the API's).</summary>
    public static object ExperimentProjection(OpportunityExperiment e) => new
    {
        id = e.Id,
        goal_id = e.GoalId,
        opportunity_id = e.OpportunityId,
        hypothesis = e.Hypothesis,
        metric = e.Metric,
        target = e.Target,
        budget_eur = e.BudgetEur,
        deadline = e.Deadline,
        stop_conditions = e.StopConditions,
        plan = e.Plan.Select(s => new { index = s.Index, description = s.Description, executor_kind = s.ExecutorKind, budget_eur = s.BudgetEur, success_check = s.SuccessCheck, action_kind = s.ActionKind }).ToList(),
        status = e.Status,
        spent_eur = e.SpentEur,
        actual_value = e.ActualValue,
        decision = e.Decision,
        decision_note = e.DecisionNote,
        proposed_by = e.ProposedBy,
        created_at = e.CreatedAt,
        updated_at = e.UpdatedAt,
        closed_at = e.ClosedAt,
    };

    /// <summary>The public shape of an action (kind, amount and reason included).</summary>
    public static object ActionProjection(ExperimentAction a) => new
    {
        id = a.Id,
        experiment_id = a.ExperimentId,
        step_index = a.StepIndex,
        action_kind = a.ActionKind,
        amount_eur = a.AmountEur,
        reason = a.Reason,
        expected_benefit = a.ExpectedBenefit,
        status = a.Status,
        rule_id = a.RuleId,
        requested_by = a.RequestedBy,
        decided_by = a.DecidedBy,
        created_at = a.CreatedAt,
        updated_at = a.UpdatedAt,
    };

    public static string ExperimentJson(OpportunityExperiment e) => JsonSerializer.Serialize(ExperimentProjection(e), Options);

    public static string ActionJson(ExperimentAction a) => JsonSerializer.Serialize(ActionProjection(a), Options);

    public static string ExperimentSha256(OpportunityExperiment e) => ContentHash.Sha256Hex(ExperimentJson(e));

    public static string ActionSha256(ExperimentAction a) => ContentHash.Sha256Hex(ActionJson(a));
}

/// <summary>What the owner approved is no longer what is stored (TRUST10B3): nothing was written.</summary>
public sealed class ExperimentContentChangedException() : Exception("The content changed after the authorization.");
