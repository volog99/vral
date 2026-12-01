using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Evals;
using Ryzhuk.Assistant.Core.Executors;
using Ryzhuk.Assistant.Core.Goals;

namespace Ryzhuk.Assistant.Core.Orchestration.Coordinator;

/// <summary>The owner's verdict words of the coordinator and their TASK046D spelling.</summary>
public static class CoordinatorVerdicts
{
    public const string Pass = "pass";
    public const string Fail = "fail";

    /// <summary>Exact, case-sensitive: anything but <c>pass</c> or <c>fail</c> (blank, padded, other spelling) is an <see cref="ArgumentException"/>.</summary>
    public static string ToActivityVerdict(string v) => v switch
    {
        Pass => "accepted",
        Fail => "rejected",
        _ => throw new ArgumentException("verdict must be pass or fail", nameof(v)),
    };
}

/// <summary><paramref name="Event"/> is <c>verdict_pass</c>, <c>verdict_fail</c> or empty (none yet); <paramref name="Code"/> is a fixed code, never text.</summary>
public sealed record NodeVerdict(string Event, string Code);

/// <summary>What the reconciler asks to settle a <c>to_verify</c> node (tick step 0).</summary>
public interface INodeVerdictReader
{
    NodeVerdict Read(CoordinatorNode node, string goalId);
}

/// <summary>
/// COORD8: the bridge between a coordinator node waiting in <c>to_verify</c> and the owner's TASK046D verdict. <see cref="SubmitAsync"/> forwards the
/// verdict with the node's own executor run and records nothing else: the node moves at the next tick, from <see cref="Read"/>, which looks only at what
/// TASK046D persisted (the run's stored verdict and the activity status), so a crash between the two loses nothing. A pass needs the stored verdict
/// accepted AND <see cref="CompletionVerifier"/> to accept the evidence (run completed with an artifact, activity done); a fail needs the stored verdict
/// rejected and the activity reopened. Ids, codes and numbers only.
/// </summary>
public sealed partial class CoordinatorVerification(Orchestrator orchestrator, CoordinatorStore store, CoordinatorJournal journal, GoalService goals, AuditLedger audit) : INodeVerdictReader
{
    private const string AuditAction = "coordinator.verdict";
    private const string RunRefRecorded = "run_ref_recorded";
    private static readonly NodeVerdict Pending = new(string.Empty, "pending");

    [GeneratedRegex(@"^[A-Za-z0-9:_.-]{1,80}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RefPattern();

    public async Task<NodeVerdict> SubmitAsync(string nodeId, string verdict, ActionOrigin origin, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string mapped;
        try
        {
            mapped = CoordinatorVerdicts.ToActivityVerdict(verdict);
        }
        catch (ArgumentException)
        {
            return Refuse("invalid_verdict", nodeId: null);
        }

        if (!CoordinatorIds.IsNodeId(nodeId))
        {
            return Refuse("invalid_id", nodeId: null);
        }

        if (store.GetNode(nodeId) is not { } node || store.GetRun(node.RunId) is not { } run)
        {
            return Refuse("node_not_found", nodeId);
        }

        // Only a node that waits for a verdict takes one: a verdict for a running or closed node would desynchronise it from its activity.
        if (node.State != NodeStates.ToVerify)
        {
            return Refuse("not_to_verify", nodeId);
        }

        string? runRef;
        try
        {
            runRef = CurrentRunRef(node);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            return Refuse("journal_unreadable", nodeId);
        }

        if (runRef is null)
        {
            return Refuse("no_run", nodeId);
        }

        var result = await orchestrator.RecordActivityVerdictAsync(run.GoalId, node.ActivityId, runRef, mapped, origin, ct).ConfigureAwait(false);
        if (result.Outcome != DelegationOutcomes.Recorded)
        {
            return new NodeVerdict(string.Empty, result.Outcome); // TASK046D audited its own refusal
        }

        return new NodeVerdict(verdict == CoordinatorVerdicts.Pass ? NodeEvents.VerdictPass : NodeEvents.VerdictFail, DelegationOutcomes.Recorded);
    }

    public NodeVerdict Read(CoordinatorNode node, string goalId)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.State != NodeStates.ToVerify || CurrentRunRef(node) is not { } runRef || orchestrator.FindRun(runRef) is not { } run)
        {
            return Pending;
        }

        var status = goals.ListActivities(goalId).FirstOrDefault(a => string.Equals(a.Id, node.ActivityId, StringComparison.Ordinal))?.Status;
        switch (run.Verdict)
        {
            case ExecutionVerdict.Rejected when status == ActivityStatuses.Todo:
                return new NodeVerdict(NodeEvents.VerdictFail, DelegationOutcomes.Recorded);
            case ExecutionVerdict.Accepted:
                var evidence = new[]
                {
                    new CompletionEvidence(CompletionVerifier.ExecutionCompleted, run.Status == ExecutionStatus.Completed && !string.IsNullOrEmpty(run.ArtifactId), run.RunId),
                    new CompletionEvidence(CompletionVerifier.OwnerConfirmed, status == ActivityStatuses.Done, run.RunId),
                };
                var decision = CompletionVerifier.Verify(evidence, CompletionVerifier.ProductionKinds);
                return decision.Allowed ? new NodeVerdict(NodeEvents.VerdictPass, DelegationOutcomes.Recorded) : new NodeVerdict(string.Empty, decision.Reason);
            default:
                return Pending;
        }
    }

    /// <summary>The executor run of the node's current attempt: its latest <c>run_ref_recorded</c> row after its latest <c>step_started</c>; null when none or unusable.</summary>
    private string? CurrentRunRef(CoordinatorNode node)
    {
        var rows = journal.All(node.RunId);
        var startedSeq = rows.LastOrDefault(e => e.NodeId == node.Id && e.Event == JournalEvents.StepStarted)?.Seq ?? 0;
        var recorded = rows.LastOrDefault(e => e.Seq > startedSeq && e.NodeId == node.Id && e.Event == JournalEvents.NodeState && e.Data.Code == RunRefRecorded)?.Data.Ref;
        return recorded is not null && RefPattern().IsMatch(recorded) ? recorded : null;
    }

    /// <summary>A refusal with its own audit row (action prefix <c>coordinator.verdict</c>); a failing ledger never turns the refusal into an allow.</summary>
    private NodeVerdict Refuse(string code, string? nodeId)
    {
        try
        {
            audit.Write(actor: "coordinator", action: AuditAction, outcome: "deny", reason: code, detail: (nodeId is null ? string.Empty : "node=" + nodeId + " ") + "code=" + code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The refusal stands without its audit row.
        }

        return new NodeVerdict(string.Empty, code);
    }
}
