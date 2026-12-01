using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Benchmarks;

/// <summary>One fixed drive: an anonymous id (never a path or label) and its total capacity.</summary>
public sealed record FixedDiskInfo(string Id, ulong TotalBytes);

/// <summary>
/// Portable host facts the hardware profile needs besides <see cref="IHardwareProbe"/>. Read-only; members may throw
/// (the profile then records UNKNOWN with a reason).
/// </summary>
public interface IHardwareProfileHost
{
    string OsDescription { get; }

    string OsArchitecture { get; }

    int LogicalProcessors { get; }

    string DotnetRuntimeVersion { get; }

    IReadOnlyList<FixedDiskInfo> GetFixedDisks();

    /// <summary>Whether an executable of this name is on PATH. Never executes it and never returns PATH contents.</summary>
    bool IsToolOnPath(string name);
}

public sealed class SystemHardwareProfileHost : IHardwareProfileHost
{
    private const int MaxDrives = 32;

    public string OsDescription => RuntimeInformation.OSDescription;

    public string OsArchitecture => RuntimeInformation.OSArchitecture.ToString();

    public int LogicalProcessors => Environment.ProcessorCount;

    public string DotnetRuntimeVersion => Environment.Version.ToString();

    /// <remarks>
    /// Known limitation: on non-Windows hosts the fixed-drive list comes from <see cref="DriveInfo"/>, which may include
    /// pseudo or container filesystems typed as fixed, and a drive whose ready state flips between calls appears or disappears.
    /// Both change the fingerprint and so regenerate the profile; the numbered ids (<c>fixed_N</c>) also shift when a drive
    /// is added or removed.
    /// </remarks>
    public IReadOnlyList<FixedDiskInfo> GetFixedDisks()
    {
        // Drive keys follow the inventory on Windows (letter based, no path). Elsewhere mount points can embed user
        // names, so drives are numbered by their sorted mount name instead; the name itself is never exposed.
        var drives = DriveInfo.GetDrives().Take(MaxDrives).OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();
        var disks = new List<FixedDiskInfo>();
        var ordinal = 0;
        foreach (var drive in drives)
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var id = OperatingSystem.IsWindows() ? RuntimeEnvironmentInventorySource.SafeDriveKey(drive.Name) : $"fixed_{ordinal}";
                ordinal++;
                disks.Add(new FixedDiskInfo(id.Length == 0 ? "root" : id, (ulong)Math.Max(0, drive.TotalSize)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return disks;
    }

    public bool IsToolOnPath(string name) => RuntimeEnvironmentInventorySource.FindExecutable(name);
}

/// <summary>Stable fingerprint of a hardware profile: SHA-256 of the canonical JSON of its stable fields only.</summary>
public static class HardwareProfileFingerprint
{
    public const string Prefix = "sha256:";

    /// <summary>
    /// Covers schema version, OS description and architecture, CPU model and logical processor count, physical RAM, GPUs (model,
    /// driver, VRAM), fixed disks (id, total capacity) and the runtime set including the .NET runtime version. Excludes
    /// <c>generated_at</c>, the reasons and every volatile value (free space, available memory, GC limit). UNKNOWN participates:
    /// moving a field from UNKNOWN to known changes the fingerprint. The OS description is included deliberately: a Windows update
    /// that changes it is a legitimate change of the runtime the profile describes.
    /// </summary>
    public static string Compute(HardwareProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var gpus = profile.Gpus
            .OrderBy(x => x.Model, StringComparer.Ordinal)
            .ThenBy(x => x.DriverVersion, StringComparer.Ordinal)
            .ThenBy(x => x.VramBytes, StringComparer.Ordinal)
            .Select(x => Map(("model", x.Model), ("driver_version", x.DriverVersion), ("vram_bytes", x.VramBytes)))
            .ToArray();
        var disks = profile.Disks
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .ThenBy(x => x.TotalBytes, StringComparer.Ordinal)
            .Select(x => Map(("id", x.Id), ("total_bytes", x.TotalBytes)))
            .ToArray();

        var stable = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["schema_version"] = profile.SchemaVersion,
            ["os"] = Map(("architecture", profile.Os.Architecture), ("description", profile.Os.Description)),
            ["cpu"] = Map(("model", profile.Cpu.Model), ("logical_processors", profile.Cpu.LogicalProcessors)),
            ["ram"] = Map(("physical_bytes", profile.Ram.PhysicalBytes)),
            ["gpus"] = gpus,
            ["disks"] = disks,
            ["runtimes"] = Map(
                ("dotnet", profile.Runtimes.Dotnet),
                ("dotnet_runtime_version", profile.Runtimes.DotnetRuntimeVersion),
                ("git", profile.Runtimes.Git),
                ("ollama", profile.Runtimes.Ollama),
                ("claude", profile.Runtimes.Claude),
                ("codex", profile.Runtimes.Codex))
        };

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
            WriteCanonical(writer, stable);
        return Prefix + Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static SortedDictionary<string, object> Map(params (string Key, string Value)[] entries)
    {
        var map = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var (key, value) in entries) map[key] = value;
        return map;
    }

    // Keys are written in ordinal order (SortedDictionary); arrays keep the order the caller already made deterministic.
    private static void WriteCanonical(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case string text:
                writer.WriteStringValue(text);
                break;
            case SortedDictionary<string, object> map:
                writer.WriteStartObject();
                foreach (var (key, item) in map)
                {
                    writer.WritePropertyName(key);
                    WriteCanonical(writer, item);
                }
                writer.WriteEndObject();
                break;
            case SortedDictionary<string, object>[] items:
                writer.WriteStartArray();
                foreach (var item in items) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                throw new InvalidOperationException("Unsupported canonical value.");
        }
    }
}

