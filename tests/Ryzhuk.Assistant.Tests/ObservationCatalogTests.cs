using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Observations;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// The observation catalog with fake seams: status and timestamps come only from what the seams report, a failing seam only
/// affects its own entries, and sources without an implementation are never active.
/// </summary>
public sealed class ObservationCatalogTests
{
    private static readonly DateTimeOffset ScanTime = new(2026, 10, 14, 8, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] FixedIds =
        ["desktop.windows", "browser.pages", "audio.microphone", "video.webcam", "screen.ocr", "events.inter_agent"];

    [Fact]
    public void Observed_inventory_makes_hardware_active_with_the_scan_time()
    {
        var report = Build(inventory: Snapshot(
            Observed("os.description", "RuntimeInformation"),
            Observed("hardware.physical_memory_bytes", "GlobalMemoryStatusEx"),
            Observed("hardware.gpu_models", "Registry display class"),
            Observed("hardware.driver_versions", "Registry display class")));

        var memory = Entry(report, "hardware.memory");
        var gpu = Entry(report, "hardware.gpu");
        Assert.Equal(ObservationStatus.Active, memory.Status);
        Assert.Equal(ScanTime, memory.LastObservedAt);
        Assert.Equal("GlobalMemoryStatusEx", memory.Source);
        Assert.Equal(ObservationStatus.Active, gpu.Status);
        Assert.Equal(ScanTime, gpu.LastObservedAt);
        Assert.Null(gpu.DetailReason);
    }

    [Fact]
    public void Unknown_inventory_values_are_unknown_or_partial_with_the_reason_and_no_timestamp()
    {
        var report = Build(inventory: Snapshot(
            Unknown("hardware.physical_memory_bytes", "physical_memory_provider_unavailable"),
            Observed("hardware.gpu_models", "Registry display class"),
            Unknown("hardware.driver_versions", "driver_registry_empty")));

        var memory = Entry(report, "hardware.memory");
        Assert.Equal(ObservationStatus.Unknown, memory.Status);
        Assert.Null(memory.LastObservedAt);
        Assert.Equal("physical_memory_provider_unavailable", memory.DetailReason);

        var gpu = Entry(report, "hardware.gpu");
        Assert.Equal(ObservationStatus.Partial, gpu.Status);
        Assert.Equal(ScanTime, gpu.LastObservedAt);
        Assert.Equal("driver_registry_empty", gpu.DetailReason);
    }

    [Fact]
    public void Inventory_never_scanned_is_not_active_and_has_no_timestamp()
    {
        var report = Build(inventory: null);

        foreach (var id in new[] { "system.runtime", "system.storage", "system.tools", "hardware.memory", "hardware.gpu" })
        {
            var entry = Entry(report, id);
            Assert.Equal(ObservationStatus.NotActive, entry.Status);
            Assert.Null(entry.LastObservedAt);
            Assert.Equal("mai_eseguito", entry.DetailReason);
        }
    }

    [Fact]
    public void A_degraded_event_log_is_reported_as_degraded_and_keeps_the_newest_event_time()
    {
        var newest = Now.AddMinutes(-3);

        var degraded = Entry(Build(events: new EventLogObservation(true, 4, newest)), "events.log");
        var healthy = Entry(Build(events: new EventLogObservation(false, 0, newest)), "events.log");
        var empty = Entry(Build(events: new EventLogObservation(false, 0, null)), "events.log");

        Assert.Equal(ObservationStatus.Degraded, degraded.Status);
        Assert.Equal(newest, degraded.LastObservedAt);
        Assert.Contains("eventi_non_salvati=4", degraded.Evidence, StringComparison.Ordinal);
        Assert.Equal(ObservationStatus.Active, healthy.Status);
        Assert.Equal(newest, healthy.LastObservedAt);
        Assert.Equal(ObservationStatus.Active, empty.Status);
        Assert.Null(empty.LastObservedAt);
        Assert.Equal("nessun_evento_ancora", empty.DetailReason);
        Assert.Null(healthy.DetailReason);
    }

