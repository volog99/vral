namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed record CapabilityDescriptor(
    string Id,
    string Name,
    CapabilityRisk Risk,
    bool RequiresExplicitApproval,
    string Description);
