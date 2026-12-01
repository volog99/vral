using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Policy;

namespace Ryzhuk.Assistant.Core.Runtime;

/// <summary>Answer of a simulated permission («Prova un permesso»): what would happen now, with no execution and no state change.</summary>
public sealed record PolicySimulationResult(
    string Permission,
    string Origin,
    string Risk,
    PolicyDecision Decision,
    string ReasonIt,
    bool Enforced,
    AutonomyMode Mode,
    string SimulatedPath,
    IReadOnlyList<string> Assumptions,
    string? NoteIt);

/// <summary>
/// POLICYSIM1: dry run of the real gate. It calls <see cref="AssistantService.EvaluateForGate"/>, the same builder every real call site
/// (ControlPlaneGate, executors, chat actions) uses, so the answer is the real decision for the CURRENT mode, permission state, authority
/// and owner rules, never a second copy of the rules. EvaluateForGate writes no audit, creates no approval and touches no trust state; the
/// simulation is not an approval and not a capability.
/// </summary>
public static class PolicySimulation
{
    /// <summary>Closed risk list of the route and the risk class each one stands for (medium = the usual reversible action, G2).</summary>
    private static readonly (string Wire, RiskClass Risk)[] Risks =
    [
        ("low", RiskClass.G0Observation),
        ("medium", RiskClass.G2ReversibleExperiment),
        ("high", RiskClass.G3ControlledChange),
        ("critical", RiskClass.G4CriticalAction),
    ];

    /// <summary>The real path this answer simulates: AssistantService.EvaluateForGate as used by the API gate, executors and chat actions.</summary>
    public const string SimulatedPath = "control_plane_gate";

    /// <summary>Closed list of the facts the simulation fixes (the real callers may differ); pinned by a test.</summary>
    public static readonly IReadOnlyList<string> Assumptions = ["in_scope=true", "irreversible_external=false", "untainted", "channel=owner_session"];

    private const string AutonomyGuardNote = "Quello che l'assistente fa da solo passa anche dalla guardia dell'autonomia: lo strumento deve essere approvato da te e i passi a rischio chiedono conferma. Questa risposta non lo verifica, quindi il risultato reale può essere diverso.";
    private const string UntrustedContentNote = "Le azioni nate da contenuti non fidati passano anche da controlli reali sui dati non fidati: questa risposta non lo verifica, quindi il risultato reale può essere diverso.";
    private const string AllowCaveatNote = "Il controllo simulato lo consentirebbe, ma altri controlli reali (azioni irreversibili verso l'esterno, dati o input non fidati) potrebbero comunque chiedere conferma o negare.";

    /// <summary>Risk used when the caller gives none: the permission catalog carries no per-permission risk, so it is medium.</summary>
    public const string DefaultRisk = "medium";

    public static bool TryParseRisk(string? wire, out string canonical, out RiskClass risk)
    {
        foreach (var entry in Risks)
        {
            if (string.Equals(entry.Wire, wire, StringComparison.Ordinal))
            {
                canonical = entry.Wire;
                risk = entry.Risk;
                return true;
            }
        }

        canonical = string.Empty;
        risk = default;
        return false;
    }

    /// <summary>Closed origin list: the wire names of <see cref="ActionOriginType"/>.</summary>
    public static bool TryParseOrigin(string? wire, out string canonical, out ActionOriginType origin)
    {
        foreach (var candidate in Enum.GetValues<ActionOriginType>())
        {
            var name = OriginWire(candidate);
            if (string.Equals(name, wire, StringComparison.Ordinal))
            {
                canonical = name;
                origin = candidate;
                return true;
            }
        }

        canonical = string.Empty;
        origin = default;
        return false;
    }

    public static bool IsKnownPermission(string? permission) => permission is not null && PermissionCatalog.Names.Contains(permission);

    public static PolicySimulationResult Run(AssistantService service, string permission, ActionOriginType originType, string riskWire)
    {
        if (!IsKnownPermission(permission) || !TryParseRisk(riskWire, out var risk, out var riskClass))
        {
            throw new ArgumentException("permission and risk must be validated by the caller", nameof(permission));
        }

        var decision = service.EvaluateForGate(OriginFor(originType), permission, riskClass, inScope: true);
        var enforced = !PermissionCatalog.NotYetEnforced.Contains(permission);
        return new PolicySimulationResult(
            permission,
            OriginWire(originType),
            risk,
            decision,
            // A permission with no real check point always gets the fixed sentence, even when the runtime is paused (the pause denial is not the reason).
            PolicyReasonText.Italian(enforced ? decision.Reason : PolicyReasonText.NotYetEnforcedReason),
            enforced,
            decision.AutonomyMode ?? service.GetConfig().AutonomyMode,
            SimulatedPath,
            Assumptions,
            NoteFor(originType, decision.Decision));
    }

    /// <summary>The origin note of each origin whose real checks the simulation does not run; an owner command has none.</summary>
    private static string? OriginNoteFor(ActionOriginType origin) => origin switch
    {
        ActionOriginType.OwnerCommand => null,
        ActionOriginType.SelfInitiative => AutonomyGuardNote,
        ActionOriginType.UntrustedContent => UntrustedContentNote,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "unmapped origin"),
    };

    /// <summary>Never claims more certainty than the simulated path gives: non-owner origins also pass real checks not run here, an allow can still be asked or denied elsewhere.</summary>
    private static string? NoteFor(ActionOriginType origin, PolicyOutcome outcome)
    {
        var parts = new List<string>(2);
        // The origin note stays on a deny too, the same for both non-owner origins: those extra real checks run whatever this gate says; an owner deny has none.
        var originNote = OriginNoteFor(origin);
        if (originNote is not null)
        {
            parts.Add(originNote);
        }

        if (outcome == PolicyOutcome.Allow)
        {
            parts.Add(AllowCaveatNote);
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private static string OriginWire(ActionOriginType origin) => origin switch
    {
        ActionOriginType.OwnerCommand => "owner_command",
        ActionOriginType.SelfInitiative => "self_initiative",
        ActionOriginType.UntrustedContent => "untrusted_content",
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "unmapped origin"),
    };

    /// <summary>The origin a real call of that type carries (the owner's own session for owner_command; a source reference for untrusted content).</summary>
    private static ActionOrigin OriginFor(ActionOriginType type) => type switch
    {
        ActionOriginType.OwnerCommand => ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession),
        ActionOriginType.UntrustedContent => new ActionOrigin { Type = type, SourceRef = "policy_simulation" },
        _ => new ActionOrigin { Type = type },
    };
}