/// <param name="Profile">The current profile: freshly generated, or the stored one when its fingerprint still matches.</param>
/// <param name="Regenerated">True when a new profile replaced (or created) the stored one.</param>
/// <param name="PreviousFingerprint">Fingerprint of the profile that was replaced; null when nothing was replaced, none was stored or it was unreadable.</param>
/// <param name="PreviousStatus"><c>none</c>, <c>valid</c> or <c>corrupt</c>: state of the stored file found at the start of the call.</param>
/// <param name="PersistenceStatus"><c>unchanged</c>, <c>persisted</c> or <c>persistence_unavailable</c>.</param>
public sealed record HardwareProfileResult(
    HardwareProfile Profile,
    bool Regenerated,
    string? PreviousFingerprint,
    string PreviousStatus,
    string PersistenceStatus);

/// <summary>
/// Builds the <c>rz.data.hardware_profile</c> from the hardware probe and host facts and keeps the last one in the
/// assistant data directory. The profile is rewritten only when the fingerprint of a fresh candidate differs from the
/// stored one, so <c>generated_at</c> marks the last real hardware or runtime change. Probe failures and exceptions never
/// escape: the affected field becomes UNKNOWN with a reason. An unreadable stored file is replaced.
/// </summary>
public sealed class HardwareProfileService
{
    private const long MaxStoredBytes = 256 * 1024;

    private readonly IHardwareProbe _probe;
    private readonly IHardwareProfileHost _host;
    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public HardwareProfileService(IHardwareProbe probe, IHardwareProfileHost host, AssistantDataPaths paths, TimeProvider? timeProvider = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(paths);
        _path = paths.HardwareProfilePath;
        _time = timeProvider ?? TimeProvider.System;
    }

    public async Task<HardwareProfileResult> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = BuildCandidate();
            var (stored, previousStatus) = await LoadStoredAsync(cancellationToken).ConfigureAwait(false);
            if (stored is not null && StringComparer.Ordinal.Equals(stored.Fingerprint, candidate.Fingerprint))
                return new HardwareProfileResult(stored, false, null, previousStatus, "unchanged");

