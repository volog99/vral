namespace Ryzhuk.Assistant.Core.Capabilities;

/// <summary>Policy seam for the future persistent owner-approval service.</summary>
public sealed class ApprovedCapabilityPolicy(Func<CapabilityRequest, bool> approvalCheck) : ICapabilityPolicy
{
    public CapabilityDecision Evaluate(CapabilityRequest request, CapabilityDescriptor descriptor)
    {
        if ((descriptor.Risk is CapabilityRisk.Critical || descriptor.RequiresExplicitApproval) && !approvalCheck(request))
            return new(CapabilityDecisionKind.RequiresApproval, descriptor.Id, "Owner approval is required and has not been granted.");

        return new(CapabilityDecisionKind.Allowed, descriptor.Id, "Capability allowed by the configured approval policy.");
    }
}
