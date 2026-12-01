namespace Ryzhuk.Assistant.Core.Capabilities;

public enum CapabilityDecisionKind
{
    Allowed,
    RequiresApproval,
    Denied
}

public sealed record CapabilityDecision(
    CapabilityDecisionKind Kind,
    string CapabilityId,
    string Reason);
