using System.Runtime.InteropServices;
using System.Text.Json;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Benchmarks;

public enum InventoryValueState { Observed, Unknown }

public sealed record EnvironmentInventoryValue(
    string Key,
    string? Value,
    InventoryValueState State,
    string Source);

public sealed record EnvironmentInventorySnapshot(
    string SnapshotId,
    DateTimeOffset CollectedAtUtc,
    string OperatingSystem,
    string ProcessArchitecture,
    IReadOnlyList<EnvironmentInventoryValue> Values,
    string Coverage);

public sealed record EnvironmentInventoryChange(
    string Key,
    string ChangeType,
    string? PreviousValue,
    string? CurrentValue);

public sealed record EnvironmentInventoryReport(
    EnvironmentInventorySnapshot Current,
    bool IsInitialBaseline,
    string PreviousBaselineStatus,
    IReadOnlyList<EnvironmentInventoryChange> Changes,
    string PersistenceStatus);

public interface IEnvironmentInventorySource
{
    Task<IReadOnlyList<EnvironmentInventoryValue>> CollectAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Bounded read-only inventory. Never returns PATH contents, environment values, command output,
/// credentials, browser profiles, or process command lines. Hardware fields (physical RAM, GPU
/// models, driver versions) come from an <see cref="IHardwareProbe"/>; whenever it is unavailable
/// or fails they remain explicitly UNKNOWN with a reason.
/// </summary>
public sealed class RuntimeEnvironmentInventorySource : IEnvironmentInventorySource
{
    private const int MaxHardwareListEntries = 8;
    private const int MaxHardwareListChars = 512;
    internal const int MaxHardwareEntryChars = 128;
    private static readonly string[] KnownExecutables = ["dotnet", "git", "claude", "codex", "ollama"];

    private readonly IHardwareProbe _hardwareProbe;

    public RuntimeEnvironmentInventorySource() : this(HardwareProbes.CreateDefault()) { }

    public RuntimeEnvironmentInventorySource(IHardwareProbe hardwareProbe)
    {
        _hardwareProbe = hardwareProbe ?? throw new ArgumentNullException(nameof(hardwareProbe));
    }

    public Task<IReadOnlyList<EnvironmentInventoryValue>> CollectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var values = new List<EnvironmentInventoryValue>
        {
            Observed("os.description", RuntimeInformation.OSDescription, "RuntimeInformation"),
            Observed("os.architecture", RuntimeInformation.OSArchitecture.ToString(), "RuntimeInformation"),
            Observed("runtime.framework", RuntimeInformation.FrameworkDescription, "RuntimeInformation"),
            Observed("runtime.version", Environment.Version.ToString(), "Environment.Version"),
            Observed("cpu.logical_processors", Environment.ProcessorCount.ToString(), "Environment.ProcessorCount"),
            Observed("runtime.memory_limit_bytes", GC.GetGCMemoryInfo().TotalAvailableMemoryBytes.ToString(), "GC.GetGCMemoryInfo")
        };
        values.Add(CollectPhysicalMemory());
        values.AddRange(CollectDisplayAdapters());

