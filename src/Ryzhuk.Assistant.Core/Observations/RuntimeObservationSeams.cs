using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents;
using Ryzhuk.Assistant.Core.Runtime;

namespace Ryzhuk.Assistant.Core.Observations;

// Production seams: each one only reads what the wrapped service already holds in memory (or its own persisted status).

public sealed class InventoryObservationSource(EnvironmentInventoryService service) : IInventoryObservationSource
{
    public EnvironmentInventorySnapshot? GetLastSnapshot() => service.LastScan;
}

public sealed class CodingAgentObservationSource(CodingAgentStatusService service) : ICodingAgentObservationSource
{
    public CodingAgentProbeResult? GetLastProbe() => service.LastProbe;
}

public sealed class AgentActivityObservationSource(IAgentActivityStore store) : IAgentActivityObservationSource
{
    public ScanStatus? GetLastScan() => store.GetLastScanStatus();
}

public sealed class BenchmarkObservationSource(SelfAssessmentRunner runner) : IBenchmarkObservationSource
{
    public BenchmarkRunObservation? GetLastRun() =>
        runner.LastReport is { } report
            ? new BenchmarkRunObservation(report.CompletedAtUtc, report.PassCount, report.Results.Count, report.OverallStatus)
            : null;
}

/// <summary>
/// The newest event time comes from the in-memory history first; the persistent log is read (one event) only when memory is empty,
/// e.g. right after a restart.
/// </summary>
public sealed class EventLogObservationSource(EventLogStore store, AssistantEventBus bus) : IEventLogObservationSource
{
    public EventLogObservation Read()
    {
        var newest = bus.GetRecent(1).LastOrDefault() ?? store.Query(new EventQuery { Limit = 1 }).LastOrDefault();
        DateTimeOffset? at = newest is not null && EventQuery.TryParseTime(newest.Time, out var parsed) ? parsed : null;
        return new EventLogObservation(store.IsDegraded, store.DroppedCount, at);
    }
}
