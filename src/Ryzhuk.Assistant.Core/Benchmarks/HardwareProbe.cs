using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace Ryzhuk.Assistant.Core.Benchmarks;

/// <summary>Outcome of one hardware probe: a value, or a short machine-readable failure reason.</summary>
public sealed record HardwareProbeResult<T>(T? Value, string? FailureReason)
{
    public static HardwareProbeResult<T> Success(T value) => new(value, null);

    public static HardwareProbeResult<T> Failure(string reason) => new(default, reason);
}

/// <summary>
/// One display adapter as reported by the platform; text fields are raw and unsanitized.
/// <paramref name="VramBytes"/> is null when the platform did not report a usable adapter memory;
/// <paramref name="VramUnavailableReason"/> is then an optional short snake_case reason (for example a capped legacy value).
/// </summary>
public sealed record DisplayAdapterInfo(string? Description, string? DriverVersion, ulong? VramBytes = null, string? VramUnavailableReason = null);

/// <summary>
/// Read-only hardware discovery seam for the environment inventory and the hardware profile. Implementations must not spawn
/// processes, write anything, or touch the network. They may throw; callers treat that as UNKNOWN.
/// </summary>
public interface IHardwareProbe
{
    HardwareProbeResult<ulong> GetPhysicalMemoryBytes();

    HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters();

    HardwareProbeResult<string> GetCpuModel();
}

/// <summary>Probe for platforms without a supported provider; every value stays UNKNOWN.</summary>
public sealed class NullHardwareProbe : IHardwareProbe
{
    public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() =>
        HardwareProbeResult<ulong>.Failure("physical_memory_provider_unavailable");

    public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() =>
        HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Failure("gpu_inventory_provider_unavailable");

    public HardwareProbeResult<string> GetCpuModel() =>
        HardwareProbeResult<string>.Failure("cpu_model_provider_unavailable");
}

/// <summary>Pure parsers for registry values the Windows probe reads; kept platform-neutral so tests need no registry.</summary>
public static class RegistryValueParsing
{
    private const int MaxBinaryBytes = 8;

    /// <summary>
    /// Adapter memory from a display-class registry value: a QWORD (<see cref="long"/>), a DWORD (<see cref="int"/>,
    /// reinterpreted as unsigned) or a little-endian REG_BINARY of up to 8 bytes. Anything else, or zero, is unknown (null).
    /// </summary>
    public static ulong? ParseVramBytes(object? value)
    {
        ulong parsed;
        switch (value)
        {
            case long qword:
                parsed = unchecked((ulong)qword);
                break;
            case int dword:
                parsed = unchecked((uint)dword);
                break;
            case byte[] { Length: > 0 and <= MaxBinaryBytes } bytes:
                parsed = 0;
                for (var i = bytes.Length - 1; i >= 0; i--)
                    parsed = (parsed << 8) | bytes[i];
                break;
            default:
                return null;
        }
        return parsed == 0 ? null : parsed;
    }

    /// <summary>
    /// Adapter memory from the 64-bit value when present, else from the legacy 32-bit <c>MemorySize</c>. The legacy value
    /// saturates at 4 GiB - 1, so a fallback of <c>0xFFFFFFFF</c> or more is not trusted: unknown, reason <c>vram_value_capped</c>.
    /// </summary>
    public static (ulong? Bytes, string? Reason) ResolveVram(object? qwordValue, object? legacyValue)
    {
        if (ParseVramBytes(qwordValue) is { } exact) return (exact, null);
        if (ParseVramBytes(legacyValue) is not { } legacy) return (null, null);
        return legacy >= uint.MaxValue ? (null, "vram_value_capped") : (legacy, null);
    }
}

/// <summary>
/// Windows probe: physical RAM via kernel32 <c>GlobalMemoryStatusEx</c>, display adapters (with VRAM) via a
/// read-only walk of the display-class registry key, and the CPU model from the CentralProcessor key. No WMI, no child processes, no writes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareProbe : IHardwareProbe
{
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string CpuKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    private const int MaxAdapterSubKeys = 64;

    public HardwareProbeResult<ulong> GetPhysicalMemoryBytes()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
            return HardwareProbeResult<ulong>.Failure("physical_memory_api_failed");
        return HardwareProbeResult<ulong>.Success(status.ullTotalPhys);
    }

    public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters()
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(DisplayClassKey, writable: false);
            if (classKey is null)
                return HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Failure("gpu_registry_unavailable");

            var adapters = new List<DisplayAdapterInfo>();
            foreach (var name in classKey.GetSubKeyNames().Where(IsAdapterSubKeyName).Take(MaxAdapterSubKeys))
            {
                try
                {
                    using var adapterKey = classKey.OpenSubKey(name, writable: false);
                    if (adapterKey is null) continue;
                    // qwMemorySize is the 64-bit value (VRAM above 4 GiB); MemorySize is the legacy 32-bit fallback.
                    var (vram, vramReason) = RegistryValueParsing.ResolveVram(
                        adapterKey.GetValue("HardwareInformation.qwMemorySize"),
                        adapterKey.GetValue("HardwareInformation.MemorySize"));
                    adapters.Add(new DisplayAdapterInfo(
                        adapterKey.GetValue("DriverDesc") as string,
                        adapterKey.GetValue("DriverVersion") as string,
                        vram,
                        vramReason));
                }
                catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException) { }
            }
            return HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success(adapters);
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
            return HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Failure("gpu_registry_access_denied");
        }
    }

    public HardwareProbeResult<string> GetCpuModel()
    {
        try
        {
            using var cpuKey = Registry.LocalMachine.OpenSubKey(CpuKey, writable: false);
            if (cpuKey is null)
                return HardwareProbeResult<string>.Failure("cpu_registry_unavailable");
            return cpuKey.GetValue("ProcessorNameString") is string { Length: > 0 } name
                ? HardwareProbeResult<string>.Success(name)
                : HardwareProbeResult<string>.Failure("cpu_model_unavailable");
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
            return HardwareProbeResult<string>.Failure("cpu_registry_access_denied");
        }
    }

    // Display adapters live in numeric subkeys (0000, 0001, ...); "Properties" and similar are skipped.
    private static bool IsAdapterSubKeyName(string name) =>
        name.Length is > 0 and <= 8 && name.All(char.IsAsciiDigit);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}

public static class HardwareProbes
{
    /// <summary>The Windows probe on Windows, otherwise a probe that reports everything as unavailable.</summary>
    public static IHardwareProbe CreateDefault() =>
        OperatingSystem.IsWindows() ? new WindowsHardwareProbe() : new NullHardwareProbe();
}
