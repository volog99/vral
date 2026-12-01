using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Policy;
using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Autonomy;

/// <summary>
/// The one gate every step of an <see cref="ActionPlan"/> passes (PrivilegedBroker plan T1). It composes <see cref="PolicyEngine"/> (which already
/// holds the untrusted-content clamp and the Rule of Two) and can only TIGHTEN its decision: an unknown subsystem, operation or capability, or a
/// capability that is off, is a deny; a risky flag or an untrusted step of class G3+ asks the owner; an owner rule deny/ask is honoured. Every
/// deny and every question writes an <c>autonomy.</c> audit record; if that write fails the step is refused (fail closed). The mode, the D8
/// permission and the paused state are injected from the live configuration and required: the guard never invents them.
/// </summary>
public sealed class AutonomyGuard
{
    /// <summary>Longest plan or step id the guard accepts; a longer id is refused and never reaches the audit ledger.</summary>
    public const int MaxIdLength = 64;

    /// <summary>The audit node id written when a plan or step id fails the grammar (the raw id is never stored).</summary>
    public const string InvalidNodeId = "invalid-id";

    public const string Actor = "autonomy";
    public const string DeniedAction = "autonomy.denied";
    public const string UnknownAction = "autonomy.unknown";
    public const string ApprovalRequiredAction = "autonomy.approval_required";

