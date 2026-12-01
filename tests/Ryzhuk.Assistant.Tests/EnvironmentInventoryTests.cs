using System.Runtime.Versioning;
using Ryzhuk.Assistant.Core.Benchmarks;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class EnvironmentInventoryTests
{
    [Fact]
    public async Task First_scan_establishes_baseline_without_claiming_changes()
    {
        var service = new EnvironmentInventoryService(new FakeSource([Value("cpu.logical_processors", "16")]));

        var report = await service.ScanAsync();

        Assert.True(report.IsInitialBaseline);
        Assert.Equal("none_available_initial_scan", report.PreviousBaselineStatus);
        Assert.Empty(report.Changes);
        Assert.NotEmpty(report.Current.SnapshotId);
    }

    [Fact]
    public async Task Snapshot_diff_detects_added_removed_and_changed_values()
    {
        var source = new FakeSource(
        [
            Value("tool.git.available", "false"),
            Value("cpu.logical_processors", "8"),
            Value("old.key", "old")
        ],
        [
            Value("tool.git.available", "true"),
            Value("cpu.logical_processors", "16"),
            Value("new.key", "new")
        ]);
        var service = new EnvironmentInventoryService(source);
        await service.ScanAsync();

        var report = await service.ScanAsync();

        Assert.False(report.IsInitialBaseline);
        Assert.Contains(report.Changes, x => x.Key == "tool.git.available" && x.ChangeType == "changed" && x.PreviousValue == "false" && x.CurrentValue == "true");
        Assert.Contains(report.Changes, x => x.Key == "cpu.logical_processors" && x.ChangeType == "changed");
        Assert.Contains(report.Changes, x => x.Key == "old.key" && x.ChangeType == "removed");
        Assert.Contains(report.Changes, x => x.Key == "new.key" && x.ChangeType == "added");
    }

    [Fact]
    public async Task Unknown_value_is_not_fabricated_and_state_change_is_reported()
    {
        var service = new EnvironmentInventoryService(new FakeSource(
            [new("hardware.gpu_models", null, InventoryValueState.Unknown, "provider_unavailable")],
            [Value("hardware.gpu_models", "NVIDIA RTX", "test_fixture")]));

        await service.ScanAsync();
        var report = await service.ScanAsync();

        var change = Assert.Single(report.Changes);
        Assert.Equal("hardware.gpu_models", change.Key);
        Assert.Equal("changed", change.ChangeType);
        Assert.Null(change.PreviousValue);
        Assert.Equal("NVIDIA RTX", change.CurrentValue);
    }

    [Fact]
    public async Task Runtime_inventory_does_not_return_raw_path_or_secret_values()
    {
        var values = await new RuntimeEnvironmentInventorySource(new NullHardwareProbe()).CollectAsync(CancellationToken.None);

        Assert.Contains(values, x => x.Key == "os.description" && x.State == InventoryValueState.Observed);
        Assert.Contains(values, x => x.Key == "hardware.gpu_models" && x.State == InventoryValueState.Unknown);
        Assert.DoesNotContain(values, x => x.Key.Contains("PATH", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(values, x => x.Key.Contains("token", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(values, x => x.Source.Contains(Environment.GetEnvironmentVariable("PATH") ?? "\0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Hardware_probe_values_become_observed_entries_with_exact_values_and_sources()
    {
        var probe = new FakeProbe(
            HardwareProbeResult<ulong>.Success(34_359_738_368UL),
            HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success(
            [
                new("NVIDIA GeForce RTX 4070", "31.0.15.5123"),
                new("AMD Radeon(TM) Graphics", "32.0.11.2")
            ]));

        var values = await new RuntimeEnvironmentInventorySource(probe).CollectAsync(CancellationToken.None);

        AssertObserved(values, "hardware.physical_memory_bytes", "34359738368", "GlobalMemoryStatusEx");
        AssertObserved(values, "hardware.gpu_models", "AMD Radeon(TM) Graphics; NVIDIA GeForce RTX 4070", "Registry display class");
        AssertObserved(values, "hardware.driver_versions", "31.0.15.5123; 32.0.11.2", "Registry display class");
    }

    [Theory]
    [InlineData("throw")]
    [InlineData("null")]
    [InlineData("failure")]
    public async Task Hardware_probe_failure_yields_unknown_with_reasons_and_collect_succeeds(string mode)
    {
        IHardwareProbe probe = mode switch
        {
            "throw" => new ThrowingProbe(),
            "null" => new FakeProbe(null!, null!),
            _ => new FakeProbe(
                HardwareProbeResult<ulong>.Failure("physical_memory_api_failed"),
                HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Failure("gpu_registry_unavailable"))
        };

        var values = await new RuntimeEnvironmentInventorySource(probe).CollectAsync(CancellationToken.None);

        foreach (var key in new[] { "hardware.physical_memory_bytes", "hardware.gpu_models", "hardware.driver_versions" })
        {
            var value = Assert.Single(values, x => x.Key == key);
            Assert.Equal(InventoryValueState.Unknown, value.State);
            Assert.Null(value.Value);
            Assert.Matches("^[a-z0-9_]+$", value.Source);
        }
        Assert.Contains(values, x => x.Key == "os.description" && x.State == InventoryValueState.Observed);
        if (mode == "failure")
        {
            Assert.Equal("physical_memory_api_failed", values.Single(x => x.Key == "hardware.physical_memory_bytes").Source);
            Assert.Equal("gpu_registry_unavailable", values.Single(x => x.Key == "hardware.gpu_models").Source);
        }
    }

    [Fact]
    public async Task Hardware_probe_with_empty_adapter_list_and_unsafe_reason_stays_unknown()
    {
        var empty = new FakeProbe(
            HardwareProbeResult<ulong>.Failure("C:\\secret path\nwith control chars"),
            HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success([new(null, "  "), new("\t", null)]));

        var values = await new RuntimeEnvironmentInventorySource(empty).CollectAsync(CancellationToken.None);

        Assert.Equal("gpu_registry_empty", values.Single(x => x.Key == "hardware.gpu_models").Source);
        Assert.Equal("driver_registry_empty", values.Single(x => x.Key == "hardware.driver_versions").Source);
        Assert.Equal("physical_memory_unavailable", values.Single(x => x.Key == "hardware.physical_memory_bytes").Source);
    }

    [Fact]
    public async Task Hardware_lists_are_deduped_sorted_capped_and_stripped_of_control_characters()
    {
        var adapters = Enumerable.Range(0, 12)
            .Select(i => new DisplayAdapterInfo($"GPU {i:00}", $"1.0.{i}"))
            .Append(new DisplayAdapterInfo("GPU 00", "1.0.0"))
            .Append(new DisplayAdapterInfo("Bad\u0000\u001b[31mName\r\n", "9.9\t9"))
            .ToArray();

        var values = await new RuntimeEnvironmentInventorySource(Probe(adapters)).CollectAsync(CancellationToken.None);

        var gpus = values.Single(x => x.Key == "hardware.gpu_models").Value!;
        Assert.Equal("Bad[31mName; GPU 00; GPU 01; GPU 02; GPU 03; GPU 04; GPU 05; GPU 06", gpus);
        Assert.Equal(8, gpus.Split("; ").Length);
        Assert.DoesNotContain(gpus, char.IsControl);
        var drivers = values.Single(x => x.Key == "hardware.driver_versions").Value!;
        Assert.DoesNotContain(drivers, char.IsControl);
        Assert.StartsWith("1.0.0; 1.0.1;", drivers, StringComparison.Ordinal);
        Assert.Equal(8, drivers.Split("; ").Length);
    }

    [Fact]
    public async Task Hardware_entries_are_trimmed_to_128_chars_and_lists_to_512_chars()
    {
        var adapters = Enumerable.Range(0, 8)
            .Select(i => new DisplayAdapterInfo(new string((char)('a' + i), 300), new string((char)('a' + i), 200)))
            .ToArray();

        var values = await new RuntimeEnvironmentInventorySource(Probe(adapters)).CollectAsync(CancellationToken.None);

        foreach (var key in new[] { "hardware.gpu_models", "hardware.driver_versions" })
        {
            var value = values.Single(x => x.Key == key).Value!;
            Assert.True(value.Length <= 512, $"{key} length {value.Length}");
            Assert.All(value.Split("; "), entry => Assert.True(entry.Length <= 128));
        }
        // 3 entries of 128 chars + 2 separators = 388; a 4th would exceed 512 (4 * 128 + 3 * 2 = 518).
        Assert.Equal(3, values.Single(x => x.Key == "hardware.gpu_models").Value!.Split("; ").Length);
    }

    [SkippableFact]
    [SupportedOSPlatform("windows")]
    public void Windows_probe_reports_positive_physical_memory()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows-only kernel32 probe");

        var result = new WindowsHardwareProbe().GetPhysicalMemoryBytes();

        Assert.Null(result.FailureReason);
        Assert.True(result.Value > 0);
    }

    [Fact]
    public async Task Source_returning_duplicate_keys_never_throws_on_repeated_scans_and_first_value_wins()
    {
        var scan = new[] { Value("storage._dev_pts.total_bytes", "1"), Value("storage._dev_pts.total_bytes", "2"), Value("cpu.logical_processors", "4") };
        var service = new EnvironmentInventoryService(new FakeSource(scan, scan));

        var first = await service.ScanAsync();
        var second = await service.ScanAsync();

        foreach (var report in new[] { first, second })
        {
            Assert.Equal(report.Current.Values.Count, report.Current.Values.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count());
            Assert.Equal("1", Assert.Single(report.Current.Values, x => x.Key == "storage._dev_pts.total_bytes").Value);
        }
        Assert.Empty(second.Changes);
    }

    [Fact]
    public void Colliding_drive_names_are_all_kept_with_distinct_keys_and_plain_names_keep_their_keys()
    {
        var names = new[] { "/", "/dev/pts", "/dev_pts", "/dev/shm", "/dev_shm", "/mnt/data" };

        var keys = RuntimeEnvironmentInventorySource.ReadyDriveKeys(names, _ => true);

        Assert.Equal(names.Length, keys.Count);
        Assert.Equal(names.OrderBy(x => x, StringComparer.Ordinal).ToArray(), keys.Select(x => x.DriveName).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(keys.Count, keys.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count());
        foreach (var name in new[] { "/", "/mnt/data" })
            Assert.Equal(RuntimeEnvironmentInventorySource.SafeDriveKey(name), keys.Single(x => x.DriveName == name).Key);
        // Both mounts of each colliding pair are present: one plain key, one suffixed key.
        Assert.Equal("_dev_pts", keys.Single(x => x.DriveName == "/dev/pts").Key);
        Assert.Equal("_dev_pts_2", keys.Single(x => x.DriveName == "/dev_pts").Key);
    }

    [Fact]
    public void A_not_ready_first_mount_does_not_hide_a_ready_second_mount_with_the_same_key()
    {
        var keys = RuntimeEnvironmentInventorySource.ReadyDriveKeys(["/mnt/data-1", "/mnt/data_1"], name => name == "/mnt/data_1");

        var only = Assert.Single(keys);
        Assert.Equal("/mnt/data_1", only.DriveName);
        Assert.Equal("_mnt_data_1", only.Key);
    }

    [Fact]
    public void Suffix_assignment_is_stable_across_input_order_and_never_reuses_a_natural_key()
    {
        var names = new[] { "/mnt/data-1", "/mnt/data_1", "/mnt/data.1", "/mnt/data_1_2", "/mnt/data 1" };

        var forward = RuntimeEnvironmentInventorySource.ReadyDriveKeys(names, _ => true);
        var reversed = RuntimeEnvironmentInventorySource.ReadyDriveKeys(names.Reverse().ToArray(), _ => true);

        Assert.Equal(
            forward.OrderBy(x => x.DriveName, StringComparer.Ordinal).ToArray(),
            reversed.OrderBy(x => x.DriveName, StringComparer.Ordinal).ToArray());
        Assert.Equal(names.Length, forward.Count);
        Assert.Equal(forward.Count, forward.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count());
    }

    private static IHardwareProbe Probe(IReadOnlyList<DisplayAdapterInfo> adapters) =>
        new FakeProbe(
            HardwareProbeResult<ulong>.Success(1),
            HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success(adapters));

    private static void AssertObserved(IReadOnlyList<EnvironmentInventoryValue> values, string key, string expected, string source)
    {
        var value = Assert.Single(values, x => x.Key == key);
        Assert.Equal(InventoryValueState.Observed, value.State);
        Assert.Equal(expected, value.Value);
        Assert.Equal(source, value.Source);
    }

    private sealed class FakeProbe(
        HardwareProbeResult<ulong> memory,
        HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> adapters) : IHardwareProbe
    {
        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => memory;
        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() => adapters;
        public HardwareProbeResult<string> GetCpuModel() => HardwareProbeResult<string>.Failure("cpu_model_unavailable");
    }

    private sealed class ThrowingProbe : IHardwareProbe
    {
        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => throw new InvalidOperationException("boom");
        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() => throw new UnauthorizedAccessException("denied");
        public HardwareProbeResult<string> GetCpuModel() => throw new InvalidOperationException("boom");
    }

    private static EnvironmentInventoryValue Value(string key, string value, string source = "test_fixture") =>
        new(key, value, InventoryValueState.Observed, source);

    private sealed class FakeSource(params IReadOnlyList<EnvironmentInventoryValue>[] scans) : IEnvironmentInventorySource
    {
        private int _index;
        public Task<IReadOnlyList<EnvironmentInventoryValue>> CollectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var selected = scans[Math.Min(Interlocked.Increment(ref _index) - 1, scans.Length - 1)];
            return Task.FromResult(selected);
        }
    }
}
