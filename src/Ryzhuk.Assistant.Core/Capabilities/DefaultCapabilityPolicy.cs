namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed class DefaultCapabilityPolicy : ICapabilityPolicy
{
    public CapabilityDecision Evaluate(CapabilityRequest request, CapabilityDescriptor descriptor)
    {
        if (descriptor.Risk is CapabilityRisk.Critical || descriptor.RequiresExplicitApproval)
            return new(CapabilityDecisionKind.RequiresApproval, descriptor.Id, "Explicit owner approval is required for this capability.");

        return new(CapabilityDecisionKind.Allowed, descriptor.Id, "Capability allowed by the current policy.");
    }
}
