using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>Broker/UIA plan S1: the summary of a finished plan and the undo of one step, over the real runner, guard, rule service and audit ledger.</summary>
public sealed class PlanSummaryTests : IDisposable
{
    private const string MissionId = "mission-1";
    private const string SecretValue = "sk-test-NOT-A-REAL-SECRET-4242";
    private const string CommandText = "Remove-Item -Recurse C:\\Users\\owner\\Documents";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-plan-summary-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly AuditLedger _audit;
    private readonly OwnerRuleStore _ruleStore;
    private readonly OwnerRuleService _rules;
    private readonly CapabilityEmergencyStop _stop = new();

    public PlanSummaryTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
        _audit = new AuditLedger(_paths);
        _ruleStore = new OwnerRuleStore(_paths);
        _rules = new OwnerRuleService(_ruleStore, _audit, TimeProvider.System);
        var approval = _approvals.Create(AutonomyGuard.OwnerRequest(CapabilityIds.Broker));
        Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private ActionPlanRunner Runner() =>
        new(new AutonomyGuard(_approvals, _audit, () => AutonomyMode.Mission, _ => PermissionState.On(), () => false), _audit, _stop, MissionId);

    private PlanSummary Summary(AuditLedger? audit = null) => new(audit ?? _audit, _stop, _rules);

    private static ActionStep Step(string id) =>
        new(id, "run_process", new Dictionary<string, string> { ["command"] = CommandText, ["token"] = SecretValue }, RiskClass.G1SafeOptimization, CommandRiskFlags.None, StepTaint.None, Reversible: true);

    private static ActionPlan Plan(string id, params ActionStep[] steps) => new(id, "broker", steps, TrustLabel.Trusted);

