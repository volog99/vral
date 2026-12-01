using System.Text.Json;
using System.Text.Json.Nodes;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Tests;

public sealed class HardwareProfileTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "rz-assistant-hwprofile-" + Guid.NewGuid().ToString("n"));
    private readonly FakeProbe _probe = new();
    private readonly FakeHost _host = new();
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 10, 15, 8, 0, 0, TimeSpan.Zero));

    public HardwareProfileTests() => Directory.CreateDirectory(_dataRoot);

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private AssistantDataPaths Paths => new(_dataRoot, Path.Combine(_dataRoot, "missions"));

    private HardwareProfileService NewService() => new(_probe, _host, Paths, _time);

    [Fact]
    public async Task All_known_inputs_produce_the_contract_shape_with_string_leaves_and_no_unknowns()
    {
        var result = await NewService().GetCurrentAsync();

        var profile = result.Profile;
        Assert.True(result.Regenerated);
        Assert.Equal("none", result.PreviousStatus);
        Assert.Null(result.PreviousFingerprint);
        Assert.Equal("persisted", result.PersistenceStatus);
        Assert.Equal("rz.data.hardware_profile", profile.Contract);
        Assert.Equal("1.0", profile.SchemaVersion);
        Assert.Equal("2026-10-15T08:00:00.0000000Z", profile.GeneratedAt);
        Assert.Matches("^sha256:[0-9a-f]{64}$", profile.Fingerprint);
        Assert.Equal("Test OS 1.0", profile.Os.Description);
        Assert.Equal("X64", profile.Os.Architecture);
        Assert.Equal("Test CPU 9000", profile.Cpu.Model);
        Assert.Equal("16", profile.Cpu.LogicalProcessors);
        Assert.Equal("34359738368", profile.Ram.PhysicalBytes);
        var gpu = Assert.Single(profile.Gpus);
        Assert.Equal(("Test GPU", "31.0.1", "12884901888"), (gpu.Model, gpu.DriverVersion, gpu.VramBytes));
        var disk = Assert.Single(profile.Disks);
        Assert.Equal(("c_", "1000000000000"), (disk.Id, disk.TotalBytes));
        Assert.Equal(("true", "true", "false", "false", "false", "10.0.1"),
            (profile.Runtimes.Dotnet, profile.Runtimes.Git, profile.Runtimes.Ollama, profile.Runtimes.Claude, profile.Runtimes.Codex, profile.Runtimes.DotnetRuntimeVersion));
        Assert.Empty(profile.UnknownReasons);

        // Wire format: snake_case, every leaf scalar a string.
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(profile, RyzhukJson.Options));
        var root = document.RootElement;
        foreach (var name in new[] { "contract", "schema_version", "generated_at", "fingerprint", "os", "cpu", "ram", "gpus", "disks", "runtimes", "unknown_reasons" })
            Assert.True(root.TryGetProperty(name, out _), $"missing {name}");
        AssertAllLeavesAreStrings(root);
        Assert.Equal("true", root.GetProperty("runtimes").GetProperty("dotnet").GetString());
        Assert.Equal("10.0.1", root.GetProperty("runtimes").GetProperty("dotnet_runtime_version").GetString());
        Assert.Equal("12884901888", root.GetProperty("gpus")[0].GetProperty("vram_bytes").GetString());
    }

    [Fact]
    public async Task Failing_probes_and_host_members_become_UNKNOWN_with_a_reason_and_never_throw()
    {
        _probe.Cpu = HardwareProbeResult<string>.Failure("cpu_registry_access_denied");
        _probe.Memory = HardwareProbeResult<ulong>.Failure("Not A Safe Code!");
        _probe.Adapters = HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Failure("gpu_registry_unavailable");
        _host.ThrowAll = true;

        var result = await NewService().GetCurrentAsync();

        var profile = result.Profile;
        Assert.Equal("UNKNOWN", profile.Cpu.Model);
        Assert.Equal("UNKNOWN", profile.Cpu.LogicalProcessors);
        Assert.Equal("UNKNOWN", profile.Ram.PhysicalBytes);
        Assert.Equal("UNKNOWN", profile.Os.Description);
        Assert.Equal("UNKNOWN", profile.Os.Architecture);
        Assert.Equal("UNKNOWN", profile.Runtimes.DotnetRuntimeVersion);
        Assert.All(new[] { profile.Runtimes.Dotnet, profile.Runtimes.Git, profile.Runtimes.Ollama, profile.Runtimes.Claude, profile.Runtimes.Codex },
            value => Assert.Equal("UNKNOWN", value));
        var gpu = Assert.Single(profile.Gpus);
        Assert.Equal(("UNKNOWN", "UNKNOWN", "UNKNOWN"), (gpu.Model, gpu.DriverVersion, gpu.VramBytes));
        var disk = Assert.Single(profile.Disks);
        Assert.Equal(("UNKNOWN", "UNKNOWN"), (disk.Id, disk.TotalBytes));

        var reasons = profile.UnknownReasons;
        Assert.Equal("cpu_registry_access_denied", reasons["cpu.model"]);
        Assert.Equal("physical_memory_unavailable", reasons["ram.physical_bytes"]);
        Assert.Equal("gpu_registry_unavailable", reasons["gpus"]);
        Assert.Equal("disk_probe_failed", reasons["disks"]);
        Assert.Equal("os_info_unavailable", reasons["os.description"]);
        Assert.Equal("cpu_count_unavailable", reasons["cpu.logical_processors"]);
        Assert.Equal("tool_probe_failed", reasons["runtimes.git"]);
        Assert.Equal("runtime_version_unavailable", reasons["runtimes.dotnet_runtime_version"]);
        Assert.All(reasons.Values, value => Assert.Matches("^[a-z0-9_]{1,64}$", value));
    }

    [Fact]
    public async Task Throwing_probes_become_UNKNOWN_with_probe_failed_reasons()
    {
        var service = new HardwareProfileService(new ThrowingProbe(), _host, Paths, _time);

        var profile = (await service.GetCurrentAsync()).Profile;

        Assert.Equal("UNKNOWN", profile.Cpu.Model);
        Assert.Equal("UNKNOWN", profile.Ram.PhysicalBytes);
        Assert.Equal("UNKNOWN", Assert.Single(profile.Gpus).Model);
        Assert.Equal("cpu_model_probe_failed", profile.UnknownReasons["cpu.model"]);
        Assert.Equal("physical_memory_probe_failed", profile.UnknownReasons["ram.physical_bytes"]);
        Assert.Equal("gpu_registry_probe_failed", profile.UnknownReasons["gpus"]);
    }

    [Fact]
    public async Task The_null_probe_leaves_every_hardware_value_UNKNOWN()
    {
        var service = new HardwareProfileService(new NullHardwareProbe(), _host, Paths, _time);

        var profile = (await service.GetCurrentAsync()).Profile;

        Assert.Equal("UNKNOWN", profile.Cpu.Model);
        Assert.Equal("UNKNOWN", profile.Ram.PhysicalBytes);
        Assert.Equal("UNKNOWN", Assert.Single(profile.Gpus).Model);
        Assert.Equal("cpu_model_provider_unavailable", profile.UnknownReasons["cpu.model"]);
    }

    [Fact]
    public async Task A_gpu_without_vram_reports_UNKNOWN_for_that_field_only()
    {
        _probe.Adapters = Adapters(new DisplayAdapterInfo("Test GPU", "31.0.1", null));

        var profile = (await NewService().GetCurrentAsync()).Profile;

        var gpu = Assert.Single(profile.Gpus);
        Assert.Equal(("Test GPU", "31.0.1", "UNKNOWN"), (gpu.Model, gpu.DriverVersion, gpu.VramBytes));
        Assert.Equal("gpu_vram_unavailable", profile.UnknownReasons["gpus[0].vram_bytes"]);
        Assert.Single(profile.UnknownReasons);
    }

    [Fact]
    public async Task A_probe_supplied_vram_reason_is_reported_when_safe_and_replaced_when_not()
    {
        _probe.Adapters = Adapters(
            new DisplayAdapterInfo("GPU A", "1.0", null, "vram_value_capped"),
            new DisplayAdapterInfo("GPU B", "1.0", null, "Not A Safe Code!"));

        var profile = (await NewService().GetCurrentAsync()).Profile;

        Assert.Equal("vram_value_capped", profile.UnknownReasons["gpus[0].vram_bytes"]);
        Assert.Equal("gpu_vram_unavailable", profile.UnknownReasons["gpus[1].vram_bytes"]);
        Assert.All(profile.Gpus, gpu => Assert.Equal("UNKNOWN", gpu.VramBytes));
    }

    [Fact]
    public async Task Same_inputs_twice_keep_the_fingerprint_and_return_the_stored_profile_unchanged()
    {
        var first = await NewService().GetCurrentAsync();
        _time.Advance(TimeSpan.FromHours(3));
        var second = await NewService().GetCurrentAsync();

        Assert.True(first.Regenerated);
        Assert.False(second.Regenerated);
        Assert.Equal("unchanged", second.PersistenceStatus);
        Assert.Equal("valid", second.PreviousStatus);
        Assert.Null(second.PreviousFingerprint);
        Assert.Equal(first.Profile.Fingerprint, second.Profile.Fingerprint);
        Assert.Equal(first.Profile.GeneratedAt, second.Profile.GeneratedAt);
        Assert.Equal(first.Profile, second.Profile, ProfileComparer.Instance);
    }

    [Fact]
    public async Task Two_services_over_the_same_inputs_compute_the_same_fingerprint()
    {
        var first = (await NewService().GetCurrentAsync()).Profile;
        File.Delete(Paths.HardwareProfilePath);
        _time.Advance(TimeSpan.FromDays(2));

        var second = (await NewService().GetCurrentAsync()).Profile;

        Assert.NotEqual(first.GeneratedAt, second.GeneratedAt);
        Assert.Equal(first.Fingerprint, second.Fingerprint);
    }

    [Theory]
    [InlineData("driver")]
    [InlineData("ram")]
    [InlineData("disk")]
    [InlineData("runtime")]
    [InlineData("cpu")]
    [InlineData("os")]
    public async Task A_stable_change_regenerates_with_a_new_fingerprint_and_generated_at(string change)
    {
        var first = await NewService().GetCurrentAsync();
        switch (change)
        {
            case "driver": _probe.Adapters = Adapters(new DisplayAdapterInfo("Test GPU", "31.0.2", 12884901888)); break;
            case "ram": _probe.Memory = HardwareProbeResult<ulong>.Success(17179869184); break;
            case "disk": _host.Disks = [new FixedDiskInfo("c_", 1_000_000_000_000), new FixedDiskInfo("d_", 2_000_000_000_000)]; break;
            case "runtime": _host.Tools = new HashSet<string> { "dotnet", "git", "ollama" }; break;
            case "cpu": _probe.Cpu = HardwareProbeResult<string>.Success("Other CPU"); break;
            case "os": _host.Os = "Test OS 1.1"; break;
        }
        _time.Advance(TimeSpan.FromHours(1));

        var second = await NewService().GetCurrentAsync();

        Assert.True(second.Regenerated);
        Assert.Equal("valid", second.PreviousStatus);
        Assert.Equal(first.Profile.Fingerprint, second.PreviousFingerprint);
        Assert.NotEqual(first.Profile.Fingerprint, second.Profile.Fingerprint);
        Assert.NotEqual(first.Profile.GeneratedAt, second.Profile.GeneratedAt);
        Assert.Equal("persisted", second.PersistenceStatus);

        // The new profile is now the stored one.
        var third = await NewService().GetCurrentAsync();
        Assert.False(third.Regenerated);
        Assert.Equal(second.Profile.GeneratedAt, third.Profile.GeneratedAt);
    }

    [Fact]
    public async Task Moving_a_field_from_UNKNOWN_to_known_changes_the_fingerprint()
    {
        _probe.Memory = HardwareProbeResult<ulong>.Failure("physical_memory_api_failed");
        var unknown = await NewService().GetCurrentAsync();
        _probe.Memory = HardwareProbeResult<ulong>.Success(34359738368);

        var known = await NewService().GetCurrentAsync();

        Assert.True(known.Regenerated);
        Assert.NotEqual(unknown.Profile.Fingerprint, known.Profile.Fingerprint);
    }

    [Fact]
    public async Task Gpu_order_does_not_change_the_fingerprint()
    {
        var a = new DisplayAdapterInfo("GPU A", "1.0", 8_000_000_000);
        var b = new DisplayAdapterInfo("GPU B", "2.0", 4_000_000_000);
        _probe.Adapters = Adapters(a, b);
        var first = await NewService().GetCurrentAsync();
        _probe.Adapters = Adapters(b, a);

        var second = await NewService().GetCurrentAsync();

        Assert.False(second.Regenerated);
        Assert.Equal(first.Profile.Fingerprint, second.Profile.Fingerprint);
        Assert.Equal(["GPU A", "GPU B"], second.Profile.Gpus.Select(x => x.Model));
    }

    [Fact]
    public async Task Disk_order_does_not_change_the_fingerprint()
    {
        _host.Disks = [new FixedDiskInfo("c_", 1), new FixedDiskInfo("d_", 2)];
        var first = await NewService().GetCurrentAsync();
        _host.Disks = [new FixedDiskInfo("d_", 2), new FixedDiskInfo("c_", 1)];

        var second = await NewService().GetCurrentAsync();

        Assert.False(second.Regenerated);
        Assert.Equal(first.Profile.Fingerprint, second.Profile.Fingerprint);
    }

    [Theory]
    [InlineData("corrupt-json")]
    [InlineData("empty")]
    [InlineData("wrong-contract")]
    [InlineData("tampered")]
    [InlineData("oversized")]
    [InlineData("null-scalar")]
    [InlineData("null-gpu-leaf")]
    [InlineData("null-disk-leaf")]
    [InlineData("null-runtime-leaf")]
    [InlineData("null-gpu-element")]
    [InlineData("null-gpus-array")]
    [InlineData("null-disks-array")]
    [InlineData("null-os-object")]
    [InlineData("null-reason-value")]
    public async Task A_corrupt_stored_file_is_replaced_and_reported(string damage)
    {
        var first = await NewService().GetCurrentAsync();
        var path = Paths.HardwareProfilePath;
        switch (damage)
        {
            case "corrupt-json": await File.WriteAllTextAsync(path, "{ not json"); break;
            case "empty": await File.WriteAllTextAsync(path, string.Empty); break;
            case "wrong-contract": await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("rz.data.hardware_profile", "something.else")); break;
            case "tampered": await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("34359738368", "1")); break;
            case "oversized": await File.WriteAllTextAsync(path, new string(' ', 300 * 1024)); break;
            case "null-scalar": await NullOutAsync(path, root => root["os"]!["description"] = null); break;
            case "null-gpu-leaf": await NullOutAsync(path, root => root["gpus"]![0]!["model"] = null); break;
            case "null-disk-leaf": await NullOutAsync(path, root => root["disks"]![0]!["total_bytes"] = null); break;
            case "null-runtime-leaf": await NullOutAsync(path, root => root["runtimes"]!["git"] = null); break;
            case "null-gpu-element": await NullOutAsync(path, root => root["gpus"]!.AsArray()[0] = null); break;
            case "null-gpus-array": await NullOutAsync(path, root => root["gpus"] = null); break;
            case "null-disks-array": await NullOutAsync(path, root => root["disks"] = null); break;
            case "null-os-object": await NullOutAsync(path, root => root["os"] = null); break;
            case "null-reason-value": await NullOutAsync(path, root => root["unknown_reasons"] = new JsonObject { ["x"] = null }); break;
        }
        _time.Advance(TimeSpan.FromHours(1));

        var second = await NewService().GetCurrentAsync();

        Assert.True(second.Regenerated);
        Assert.Equal("corrupt", second.PreviousStatus);
        Assert.Null(second.PreviousFingerprint);
        Assert.Equal(first.Profile.Fingerprint, second.Profile.Fingerprint);
        Assert.Equal("persisted", second.PersistenceStatus);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal(second.Profile.GeneratedAt, document.RootElement.GetProperty("generated_at").GetString());
    }

    [Fact]
    public async Task The_stored_file_is_snake_case_json_and_leaves_no_temporary_file()
    {
        await NewService().GetCurrentAsync();

        var path = Paths.HardwareProfilePath;
        Assert.Equal("hardware_profile.json", Path.GetFileName(path));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal("rz.data.hardware_profile", document.RootElement.GetProperty("contract").GetString());
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public async Task A_failed_write_is_reported_without_throwing()
    {
        Directory.CreateDirectory(Paths.HardwareProfilePath); // a directory where the file should go: the move must fail

        var result = await NewService().GetCurrentAsync();

        Assert.True(result.Regenerated);
        Assert.Equal("persistence_unavailable", result.PersistenceStatus);
        Assert.False(File.Exists(Paths.HardwareProfilePath + ".tmp"));
    }

    [Fact]
    public async Task More_than_eight_gpus_are_capped_deterministically_and_flagged()
    {
        _probe.Adapters = Adapters(Enumerable.Range(0, 12).Reverse().Select(i => new DisplayAdapterInfo($"GPU {i:00}", "1.0", 1000)).ToArray());

        var profile = (await NewService().GetCurrentAsync()).Profile;

        Assert.Equal(8, profile.Gpus.Count);
        Assert.Equal(Enumerable.Range(0, 8).Select(i => $"GPU {i:00}"), profile.Gpus.Select(x => x.Model));
        Assert.Equal("gpu_list_truncated", profile.UnknownReasons["gpus"]);
    }

    [Fact]
    public async Task Strings_are_stripped_of_control_characters_and_capped()
    {
        _probe.Adapters = Adapters(new DisplayAdapterInfo("Bad\u0000\u001b[31mName\r\n" + new string('x', 300), "9.9\t9", 5));
        _probe.Cpu = HardwareProbeResult<string>.Success("  CPU\u0007 " + new string('y', 500));

        var profile = (await NewService().GetCurrentAsync()).Profile;

        var gpu = Assert.Single(profile.Gpus);
        Assert.DoesNotContain(gpu.Model, char.IsControl);
        Assert.StartsWith("Bad[31mNamexxx", gpu.Model);
        Assert.True(gpu.Model.Length <= 128);
        Assert.Equal("9.99", gpu.DriverVersion);
        Assert.DoesNotContain(profile.Cpu.Model, char.IsControl);
        Assert.True(profile.Cpu.Model.Length <= 128);
    }

    [Fact]
    public async Task Blank_adapter_text_is_UNKNOWN_and_fully_empty_adapters_are_ignored()
    {
        _probe.Adapters = Adapters(new DisplayAdapterInfo("  ", "\t", null), new DisplayAdapterInfo("Real GPU", "  ", 7));

        var profile = (await NewService().GetCurrentAsync()).Profile;

        var gpu = Assert.Single(profile.Gpus);
        Assert.Equal(("Real GPU", "UNKNOWN", "7"), (gpu.Model, gpu.DriverVersion, gpu.VramBytes));
        Assert.Equal("gpu_driver_unavailable", profile.UnknownReasons["gpus[0].driver_version"]);
    }

    [Fact]
    public async Task Concurrent_calls_regenerate_exactly_once()
    {
        var service = NewService();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => service.GetCurrentAsync()));

        Assert.Single(results, x => x.Regenerated);
        Assert.Single(results.Select(x => x.Profile.GeneratedAt).Distinct());
    }

    [Fact]
    public async Task The_system_host_profile_leaks_no_machine_or_user_name()
    {
        var service = new HardwareProfileService(new NullHardwareProbe(), new SystemHardwareProfileHost(), Paths, _time);

        var result = await service.GetCurrentAsync();

        var json = JsonSerializer.Serialize(result, RyzhukJson.Options) + await File.ReadAllTextAsync(Paths.HardwareProfilePath);
        foreach (var canary in new[] { Environment.MachineName, Environment.UserName }.Where(x => x.Length >= 5))
            Assert.DoesNotContain(canary, json, StringComparison.OrdinalIgnoreCase);
        Assert.All(result.Profile.Disks, disk => Assert.DoesNotContain(disk.Id, c => c is '/' or '\\' or ':'));
        Assert.True(int.Parse(result.Profile.Cpu.LogicalProcessors, System.Globalization.CultureInfo.InvariantCulture) > 0);
    }

    [Fact]
    public async Task The_fingerprint_function_is_deterministic_and_ignores_generated_at_and_reasons()
    {
        var profile = (await NewService().GetCurrentAsync()).Profile;

        var changed = profile with
        {
            GeneratedAt = "1999-01-01T00:00:00.0000000Z",
            UnknownReasons = new Dictionary<string, string> { ["x"] = "y" }
        };

        Assert.Equal(HardwareProfileFingerprint.Compute(profile), HardwareProfileFingerprint.Compute(changed));
        Assert.Equal(profile.Fingerprint, HardwareProfileFingerprint.Compute(profile));
    }

    private static async Task NullOutAsync(string path, Action<JsonNode> edit)
    {
        var root = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        edit(root);
        await File.WriteAllTextAsync(path, root.ToJsonString());
    }

    private static IReadOnlyList<DisplayAdapterInfo> AdapterList(params DisplayAdapterInfo[] adapters) => adapters;

    private static HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> Adapters(params DisplayAdapterInfo[] adapters) =>
        HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>>.Success(AdapterList(adapters));

    private static void AssertAllLeavesAreStrings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) AssertAllLeavesAreStrings(property.Value);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) AssertAllLeavesAreStrings(item);
                break;
            default:
                Assert.Equal(JsonValueKind.String, element.ValueKind);
                break;
        }
    }

    private sealed class ProfileComparer : IEqualityComparer<HardwareProfile>
    {
        public static readonly ProfileComparer Instance = new();

        public bool Equals(HardwareProfile? x, HardwareProfile? y) =>
            JsonSerializer.Serialize(x, RyzhukJson.Options) == JsonSerializer.Serialize(y, RyzhukJson.Options);

        public int GetHashCode(HardwareProfile obj) => obj.Fingerprint.GetHashCode(StringComparison.Ordinal);
    }

    private sealed class FakeProbe : IHardwareProbe
    {
        public HardwareProbeResult<ulong> Memory { get; set; } = HardwareProbeResult<ulong>.Success(34359738368);

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> Adapters { get; set; } =
            HardwareProfileTests.Adapters(new DisplayAdapterInfo("Test GPU", "31.0.1", 12884901888));

        public HardwareProbeResult<string> Cpu { get; set; } = HardwareProbeResult<string>.Success("Test CPU 9000");

        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => Memory;

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() => Adapters;

        public HardwareProbeResult<string> GetCpuModel() => Cpu;
    }

    private sealed class ThrowingProbe : IHardwareProbe
    {
        public HardwareProbeResult<ulong> GetPhysicalMemoryBytes() => throw new InvalidOperationException("boom");

        public HardwareProbeResult<IReadOnlyList<DisplayAdapterInfo>> GetDisplayAdapters() => throw new UnauthorizedAccessException("denied");

        public HardwareProbeResult<string> GetCpuModel() => throw new IOException("io");
    }

    private sealed class FakeHost : IHardwareProfileHost
    {
        public bool ThrowAll { get; set; }

        public string Os { get; set; } = "Test OS 1.0";

        public IReadOnlyList<FixedDiskInfo> Disks { get; set; } = [new FixedDiskInfo("c_", 1_000_000_000_000)];

        public HashSet<string> Tools { get; set; } = ["dotnet", "git"];

        public string OsDescription => Guard(Os);

        public string OsArchitecture => Guard("X64");

        public int LogicalProcessors => Guard(16);

        public string DotnetRuntimeVersion => Guard("10.0.1");

        public IReadOnlyList<FixedDiskInfo> GetFixedDisks() => Guard(Disks);

        public bool IsToolOnPath(string name) => Guard(Tools.Contains(name));

        private T Guard<T>(T value) => ThrowAll ? throw new InvalidOperationException("host failure") : value;
    }

    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
