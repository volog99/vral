using CapabilityIds = Ryzhuk.Assistant.Core.Capabilities.Capabilities;

namespace Ryzhuk.Assistant.Core.Perception;

/// <summary>What the assistant may look at on the owner's machine. Each kind has its own capability and its own owner switch.</summary>
public enum PerceptionKind
{
    Processes,
    Windows,
}

public static class PerceptionKinds
{
    public static string CapabilityId(PerceptionKind kind) => kind == PerceptionKind.Processes ? CapabilityIds.PerceptionProcesses : CapabilityIds.PerceptionWindows;

    /// <summary>Stable lowercase name used in routes, audit actions and events.</summary>
    public static string Slug(PerceptionKind kind) => kind == PerceptionKind.Processes ? "processes" : "windows";

    public static bool TryParse(string? slug, out PerceptionKind kind)
    {
        kind = PerceptionKind.Processes;
        if (string.Equals(slug, "processes", StringComparison.Ordinal))
            return true;
        if (string.Equals(slug, "windows", StringComparison.Ordinal))
        {
            kind = PerceptionKind.Windows;
            return true;
        }

        return false;
    }
}

/// <summary>A running process as a provider reports it. Untrusted data: a name is never an instruction.</summary>
public sealed record ProcessEntry(int Pid, string Name);

/// <summary>A top-level window as a provider reports it. The title is untrusted data and may carry secrets.</summary>
public sealed record WindowEntry(int Pid, string Title, bool Focused);

/// <summary>Lists running processes. Replaceable; the service calls it only while <c>perception.processes</c> is on.</summary>
public interface IProcessProvider
{
    Task<IReadOnlyList<ProcessEntry>> ListAsync(CancellationToken ct);
}

/// <summary>Lists top-level windows. Replaceable; the service calls it only while <c>perception.windows</c> is on.</summary>
public interface IWindowProvider
{
    Task<IReadOnlyList<WindowEntry>> ListAsync(CancellationToken ct);
}

/// <summary>Stable codes of a refused or failed perception call.</summary>
public static class PerceptionCodes
{
    public const string Ok = "ok";
    public const string CapabilityOff = "capability_off";
    public const string EmergencyStop = "emergency_stop";
    public const string ProviderFailed = "provider_failed";
    public const string ProviderTimeout = "provider_timeout";
    public const string AuditFailed = "audit_failed";
}

/// <summary>The outcome of one perception call; only the list of the requested kind is filled, and only when <see cref="Ok"/>.</summary>
public sealed record PerceptionResult(
    bool Ok,
    string Code,
    IReadOnlyList<ProcessEntry> Processes,
    IReadOnlyList<WindowEntry> Windows,
    bool Truncated)
{
    public static PerceptionResult Refused(string code) => new(false, code, [], [], false);
}
