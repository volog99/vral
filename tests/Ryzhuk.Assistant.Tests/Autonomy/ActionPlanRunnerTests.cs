using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>PrivilegedBroker plan T3: the plan runner over a fake executor, with the real AutonomyGuard, PolicyEngine, approval store and audit ledger.</summary>
public sealed class ActionPlanRunnerTests : IDisposable
{
    private const string MissionId = "mission-1";
    private const string SecretValue = "sk-test-NOT-A-REAL-SECRET-4242";
    private const string CommandText = "Remove-Item -Recurse C:\\Users\\owner\\Documents";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-plan-runner-" + Guid.NewGuid().ToString("N"));
    private readonly AssistantDataPaths _paths;
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly AuditLedger _audit;
    private readonly CapabilityEmergencyStop _stop = new();

    public ActionPlanRunnerTests()
    {
        Directory.CreateDirectory(_root);
        _paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(_paths);
        _audit = new AuditLedger(_paths);
        var approval = _approvals.Create(AutonomyGuard.OwnerRequest(CapabilityIds.Broker));
        Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    private ActionPlanRunner Runner(AutonomyMode mode = AutonomyMode.Mission, string? missionId = MissionId) =>
        new(new AutonomyGuard(_approvals, _audit, () => mode, _ => PermissionState.On(), () => false), _audit, _stop, missionId);

    private static ActionStep Step(string id, string operation = "run_process", CommandRiskFlags flags = CommandRiskFlags.None, RiskClass risk = RiskClass.G1SafeOptimization) =>
        new(id, operation, new Dictionary<string, string> { ["command"] = CommandText, ["token"] = SecretValue }, risk, flags, StepTaint.None, Reversible: true);

    private static ActionPlan Plan(params ActionStep[] steps) => new("plan-1", "broker", steps, TrustLabel.Trusted);

    private AuditRecord[] AutonomyAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("autonomy.", StringComparison.Ordinal)).ToArray();

    /// <summary>Records every call; per step id it can fail verify, throw, skip the snapshot or run a hook inside Execute.</summary>
    private sealed class FakeExecutor : IStepExecutor
    {
        public List<string> Calls { get; } = [];
        public HashSet<string> VerifyFalse { get; } = [];
        public HashSet<string> ThrowOnExecute { get; } = [];
        public HashSet<string> ThrowOnVerify { get; } = [];
        public HashSet<string> NoSnapshot { get; } = [];
        public Dictionary<string, Action> OnExecute { get; } = [];
        public List<StepSnapshot> RolledBack { get; } = [];
        public bool ThrowOnRollback { get; set; }
        public Action? OnSnapshot { get; set; }

        public Task<StepSnapshot?> SnapshotAsync(ActionStep step, CancellationToken ct)
        {
            Calls.Add("snapshot:" + step.Id);
            OnSnapshot?.Invoke();
            return Task.FromResult(NoSnapshot.Contains(step.Id) ? null : new StepSnapshot(step.Id, new Dictionary<string, string> { ["before"] = "state-" + step.Id }));
        }

        public Task<StepOutcome> ExecuteAsync(ActionStep step, CancellationToken ct)
        {
            Calls.Add("execute:" + step.Id);
            if (OnExecute.TryGetValue(step.Id, out var hook))
                hook();
            if (ThrowOnExecute.Contains(step.Id))
                throw new InvalidOperationException("executor broke");
            return Task.FromResult(new StepOutcome(true, "ok"));
        }

        public Task<bool> VerifyAsync(ActionStep step, StepOutcome outcome, CancellationToken ct)
        {
            Calls.Add("verify:" + step.Id);
            if (ThrowOnVerify.Contains(step.Id))
                throw new IOException("verify broke");
            return Task.FromResult(!VerifyFalse.Contains(step.Id));
        }