    [Theory]
    [InlineData(ScanState.Completed, ObservationStatus.Active, true)]
    [InlineData(ScanState.Partial, ObservationStatus.Partial, true)]
    [InlineData(ScanState.Running, ObservationStatus.Partial, false)]
    [InlineData(ScanState.Failed, ObservationStatus.Degraded, false)]
    [InlineData(ScanState.Idle, ObservationStatus.NotActive, false)]
    public void Transcript_scan_state_maps_to_status_and_only_finished_scans_carry_a_time(ScanState state, ObservationStatus expected, bool hasTime)
    {
        var scan = new ScanStatus(state, ScanTime.AddMinutes(-1), ScanTime, 3, 1, 0, "free text that must not be copied");

        var entry = Entry(Build(activity: scan), "agents.activity");

        Assert.Equal(expected, entry.Status);
        Assert.Equal(hasTime ? ScanTime : null, entry.LastObservedAt);
        Assert.DoesNotContain("free text", entry.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Transcripts_never_scanned_are_not_active_without_a_timestamp()
    {
        var entry = Entry(Build(activity: null), "agents.activity");

        Assert.Equal(ObservationStatus.NotActive, entry.Status);
        Assert.Null(entry.LastObservedAt);
    }

    [Fact]
    public void A_finished_scan_without_a_finish_time_stays_without_a_timestamp()
    {
        var scan = new ScanStatus(ScanState.Completed, null, null, 1, 0, 0, null);

        Assert.Null(Entry(Build(activity: scan), "agents.activity").LastObservedAt);
    }

    [Fact]
    public void Coding_agent_probe_maps_availability_to_status()
    {
        static CodingAgentProbeResult Probe(CodingAgentAvailability first, CodingAgentAvailability second) =>
            new(ScanTime, [Status(CodingAgentProvider.ClaudeCode, first), Status(CodingAgentProvider.OpenAiCodex, second)]);

        var both = Entry(Build(agents: Probe(CodingAgentAvailability.Available, CodingAgentAvailability.Available)), "agents.coding_cli");
        var one = Entry(Build(agents: Probe(CodingAgentAvailability.Available, CodingAgentAvailability.Missing)), "agents.coding_cli");
        var none = Entry(Build(agents: Probe(CodingAgentAvailability.Missing, CodingAgentAvailability.AuthRequired)), "agents.coding_cli");
        var failed = Entry(Build(agents: Probe(CodingAgentAvailability.Error, CodingAgentAvailability.Error)), "agents.coding_cli");
        var never = Entry(Build(agents: null), "agents.coding_cli");

        Assert.Equal((ObservationStatus.Active, ScanTime), (both.Status, both.LastObservedAt));
        Assert.Equal((ObservationStatus.Partial, ScanTime), (one.Status, one.LastObservedAt));
        Assert.Equal((ObservationStatus.NotConnected, ScanTime), (none.Status, none.LastObservedAt));
        Assert.Equal(ObservationStatus.Degraded, failed.Status);
        Assert.Null(failed.LastObservedAt);
        Assert.Equal(ObservationStatus.NotActive, never.Status);
        Assert.Null(never.LastObservedAt);
    }

    [Fact]
    public void Self_assessment_reports_the_last_run_time_or_null()
    {
        var ran = Entry(Build(benchmarks: new BenchmarkRunObservation(ScanTime, 5, 5, BenchmarkStatus.Pass)), "self_assessment.benchmarks");
        var never = Entry(Build(benchmarks: null), "self_assessment.benchmarks");

        Assert.Equal((ObservationStatus.Active, ScanTime), (ran.Status, ran.LastObservedAt));
        Assert.Equal(ObservationStatus.NotActive, never.Status);
        Assert.Null(never.LastObservedAt);
    }

    [Theory]
    [InlineData(BenchmarkStatus.Pass, ObservationStatus.Active, null)]
    [InlineData(BenchmarkStatus.Fail, ObservationStatus.Degraded, "esito_fallito")]
    [InlineData(BenchmarkStatus.Inconclusive, ObservationStatus.Partial, "esito_non_conclusivo")]
    [InlineData(BenchmarkStatus.Blocked, ObservationStatus.Partial, "esito_bloccato")]
    [InlineData(BenchmarkStatus.Regression, ObservationStatus.Partial, "esito_regressione")]
    public void Self_assessment_is_active_only_when_the_last_run_passed(BenchmarkStatus overall, ObservationStatus expected, string? reason)
    {
        var entry = Entry(Build(benchmarks: new BenchmarkRunObservation(ScanTime, 3, 5, overall)), "self_assessment.benchmarks");

        Assert.Equal(expected, entry.Status);
        Assert.Equal(reason, entry.DetailReason);
        Assert.Equal(ScanTime, entry.LastObservedAt);
    }

    [Fact]
    public void A_failing_seam_makes_only_its_own_entries_unknown_and_the_catalog_still_lists_everything()
    {
        var baseline = Build().Sources.Select(static s => s.Id).ToArray();
        var catalog = new ObservationCatalog(
            new Inventory(null) { Failure = new IOException(@"C:\Users\secret\inventory.json") },
            new Agents(null) { Failure = new InvalidOperationException("boom") },
            new Events(new EventLogObservation(false, 0, ScanTime)) { Failure = new UnauthorizedAccessException() },
            new Activity(null) { Failure = new InvalidOperationException("boom") },
            new Bench(null) { Failure = new InvalidOperationException("boom") },
            new FixedClock(Now));

        var report = catalog.Build();

        Assert.Equal(baseline.Order(), report.Sources.Select(static s => s.Id).Order());
        foreach (var id in new[] { "system.runtime", "system.storage", "system.tools", "hardware.memory", "hardware.gpu",
                     "agents.coding_cli", "agents.activity", "events.log", "self_assessment.benchmarks" })
        {
            var entry = Entry(report, id);
            Assert.Equal(ObservationStatus.Unknown, entry.Status);
            Assert.Null(entry.LastObservedAt);
            Assert.Equal("lettura_non_riuscita", entry.DetailReason);
            Assert.DoesNotContain("secret", entry.Evidence + entry.DetailReason, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(FixedIds, id => Assert.NotEqual(ObservationStatus.Unknown, Entry(report, id).Status));
    }

    [Fact]
    public void One_failing_seam_does_not_change_the_other_entries()
    {
        var report = new ObservationCatalog(
            new Inventory(Snapshot(Observed("os.description", "RuntimeInformation"))),
            new Agents(null) { Failure = new InvalidOperationException("boom") },
            new Events(new EventLogObservation(false, 0, ScanTime)),
            new Activity(null),
            new Bench(null),
            new FixedClock(Now)).Build();

        Assert.Equal(ObservationStatus.Unknown, Entry(report, "agents.coding_cli").Status);
        Assert.Equal(ObservationStatus.Active, Entry(report, "system.runtime").Status);
        Assert.Equal(ObservationStatus.Active, Entry(report, "events.log").Status);
    }

    [Fact]
    public void Sources_without_an_implementation_are_never_active_and_need_explicit_consent()
    {
        // Every seam reports the best possible state: the fixed entries must not change.
        var report = Build(
            inventory: Snapshot(Observed("hardware.physical_memory_bytes", "GlobalMemoryStatusEx")),
            agents: new CodingAgentProbeResult(ScanTime, [Status(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available)]),
            activity: new ScanStatus(ScanState.Completed, ScanTime, ScanTime, 1, 0, 0, null),
            events: new EventLogObservation(false, 0, ScanTime),
            benchmarks: new BenchmarkRunObservation(ScanTime, 1, 1, BenchmarkStatus.Pass));

        Assert.All(FixedIds, id =>
        {
            var entry = Entry(report, id);
            Assert.True(entry.Status is ObservationStatus.NotConnected or ObservationStatus.NotActive, $"{id} was {entry.Status}");
            Assert.Equal(ObservationAuthorization.ExplicitConsentRequired, entry.Authorization);
            Assert.Null(entry.LastObservedAt);
        });
    }

    [Fact]
    public void No_entry_has_a_timestamp_unless_a_seam_provided_one()
    {
        var report = Build(
            inventory: new EnvironmentInventorySnapshot("id", ScanTime, "os", "x64", [], "coverage"),
            agents: null,
            activity: null,
            events: new EventLogObservation(false, 0, null),
            benchmarks: null);

        Assert.All(report.Sources, entry => Assert.Null(entry.LastObservedAt));
    }

    [Fact]
    public void Entries_are_ordered_by_category_then_name_with_unique_ids_and_italian_texts()
    {
        var report = Build();

        var expected = report.Sources
            .OrderBy(static s => s.Category)
            .ThenBy(static s => s.NameIt, StringComparer.OrdinalIgnoreCase)
            .Select(static s => s.Id)
            .ToArray();
        Assert.Equal(expected, report.Sources.Select(static s => s.Id));
        Assert.Equal(report.Sources.Count, report.Sources.Select(static s => s.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Now, report.GeneratedAt);
        Assert.All(report.Sources, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.NameIt));
            Assert.False(string.IsNullOrWhiteSpace(entry.ExplanationIt));
            Assert.False(string.IsNullOrWhiteSpace(entry.CoverageIt));
            Assert.False(string.IsNullOrWhiteSpace(entry.Source));
            Assert.False(string.IsNullOrWhiteSpace(entry.Evidence));
        });
        Assert.Contains(report.Sources, static s => s.Category == ObservationCategory.Hardware);
        Assert.Contains(report.Sources, static s => s.Category == ObservationCategory.Screen);
    }

    [Fact]
    public void Real_event_log_seam_reports_degraded_and_the_newest_event_from_memory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "rz-observation-" + Guid.NewGuid().ToString("n"));
        // The events "directory" is a regular file: every write fails with an IOException and the store becomes degraded.
        File.WriteAllText(directory, "not a directory");
        try
        {
            var redactor = SecretRedactor.FromJson("""{"patterns":[{"name":"never","regex":"ZZZ_NEVER_MATCHES"}]}""");
            var store = new EventLogStore(directory, redactor);
            var bus = new AssistantEventBus(store);
            var seam = new EventLogObservationSource(store, bus);

            Assert.Null(seam.Read().NewestEventAt);

            bus.Publish(bus.BuildEnvelope("rz.test.one", "s", new { }, ActorType.System, "ryzhuk-assistant", EventVisibility.Owner, EventRisk.Low, "c1"));
            var state = seam.Read();

            Assert.True(state.IsDegraded);
            Assert.NotNull(state.NewestEventAt);
            var entry = Entry(Build(events: state), "events.log");
            Assert.Equal(ObservationStatus.Degraded, entry.Status);
        }
        finally
        {
            File.Delete(directory);
        }
    }

