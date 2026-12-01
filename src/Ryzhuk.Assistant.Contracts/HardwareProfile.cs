namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// <c>rz.data.hardware_profile</c> 1.0 (TASK-020, RFC-020 §5): what this machine can run, with a stable fingerprint so the
/// profile is regenerated only when the hardware or runtime set changes. Every leaf scalar is a string; a value the
/// platform did not report is the literal <see cref="Unknown"/> (never null, 0 or empty) and its reason is in
/// <see cref="UnknownReasons"/>, keyed by field path. Contains no serials, MAC addresses, host or user names, volume
/// labels, paths or PATH contents. Serialized with <see cref="RyzhukJson"/> (snake_case).
/// </summary>
public sealed record HardwareProfile
{
    public const string ContractName = "rz.data.hardware_profile";
    public const string CurrentSchemaVersion = "1.0";
    public const string Unknown = "UNKNOWN";
    public const int MaxGpus = 8;
    public const int MaxDisks = 32;
    public const int MaxTextChars = 128;

    public required string Contract { get; init; }

    public required string SchemaVersion { get; init; }

    /// <summary>UTC ISO-8601 round-trip time at which this profile was generated; not part of the fingerprint.</summary>
    public required string GeneratedAt { get; init; }

    /// <summary><c>sha256:</c> + lowercase hex of the canonical stable fields; see <c>HardwareProfileFingerprint</c>.</summary>
    public required string Fingerprint { get; init; }

    public required HardwareProfileOs Os { get; init; }

    public required HardwareProfileCpu Cpu { get; init; }

    public required HardwareProfileRam Ram { get; init; }

    /// <summary>At most <see cref="MaxGpus"/> adapters, ordered by model, driver, memory. A single all-UNKNOWN entry when none could be observed.</summary>
    public required IReadOnlyList<HardwareProfileGpu> Gpus { get; init; }

    /// <summary>Fixed drives only, ordered by id. A single all-UNKNOWN entry when none could be observed.</summary>
    public required IReadOnlyList<HardwareProfileDisk> Disks { get; init; }

    public required HardwareProfileRuntimes Runtimes { get; init; }

    /// <summary>Field path (for example <c>cpu.model</c>, <c>gpus[0].vram_bytes</c>) to a fixed snake_case reason code.</summary>
    public required IReadOnlyDictionary<string, string> UnknownReasons { get; init; }
}

public sealed record HardwareProfileOs
{
    public required string Description { get; init; }

    public required string Architecture { get; init; }
}

public sealed record HardwareProfileCpu
{
    public required string Model { get; init; }

    public required string LogicalProcessors { get; init; }
}

public sealed record HardwareProfileRam
{
    public required string PhysicalBytes { get; init; }
}

public sealed record HardwareProfileGpu
{
    public required string Model { get; init; }

    public required string DriverVersion { get; init; }

    public required string VramBytes { get; init; }
}

public sealed record HardwareProfileDisk
{
    /// <summary>Drive key (Windows: lower-case letter plus underscore, e.g. <c>c_</c>); never a path or a volume label.</summary>
    public required string Id { get; init; }

    public required string TotalBytes { get; init; }
}

/// <summary>Tool availability is <c>"true"</c>, <c>"false"</c> or UNKNOWN; presence on PATH only, never executed.</summary>
public sealed record HardwareProfileRuntimes
{
    public required string Dotnet { get; init; }

    public required string Git { get; init; }

    public required string Ollama { get; init; }

    public required string Claude { get; init; }

    public required string Codex { get; init; }

    public required string DotnetRuntimeVersion { get; init; }
}
