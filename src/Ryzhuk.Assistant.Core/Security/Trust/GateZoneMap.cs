namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>Which zone and operation a <c>ControlPlaneGate</c> request touches (spec 7.2). The declared origin never enters: only the capability or action kind.</summary>
public static class GateZoneMap
{
    public static (string Zone, ZoneOperation Op) For(string capability) => capability switch
    {
        "memory_search" => (ZoneIds.Memory, ZoneOperation.Read),
        "memory_propose" => (ZoneIds.Memory, ZoneOperation.Write),
        _ => (ZoneIds.Jobs, ZoneOperation.Write),
    };

    /// <summary>For the approve routes: <c>memory.*</c> kinds are memory writes, everything else is a jobs write.</summary>
    public static (string Zone, ZoneOperation Op) ForActionKind(string actionKind) =>
        actionKind is not null && actionKind.StartsWith("memory.", StringComparison.Ordinal) ? (ZoneIds.Memory, ZoneOperation.Write) : (ZoneIds.Jobs, ZoneOperation.Write);
}