    [Fact]
    public async Task Services_expose_the_last_result_only_after_a_real_run()
    {
        var adapter = new ProbeAdapter(new CodingAgentProviderStatus(CodingAgentProvider.ClaudeCode, CodingAgentAvailability.Available, "1.0"));
        var service = new CodingAgentStatusService([adapter], new FixedClock(Now));
        Assert.Null(service.LastProbe);

        await service.GetStatusesAsync();

        Assert.Equal(Now, service.LastProbe!.CheckedAt);
        Assert.Equal(CodingAgentAvailability.Available, Assert.Single(service.LastProbe.Statuses).Availability);

        var runner = new SelfAssessmentRunner([]);
        Assert.Null(runner.LastReport);
        var report = await runner.RunAllAsync();
        Assert.Same(report, runner.LastReport);

        var inventory = new EnvironmentInventoryService(new StaticSource());
        Assert.Null(inventory.LastScan);
        var scan = await inventory.ScanAsync();
        Assert.Same(scan.Current, inventory.LastScan);
    }

    private static ObservationReport Build(
        EnvironmentInventorySnapshot? inventory = null,
        CodingAgentProbeResult? agents = null,
        ScanStatus? activity = null,
        EventLogObservation? events = null,
        BenchmarkRunObservation? benchmarks = null) =>
        new ObservationCatalog(
            new Inventory(inventory),
            new Agents(agents),
            new Events(events ?? new EventLogObservation(false, 0, null)),
            new Activity(activity),
            new Bench(benchmarks),
            new FixedClock(Now)).Build();

