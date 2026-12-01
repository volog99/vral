using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.OwnerRules;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Storage;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Tests.Autonomy;

/// <summary>PrivilegedBroker plan T1: the AutonomyGuard composes PolicyEngine and only tightens (real file approval store, real audit ledger).</summary>
public sealed class AutonomyGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rz-autonomy-guard-" + Guid.NewGuid().ToString("N"));
    private readonly FileCapabilityApprovalStore _approvals;
    private readonly AuditLedger _audit;

    public AutonomyGuardTests()
    {
        Directory.CreateDirectory(_root);
        var paths = new AssistantDataPaths(_root);
        _approvals = new FileCapabilityApprovalStore(paths);
        _audit = new AuditLedger(paths);
    }

    public void Dispose() => TestDirectories.DeleteRecursive(_root);

    // Key-aware like the production OwnerRulePolicySource: a verdict exists only for the exact scope action:<capability>, so a lookup under the
    // wrong key finds no rule and the test fails.
    private sealed class KeyedRules(IReadOnlyDictionary<string, OwnerRuleVerdict> byScope) : IOwnerRuleSource
    {
        public OwnerRuleVerdict? VerdictFor(string capability) => byScope.GetValueOrDefault(OwnerRuleScopes.Action(capability));
    }

    private static KeyedRules Rules(params (string Scope, OwnerRuleOutcome? Outcome)[] rules) =>
        new(rules.Where(r => r.Outcome is not null).ToDictionary(r => r.Scope, r => new OwnerRuleVerdict(r.Outcome!.Value, "r-" + r.Scope), StringComparer.Ordinal));

    private void TurnOn(params string[] capabilities)
    {
        foreach (var capability in capabilities)
        {
            var approval = _approvals.Create(AutonomyGuard.OwnerRequest(capability));
            Assert.True(_approvals.Approve(approval.ApprovalId, "owner"));
        }
    }

    private const string MissionId = "mission-1";

    private AutonomyGuard Guard(IOwnerRuleSource? rule = null, AutonomyMode mode = AutonomyMode.Mission, PermissionToggle permission = PermissionToggle.On, bool paused = false) =>
        new(_approvals, _audit, () => mode, _ => permission == PermissionToggle.On ? PermissionState.On() : PermissionState.Off(), () => paused, rule);

    private sealed class ThrowingLedger(AssistantDataPaths paths) : AuditLedger(paths)
    {
        public override AuditRecord Write(string actor, string action, string outcome, string reason = "", string capability = "", string riskClass = "", string autonomyMode = "", string nodeId = "", string detail = "") =>
            throw new IOException("audit unavailable");
    }

    private sealed class UnreadableStore : ICapabilityApprovalStore
    {
        public CapabilityApproval Create(CapabilityRequest request, TimeSpan? lifetime = null) => throw new IOException("store unreadable");

        public bool Approve(string approvalId, string decidedBy) => throw new IOException("store unreadable");

        public bool Revoke(string approvalId, string decidedBy) => throw new IOException("store unreadable");

        public bool IsApproved(CapabilityRequest request) => throw new IOException("store unreadable");

        public CapabilityApproval? FindApproved(CapabilityRequest request) => throw new IOException("store unreadable");

        public int RevokeAll(string capabilityId, string decidedBy) => throw new IOException("store unreadable");

        public IReadOnlyList<CapabilityApproval> ListPending() => throw new IOException("store unreadable");
    }

    private static ActionStep Step(string operation = "run_process", RiskClass risk = RiskClass.G1SafeOptimization, CommandRiskFlags flags = CommandRiskFlags.None, StepTaint taint = StepTaint.None) =>
        new("s1", operation, new Dictionary<string, string> { ["target"] = "x" }, risk, flags, taint, Reversible: true);

    private static ActionPlan Plan(ActionStep step, TrustLabel origin = TrustLabel.Trusted, string subsystem = "broker") => new("m1", subsystem, [step], origin);

    private AuditRecord[] AutonomyAudit() => _audit.ReadAll().Where(r => r.Action.StartsWith("autonomy.", StringComparison.Ordinal)).ToArray();

    [Theory]
    [InlineData("nope", "run_process")]
    [InlineData("broker", "format_disk")]
    [InlineData("ui", "run_process")]
    public void Decide_Unknown_Denies(string subsystem, string operation)
    {
        TurnOn(CapabilityIds.Broker, CapabilityIds.UiAutomation, CapabilityIds.UiVision);
        var step = Step(operation);

        var decision = Guard().DecideInMission(Plan(step, subsystem: subsystem), step);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains(AutonomyAudit(), r => r.Action == AutonomyGuard.UnknownAction);
    }

    [Fact]
    public void Decide_CapabilityOff_Denies()
    {
        var step = Step();

        var decision = Guard().DecideInMission(Plan(step), step);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        Assert.Contains(AutonomyAudit(), r => r.Action == AutonomyGuard.DeniedAction);
    }

    [Theory]
    [InlineData(CommandRiskFlags.ReducesSecurity)]
    [InlineData(CommandRiskFlags.DeletesPersonalData)]
    public void Decide_Flags_RequireApproval(CommandRiskFlags flags)
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step(flags: flags);

        Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(Step()), Step()).Decision);
        Assert.Equal(PolicyOutcome.RequireApproval, Guard().DecideInMission(Plan(step), step).Decision);
    }

    [Theory]
    [InlineData(RiskClass.G3ControlledChange)]
    [InlineData(RiskClass.G4CriticalAction)]
    public void Decide_UntrustedG3_RequireApproval(RiskClass risk)
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step(risk: risk);

        Assert.Equal(PolicyOutcome.RequireApproval, Guard().DecideInMission(Plan(step, TrustLabel.Untrusted), step).Decision);
    }

    [Fact]
    public void Decide_UntrustedClamp_G1()
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step(risk: RiskClass.G1SafeOptimization);

        Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(step, TrustLabel.Trusted), step).Decision);
        Assert.Equal(PolicyOutcome.RequireApproval, Guard().DecideInMission(Plan(step, TrustLabel.Untrusted), step).Decision);
    }

    [Fact]
    public void Decide_LethalTrifecta()
    {
        TurnOn(CapabilityIds.Broker);
        var all = StepTaint.PrivateData | StepTaint.UntrustedInput | StepTaint.ExternalEffect;

        var trifecta = Step(taint: all);
        var decision = Guard().DecideInMission(Plan(trifecta), trifecta);
        Assert.NotEqual(PolicyOutcome.Allow, decision.Decision);
        Assert.True(decision.AskAlways);

        foreach (var pair in new[] { all & ~StepTaint.PrivateData, all & ~StepTaint.UntrustedInput, all & ~StepTaint.ExternalEffect })
        {
            var step = Step(taint: pair);
            Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(step), step).Decision);
        }
    }

    [Theory]
    [InlineData(OwnerRuleOutcome.Deny, PolicyOutcome.Deny)]
    [InlineData(OwnerRuleOutcome.Ask, PolicyOutcome.RequireApproval)]
    public void Decide_OwnerRule(OwnerRuleOutcome rule, PolicyOutcome expected)
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step();

        var decision = Guard(Rules(("action:broker", rule))).DecideInMission(Plan(step), step);

        Assert.Equal(expected, decision.Decision);
    }

    // EvaluateForGate reads the owner rule under action:<D8 name>; the guard must honour the same scope (never looser than the gate).
    [Fact]
    public void Decide_OwnerRule_D8_name_execute_commands()
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step("run_process", RiskClass.G1SafeOptimization);

        Assert.Equal(PolicyOutcome.Allow, Guard(Rules()).Decide(Plan(step), step, "m1").Decision);
        var decision = Guard(Rules(("action:execute_commands", OwnerRuleOutcome.Deny))).Decide(Plan(step), step, "m1");

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
    }

    [Theory]
    [InlineData("click", OwnerRuleOutcome.Deny, PolicyOutcome.Deny)]
    [InlineData("screenshot", OwnerRuleOutcome.Deny, PolicyOutcome.Deny)]
    [InlineData("click", OwnerRuleOutcome.Ask, PolicyOutcome.RequireApproval)]
    [InlineData("screenshot", OwnerRuleOutcome.Ask, PolicyOutcome.RequireApproval)]
    public void Decide_OwnerRule_D8_name_app_control(string operation, OwnerRuleOutcome rule, PolicyOutcome expected)
    {
        TurnOn(CapabilityIds.UiAutomation, CapabilityIds.UiVision);
        var step = Step(operation);

        Assert.Equal(PolicyOutcome.Allow, Guard(Rules()).DecideInMission(Plan(step, subsystem: "ui"), step).Decision);
        var decision = Guard(Rules(("action:app_control", rule))).DecideInMission(Plan(step, subsystem: "ui"), step);

        Assert.Equal(expected, decision.Decision);
    }

    // Both scopes are read and the stricter verdict wins: deny over ask over allow/none.
    [Theory]
    [InlineData(OwnerRuleOutcome.Deny, OwnerRuleOutcome.Ask, PolicyOutcome.Deny)]
    [InlineData(OwnerRuleOutcome.Ask, OwnerRuleOutcome.Deny, PolicyOutcome.Deny)]
    [InlineData(OwnerRuleOutcome.Deny, OwnerRuleOutcome.Allow, PolicyOutcome.Deny)]
    [InlineData(OwnerRuleOutcome.Allow, OwnerRuleOutcome.Deny, PolicyOutcome.Deny)]
    [InlineData(OwnerRuleOutcome.Ask, OwnerRuleOutcome.Allow, PolicyOutcome.RequireApproval)]
    [InlineData(OwnerRuleOutcome.Allow, OwnerRuleOutcome.Ask, PolicyOutcome.RequireApproval)]
    [InlineData(OwnerRuleOutcome.Ask, null, PolicyOutcome.RequireApproval)]
    [InlineData(null, OwnerRuleOutcome.Ask, PolicyOutcome.RequireApproval)]
    [InlineData(OwnerRuleOutcome.Allow, OwnerRuleOutcome.Allow, PolicyOutcome.Allow)]
    public void Decide_OwnerRule_StricterOfBothScopes(OwnerRuleOutcome? capabilityScope, OwnerRuleOutcome? d8Scope, PolicyOutcome expected)
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step();

        var decision = Guard(Rules(("action:broker", capabilityScope), ("action:execute_commands", d8Scope))).DecideInMission(Plan(step), step);

        Assert.Equal(expected, decision.Decision);
    }

    [Fact]
    public void MapOrigin_NeverOwnerCommand()
    {
        var step = Step();

        var untrusted = AutonomyGuard.MapOrigin(Plan(step, TrustLabel.Untrusted), "mission-7");
        var trusted = AutonomyGuard.MapOrigin(Plan(step, TrustLabel.Trusted), "mission-7");

        Assert.Equal(ActionOriginType.UntrustedContent, untrusted.Type);
        Assert.Equal(ActionOriginType.SelfInitiative, trusted.Type);
        Assert.Equal("mission-7", trusted.InheritedFrom);

        TurnOn(CapabilityIds.Broker);
        foreach (var mode in new[] { AutonomyMode.Supervised, AutonomyMode.Manual })
        {
            Assert.Equal(PolicyOutcome.RequireApproval, Guard(mode: mode).DecideInMission(Plan(step), step).Decision);
        }
    }

    [Fact]
    public void Decide_PermissionOff_NeverAllow()
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step("install_software");

        // Baseline: the same step is allowed when the owner's D8 permission is On.
        Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(step), step).Decision);

        var off = Guard(permission: PermissionToggle.Off).DecideInMission(Plan(step), step);
        Assert.NotEqual(PolicyOutcome.Allow, off.Decision);

        var paused = Guard(paused: true).DecideInMission(Plan(step), step);
        Assert.Equal(PolicyOutcome.Deny, paused.Decision);
        Assert.Contains(AutonomyAudit(), r => r.Action == AutonomyGuard.DeniedAction && r.Reason.Contains("paused", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(AutonomyMode.Supervised)]
    [InlineData(AutonomyMode.Manual)]
    [InlineData(AutonomyMode.EmergencyStop)]
    public void Decide_ModeAndMissionNegative(AutonomyMode mode)
    {
        TurnOn(CapabilityIds.Broker);
        foreach (var risk in new[] { RiskClass.G1SafeOptimization, RiskClass.G2ReversibleExperiment, RiskClass.G3ControlledChange })
        {
            var step = Step("install_software", risk);
            Assert.NotEqual(PolicyOutcome.Allow, Guard(mode: mode).DecideInMission(Plan(step), step).Decision);
        }

        // No approved mission (null, empty): even in Mission mode a trusted step is not allowed.
        var plain = Step("install_software");
        Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(plain), plain).Decision);
        Assert.NotEqual(PolicyOutcome.Allow, Guard().Decide(Plan(plain), plain, null).Decision);
        Assert.NotEqual(PolicyOutcome.Allow, Guard().Decide(Plan(plain), plain, string.Empty).Decision);
    }

    [Fact]
    public void Decide_NoModeProvider_FailsClosed()
    {
        Func<string, PermissionState> on = _ => PermissionState.On();

        Assert.Throws<ArgumentNullException>(() => new AutonomyGuard(_approvals, _audit, null!, on, () => false));
        Assert.Throws<ArgumentNullException>(() => new AutonomyGuard(_approvals, _audit, () => AutonomyMode.Mission, null!, () => false));
        Assert.Throws<ArgumentNullException>(() => new AutonomyGuard(_approvals, _audit, () => AutonomyMode.Mission, on, null!));

        TurnOn(CapabilityIds.Broker);
        var step = Step();
        var throwingMode = new AutonomyGuard(_approvals, _audit, () => throw new InvalidOperationException("config"), on, () => false);
        Assert.Equal(PolicyOutcome.Deny, throwingMode.DecideInMission(Plan(step), step).Decision);
    }

    [Fact]
    public void Decide_UndefinedTrust_Untrusted()
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step("install_software", RiskClass.G3ControlledChange);
        var low = Step();

        Assert.Equal(ActionOriginType.UntrustedContent, AutonomyGuard.MapOrigin(Plan(step, (TrustLabel)2), MissionId).Type);
        Assert.Equal(PolicyOutcome.Allow, Guard().DecideInMission(Plan(low), low).Decision);
        Assert.NotEqual(PolicyOutcome.Allow, Guard().DecideInMission(Plan(low, (TrustLabel)2), low).Decision);
        Assert.NotEqual(PolicyOutcome.Allow, Guard().DecideInMission(Plan(step, (TrustLabel)2), step).Decision);
    }

    [Theory]
    [InlineData("s1\nforged")]
    [InlineData("s\u0000x")]
    [InlineData("")]
    [InlineData("has space")]
    public void Decide_BadStepId_Denied(string id)
    {
        TurnOn(CapabilityIds.Broker);
        var step = Step() with { Id = id };

        var decision = Guard().DecideInMission(Plan(step), step);

        Assert.Equal(PolicyOutcome.Deny, decision.Decision);
        var records = AutonomyAudit();
        Assert.Contains(records, r => r.NodeId == AutonomyGuard.InvalidNodeId);
        Assert.DoesNotContain(records, r => r.NodeId.Contains(id, StringComparison.Ordinal) && id.Length > 0);
    }

    [Fact]
    public void Decide_OverlongIds_Denied()
    {
        TurnOn(CapabilityIds.Broker);
        var longId = new string('a', AutonomyGuard.MaxIdLength + 1);
        var step = Step() with { Id = longId };
        var plan = Plan(Step()) with { Id = longId };

        Assert.Equal(PolicyOutcome.Deny, Guard().DecideInMission(Plan(step), step).Decision);
        Assert.Equal(PolicyOutcome.Deny, Guard().DecideInMission(plan, Step()).Decision);
        Assert.DoesNotContain(AutonomyAudit(), r => r.NodeId.Contains(longId, StringComparison.Ordinal));
    }

    [Fact]
    public void Decide_AuditAndStoreFailures_FailClosed()
    {
        TurnOn(CapabilityIds.Broker);
        var paths = new AssistantDataPaths(_root);
        var flagged = Step(flags: CommandRiskFlags.ReducesSecurity);
        var plain = Step();
        Func<string, PermissionState> on = _ => PermissionState.On();

        // The audit write throws: the question (RequireApproval) and the unknown deny both come back as a Deny.
        var noAudit = new AutonomyGuard(_approvals, new ThrowingLedger(paths), () => AutonomyMode.Mission, on, () => false);
        var asked = noAudit.DecideInMission(Plan(flagged), flagged);
        Assert.Equal(PolicyOutcome.Deny, asked.Decision);
        Assert.Contains("audit not writable", asked.Reason, StringComparison.Ordinal);
        Assert.Equal(PolicyOutcome.Deny, noAudit.DecideInMission(Plan(Step("format_disk")), Step("format_disk")).Decision);

        // The approval store is unreadable: the capability counts as off, never as on.
        var noStore = new AutonomyGuard(new UnreadableStore(), _audit, () => AutonomyMode.Mission, on, () => false);
        var denied = noStore.DecideInMission(Plan(plain), plain);
        Assert.Equal(PolicyOutcome.Deny, denied.Decision);
        Assert.Contains(AutonomyAudit(), r => r.Action == AutonomyGuard.DeniedAction && r.Reason.Contains("off", StringComparison.Ordinal));
    }

    [Fact]
    public void Capabilities_NewAreOff()
    {
        var guard = Guard();
        foreach (var (subsystem, operation) in new[] { ("broker", "run_process"), ("ui", "click"), ("ui", "screenshot") })
        {
            var step = Step(operation);
            Assert.Equal(PolicyOutcome.Deny, guard.DecideInMission(Plan(step, subsystem: subsystem), step).Decision);
        }

        foreach (var id in new[] { CapabilityIds.Broker, CapabilityIds.UiAutomation, CapabilityIds.UiVision })
        {
            Assert.False(_approvals.IsApproved(AutonomyGuard.OwnerRequest(id)));
            Assert.True(Assert.Single(CapabilityCatalog.CreateDefaults(), d => d.Id == id).RequiresExplicitApproval);
        }
    }
}

/// <summary>Test helper: decides inside the approved mission "mission-1" (the production signature has no default mission).</summary>
internal static class AutonomyGuardTestExtensions
{
    public static PolicyDecision DecideInMission(this AutonomyGuard guard, ActionPlan plan, ActionStep step) => guard.Decide(plan, step, "mission-1");
}