    private int UndoAudits(string outcome) => _audit.ReadAll().Count(r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) && r.Outcome == outcome);

    private sealed class FakeExecutor : IStepExecutor
    {
        private int _rollbacks;

        public HashSet<string> NoSnapshot { get; } = [];
        public HashSet<string> ThrowOnExecute { get; } = [];
        public List<StepSnapshot> RolledBack { get; } = [];
        public Task? RollbackGate { get; set; }
        public bool ThrowOnRollback { get; set; }

        public int Rollbacks => Volatile.Read(ref _rollbacks);

        public Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct) =>
            Task.FromResult(NoSnapshot.Contains(step.Id) ? null : new StepSnapshot(step.Id, new Dictionary<string, string> { ["before"] = "state-" + step.Id }));

        public Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct) =>
            ThrowOnExecute.Contains(step.Id) ? throw new InvalidOperationException("executor broke") : Task.FromResult(new StepOutcome(true, "ok"));

        public Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct) => Task.FromResult(true);

        public async Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct)
        {
            Interlocked.Increment(ref _rollbacks);
            lock (RolledBack)
                RolledBack.Add(snapshot);
            if (RollbackGate is { } gate)
                await gate.ConfigureAwait(false);
            if (ThrowOnRollback)
                throw new IOException("rollback broke");
        }
    }

    private sealed class ThrowingAuditLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal) ? throw new IOException("ledger broke") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public async Task Summary_ListsEveryStep_WithStatusAndUndoable_ButNoCommandTextOrSecret()
    {
        var summary = Summary();
        var executor = new FakeExecutor { NoSnapshot = { "s2" } };
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1"), Step("s2")), executor, CancellationToken.None);

        var view = summary.Get("plan-1");

        Assert.NotNull(view);
        Assert.True(view.Completed);
        Assert.Equal([new PlanSummaryStep("s1", StepStatus.Done, true), new PlanSummaryStep("s2", StepStatus.Done, false)], view.Steps);
        var json = JsonSerializer.Serialize(view);
        Assert.DoesNotContain(CommandText, json, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, json, StringComparison.Ordinal);
        Assert.DoesNotContain("state-s1", json, StringComparison.Ordinal);
        Assert.Null(summary.Get("plan-unknown"));
    }

    [Fact]
    public async Task Undo_UndoableStep_RollsBackOnceWithItsSnapshot_AndBecomesRolledBack()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1"), Step("s2")), executor, CancellationToken.None);

        var outcome = await summary.UndoAsync("plan-1", "s2", CancellationToken.None);

        Assert.Equal(UndoResult.Undone, outcome.Result);
        var snapshot = Assert.Single(executor.RolledBack);
        Assert.Equal("s2", snapshot.StepId);
        Assert.Equal("state-s2", snapshot.Data["before"]);
        var steps = summary.Get("plan-1")!.Steps;
        Assert.Equal(new PlanSummaryStep("s2", StepStatus.RolledBack, false), steps[1]);
        Assert.Equal(new PlanSummaryStep("s1", StepStatus.Done, true), steps[0]);
    }

    [Fact]
    public async Task Undo_StepWithoutSnapshot_IsRefused_WithoutRollback()
    {
        var summary = Summary();
        var executor = new FakeExecutor { NoSnapshot = { "s1" } };
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        Assert.Equal(UndoResult.NotUndoable, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_AlreadyUndoneStep_IsRefused_WithoutSecondRollback()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);
        Assert.Equal(UndoResult.Undone, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);

        Assert.Equal(UndoResult.AlreadyUndone, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(1, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_StepThatIsNotDone_IsRefused_WithoutRollback()
    {
        var summary = Summary();
        var executor = new FakeExecutor { NoSnapshot = { "s1" }, ThrowOnExecute = { "s1" } };
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1"), Step("s2")), executor, CancellationToken.None);
        Assert.Equal(StepStatus.Failed, summary.Get("plan-1")!.Steps[0].Status);

        Assert.Equal(UndoResult.NotDone, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(UndoResult.NotFound, (await summary.UndoAsync("plan-1", "s2", CancellationToken.None)).Result);
        Assert.Equal(UndoResult.NotFound, (await summary.UndoAsync("plan-x", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/../b")]
    [InlineData("s1\r\nx")]
    [InlineData("")]
    public async Task Undo_HostileId_IsInvalid_WithoutRollback(string id)
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        Assert.Equal(UndoResult.InvalidId, (await summary.UndoAsync(id, "s1", CancellationToken.None)).Result);
        Assert.Equal(UndoResult.InvalidId, (await summary.UndoAsync("plan-1", id, CancellationToken.None)).Result);
        Assert.Equal(UndoResult.InvalidId, (await summary.UndoAsync("plan-1", new string('a', AutonomyGuard.MaxIdLength + 1), CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_ProposesAskRuleOnTheStepScope_ThatIsNotInForceUntilTheOwnerAccepts()
    {
        var summary = Summary();
        var evaluator = new OwnerRuleEvaluator(_ruleStore);
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), new FakeExecutor(), CancellationToken.None);

        var outcome = await summary.UndoAsync("plan-1", "s1", CancellationToken.None);

        Assert.NotNull(outcome.ProposedRuleId);
        var rule = _rules.Get(outcome.ProposedRuleId)!;
        Assert.Equal(OwnerRuleStatuses.Proposed, rule.Status);
        Assert.Equal(OwnerRuleEffects.Ask, rule.Effect);
        Assert.Equal(OwnerRuleScopes.Action(CapabilityIds.Broker), rule.Scope);
        Assert.Equal(OwnerRuleActors.Assistant, rule.ProposedBy);
        Assert.DoesNotContain(CommandText, rule.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, rule.Text, StringComparison.Ordinal);
        Assert.Null(evaluator.EvaluateForPolicy(rule.Scope));

        _rules.Activate(rule.Id, OwnerRuleActors.Owner);
        Assert.Equal(OwnerRuleOutcome.Ask, evaluator.EvaluateForPolicy(rule.Scope)!.Outcome);
    }

    [Fact]
    public async Task Undo_Refused_ProposesNoRule()
    {
        var summary = Summary();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), new FakeExecutor { NoSnapshot = { "s1" } }, CancellationToken.None);

        Assert.Null((await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).ProposedRuleId);
        Assert.Empty(_rules.List(null, 100));
    }

    [Fact]
    public async Task Undo_ConcurrentCallsOnTheSameStep_RollBackOnlyOnce()
    {
        for (var i = 0; i < 20; i++)
        {
            var summary = Summary();
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var executor = new FakeExecutor { RollbackGate = gate.Task };
            await summary.RunAsync(Runner(), Plan("plan-" + i, Step("s1")), executor, CancellationToken.None);

            var calls = Enumerable.Range(0, 16).Select(_ => Task.Run(() => summary.UndoAsync("plan-" + i, "s1", CancellationToken.None))).ToArray();
            gate.SetResult();
            var results = await Task.WhenAll(calls);

            Assert.Equal(1, executor.Rollbacks);
            Assert.Single(results, r => r.Result == UndoResult.Undone);
        }
    }

    [Fact]
    public async Task Undo_WhileEmergencyStopIsActive_IsRefused_WithoutRollback()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);
        _stop.Engage();

        Assert.Equal(UndoResult.Stopped, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
        Assert.Equal(1, UndoAudits("stopped"));
        Assert.Equal(new PlanSummaryStep("s1", StepStatus.Done, true), summary.Get("plan-1")!.Steps[0]);
    }

    private sealed class StopEngagingAuditLedger(AssistantDataPaths paths, CapabilityEmergencyStop stop) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "")
        {
            var record = base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
            if (action == PlanSummary.UndoStartedAction)
                stop.Engage();
            return record;
        }
    }

    [Fact]
    public async Task Undo_WhenTheStopEngagesAfterTheClaim_IsRefused_WithoutRollback()
    {
        var summary = Summary(new StopEngagingAuditLedger(_paths, _stop));
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        Assert.Equal(UndoResult.Stopped, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
        Assert.Equal(new PlanSummaryStep("s1", StepStatus.Done, true), summary.Get("plan-1")!.Steps[0]);
    }

    [Fact]
    public async Task Undo_AlreadyCancelled_IsAudited_AndRollsNothingBack()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => summary.UndoAsync("plan-1", "s1", new CancellationToken(canceled: true)));
        Assert.Equal(1, UndoAudits("cancelled"));
        Assert.Equal(0, executor.Rollbacks);
    }

    [Fact]
    public async Task Undo_EveryOutcome_WritesAnAutonomyUndoRecord_WithoutCommandText()
    {
        var summary = Summary();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1"), Step("s2")), new FakeExecutor { NoSnapshot = { "s2" } }, CancellationToken.None);

        await summary.UndoAsync("plan-1", "s1", CancellationToken.None);
        await summary.UndoAsync("plan-1", "s1", CancellationToken.None);
        await summary.UndoAsync("plan-1", "s2", CancellationToken.None);
        await summary.UndoAsync("plan-1", "s9", CancellationToken.None);
        await summary.UndoAsync("..", "s1", CancellationToken.None);

        Assert.StartsWith("autonomy.", PlanSummary.UndoAction, StringComparison.Ordinal);
        Assert.Equal(1, UndoAudits("undone"));
        Assert.Equal(1, UndoAudits("already_undone"));
        Assert.Equal(1, UndoAudits("not_undoable"));
        Assert.Equal(1, UndoAudits("not_found"));
        Assert.Equal(1, UndoAudits("invalid_id"));
        var records = _audit.ReadAll().Where(r => r.Action.StartsWith(PlanSummary.UndoAction, StringComparison.Ordinal)).ToArray();
        Assert.All(records, r => Assert.DoesNotContain(CommandText, JsonSerializer.Serialize(r), StringComparison.Ordinal));
        Assert.Contains(records, r => r.NodeId == "plan-1/s1");
        Assert.DoesNotContain(records, r => r.NodeId.Contains("..", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Undo_WhenTheAuditCannotBeWritten_IsRefused_WithoutRollback()
    {
        var summary = Summary(new ThrowingAuditLedger(_paths));
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        Assert.Equal(UndoResult.AuditFailed, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
        Assert.Equal(new PlanSummaryStep("s1", StepStatus.Done, true), summary.Get("plan-1")!.Steps[0]);
    }

    [Fact]
    public async Task Undo_FailedRollback_IsReportedAndAudited_AndNotRetried_AndProposesNoRule()
    {
        var summary = Summary();
        var executor = new FakeExecutor { ThrowOnRollback = true };
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1")), executor, CancellationToken.None);

        var outcome = await summary.UndoAsync("plan-1", "s1", CancellationToken.None);

        Assert.Equal(UndoResult.RollbackFailed, outcome.Result);
        Assert.Null(outcome.ProposedRuleId);
        Assert.Equal(1, UndoAudits("rollback_failed"));
        Assert.Equal(new PlanSummaryStep("s1", StepStatus.Failed, false), summary.Get("plan-1")!.Steps[0]);
        Assert.Equal(UndoResult.NotDone, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(1, executor.Rollbacks);
    }

    [Fact]
    public async Task Summary_KeepsAtMostMaxPlans_DroppingTheOldest()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        for (var i = 0; i <= PlanSummary.MaxPlans; i++)
            await summary.RunAsync(Runner(), Plan("plan-" + i, Step("s1")), executor, CancellationToken.None);

        Assert.Null(summary.Get("plan-0"));
        Assert.NotNull(summary.Get("plan-1"));
        Assert.NotNull(summary.Get("plan-" + PlanSummary.MaxPlans));
    }

    [Fact]
    public async Task Summary_DuplicateStepIds_AreNeverUndoable()
    {
        var summary = Summary();
        var executor = new FakeExecutor();
        await summary.RunAsync(Runner(), Plan("plan-1", Step("s1"), Step("s1")), executor, CancellationToken.None);

        Assert.All(summary.Get("plan-1")!.Steps, s => Assert.False(s.Undoable));
        Assert.Equal(UndoResult.NotUndoable, (await summary.UndoAsync("plan-1", "s1", CancellationToken.None)).Result);
        Assert.Equal(0, executor.Rollbacks);
    }
}