    private static ObservationSource Entry(ObservationReport report, string id) => Assert.Single(report.Sources, s => s.Id == id);

    private static EnvironmentInventorySnapshot Snapshot(params EnvironmentInventoryValue[] values) =>
        new("snapshot", ScanTime, "test-os", "x64", values, "test coverage");

    private static EnvironmentInventoryValue Observed(string key, string source) => new(key, "value", InventoryValueState.Observed, source);

    private static EnvironmentInventoryValue Unknown(string key, string reason) => new(key, null, InventoryValueState.Unknown, reason);

    private static CodingAgentProviderStatus Status(CodingAgentProvider provider, CodingAgentAvailability availability) => new(provider, availability);

    private sealed class Inventory(EnvironmentInventorySnapshot? value) : IInventoryObservationSource
    {
        public Exception? Failure { get; init; }

        public EnvironmentInventorySnapshot? GetLastSnapshot() => Failure is null ? value : throw Failure;
    }

    private sealed class Agents(CodingAgentProbeResult? value) : ICodingAgentObservationSource
    {
        public Exception? Failure { get; init; }

        public CodingAgentProbeResult? GetLastProbe() => Failure is null ? value : throw Failure;
    }

    private sealed class Events(EventLogObservation value) : IEventLogObservationSource
    {
        public Exception? Failure { get; init; }

        public EventLogObservation Read() => Failure is null ? value : throw Failure;
    }

    private sealed class Activity(ScanStatus? value) : IAgentActivityObservationSource
    {
        public Exception? Failure { get; init; }

        public ScanStatus? GetLastScan() => Failure is null ? value : throw Failure;
    }

    private sealed class Bench(BenchmarkRunObservation? value) : IBenchmarkObservationSource
    {
        public Exception? Failure { get; init; }

        public BenchmarkRunObservation? GetLastRun() => Failure is null ? value : throw Failure;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StaticSource : IEnvironmentInventorySource
    {
        public Task<IReadOnlyList<EnvironmentInventoryValue>> CollectAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EnvironmentInventoryValue>>([Observed("os.description", "RuntimeInformation")]);
    }

    private sealed class ProbeAdapter(CodingAgentProviderStatus status) : ICodingAgentProviderAdapter
    {
        public CodingAgentProvider Provider => status.Provider;

        public Task<CodingAgentProviderStatus> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult(status);

        public Task<CodingAgentTaskResult> RunTaskAsync(CodingAgentTaskRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
