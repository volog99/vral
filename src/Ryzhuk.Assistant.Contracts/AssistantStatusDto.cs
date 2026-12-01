namespace Ryzhuk.Assistant.Contracts;

/// <summary>AssistantStatus (OpenAPI, GET /status). Stato iniziale: state=offline prima di /start.</summary>
public sealed record AssistantStatusDto
{
    public required AssistantState State { get; init; }

    public required AutonomyMode AutonomyMode { get; init; }

    public string? PrimaryModel { get; init; }

    public int? ActiveTools { get; init; }

    public int? ActiveTasks { get; init; }

    /// <summary>D7: Ryzhuk OS spento -&gt; degrado di funzione, mai errore bloccante.</summary>
    public bool? RyzhukOsReachable { get; init; }

    /// <summary>TASK-019c: negotiated protocol toward Ryzhuk OS (mode + whether the endpoint is loopback). No token, no URL.</summary>
    public RyzhukOsProtocolStatusDto? RyzhukOsProtocol { get; init; }

    /// <summary>T-015 requisito A.2: stato della replica dell'audit verso Ryzhuk OS (in coda, ultimo invio, ultimo errore).</summary>
    public AuditReplicaStatusDto? AuditReplica { get; init; }

    /// <summary>TASK-013b: health of the persistent event log, so lost or degraded I/O is visible to the owner.</summary>
    public EventLogStatusDto? EventLog { get; init; }

    /// <summary>TASK-032b: reasons (forced_by_owner, repeated_crash, invalid_config) of an automatic or forced start in recovery safe mode; absent in a normal run or once the owner left safe mode.</summary>
    public IReadOnlyList<string>? SafeModeReason { get; init; }
}

/// <summary>
/// Protocol state toward Ryzhuk OS in GET /status (<c>ryzhuk_os_protocol</c>). <see cref="Mode"/> is one of
/// <c>legacy</c>, <c>signed_1_2_capable</c>, <c>insecure</c>, <c>unsupported</c>. Never carries the peer token or the URL.
/// </summary>
public sealed record RyzhukOsProtocolStatusDto
{
    public required string Mode { get; init; }

    public required bool Loopback { get; init; }
}

/// <summary>Persistent event log counters exposed in GET /status (<c>event_log</c>). No event data, only counters.</summary>
public sealed record EventLogStatusDto
{
    /// <summary>True when the last write to the event log failed; cleared by the next successful write.</summary>
    public required bool Degraded { get; init; }

    /// <summary>Events that were not persisted (I/O failure, size cap, redaction failure) since the process started.</summary>
    public required long DroppedEvents { get; init; }
}