            var persistence = await SaveAsync(candidate, cancellationToken).ConfigureAwait(false);
            return new HardwareProfileResult(candidate, true, stored?.Fingerprint, previousStatus, persistence);
        }
        finally { _gate.Release(); }
    }

    private HardwareProfile BuildCandidate()
    {
        var reasons = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var unsigned = new HardwareProfile
        {
            Contract = HardwareProfile.ContractName,
            SchemaVersion = HardwareProfile.CurrentSchemaVersion,
            GeneratedAt = _time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            Fingerprint = string.Empty,
            Os = new HardwareProfileOs
            {
                Description = ObserveText(() => _host.OsDescription, "os.description", "os_info_unavailable", reasons),
                Architecture = ObserveText(() => _host.OsArchitecture, "os.architecture", "os_info_unavailable", reasons)
            },
            Cpu = new HardwareProfileCpu
            {
                Model = ObserveProbeText(_probe.GetCpuModel, "cpu.model", "cpu_model_unavailable", "cpu_model_probe_failed", reasons),
                LogicalProcessors = ObserveNumber(() => (ulong)Math.Max(0, _host.LogicalProcessors), "cpu.logical_processors", "cpu_count_unavailable", reasons)
            },
            Ram = new HardwareProfileRam
            {
                PhysicalBytes = ObserveProbeNumber(_probe.GetPhysicalMemoryBytes, "ram.physical_bytes", "physical_memory_unavailable", "physical_memory_probe_failed", reasons)
            },
            Gpus = BuildGpus(reasons),
            Disks = BuildDisks(reasons),
            Runtimes = new HardwareProfileRuntimes
            {
                Dotnet = ObserveTool("dotnet", reasons),
                Git = ObserveTool("git", reasons),
                Ollama = ObserveTool("ollama", reasons),
                Claude = ObserveTool("claude", reasons),
                Codex = ObserveTool("codex", reasons),
                DotnetRuntimeVersion = ObserveText(() => _host.DotnetRuntimeVersion, "runtimes.dotnet_runtime_version", "runtime_version_unavailable", reasons)
            },
            UnknownReasons = reasons
        };
        return unsigned with { Fingerprint = HardwareProfileFingerprint.Compute(unsigned) };
    }

    private IReadOnlyList<HardwareProfileGpu> BuildGpus(SortedDictionary<string, string> reasons)
    {
        IReadOnlyList<HardwareProfileGpu> Unobserved(string reason)
        {
            reasons["gpus"] = reason;
            return [new HardwareProfileGpu { Model = HardwareProfile.Unknown, DriverVersion = HardwareProfile.Unknown, VramBytes = HardwareProfile.Unknown }];
        }

        try
        {
            var result = _probe.GetDisplayAdapters();
            if (result is null) return Unobserved("gpu_inventory_provider_unavailable");
            if (result.FailureReason is not null || result.Value is null)
                return Unobserved(RuntimeEnvironmentInventorySource.SafeReason(result.FailureReason, "gpu_registry_unavailable"));

            var entries = result.Value
                .Where(x => x is not null)
                .Select(x => (Model: Clean(x.Description), Driver: Clean(x.DriverVersion), Vram: x.VramBytes is > 0 ? x.VramBytes : null, VramReason: x.VramUnavailableReason))
                .Where(x => x.Model is not null || x.Driver is not null || x.Vram is not null)
                .OrderBy(x => x.Model ?? HardwareProfile.Unknown, StringComparer.Ordinal)
                .ThenBy(x => x.Driver ?? HardwareProfile.Unknown, StringComparer.Ordinal)
                .ThenBy(x => x.Vram?.ToString(CultureInfo.InvariantCulture) ?? HardwareProfile.Unknown, StringComparer.Ordinal)
                .ToList();
            if (entries.Count == 0) return Unobserved("gpu_registry_empty");
            if (entries.Count > HardwareProfile.MaxGpus)
            {
                reasons["gpus"] = "gpu_list_truncated";
                entries = entries.Take(HardwareProfile.MaxGpus).ToList();
            }

            var gpus = new List<HardwareProfileGpu>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var (model, driver, vram, vramReason) = entries[i];
                if (model is null) reasons[$"gpus[{i}].model"] = "gpu_model_unavailable";
                if (driver is null) reasons[$"gpus[{i}].driver_version"] = "gpu_driver_unavailable";
                if (vram is null) reasons[$"gpus[{i}].vram_bytes"] = RuntimeEnvironmentInventorySource.SafeReason(vramReason, "gpu_vram_unavailable");
                gpus.Add(new HardwareProfileGpu
                {
                    Model = model ?? HardwareProfile.Unknown,
                    DriverVersion = driver ?? HardwareProfile.Unknown,
                    VramBytes = vram?.ToString(CultureInfo.InvariantCulture) ?? HardwareProfile.Unknown
                });
            }
            return gpus;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unobserved("gpu_registry_probe_failed");
        }
    }

    private IReadOnlyList<HardwareProfileDisk> BuildDisks(SortedDictionary<string, string> reasons)
    {
        IReadOnlyList<HardwareProfileDisk> Unobserved(string reason)
        {
            reasons["disks"] = reason;
            return [new HardwareProfileDisk { Id = HardwareProfile.Unknown, TotalBytes = HardwareProfile.Unknown }];
        }

        try
        {
            var disks = (_host.GetFixedDisks() ?? [])
                .Where(x => x is not null && x.TotalBytes > 0)
                .Select(x => (Id: Clean(x.Id), x.TotalBytes))
                .Where(x => x.Id is not null)
                .OrderBy(x => x.Id, StringComparer.Ordinal)
                .ThenBy(x => x.TotalBytes)
                .Take(HardwareProfile.MaxDisks)
                .Select(x => new HardwareProfileDisk { Id = x.Id!, TotalBytes = x.TotalBytes.ToString(CultureInfo.InvariantCulture) })
                .ToList();
            return disks.Count == 0 ? Unobserved("disk_inventory_empty") : disks;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unobserved("disk_probe_failed");
        }
    }

    private string ObserveTool(string name, SortedDictionary<string, string> reasons)
    {
        try
        {
            return _host.IsToolOnPath(name) ? "true" : "false";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reasons[$"runtimes.{name}"] = "tool_probe_failed";
            return HardwareProfile.Unknown;
        }
    }

    private static string ObserveText(Func<string?> read, string path, string reason, SortedDictionary<string, string> reasons)
    {
        try
        {
            if (Clean(read()) is { } text) return text;
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { }
        reasons[path] = reason;
        return HardwareProfile.Unknown;
    }

    private static string ObserveNumber(Func<ulong> read, string path, string reason, SortedDictionary<string, string> reasons)
    {
        try
        {
            var value = read();
            if (value > 0) return value.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { }
        reasons[path] = reason;
        return HardwareProfile.Unknown;
    }

    private static string ObserveProbeText(Func<HardwareProbeResult<string>> read, string path, string unavailable, string failed, SortedDictionary<string, string> reasons)
    {
        try
        {
            var result = read();
            if (result is not null && result.FailureReason is null && Clean(result.Value) is { } text) return text;
            reasons[path] = RuntimeEnvironmentInventorySource.SafeReason(result?.FailureReason, unavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reasons[path] = failed;
        }
        return HardwareProfile.Unknown;
    }

    private static string ObserveProbeNumber(Func<HardwareProbeResult<ulong>> read, string path, string unavailable, string failed, SortedDictionary<string, string> reasons)
    {
        try
        {
            var result = read();
            if (result is not null && result.FailureReason is null && result.Value > 0)
                return result.Value.ToString(CultureInfo.InvariantCulture);
            reasons[path] = RuntimeEnvironmentInventorySource.SafeReason(result?.FailureReason, unavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reasons[path] = failed;
        }
        return HardwareProfile.Unknown;
    }

    // Shares the inventory sanitization (control characters stripped, trimmed, at most 128 chars); empty means unobserved.
    private static string? Clean(string? raw)
    {
        var text = RuntimeEnvironmentInventorySource.SanitizeHardwareText(raw);
        return text.Length == 0 ? null : text;
    }

    private async Task<(HardwareProfile? Profile, string Status)> LoadStoredAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(_path)) return (null, "none");
            if (new FileInfo(_path).Length is <= 0 or > MaxStoredBytes) return (null, "corrupt");
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            var profile = await JsonSerializer.DeserializeAsync<HardwareProfile>(stream, RyzhukJson.Options, cancellationToken).ConfigureAwait(false);
            return IsValid(profile) ? (profile, "valid") : (null, "corrupt");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Anything else (I/O, malformed JSON, a shape the validator did not anticipate) means the file is unusable:
            // it is replaced, never surfaced to the caller.
            return (null, "corrupt");
        }
    }

    // A stored profile is trusted only if it is of this contract/schema, every leaf is present (JSON null deserializes into
    // non-nullable members) and its fingerprint matches its own stable fields.
    private static bool IsValid(HardwareProfile? profile) =>
        profile is { Os: not null, Cpu: not null, Ram: not null, Gpus: not null, Disks: not null, Runtimes: not null, UnknownReasons: not null }
        && profile.Contract == HardwareProfile.ContractName
        && profile.SchemaVersion == HardwareProfile.CurrentSchemaVersion
        && profile.Gpus.Count <= HardwareProfile.MaxGpus
        && profile.Disks.Count <= HardwareProfile.MaxDisks
        && Present(profile.GeneratedAt, profile.Fingerprint, profile.Os.Description, profile.Os.Architecture, profile.Cpu.Model,
            profile.Cpu.LogicalProcessors, profile.Ram.PhysicalBytes, profile.Runtimes.Dotnet, profile.Runtimes.Git,
            profile.Runtimes.Ollama, profile.Runtimes.Claude, profile.Runtimes.Codex, profile.Runtimes.DotnetRuntimeVersion)
        && profile.Gpus.All(x => x is not null && Present(x.Model, x.DriverVersion, x.VramBytes))
        && profile.Disks.All(x => x is not null && Present(x.Id, x.TotalBytes))
        && profile.UnknownReasons.All(x => Present(x.Key, x.Value))
        && StringComparer.Ordinal.Equals(profile.Fingerprint, HardwareProfileFingerprint.Compute(profile));

    private static bool Present(params string?[] values) => values.All(x => x is not null);

    private async Task<string> SaveAsync(HardwareProfile profile, CancellationToken cancellationToken)
    {
        var temporaryPath = _path + ".tmp";
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(profile, RyzhukJson.Options);
            await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, _path, overwrite: true);
            return "persisted";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(temporaryPath);
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            TryDelete(temporaryPath);
            return "persistence_unavailable";
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