        // The same mount point can be listed twice on Linux, so build the lookup with TryAdd (first wins) instead of ToDictionary.
        var drives = new Dictionary<string, DriveInfo>(StringComparer.Ordinal);
        foreach (var candidate in DriveInfo.GetDrives().Take(32)) drives.TryAdd(candidate.Name, candidate);
        foreach (var (driveKey, driveName) in ReadyDriveKeys(drives.Keys, name => IsDriveReady(drives[name])))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var drive = drives[driveName];
                var key = $"storage.{driveKey}";
                values.Add(Observed($"{key}.total_bytes", drive.TotalSize.ToString(), "DriveInfo"));
                values.Add(Observed($"{key}.available_bytes", drive.AvailableFreeSpace.ToString(), "DriveInfo"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        foreach (var executable in KnownExecutables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            values.Add(Observed($"tool.{executable}.available", FindExecutable(executable) ? "true" : "false", "PATH executable presence; not executed"));
        }

        return Task.FromResult<IReadOnlyList<EnvironmentInventoryValue>>(values);
    }

    private EnvironmentInventoryValue CollectPhysicalMemory()
    {
        const string key = "hardware.physical_memory_bytes";
        try
        {
            var result = _hardwareProbe.GetPhysicalMemoryBytes();
            if (result is null) return Unknown(key, "physical_memory_provider_unavailable");
            if (result.FailureReason is not null) return Unknown(key, SafeReason(result.FailureReason, "physical_memory_unavailable"));
            return result.Value > 0
                ? Observed(key, result.Value.ToString(), "GlobalMemoryStatusEx")
                : Unknown(key, "physical_memory_unavailable");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unknown(key, "physical_memory_probe_failed");
        }
    }

    private IEnumerable<EnvironmentInventoryValue> CollectDisplayAdapters()
    {
        const string gpuKey = "hardware.gpu_models";
        const string driverKey = "hardware.driver_versions";
        try
        {
            var result = _hardwareProbe.GetDisplayAdapters();
            if (result is null)
                return [Unknown(gpuKey, "gpu_inventory_provider_unavailable"), Unknown(driverKey, "driver_inventory_provider_unavailable")];
            if (result.FailureReason is not null || result.Value is null)
            {
                var reason = SafeReason(result.FailureReason, "gpu_registry_unavailable");
                return [Unknown(gpuKey, reason), Unknown(driverKey, reason)];
            }

            var adapters = result.Value.Where(x => x is not null).ToArray();
            var gpus = JoinBounded(adapters.Select(x => x.Description));
            var drivers = JoinBounded(adapters.Select(x => x.DriverVersion));
            return
            [
                gpus is null ? Unknown(gpuKey, "gpu_registry_empty") : Observed(gpuKey, gpus, "Registry display class"),
                drivers is null ? Unknown(driverKey, "driver_registry_empty") : Observed(driverKey, drivers, "Registry display class")
            ];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [Unknown(gpuKey, "gpu_registry_probe_failed"), Unknown(driverKey, "driver_registry_probe_failed")];
        }
    }

    // Probe-supplied reasons end up in the snapshot (and the hardware profile), so only short snake_case codes are accepted.
    internal static string SafeReason(string? reason, string fallback) =>
        reason is { Length: > 0 and <= 64 } && reason.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')
            ? reason
            : fallback;

    /// <summary>Sanitizes, dedupes and sorts raw values, then joins at most 8 entries within 512 chars.</summary>
    private static string? JoinBounded(IEnumerable<string?> rawValues)
    {
        var entries = rawValues
            .Select(SanitizeHardwareText)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Take(MaxHardwareListEntries)
            .ToList();
        while (entries.Count > 0 && string.Join("; ", entries).Length > MaxHardwareListChars)
            entries.RemoveAt(entries.Count - 1);
        return entries.Count == 0 ? null : string.Join("; ", entries);
    }

    internal static string SanitizeHardwareText(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        var cleaned = new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > MaxHardwareEntryChars ? cleaned[..MaxHardwareEntryChars].TrimEnd() : cleaned;
    }

    private static EnvironmentInventoryValue Observed(string key, string value, string source) =>
        new(key, value, InventoryValueState.Observed, source);

    private static EnvironmentInventoryValue Unknown(string key, string reason) =>
        new(key, null, InventoryValueState.Unknown, reason);

    internal static string SafeDriveKey(string name) =>
        new(name.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray());

    private static bool IsDriveReady(DriveInfo drive)
    {
        try { return drive.IsReady; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Maps the ready drives to unique <see cref="SafeDriveKey"/> keys. Several mounts can sanitize to the same key on Linux
    /// (for example <c>/mnt/data-1</c> and <c>/mnt/data_1</c>); the filter runs first so a not-ready mount never hides a ready one,
    /// then names are taken in ordinal order and a colliding key gets the first free suffix <c>_2</c>, <c>_3</c>, ... so every
    /// ready drive is reported and the result does not depend on the enumeration order.
    /// </summary>
    internal static IReadOnlyList<(string Key, string DriveName)> ReadyDriveKeys(IEnumerable<string> driveNames, Func<string, bool> isReady)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string Key, string DriveName)>();
        foreach (var name in driveNames.Where(isReady).OrderBy(x => x, StringComparer.Ordinal))
        {
            var baseKey = SafeDriveKey(name);
            var key = baseKey;
            for (var n = 2; !seen.Add(key); n++) key = $"{baseKey}_{n}";
            result.Add((key, name));
        }
        return result;
    }

    internal static bool FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return false;
        var extensions = OperatingSystem.IsWindows()
            ? new[] { ".exe", ".cmd", ".bat", "" }
            : new[] { "" };
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Take(256))
        foreach (var extension in extensions)
        {
            try
            {
                if (File.Exists(Path.Combine(directory, name + extension))) return true;
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return false;
    }
}

/// <summary>
/// Keeps a validated JSON baseline in the assistant data directory, with an in-memory fallback
/// for tests. The persisted file contains only this bounded, non-secret inventory schema.
/// </summary>
public sealed class EnvironmentInventoryService
{
    private readonly IEnvironmentInventorySource _source;
    private readonly string? _baselinePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private EnvironmentInventorySnapshot? _baseline;
    private volatile EnvironmentInventorySnapshot? _lastScan;
    private bool _baselineLoadAttempted;
    private string _baselineStatus = "none_available_initial_scan";

    public EnvironmentInventoryService(IEnvironmentInventorySource source) : this(source, baselinePath: null) { }