        public Task RollbackAsync(ActionStep step, StepSnapshot snapshot, CancellationToken ct)
        {
            Calls.Add("rollback:" + step.Id);
            RolledBack.Add(snapshot);
            return ThrowOnRollback ? throw new IOException("rollback broke") : Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData("run_process", CommandRiskFlags.ReducesSecurity, StepStatus.AwaitingApproval)]
    [InlineData("format_disk", CommandRiskFlags.None, StepStatus.Denied)]
    public async Task NotAllowed_NoSnapshotNoExecute(string operation, CommandRiskFlags flags, StepStatus expected)
    {
        var executor = new FakeExecutor();

        var report = await Runner().RunAsync(Plan(Step("s1", operation, flags), Step("s2")), executor, CancellationToken.None);

        Assert.Empty(executor.Calls);
        Assert.Equal(expected, Assert.Single(report.Steps).Status);
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task VerifyFalse_RollsBackWithItsSnapshot_AndStops()
    {
        var executor = new FakeExecutor();
        executor.VerifyFalse.Add("s2");

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2"), Step("s3")), executor, CancellationToken.None);

        Assert.Equal("state-s2", Assert.Single(executor.RolledBack).Data["before"]);
        Assert.Equal([StepStatus.Done, StepStatus.RolledBack], report.Steps.Select(s => s.Status));
        Assert.False(report.Steps[1].Undoable);
        Assert.DoesNotContain(executor.Calls, c => c.EndsWith(":s3", StringComparison.Ordinal));
        Assert.False(report.Completed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteOrVerifyThrows_FailedWithRollback_NoLaterStep(bool onExecute)
    {
        var executor = new FakeExecutor();
        (onExecute ? executor.ThrowOnExecute : executor.ThrowOnVerify).Add("s1");

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2")), executor, CancellationToken.None);

        var step = Assert.Single(report.Steps);
        Assert.Equal(StepStatus.Failed, step.Status);
        Assert.Equal("s1", Assert.Single(executor.RolledBack).StepId);
        Assert.DoesNotContain(executor.Calls, c => c.EndsWith(":s2", StringComparison.Ordinal));
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task ExecuteThrows_WithoutSnapshot_FailedAndNoRollback()
    {
        var executor = new FakeExecutor();
        executor.NoSnapshot.Add("s1");
        executor.ThrowOnExecute.Add("s1");

        var report = await Runner().RunAsync(Plan(Step("s1")), executor, CancellationToken.None);

        Assert.Equal(StepStatus.Failed, Assert.Single(report.Steps).Status);
        Assert.Empty(executor.RolledBack);
    }

    [Fact]
    public async Task EmergencyStopDuringStep2_Step3NotRun()
    {
        var executor = new FakeExecutor();
        executor.OnExecute["s2"] = _stop.Engage;

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2"), Step("s3")), executor, CancellationToken.None);

        Assert.DoesNotContain(executor.Calls, c => c.EndsWith(":s3", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Steps, s => s.StepId == "s3");
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task CancelledDuringStep1_NoLaterStep_NoException()
    {
        using var cts = new CancellationTokenSource();
        var executor = new FakeExecutor();
        executor.OnExecute["s1"] = cts.Cancel;

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2")), executor, cts.Token);

        Assert.DoesNotContain(executor.Calls, c => c.EndsWith(":s2", StringComparison.Ordinal));
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task AlreadyCancelled_NothingRuns_NoException()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var executor = new FakeExecutor();

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2")), executor, cts.Token);

        Assert.Empty(executor.Calls);
        Assert.Empty(report.Steps);
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task EveryStep_HasAutonomyAuditRecord_WithoutCommandTextOrSecret()
    {
        var executor = new FakeExecutor();
        executor.VerifyFalse.Add("s2");

        await Runner().RunAsync(Plan(Step("s1"), Step("s2"), Step("s3")), executor, CancellationToken.None);

        var records = AutonomyAudit();
        foreach (var id in new[] { "s1", "s2", "s3" })
        {
            Assert.Contains(records, r => r.NodeId == "plan-1/" + id);
        }

        var ledger = TestDirectories.ReadSharedText(_paths.AuditLogPath);
        Assert.DoesNotContain(SecretValue, ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove-Item", ledger, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AutonomyMode.Supervised)]
    [InlineData(AutonomyMode.Manual)]
    [InlineData(AutonomyMode.Locked)]
    [InlineData(AutonomyMode.SafeMode)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public async Task NonMissionMode_TrustedG1Step_NotRunWithoutApproval(AutonomyMode mode)
    {
        var executor = new FakeExecutor();

        var report = await Runner(mode).RunAsync(Plan(Step("s1")), executor, CancellationToken.None);

        Assert.Empty(executor.Calls);
        Assert.Contains(Assert.Single(report.Steps).Status, new[] { StepStatus.AwaitingApproval, StepStatus.Denied });
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task AllStepsSucceed_Completed_UndoableFollowsSnapshot()
    {
        var executor = new FakeExecutor();
        executor.NoSnapshot.Add("s2");

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2")), executor, CancellationToken.None);

        Assert.True(report.Completed);
        Assert.All(report.Steps, s => Assert.Equal(StepStatus.Done, s.Status));
        Assert.Equal([true, false], report.Steps.Select(s => s.Undoable));
        Assert.Empty(executor.RolledBack);
    }

    [Fact]
    public async Task SnapshotRequired_ButNone_StepDoesNotExecute()
    {
        var executor = new FakeExecutor();
        executor.NoSnapshot.Add("s1");

        var report = await Runner().RunAsync(Plan(Step("s1", "install_software", risk: RiskClass.G3ControlledChange)), executor, CancellationToken.None);

        Assert.DoesNotContain("execute:s1", executor.Calls);
        Assert.Equal(StepStatus.Failed, Assert.Single(report.Steps).Status);
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task SnapshotRequired_WithSnapshot_Runs()
    {
        var executor = new FakeExecutor();

        var report = await Runner().RunAsync(Plan(Step("s1", "install_software", risk: RiskClass.G3ControlledChange)), executor, CancellationToken.None);

        Assert.Contains("execute:s1", executor.Calls);
        Assert.Equal(StepStatus.Done, Assert.Single(report.Steps).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RollbackThrows_FailedWithRollbackFailedAudit(bool executeThrows)
    {
        var executor = new FakeExecutor { ThrowOnRollback = true };
        (executeThrows ? executor.ThrowOnExecute : executor.VerifyFalse).Add("s1");

        var report = await Runner().RunAsync(Plan(Step("s1")), executor, CancellationToken.None);

        Assert.Equal(StepStatus.Failed, Assert.Single(report.Steps).Status);
        Assert.Contains(AutonomyAudit(), r => r.Action == ActionPlanRunner.RollbackFailedAction && r.NodeId == "plan-1/s1");
    }

    [Fact]
    public async Task EmergencyStopDuringSnapshot_StepDoesNotExecute()
    {
        var executor = new FakeExecutor { OnSnapshot = _stop.Engage };

        var report = await Runner().RunAsync(Plan(Step("s1"), Step("s2")), executor, CancellationToken.None);

        Assert.DoesNotContain("execute:s1", executor.Calls);
        Assert.Equal(StepStatus.Failed, Assert.Single(report.Steps).Status);
    }

    private sealed class ThrowingRules : IOwnerRuleSource
    {
        public OwnerRuleVerdict? VerdictFor(string capability) => throw new IOException("rules unreadable");
    }

    [Fact]
    public async Task GuardThrows_DeniedWithAuditRecord()
    {
        var runner = new ActionPlanRunner(new AutonomyGuard(_approvals, _audit, () => AutonomyMode.Mission, _ => PermissionState.On(), () => false, new ThrowingRules()), _audit, _stop, MissionId);
        var executor = new FakeExecutor();

        var report = await runner.RunAsync(Plan(Step("s1")), executor, CancellationToken.None);

        Assert.Empty(executor.Calls);
        Assert.Equal(StepStatus.Denied, Assert.Single(report.Steps).Status);
        Assert.Contains(AutonomyAudit(), r => r.Action == AutonomyGuard.DeniedAction && r.NodeId == "plan-1/s1" && r.Reason == "autonomy: guard failed, step refused");
    }

    private sealed class StartRefusingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            action == ActionPlanRunner.StartedAction ? throw new IOException("audit unavailable") : base.Write(actor, action, outcome, reason, capability, riskClass, autonomyMode, nodeId, detail);
    }

    [Fact]
    public async Task StartAuditNotWritable_StepDoesNotRun()
    {
        var ledger = new StartRefusingLedger(_paths);
        var runner = new ActionPlanRunner(new AutonomyGuard(_approvals, ledger, () => AutonomyMode.Mission, _ => PermissionState.On(), () => false), ledger, _stop, MissionId);
        var executor = new FakeExecutor();

        var report = await runner.RunAsync(Plan(Step("s1"), Step("s2")), executor, CancellationToken.None);

        Assert.Empty(executor.Calls);
        Assert.Equal(StepStatus.Denied, Assert.Single(report.Steps).Status);
        Assert.False(report.Completed);
    }

    [Fact]
    public async Task InvalidStepId_NeverReachesAudit()
    {
        var executor = new FakeExecutor();
        var hostile = "s1 " + CommandText;

        var report = await Runner().RunAsync(Plan(Step(hostile)), executor, CancellationToken.None);

        Assert.Empty(executor.Calls);
        Assert.Equal(StepStatus.Denied, Assert.Single(report.Steps).Status);
        Assert.DoesNotContain("Remove-Item", TestDirectories.ReadSharedText(_paths.AuditLogPath), StringComparison.Ordinal);
    }
}
