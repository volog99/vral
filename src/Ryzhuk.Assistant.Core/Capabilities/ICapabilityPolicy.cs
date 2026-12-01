namespace Ryzhuk.Assistant.Core.Capabilities;

public interface ICapabilityPolicy
{
    CapabilityDecision Evaluate(CapabilityRequest request, CapabilityDescriptor descriptor);
}