    public EnvironmentInventoryService(IEnvironmentInventorySource source, AssistantDataPaths paths)
        : this(source, Path.Combine(paths.RootDirectory, "environment-inventory-baseline.json")) { }

    private EnvironmentInventoryService(IEnvironmentInventorySource source, string? baselinePath)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _baselinePath = baselinePath;
    }

    /// <summary>
    /// The snapshot of the latest scan completed by this process, or null before the first one. Read-only: it never scans,
    /// and a baseline persisted by an earlier run does not count (its values are not a current observation).
    /// </summary>
    public EnvironmentInventorySnapshot? LastScan => _lastScan;

    public async Task<EnvironmentInventoryReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await LoadBaselineOnceAsync(cancellationToken).ConfigureAwait(false);
            var values = await _source.CollectAsync(cancellationToken).ConfigureAwait(false);
            var current = new EnvironmentInventorySnapshot(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture.ToString(),
                DistinctByKey(values),
                "portable-runtime, logical CPU count, storage, and known executable presence; physical RAM/GPU/driver details only where the platform probe succeeds, otherwise UNKNOWN");

            if (_baseline is null)
            {
                _baseline = current;
                _lastScan = current;
                var persistence = await SaveBaselineAsync(current, cancellationToken).ConfigureAwait(false);
                return new(current, true, _baselineStatus, Array.Empty<EnvironmentInventoryChange>(), persistence);
            }

            var previousByKey = _baseline.Values.ToDictionary(x => x.Key, StringComparer.Ordinal);
            var currentByKey = current.Values.ToDictionary(x => x.Key, StringComparer.Ordinal);
            var changes = new List<EnvironmentInventoryChange>();

            foreach (var oldValue in previousByKey.Values)
            {
                if (!currentByKey.TryGetValue(oldValue.Key, out var newValue))
                    changes.Add(new(oldValue.Key, "removed", oldValue.Value, null));
                else if (oldValue.State != newValue.State || !StringComparer.Ordinal.Equals(oldValue.Value, newValue.Value))
                    changes.Add(new(oldValue.Key, "changed", oldValue.Value, newValue.Value));
            }

            foreach (var newValue in currentByKey.Values)
                if (!previousByKey.ContainsKey(newValue.Key))
                    changes.Add(new(newValue.Key, "added", null, newValue.Value));

            _baseline = current;
            _lastScan = current;
            var saveStatus = await SaveBaselineAsync(current, cancellationToken).ConfigureAwait(false);
            return new(current, false, "previous_validated_baseline", changes.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray(), saveStatus);
        }
        finally { _gate.Release(); }
    }

    // A source must emit unique keys, but a duplicate must never fail the scan or poison the baseline: first value wins, ordinal order.
    private static EnvironmentInventoryValue[] DistinctByKey(IEnumerable<EnvironmentInventoryValue> values) =>
        values.GroupBy(x => x.Key, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .ToArray();

    private async Task LoadBaselineOnceAsync(CancellationToken cancellationToken)
    {
        if (_baselineLoadAttempted) return;
        _baselineLoadAttempted = true;
        if (string.IsNullOrWhiteSpace(_baselinePath) || !File.Exists(_baselinePath))
        {
            _baselineStatus = "none_available_initial_scan";
            return;
        }

        try
        {
            var info = new FileInfo(_baselinePath);
            if (info.Length is <= 0 or > 2_000_000)
            {
                _baselineStatus = "baseline_invalid_size";
                return;
            }
            await using var stream = new FileStream(_baselinePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            var snapshot = await JsonSerializer.DeserializeAsync<EnvironmentInventorySnapshot>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (snapshot is null || snapshot.Values is null || snapshot.Values.Count > 500
                || snapshot.Values.Any(x => x is null || string.IsNullOrWhiteSpace(x.Key) || x.Key.Length > 160
                    || (x.Value?.Length ?? 0) > 2048 || string.IsNullOrWhiteSpace(x.Source) || x.Source.Length > 160)
                || snapshot.Values.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != snapshot.Values.Count)
            {
                _baselineStatus = "baseline_invalid_schema";
                return;
            }
            _baseline = snapshot;
            _baselineStatus = "previous_persisted_baseline";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _baselineStatus = "baseline_unreadable";
        }
    }

    private async Task<string> SaveBaselineAsync(EnvironmentInventorySnapshot snapshot, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_baselinePath)) return "in_memory_only";
        var temporaryPath = _baselinePath + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(snapshot);
            if (json.Length > 1_000_000) return "baseline_not_saved_size_limit";
            await File.WriteAllTextAsync(temporaryPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, _baselinePath, overwrite: true);
            return "persisted";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch (IOException) { }
            return "persistence_unavailable";
        }
    }
}
