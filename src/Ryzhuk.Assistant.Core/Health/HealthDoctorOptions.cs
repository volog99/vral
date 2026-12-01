using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Backup;
using Ryzhuk.Assistant.Core.Benchmarks;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Diagnostics;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Health;

/// <summary>Where the doctor runs: <see cref="Cli"/> (no service of ours is running) or <see cref="Service"/> (inside the running host).</summary>
public enum HealthRunMode
{
    Cli,
    Service,
}

/// <summary>What a probe of the configured port found.</summary>
public enum PortState
{
    /// <summary>Nobody listens: the service can bind it.</summary>
    Free,

    /// <summary>Another Ryzhuk Assistant instance answers on it.</summary>
    InUseByAssistant,

    /// <summary>Something else holds the port.</summary>
    InUseByOther,

    /// <summary>The system refuses to let this user bind it (reserved range or policy), even though nobody listens.</summary>
    Forbidden,
}

/// <summary>
/// Everything <see cref="HealthDoctor"/> reads, with the real, read-only implementations as defaults. Tests replace the
/// probe delegates with fakes; no probe may modify state (the data-directory write test uses a temporary file it deletes).
/// </summary>
public sealed class HealthDoctorOptions
{
    /// <summary>Default upper bound of a single check.</summary>
    public static readonly TimeSpan DefaultCheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Default upper bound of the whole run.</summary>
    public static readonly TimeSpan DefaultTotalTimeout = TimeSpan.FromSeconds(15);

    public required string DataRoot { get; init; }

    public required string OwnerTokenPath { get; init; }

    public required string EventsDirectory { get; init; }

    public required string DatabasePath { get; init; }

    /// <summary>The effective port the service listens on (or would listen on).</summary>
    public int Port { get; init; }

    /// <summary>Raw value of RYZHUK_ASSISTANT_PORT, to tell an unusable setting from the default.</summary>
    public string? RawPortSetting { get; init; }

    public HealthRunMode Mode { get; init; } = HealthRunMode.Cli;

    public TimeSpan CheckTimeout { get; init; } = DefaultCheckTimeout;

    public TimeSpan TotalTimeout { get; init; } = DefaultTotalTimeout;

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Runs the <see cref="CheckTimeout"/> and <see cref="TotalTimeout"/> timers: the system timer, a test seam to fire a budget on cue.</summary>
    public TimeProvider BudgetTimers { get; init; } = TimeProvider.System;

    /// <summary>The existing inventory source: tool presence is read from it, never probed a second time.</summary>
    public IEnvironmentInventorySource Inventory { get; init; } = new RuntimeEnvironmentInventorySource();

    /// <summary>True when <c>docker info</c> reports a reachable Linux engine. The reason text is deliberately dropped.</summary>
    public Func<bool> DockerProbe { get; init; } = static () => DockerAvailability.IsAvailable(out _);

    public Func<int, CancellationToken, Task<PortState>> PortProbe { get; init; } = HealthProbes.ProbePortAsync;

    /// <summary>True when the emergency stop is engaged, false when it is not, null when nothing is recorded yet.</summary>
    public Func<bool?>? EmergencyStopProbe { get; init; }

    /// <summary>Live event-log state of the running service (not available from the CLI).</summary>
    public Func<(bool Degraded, long DroppedEvents)>? EventLogLiveProbe { get; init; }

    /// <summary>Reasons (labels) of the recovery safe mode this run is in (TASK-032b); empty = normal run, null = not knowable here (the CLI).</summary>
    public Func<IReadOnlyList<string>>? RecoveryProbe { get; init; }

    /// <summary>Counters of errors the background code swallowed on purpose (STAB6); null = not knowable here (the CLI).</summary>
    public Func<(BackgroundErrorSnapshot AuditGaps, BackgroundErrorSnapshot SendLoops)>? BackgroundErrorsProbe { get; init; }

    /// <summary>True when the copy of an invalid stored configuration could not be written (TASK-032b review); null = unknown/not applicable.</summary>
    public Func<bool>? RecoveryCopyFailedProbe { get; init; }

    /// <summary>When the last backup completed (UTC); null while no backup record exists.</summary>
    public Func<DateTimeOffset?> LastBackupProbe { get; init; } = static () => null;

    /// <summary>Runs the audit ledger verification (HEALTH2); null = not available here (the CLI must not construct the ledger, which writes keys).</summary>
    public Func<AuditVerifyResult>? AuditVerifyProbe { get; init; }

    /// <summary>True while the external audit anchor is behind the log (AUDITANCHOR1 <c>AuditLedger.AnchorLagging</c>, HEALTH2B); null = not knowable here (the CLI).</summary>
    public Func<bool>? AuditAnchorLaggingProbe { get; init; }

    /// <summary>SQLite files to check with <c>PRAGMA quick_check</c>; null = the assistant's own files below <see cref="DataRoot"/>. Missing files are skipped.</summary>
    public IReadOnlyList<string>? SqliteDatabasePaths { get; init; }

    /// <summary>Approvals and missions waiting for the owner, with their start time; null = read them read-only from <see cref="DatabasePath"/>.</summary>
    public Func<IReadOnlyList<WaitingItem>>? WaitingApprovalsProbe { get; init; }

    /// <summary>Options for the CLI: paths derived from the data root without touching the disk.</summary>
    public static HealthDoctorOptions ForCli(string dataRoot, int port, string? rawPortSetting)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        var databasePath = Path.Combine(dataRoot, AssistantDataPaths.DatabaseFileName);
        return new HealthDoctorOptions
        {
            DataRoot = dataRoot,
            OwnerTokenPath = Path.Combine(dataRoot, AssistantDataPaths.OwnerTokenFileName),
            EventsDirectory = Path.Combine(dataRoot, AssistantDataPaths.EventsDirectoryName),
            DatabasePath = databasePath,
            Port = port,
            RawPortSetting = rawPortSetting,
            Mode = HealthRunMode.Cli,
            EmergencyStopProbe = () => HealthProbes.ReadEmergencyStop(databasePath),
            LastBackupProbe = () => BackupRecordStore.ReadLastCompletedUtc(dataRoot),
        };
    }
}
