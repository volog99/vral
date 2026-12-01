using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;

namespace Ryzhuk.Assistant.Core.Policy;

/// <summary>Outcome of a site's permission precondition. <see cref="Reason"/> is fixed engine text, never caller text.</summary>
public sealed record PermissionVerdict(bool Allowed, string Reason);

/// <summary>The policy question a site asks: "is this permission on and does the current mode allow it?" (implemented by <c>AssistantService</c>).</summary>
public interface IPermissionPolicy
{
    PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope);
}

/// <summary>
/// PERMREAL1B (spec permessi-reali §4.1): the injected check every enforcement site calls before it acts. Fail closed: an empty
/// capability or any exception denies; every denial writes one <c>permission.denied</c> audit record built only from validated fields;
/// a failing audit write still leaves the verdict Deny. There is no "already approved" parameter.
/// </summary>
public interface IPermissionCheck
{
    PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true);
}

public sealed partial class PermissionCheck(IPermissionPolicy policy, AuditLedger audit) : IPermissionCheck
{
    private const string Invalid = "invalid";

    [GeneratedRegex(@"\A[a-z][a-z0-9_.]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ActionPattern();

    [GeneratedRegex(@"\A[a-z][a-z0-9_]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CapabilityPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_.:-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CorrelationPattern();

    public PermissionVerdict Check(ActionOrigin origin, string? capability, RiskClass riskClass, string action, string correlationId, bool inScope = true)
    {
        PolicyDecision decision;
        if (string.IsNullOrWhiteSpace(capability))
        {
            decision = PolicyDecision.Deny(origin.Type, "capability vuota");
        }
        else
        {
            try
            {
                decision = policy.CheckPermission(origin, capability, riskClass, inScope);
            }
            catch (Exception)
            {
                // The exception text is not copied anywhere: it may carry paths or secrets.
                decision = PolicyDecision.Deny(origin.Type, "controllo del permesso non riuscito: negato");
            }
        }

        if (decision.Decision == PolicyOutcome.Allow)
        {
            return new PermissionVerdict(true, decision.Reason);
        }

        var reason = decision.Decision == PolicyOutcome.Deny ? decision.Reason : "esito non consentito dal controllo del permesso: negato";
        WriteDenied(origin, capability, riskClass, decision, reason, action, correlationId);
        return new PermissionVerdict(false, reason);
    }

    private void WriteDenied(ActionOrigin origin, string? capability, RiskClass riskClass, PolicyDecision decision, string reason, string action, string correlationId)
    {
        try
        {
            var safeAction = Valid(ActionPattern(), action);
            var safeCorrelation = Valid(CorrelationPattern(), correlationId);
            audit.Write(
                ActorLabel(origin.Type),
                "permission.denied",
                "deny",
                reason,
                capability: Valid(CapabilityPattern(), capability),
                riskClass: riskClass.ToString(),
                autonomyMode: decision.AutonomyMode?.ToString() ?? "",
                detail: $"action={safeAction} correlation={safeCorrelation} origin={OriginName(origin.Type)}");
        }
        catch (Exception)
        {
            // The verdict stays Deny; a failed audit write must not turn into an exception or an allow.
        }
    }

    // Same labels as AssistantService.ActorLabel (kept local: Policy does not depend on Runtime).
    private static string ActorLabel(ActionOriginType type) => type switch
    {
        ActionOriginType.OwnerCommand => "owner",
        ActionOriginType.SelfInitiative => "ryzhuk-assistant",
        ActionOriginType.UntrustedContent => "untrusted_content",
        _ => "unknown",
    };

    private static string Valid(Regex pattern, string? value) => value is not null && pattern.IsMatch(value) ? value : Invalid;

    private static string OriginName(ActionOriginType type) => type switch
    {
        ActionOriginType.OwnerCommand => "owner_command",
        ActionOriginType.SelfInitiative => "self_initiative",
        ActionOriginType.UntrustedContent => "untrusted_content",
        _ => Invalid,
    };
}
