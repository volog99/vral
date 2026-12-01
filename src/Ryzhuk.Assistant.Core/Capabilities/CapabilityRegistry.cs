namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed class CapabilityRegistry
{
    private readonly Dictionary<string, ICapability> _items = new(StringComparer.OrdinalIgnoreCase);

    public void Register(ICapability capability) => _items[capability.Descriptor.Id] = capability;

    public bool TryGet(string id, out ICapability? capability) => _items.TryGetValue(id, out capability);

    public IReadOnlyCollection<CapabilityDescriptor> List() => _items.Values.Select(x => x.Descriptor).ToArray();
}
