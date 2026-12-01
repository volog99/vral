using Ryzhuk.Assistant.Core.AgentActivity;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.CodingAgents;

namespace Ryzhuk.Assistant.Core.Observations;

// Small read-only seams between the catalog and the services it reports on. None of them runs a probe, a scan or a process:
// they only return what the service already knows. A seam that throws makes the affected entries Unknown, never the catalog fail.

/// <summary>The most recent environment inventory scan of this process, or null when none ran yet.</summary>
public interface IInventoryObservationSource
{
    EnvironmentInventorySnapshot? GetLastSnapshot();
}

/// <summary>The most recent coding-agent CLI probe of this process, or null when none ran yet.</summary>
public interface ICodingAgentObservationSource
{
    CodingAgentProbeResult? GetLastProbe();
}

/// <summary>State of the persistent event log: the degraded flag and the time of the newest event, if any.</summary>
public interface IEventLogObservationSource
{
    EventLogObservation Read();
}

/// <summary>The latest transcript scan status, or null when no scan was ever recorded.</summary>
public interface IAgentActivityObservationSource
{
    ScanStatus? GetLastScan();
}

/// <summary>The most recent self-assessment run of this process, or null when none ran yet.</summary>
public interface IBenchmarkObservationSource
{
    BenchmarkRunObservation? GetLastRun();
}

/// <param name="IsDegraded">Events were dropped or the log could not be read since the process started.</param>
/// <param name="DroppedCount">Events that could not be persisted.</param>
/// <param name="NewestEventAt">Time of the newest known event; null when there is none or it cannot be read.</param>
public sealed record EventLogObservation(bool IsDegraded, long DroppedCount, DateTimeOffset? NewestEventAt);

public sealed record BenchmarkRunObservation(DateTimeOffset CompletedAt, int PassCount, int TotalCount, BenchmarkStatus OverallStatus);
