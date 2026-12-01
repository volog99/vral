namespace Ryzhuk.Assistant.Core.Capabilities;

public sealed record CapabilityRequest(
    string CapabilityId,
    string RequestedBy,
    string Reason,
    IReadOnlyDictionary<string, string>? Parameters = null);