    // Operation -> capability, per subsystem. Anything not listed is unknown = deny; the table only grows.
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Operations =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["broker"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["run_powershell"] = CapabilityIds.Broker,
                ["run_process"] = CapabilityIds.Broker,
                ["install_software"] = CapabilityIds.Broker,
                ["update_software"] = CapabilityIds.Broker,
                ["service_control"] = CapabilityIds.Broker,
                ["repair_system"] = CapabilityIds.Broker,
            },
            ["ui"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["launch_app"] = CapabilityIds.UiAutomation,
                ["focus_window"] = CapabilityIds.UiAutomation,
                ["click"] = CapabilityIds.UiAutomation,
                ["type_text"] = CapabilityIds.UiAutomation,
                ["press_keys"] = CapabilityIds.UiAutomation,
                ["read_text"] = CapabilityIds.UiAutomation,
                ["screenshot"] = CapabilityIds.UiVision,
                ["describe_screen"] = CapabilityIds.UiVision,
            },
        };

    // The D8 permission the PolicyEngine knows for each new capability (the engine denies a name it does not know).
    private static readonly IReadOnlyDictionary<string, string> PolicyPermission = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CapabilityIds.Broker] = "execute_commands",
        [CapabilityIds.UiAutomation] = "app_control",
        [CapabilityIds.UiVision] = "app_control",
    };

    private readonly ICapabilityApprovalStore _approvals;
    private readonly AuditLedger _audit;
    private readonly Func<AutonomyMode> _mode;
    private readonly Func<string, PermissionState> _permissions;
    private readonly Func<bool> _isPaused;
    private readonly IOwnerRuleSource? _ownerRules;

    /// <summary>
    /// <paramref name="mode"/>, <paramref name="permissions"/> (D8 permission name to live state, Off when unknown) and <paramref name="isPaused"/>
    /// are all required, with the same sources as AssistantService.EvaluateForGate: a missing one throws, it never defaults to a permissive value.
    /// </summary>
    public AutonomyGuard(
        ICapabilityApprovalStore approvals,
        AuditLedger audit,
        Func<AutonomyMode> mode,
        Func<string, PermissionState> permissions,
        Func<bool> isPaused,
        IOwnerRuleSource? ownerRules = null)
    {
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _mode = mode ?? throw new ArgumentNullException(nameof(mode));
        _permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        _isPaused = isPaused ?? throw new ArgumentNullException(nameof(isPaused));
        _ownerRules = ownerRules;
    }

    /// <summary>The approval request that turns <paramref name="capability"/> on: the owner approves exactly this one.</summary>
    public static CapabilityRequest OwnerRequest(string capability) => new(capability, "owner", "Owner enabled " + capability);

    /// <summary>
    /// Fixed origin mapping: untrusted plan content is <see cref="ActionOriginType.UntrustedContent"/>; a trusted plan is the assistant's own
    /// initiative inheriting the approved mission. Never <see cref="ActionOriginType.OwnerCommand"/>: the plan itself is not the owner's word.
    /// Only the defined Trusted label is trusted; any other value (an undefined integer from a deserialized plan) is untrusted.
    /// </summary>
    public static ActionOrigin MapOrigin(ActionPlan plan, string missionId) => !IsTrusted(plan)
        ? new ActionOrigin { Type = ActionOriginType.UntrustedContent, SourceRef = "plan:" + plan.Id }
        : new ActionOrigin { Type = ActionOriginType.SelfInitiative, InheritedFrom = missionId };

    private static bool IsTrusted(ActionPlan plan) => plan.Origin == TrustLabel.Trusted;

    private static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= MaxIdLength
        && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-' or ':');

    /// <summary>
    /// <paramref name="approvedMissionId"/> is the id of the mission the owner approved (null or empty: none, so a trusted step asks the owner).
    /// The result is never looser than AssistantService.EvaluateForGate for the same step.
    /// </summary>
    public PolicyDecision Decide(ActionPlan plan, ActionStep step, string? approvedMissionId)
    {
        if (!IsValidId(plan.Id) || !IsValidId(step.Id))
        {
            var type = IsTrusted(plan) ? ActionOriginType.SelfInitiative : ActionOriginType.UntrustedContent;
            return Refuse(PolicyDecision.Deny(type, "autonomy: plan or step id is not a valid id"), DeniedAction, step, string.Empty, InvalidNodeId, "operation=unknown");
        }

        var origin = MapOrigin(plan, approvedMissionId ?? string.Empty);
        var originType = origin.Type;

        if (!Operations.TryGetValue(plan.Subsystem, out var table) || !table.TryGetValue(step.Operation, out var capability)
            || !PolicyPermission.ContainsKey(capability))
        {
            return Refuse(PolicyDecision.Deny(originType, "autonomy: unknown subsystem or operation"), UnknownAction, step, string.Empty, null, "operation=unknown");
        }

        if (!IsOn(capability))
        {
            return Refuse(PolicyDecision.Deny(originType, "autonomy: capability is off"), DeniedAction, step, capability);
        }

        var policyCapability = PolicyPermission[capability];
        AutonomyMode mode;
        PermissionState permission;
        bool paused;
        try
        {
            mode = _mode();
            permission = _permissions(policyCapability) ?? PermissionState.Off();
            paused = _isPaused();
        }
        catch (Exception)
        {
            return Refuse(PolicyDecision.Deny(originType, "autonomy: live configuration unreadable"), DeniedAction, step, capability);
        }

        if (paused)
        {
            return Refuse(PolicyDecision.Deny(originType, "autonomy: runtime is paused") with { Capability = policyCapability, RiskClass = step.Risk, AutonomyMode = mode }, DeniedAction, step, capability);
        }

        var label = IsTrusted(plan) ? TrustLabel.Trusted : TrustLabel.Untrusted;
        var request = new PolicyEvaluationRequest
        {
            Origin = origin,
            Mode = mode,
            RiskClass = step.Risk,
            Permission = permission,
            Capability = policyCapability,
            NodeId = plan.Id + "/" + step.Id,
            IsDestructive = step.Flags.HasFlag(CommandRiskFlags.DeletesPersonalData),
            IsConfigChange = step.Flags.HasFlag(CommandRiskFlags.ReducesSecurity),
            Taint = step.Taint,
            Arguments = step.Args.Keys.Select(name => new LabeledArgument(name, label)).ToList(),
            OwnerRule = StricterOwnerRule(capability, policyCapability),
        };

        var decision = PolicyEngine.Decide(request);
        if (decision.Decision == PolicyOutcome.Deny)
        {
            return Refuse(decision, DeniedAction, step, capability);
        }

        if (decision.Decision == PolicyOutcome.Allow)
        {
            if (step.Flags != CommandRiskFlags.None)
            {
                decision = Ask(decision, "autonomy: command reduces security or deletes personal data");
            }
            else if (!IsTrusted(plan) && step.Risk >= RiskClass.G3ControlledChange)
            {
                decision = Ask(decision, "autonomy: untrusted plan, step of class G3 or above");
            }
        }

        return decision.Decision == PolicyOutcome.RequireApproval ? Refuse(decision, ApprovalRequiredAction, step, capability) : decision;
    }

    /// <summary>
    /// Reads the owner rule under both scopes a rule can name for this step: the capability id and the D8 permission name that
    /// AssistantService.EvaluateForGate reads. The stricter verdict wins (deny over ask over allow over none), so the guard is never looser.
    /// </summary>
    private OwnerRuleVerdict? StricterOwnerRule(string capability, string policyCapability)
    {
        var byCapability = _ownerRules?.VerdictFor(capability);
        var byPermission = _ownerRules?.VerdictFor(policyCapability);
        return Rank(byPermission) > Rank(byCapability) ? byPermission : byCapability;
    }

    private static int Rank(OwnerRuleVerdict? verdict) => verdict?.Outcome switch
    {
        null => 0,
        OwnerRuleOutcome.Allow => 1,
        OwnerRuleOutcome.Ask => 2,
        _ => 3,
    };

    private bool IsOn(string capability)
    {
        try
        {
            return _approvals.IsApproved(OwnerRequest(capability));
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static PolicyDecision Ask(PolicyDecision decision, string reason) =>
        PolicyDecision.RequireApproval(decision.Origin, reason) with
        {
            NodeId = decision.NodeId,
            Capability = decision.Capability,
            RiskClass = decision.RiskClass,
            AutonomyMode = decision.AutonomyMode,
            IrreversibleExternal = decision.IrreversibleExternal,
            SnapshotRequired = decision.SnapshotRequired,
        };

    /// <summary>
    /// Writes the audit record of a deny or a question and returns the decision; if the audit write fails the step is denied. The step id and
    /// operation reach the ledger only after validation (the invalid-id and unknown paths pass fixed values), never as raw plan text.
    /// </summary>
    private PolicyDecision Refuse(PolicyDecision decision, string action, ActionStep step, string capability, string? nodeId = null, string? detail = null)
    {
        try
        {
            _audit.Write(Actor, action, decision.Decision.ToString(), decision.Reason, capability, step.Risk.ToString(), decision.AutonomyMode?.ToString() ?? string.Empty, nodeId ?? step.Id, detail ?? "operation=" + step.Operation);
            return decision;
        }
        catch (Exception)
        {
            return PolicyDecision.Deny(decision.Origin, "autonomy: audit not writable, step refused");
        }
    }
}
