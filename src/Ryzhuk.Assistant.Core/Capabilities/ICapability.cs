namespace Ryzhuk.Assistant.Core.Capabilities;

public interface ICapability
{
    CapabilityDescriptor Descriptor { get; }
    Task<object?> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken = default);
}
