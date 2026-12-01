using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Ryzhuk.Assistant.Core.Missions;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Recovery;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Snapshots;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Runtime;

public sealed record LifecycleResult(PolicyDecision? Decision, bool Conflict, string? ConflictReason = null, string? ApprovalId = null);

public sealed record ConfigPatchResult(PolicyDecision? Decision, ConfigDto? UpdatedConfig, string? ValidationError = null, string? ApprovalId = null, string? ErrorCode = null);

public enum PolicyRollbackStatus
{
    /// <summary>The patch went through PatchConfig: see <see cref="PolicyRollbackResult.Patch"/> (applied, queued for approval, or denied).</summary>
    Patched,
    NotFound,
    EmergencyRefused,
    NoChange,
}

public sealed record PolicyRollbackResult(PolicyRollbackStatus Status, ConfigPatchResult? Patch = null);

/// <summary>
/// Orchestratore del servizio: stato runtime, configurazione, motore di regole,
/// audit e stream eventi. Un'istanza per processo (Kestrel ascolta solo su
/// 127.0.0.1, un solo Assistant Service per proprietario).
/// </summary>
public sealed class AssistantService : IPermissionPolicy, IDisposable
{
    private const string LifecycleActionKind = "assistant.lifecycle";
    private const string LifecycleResourcePrefix = "lifecycle:";

    private enum LifecycleAction
    {
        Start,
        Pause,
        Resume,
        Stop,
    }

    /// <summary>Serialized into the approval queue: what to run, for which origin, under which correlation id.</summary>
    private sealed record PendingLifecycle(string Action, ActionOrigin Origin, string CorrelationId);


    private readonly AuditLedger _audit;
    private readonly SqliteAssistantStore _store;
    private readonly AssistantEventBus _events;
    private readonly Registries.ModelRegistry _models;
    private readonly Registries.ToolRegistry _tools;
    private readonly ApprovalsService _approvals;
    private readonly RunningProcessRegistry _processes;
    private readonly RyzhukOsReachabilityTracker _ryzhukOsReachability;
    private readonly AuditReplicationService _auditReplication;
    private readonly CodingTaskCancellationRegistry _codingTaskCancellation;
    private readonly EventLogStore _eventLog;
    private readonly RecoveryController? _recovery;
    private readonly Lock _lock = new();

    // SECFIX1 (audit F1): the persisted autonomy mode is the ONLY source of truth for the emergency stop. This flag is a mirror that only
    // MirrorEmergencyStop() drives (every place that assigns _config, and the end of the constructor), so it cannot diverge from the mode.
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly MissionService _missions;

    private readonly ILogger<AssistantService>? _logger;

    // DEC-054: the audit records and events of ENTERING the emergency stop run here, after the stop has taken effect, one batch after
    // the other. Anything that must come after them in the ledger (the resume) waits for this queue before it writes.
    private readonly SerialWorkQueue _deferredStopWrites;
    private static readonly TimeSpan DefaultDeferredStopWritesWait = TimeSpan.FromSeconds(30);
    private int _deferredStopWaiters;

    /// <summary>Test seam: how long an exit from the stop (and Dispose) waits for the deferred stop records. Production never sets it.</summary>
    internal TimeSpan DeferredStopWritesWait { get; set; } = DefaultDeferredStopWritesWait;

    /// <summary>Test seam: how many callers are inside the wait for the deferred stop records right now.</summary>
    internal int DeferredStopWaiters => Volatile.Read(ref _deferredStopWaiters);

    // Only the thread inside EnterEmergencyStopFirst (it holds _lock) ever sees this set: its audit/event writes are collected instead of run.
    [ThreadStatic]
    private static List<Action>? t_deferral;

    private AssistantState _state;
    private ConfigDto _config;

    /// <summary>
    /// Modalita' in vigore subito prima di un emergency_stop, per ripristinarla con
    /// /resume (o supervised se assente). Persistita in SQLite (RFC-008 §4.3): nessuna
    /// uscita da una modalita' dipende da stato non persistito, nemmeno dopo un
    /// riavvio del servizio mentre e' ancora in emergency_stop.
    /// </summary>
    private AutonomyMode? _preEmergencyMode;

    /// <summary>
    /// TASK-032b: set while this run is in recovery safe mode. <c>_config</c> then holds <see cref="AutonomyMode.SafeMode"/> while
    /// SQLite keeps this stored mode, so leaving safe mode (or the next start without a recovery reason) restores the owner's choice.
    /// Cleared the moment the autonomy mode changes by any committed configuration.
    /// </summary>
    private AutonomyMode? _recoveryStoredMode;
    private readonly IOwnerRuleSource? _ownerRules;

    public AssistantService(
        AuditLedger audit,
        SqliteAssistantStore store,
        AssistantEventBus events,
        Registries.ModelRegistry models,
        Registries.ToolRegistry tools,
        ApprovalsService approvals,
        RunningProcessRegistry processes,
        RyzhukOsReachabilityTracker ryzhukOsReachability,
        AuditReplicationService auditReplication,
        CodingTaskCancellationRegistry codingTaskCancellation,
        EventLogStore eventLog,
        CapabilityEmergencyStop emergencyStop,
        MissionService missions,
        ILogger<AssistantService>? logger = null,
        RecoveryController? recovery = null,
        IOwnerRuleSource? ownerRules = null)
    {
        _ownerRules = ownerRules;
        _emergencyStop = emergencyStop;
        _missions = missions;
        _logger = logger;
        _deferredStopWrites = new SerialWorkQueue(ex => _logger?.LogError("Emergency stop: a deferred audit or event write failed ({ExceptionType}); the stop stays in force", ex.GetType().Name));
        _recovery = recovery;
        _eventLog = eventLog;
        _codingTaskCancellation = codingTaskCancellation;
        _audit = audit;
        _store = store;
        _events = events;
        _models = models;
        _tools = tools;
        _approvals = approvals;
        _processes = processes;
        _ryzhukOsReachability = ryzhukOsReachability;
        _auditReplication = auditReplication;

        // T-016 requisito 6: PATCH /config (e /permissions, /policies che ci si appoggiano)
        // rientra nella coda persistita quando l'esito e' require_approval, invece del
        // segnaposto non persistito di T-013 (un Guid nuovo a ogni chiamata, mai
        // rieseguibile da /approvals/{id}/approve).
        approvals.RegisterHashProvider("config", _ => CanonicalJson.Sha256Hex(GetConfig()));
        approvals.RegisterIdentifiedHandler("config.patch", (approvalId, payloadJson, ct) =>
        {
            var patch = JsonSerializer.Deserialize<ConfigPatch>(payloadJson, RyzhukJson.Options)!;
            // Solo owner_command puo' approvare (ApprovalsEndpoints), ma l'origine non
            // attraversa ApproveAsync fino a qui: owner_command e' l'unica possibile.
            var applied = TryRunAfterDeferredStopWrites(
                () => PatchLeavesStop(patch),
                () =>
                {
                    ApplyConfigPatch(patch, ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli), Guid.NewGuid().ToString("n"), PolicyVersionSources.Approval, approvalId);
                    return true;
                },
                "approved_config_patch",
                out _);
            return Task.FromResult<object?>(applied ? GetConfig() : new { executed = false, reason = StopAuditPendingMessage });
        });

        // TASK-013c: lifecycle actions (start/pause/resume/stop) that need approval live in the same persisted queue.
        // Strict binding: the entry is claimed atomically before execution (at most once, replay = 409) and its hash
        // (action + runtime state + autonomy mode) must still match the current runtime at approval time.
        approvals.RegisterHashProvider("lifecycle", id => TryParseLifecycleBinding(LifecycleResourcePrefix + id, out var bound) ? LifecycleStateHash(bound.Action, bound.OriginType) : null, strict: true);
        approvals.RegisterBoundHandler(LifecycleActionKind, (resourceRef, payloadJson, _) => Task.FromResult(ExecuteApprovedLifecycle(resourceRef, payloadJson)));

        var persistedState = _store.LoadRuntimeState();
        _state = persistedState?.State ?? AssistantState.Offline;
        var mode = persistedState?.Mode ?? AutonomyMode.Supervised;
        _preEmergencyMode = persistedState?.PreEmergencyMode;

        var persistedConfigJson = _store.LoadConfigJson();
        var resolution = recovery?.ResolveConfig(persistedConfigJson);
        _config = LoadConfig(resolution is { ReplaceStored: true } ? resolution.ReplacementJson : persistedConfigJson, mode);
        if (mode == AutonomyMode.EmergencyStop && _config.AutonomyMode != AutonomyMode.EmergencyStop)
        {
            // The persisted runtime state is the truth about an emergency stop: it survives an invalid config row (the replacement carries
            // its own mode) and a config row that never got the stop written (ApplyEmergencyStopUnversioned persists it best effort).
            // pre_emergency_mode is kept for /resume.
            _config = _config with { AutonomyMode = AutonomyMode.EmergencyStop };
            _logger?.LogWarning("Persisted emergency_stop kept over the stored configuration");
        }

        if (resolution is { Reasons.Count: > 0 })
        {
            EnterRecoverySafeMode(resolution.Reasons);
        }

        // A persisted emergency_stop is in force from the first instant of this process (also in recovery: safe mode never replaces it).
        MirrorEmergencyStop();
    }

    /// <summary>Pauses idle draft/running missions when the stop engages (also called at host startup for a persisted stop). Best effort: a store failure must never undo the stop.</summary>
    public void PauseMissionsForEmergencyStop()
    {
        try
        {
            _missions.PauseAllForEmergencyStop(AuditOrDefer);
        }
        catch (Exception ex)
        {
            _logger?.LogError("Emergency stop: missions could not be paused ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>Runs an audit or event write now, or, while the emergency stop is being entered (DEC-054), collects it for the deferred queue.</summary>
    private static void AuditOrDefer(Action write)
    {
        if (t_deferral is { } collected)
        {
            collected.Add(write);
        }
        else
        {
            write();
        }
    }

    /// <summary>True when every audit and event write of an emergency-stop entry made before this call has run (false after <paramref name="timeout"/>).</summary>
    public bool WaitForDeferredStopWrites(TimeSpan timeout) => _deferredStopWrites.Wait(timeout);

    /// <summary>
    /// The ONE barrier for every exit from the emergency stop (DELETE, resume, PATCH /config out of the stop, the approved replays): the records
    /// of the stop it leaves must be in the ledger before the exit writes its own. Runs <paramref name="action"/> under <c>_lock</c>; when
    /// <paramref name="leavesStop"/> (also read under the lock) is true it first waits, OUTSIDE the lock, for the deferred queue and re-checks
    /// under the lock (a stop entered again meanwhile is waited for too). Fail closed: after <see cref="DeferredStopWritesWait"/> the exit is
    /// refused (false), the stop stays in force and the refusal is recorded behind the pending records.
    /// </summary>
    private bool TryRunAfterDeferredStopWrites<T>(Func<bool> leavesStop, Func<T> action, string exit, out T result)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            lock (_lock)
            {
                if (!leavesStop() || _deferredStopWrites.Wait(TimeSpan.Zero))
                {
                    result = action();
                    return true;
                }
            }

            var remaining = DeferredStopWritesWait - waited.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                _logger?.LogWarning("Emergency stop: the exit {Exit} was refused, deferred audit writes were still pending after {Seconds} s", exit, (int)DeferredStopWritesWait.TotalSeconds);
                _deferredStopWrites.Enqueue([() => _audit.Write("ryzhuk-assistant", "emergency_stop.leave_refused", "refused", reason: StopAuditPendingMessage, capability: "emergency_stop", autonomyMode: nameof(AutonomyMode.EmergencyStop), detail: "exit=" + exit)]);
                result = default!;
                return false;
            }

            Interlocked.Increment(ref _deferredStopWaiters);
            try
            {
                _deferredStopWrites.Wait(remaining);
            }
            finally
            {
                Interlocked.Decrement(ref _deferredStopWaiters);
            }
        }
    }

    /// <summary>True when applying <paramref name="patch"/> would move the assistant out of emergency_stop (read under <c>_lock</c>).</summary>
    private bool PatchLeavesStop(ConfigPatch patch) =>
        _config.AutonomyMode == AutonomyMode.EmergencyStop && patch.AutonomyMode.HasValue && patch.AutonomyMode.Value != AutonomyMode.EmergencyStop;

    /// <summary>Shutdown does not lose the records of a stop that was just entered (bounded wait).</summary>
    public void Dispose() => _deferredStopWrites.Wait(DeferredStopWritesWait);

    /// <summary>Makes the <see cref="CapabilityEmergencyStop"/> flag equal to "the autonomy mode is emergency_stop". Idempotent; the flag's own change event is silent when nothing changes.</summary>
    private void MirrorEmergencyStop()
    {
        if (_config.AutonomyMode == AutonomyMode.EmergencyStop)
        {
            _emergencyStop.Engage();
        }
        else
        {
            _emergencyStop.Reset();
        }
    }

    /// <summary>
    /// SECFIX1: POST /emergency-stop. Enters the stop through the same path as any mode change to emergency_stop (persisted mode and
    /// pre-emergency mode, policy version, autonomy history audit, process and coding-task kill, mission pause). A stop is never refused by
    /// the policy engine, whatever the origin: it can only make things safer. Idempotent (a second call keeps the original pre-emergency mode).
    /// DEC-054: the one exception to audit-first. The flag is set and the work stopped first; the audit records follow in a background queue.
    /// </summary>
    public void EngageEmergencyStop(ActionOrigin origin, string correlationId)
    {
        lock (_lock)
        {
            try
            {
                if (_config.AutonomyMode != AutonomyMode.EmergencyStop)
                {
                    ApplyConfigPatch(new ConfigPatch { AutonomyMode = AutonomyMode.EmergencyStop }, origin, correlationId, PolicyVersionSources.EmergencyStop);
                    PublishStatusEvent("rz.assistant.config_changed", origin, correlationId);
                }
            }
            finally
            {
                // Also when already stopped: the flag always follows the mode.
                MirrorEmergencyStop();
            }
        }
    }

    /// <summary>
    /// SECFIX1: DELETE /emergency-stop. Leaves the stop only through the <c>Resume</c> lifecycle (policy decision for the origin, restores the
    /// pre-emergency mode or supervised); never on its own. Not stopped = no-op (no decision, nothing touched, a paused service stays paused).
    /// </summary>
    public LifecycleResult LeaveEmergencyStop(ActionOrigin origin, string correlationId)
    {
        return TryRunAfterDeferredStopWrites(
            () => _config.AutonomyMode == AutonomyMode.EmergencyStop,
            () => _config.AutonomyMode == AutonomyMode.EmergencyStop
                ? RunLifecycleLocked(LifecycleAction.Resume, origin, correlationId)
                : new LifecycleResult(null, Conflict: false),
            "delete_emergency_stop",
            out var result)
            ? result
            : new LifecycleResult(null, Conflict: true, ConflictReason: StopAuditPendingMessage);
    }

    /// <summary>
    /// TASK-032b: this run starts in safe mode without touching the stored mode. emergency_stop is stronger and is never replaced
    /// (safe mode is read-only, emergency stop also kills processes and has its own owner-only exit).
    /// </summary>
    private void EnterRecoverySafeMode(IReadOnlyList<RecoveryReason> reasons)
    {
        if (_config.AutonomyMode == AutonomyMode.EmergencyStop)
        {
            _logger?.LogWarning("Recovery safe mode not applied: emergency_stop is active and stays in force");
            return;
        }

        _recoveryStoredMode = _config.AutonomyMode;
        _config = _config with { AutonomyMode = AutonomyMode.SafeMode };
        _recovery!.EnterSafeMode(reasons);
    }

    /// <summary>The configuration as it is persisted: while recovery safe mode is in force the owner's stored mode, never the temporary safe_mode.</summary>
    private ConfigDto PersistedForm(ConfigDto config) =>
        _recoveryStoredMode is { } stored ? config with { AutonomyMode = stored } : config;

    private AutonomyMode PersistedMode() => _recoveryStoredMode ?? _config.AutonomyMode;

    private ConfigDto LoadConfig(string? persistedConfigJson, AutonomyMode mode)
    {
        if (persistedConfigJson is null || JsonNode.Parse(persistedConfigJson) is not JsonObject node)
        {
            return DefaultConfig(mode);
        }

        // Presence is validated on the raw node and written back after binding, so a bad value can never fail the load nor
        // reach _config unvalidated. Absent (older file) is the default; anything that is not exactly one valid stored
        // label (invalid value, wrong type, case-variant duplicate keys, which the case-insensitive binder would
        // otherwise resolve to the last one) fails closed to the most conservative non-stop presence.
        var keys = node.Select(pair => pair.Key)
            .Where(key => string.Equals(key, "presence_mode", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var presence = PresenceModes.Default;
        if (keys.Count > 0
            && !(keys.Count == 1 && node[keys[0]] is JsonValue value && value.TryGetValue<string>(out var label) && PresenceModes.TryParse(label, out presence)))
        {
            presence = PresenceModes.FailClosed;
            _logger?.LogWarning("Persisted presence_mode is not a valid stored value; falling back to {Fallback}.", PresenceModes.Label(PresenceModes.FailClosed));
        }

        foreach (var key in keys)
        {
            node.Remove(key);
        }

        var config = node.Deserialize<ConfigDto>(RyzhukJson.Options) ?? DefaultConfig(mode);
        return config with { PresenceMode = PresenceModes.Label(presence) };
    }

    private static ConfigDto DefaultConfig(AutonomyMode mode) => new()
    {
        AutonomyMode = mode,
        Authority = AuthorityConfig.Default,
        Permissions = PermissionCatalog.Defaults,
    };

    public AssistantStatusDto GetStatus()
    {
        lock (_lock)
        {
            return new AssistantStatusDto
            {
                State = _state,
                AutonomyMode = _config.AutonomyMode,
                PrimaryModel = _models.PrimaryModelId(),
                ActiveTools = _tools.List().Count(t => t.State == PermissionToggle.On),
                ActiveTasks = 0,
                // T-015 (AS-3): stato reale dell'ultimo contatto con l'Adapter di Ryzhuk OS
                // (D7, degrado di funzione mai errore bloccante) e della coda di replica
                // dell'audit verso il suo registro firmato.
                RyzhukOsReachable = _ryzhukOsReachability.IsReachable,
                RyzhukOsProtocol = _ryzhukOsReachability.GetProtocolStatus(),
                AuditReplica = _auditReplication.GetStatus(),
                // TASK-013b: lost/degraded event-log I/O is visible, never silent.
                EventLog = new EventLogStatusDto { Degraded = _eventLog.IsDegraded, DroppedEvents = _eventLog.DroppedCount },
                // TASK-032b: why the host started in recovery safe mode (labels only); absent in a normal run.
                SafeModeReason = _recoveryStoredMode is null ? null : _recovery?.ActiveReasonLabels,
            };
        }
    }

    /// <summary>Effective configuration: presence_mode reads "emergency" while the autonomy mode is emergency_stop (the stored presence is untouched).</summary>
    public ConfigDto GetConfig()
    {
        lock (_lock)
        {
            return EffectiveConfig();
        }
    }

    /// <summary>The configuration exactly as stored (real presence, never "emergency"): what snapshots capture.</summary>
    public ConfigDto GetStoredConfig()
    {
        lock (_lock)
        {
            // Never the temporary recovery safe_mode: a snapshot restored later must not make it the stored mode.
            return PersistedForm(_config);
        }
    }

    private ConfigDto EffectiveConfig() =>
        _config.AutonomyMode == AutonomyMode.EmergencyStop ? _config with { PresenceMode = PresenceModes.Emergency } : _config;

    /// <summary>Stored presence; every path that sets <c>_config</c> normalizes it, the fallback is only defensive (fail closed).</summary>
    private PresenceMode StoredPresence() =>
        PresenceModes.TryParse(_config.PresenceMode, out var mode) ? mode : PresenceModes.FailClosed;

    public LifecycleResult Start(ActionOrigin origin, string correlationId) => RunLifecycle(LifecycleAction.Start, origin, correlationId);

    public LifecycleResult Pause(ActionOrigin origin, string correlationId) => RunLifecycle(LifecycleAction.Pause, origin, correlationId);

    /// <summary>
    /// Esce da paused (torna online) o da emergency_stop (ripristina la modalita'
    /// precedente, o supervised se assente). RFC-008 §4.3: unica via d'uscita da
    /// entrambi, sempre e solo owner_command.
    /// </summary>
    public LifecycleResult Resume(ActionOrigin origin, string correlationId) => RunLifecycle(LifecycleAction.Resume, origin, correlationId);

    public LifecycleResult Stop(ActionOrigin origin, string correlationId) => RunLifecycle(LifecycleAction.Stop, origin, correlationId);

    private LifecycleResult RunLifecycle(LifecycleAction action, ActionOrigin origin, string correlationId) =>
        TryRunAfterDeferredStopWrites(
            () => action == LifecycleAction.Resume && _config.AutonomyMode == AutonomyMode.EmergencyStop,
            () => RunLifecycleLocked(action, origin, correlationId),
            "resume",
            out var result)
            ? result
            : new LifecycleResult(null, Conflict: true, ConflictReason: StopAuditPendingMessage);

    /// <summary>The lifecycle action under <c>_lock</c> (the caller already waited for the deferred stop records when it leaves the stop).</summary>
    private LifecycleResult RunLifecycleLocked(LifecycleAction action, ActionOrigin origin, string correlationId)
    {
        lock (_lock)
        {
            var name = LifecycleName(action);
            var conflict = LifecycleConflict(action);
            if (conflict is not null)
            {
                return AuditAndReturnConflict(name, origin, conflict);
            }

            var decision = PolicyEngine.Decide(BuildLifecycleRequest(origin));
            RecordDecision(name, origin, decision, correlationId);

            if (decision.Decision == PolicyOutcome.Allow)
            {
                ApplyLifecycle(action, origin, correlationId);
            }
            else if (decision.Decision == PolicyOutcome.RequireApproval)
            {
                // TASK-013c: same mechanism as PatchConfig. The 202 carries the id of a real persisted approval bound to
                // this action, the origin and the correlation id; nothing runs until the owner approves THAT entry.
                var approval = _approvals.Enqueue(
                    ApprovalKind.Approval,
                    resourceRef: LifecycleResourcePrefix + name + ":" + origin.Type,
                    resourceHash: LifecycleStateHash(name, origin.Type.ToString()),
                    requestedBy: ActorLabel(origin),
                    reason: decision.Reason,
                    actionKind: LifecycleActionKind,
                    payloadJson: JsonSerializer.Serialize(new PendingLifecycle(name, origin, correlationId), RyzhukJson.Options),
                    snapshotRequired: false);
                return new LifecycleResult(decision, Conflict: false, ApprovalId: approval.Id);
            }

            return new LifecycleResult(decision, Conflict: false);
        }
    }

    /// <summary>Precondition shared by the direct call and the approved execution: null when the action may run in the current state.</summary>
    private string? LifecycleConflict(LifecycleAction action) => action switch
    {
        LifecycleAction.Start when _state == AssistantState.Paused => "il servizio e' in pausa: usa /resume, non /start",
        LifecycleAction.Start when _state == AssistantState.Online => "il servizio e' gia' online",
        LifecycleAction.Pause when _state != AssistantState.Online => "il servizio non e' online: niente da mettere in pausa",
        LifecycleAction.Resume when _config.AutonomyMode != AutonomyMode.EmergencyStop && _state != AssistantState.Paused =>
            "niente da riprendere: il servizio non e' in pausa ne' in emergency_stop",
        LifecycleAction.Stop when _state == AssistantState.Offline => "il servizio e' gia' offline",
        _ => null,
    };

    /// <summary>The state change itself (policy already decided by the caller: direct allow or owner approval). Must run under <c>_lock</c>.</summary>
    private void ApplyLifecycle(LifecycleAction action, ActionOrigin origin, string correlationId)
    {
        switch (action)
        {
            case LifecycleAction.Start:
                _state = AssistantState.Starting;
                PersistRuntimeState();
                PublishStatusEvent("rz.assistant.starting", origin, correlationId);

                _state = AssistantState.Online;
                PersistRuntimeState();
                PublishStatusEvent("rz.assistant.status_changed", origin, correlationId);
                break;

            case LifecycleAction.Pause:
                // Stato del runtime, non modalita' (RFC-008 §4.3): l'assistente resta
                // nella stessa modalita', ma nessuna azione viene eseguita salvo il
                // Control Plane del proprietario, finche' non arriva un /resume.
                _state = AssistantState.Paused;
                PersistRuntimeState();
                PublishStatusEvent("rz.assistant.status_changed", origin, correlationId);

                // Paused means nothing the assistant started keeps running: a coding-agent run that was already in flight is
                // cancelled (its own reason, so the task shows "paused" and not "stopped"), tracked processes are killed.
                // Approved tasks that are only queued are not touched: the worker holds them back until /resume.
                KillRunningProcessesAndPublish(origin, correlationId, CodingTaskErrors.AssistantPaused);
                break;

            case LifecycleAction.Resume:
                if (_config.AutonomyMode == AutonomyMode.EmergencyStop)
                {
                    var resumedMode = _preEmergencyMode ?? AutonomyMode.Supervised;
                    CommitConfig(_config with { AutonomyMode = resumedMode }, PolicyVersionSources.Resume, origin, correlationId);
                    _preEmergencyMode = null;
                    RecordModeChange(origin, AutonomyMode.EmergencyStop, resumedMode);
                }

                _state = AssistantState.Online;
                PersistRuntimeState();
                PublishStatusEvent("rz.assistant.status_changed", origin, correlationId);
                break;

            case LifecycleAction.Stop:
                _state = AssistantState.Offline;
                PersistRuntimeState();
                PublishStatusEvent("rz.assistant.status_changed", origin, correlationId);

                // T-016 revisione requisito 2 BLOCCANTE ("processi orfani"): POST /stop
                // termina anche tutto cio' che l'assistente ha avviato (shell.run, server
                // MCP stdio), non solo il proprio stato logico.
                KillRunningProcessesAndPublish(origin, correlationId, CodingTaskErrors.AssistantStop);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "lifecycle action not handled");
        }
    }

    /// <summary>
    /// TASK-013c: executes a lifecycle action the owner approved (ApprovalsService handler; same execute-on-approve
    /// flow as config.patch, the client never retries). The approval answers the RequireApproval outcome but never
    /// overrides a hard stop: the policy is re-evaluated for the ORIGINAL origin against the CURRENT config, and a
    /// Deny/SandboxOnly (e.g. emergency_stop entered meanwhile) or a state conflict leaves the state untouched and is
    /// audited as <c>approval_execute_blocked</c>. The approvals layer claims the entry before calling this, so it runs
    /// at most once per approval.
    /// </summary>
    private object? ExecuteApprovedLifecycle(string resourceRef, string payloadJson)
    {
        PendingLifecycle? pending;
        try
        {
            pending = JsonSerializer.Deserialize<PendingLifecycle>(payloadJson, RyzhukJson.Options);
        }
        catch (JsonException)
        {
            pending = null;
        }

        if (pending is null || !TryParseLifecycleName(pending.Action, out var action))
        {
            _audit.Write("ryzhuk-assistant", "approval_execute_blocked", "error", reason: "lifecycle payload not recognised", capability: "assistant_lifecycle");
            return new { executed = false, reason = "payload non riconosciuto" };
        }

        // The payload must agree with what the owner approved: the persisted resource_ref (and the hash derived from it)
        // names the action and the origin type. A payload edited after the fact is refused, nothing runs.
        if (!TryParseLifecycleBinding(resourceRef, out var bound)
            || !string.Equals(bound.Action, pending.Action, StringComparison.Ordinal)
            || !string.Equals(bound.OriginType, pending.Origin.Type.ToString(), StringComparison.Ordinal))
        {
            _audit.Write("ryzhuk-assistant", "approval_execute_blocked", "error", reason: "lifecycle payload does not match the approved binding", capability: "assistant_lifecycle", detail: $"correlation={pending.CorrelationId}");
            return new { executed = false, reason = "il payload non corrisponde all'azione approvata" };
        }

        return TryRunAfterDeferredStopWrites<object?>(
            () => action == LifecycleAction.Resume && _config.AutonomyMode == AutonomyMode.EmergencyStop,
            () =>
            {
                var name = LifecycleName(action);
                var decision = PolicyEngine.Decide(BuildLifecycleRequest(pending.Origin));
                var blockedReason = decision.Decision is PolicyOutcome.Deny or PolicyOutcome.SandboxOnly
                    ? decision.Reason
                    : LifecycleConflict(action);
                if (blockedReason is not null)
                {
                    _audit.Write(
                        ActorLabel(pending.Origin),
                        name,
                        outcome: "approval_execute_blocked",
                        reason: blockedReason,
                        capability: "assistant_lifecycle",
                        autonomyMode: _config.AutonomyMode.ToString(),
                        detail: $"correlation={pending.CorrelationId}");
                    return new { executed = false, reason = blockedReason };
                }

                ApplyLifecycle(action, pending.Origin, pending.CorrelationId);
                _audit.Write(
                    ActorLabel(pending.Origin),
                    name,
                    outcome: "approved_executed",
                    reason: "azione approvata dal proprietario",
                    capability: "assistant_lifecycle",
                    autonomyMode: _config.AutonomyMode.ToString(),
                    detail: $"correlation={pending.CorrelationId}");
                return new { executed = true, state = _state };
            },
            "approved_" + LifecycleName(action),
            out var executed)
            ? executed
            : new { executed = false, reason = StopAuditPendingMessage };
    }

    /// <summary>Binds a lifecycle approval to the action, the origin type and the runtime it was requested against (state + autonomy mode): a changed runtime invalidates it (409).</summary>
    private string LifecycleStateHash(string name, string originType)
    {
        lock (_lock)
        {
            return CanonicalJson.Sha256Hex(new { action = name, origin = originType, state = _state, mode = _config.AutonomyMode });
        }
    }

    /// <summary>Parses "lifecycle:&lt;action&gt;:&lt;origin type&gt;"; false (fail closed) for anything else.</summary>
    private static bool TryParseLifecycleBinding(string resourceRef, out (string Action, string OriginType) bound)
    {
        bound = default;
        if (!resourceRef.StartsWith(LifecycleResourcePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = resourceRef[LifecycleResourcePrefix.Length..].Split(':');
        if (parts.Length != 2
            || !TryParseLifecycleName(parts[0], out _)
            || !Enum.TryParse<ActionOriginType>(parts[1], ignoreCase: false, out var originType)
            || !Enum.IsDefined(originType)
            || !string.Equals(originType.ToString(), parts[1], StringComparison.Ordinal))
        {
            return false;
        }

        bound = (parts[0], parts[1]);
        return true;
    }

    private static string LifecycleName(LifecycleAction action) => action switch
    {
        LifecycleAction.Start => "start",
        LifecycleAction.Pause => "pause",
        LifecycleAction.Resume => "resume",
        LifecycleAction.Stop => "stop",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "lifecycle action not handled"),
    };

    private static bool TryParseLifecycleName(string name, out LifecycleAction action)
    {
        foreach (var candidate in Enum.GetValues<LifecycleAction>())
        {
            if (string.Equals(LifecycleName(candidate), name, StringComparison.Ordinal))
            {
                action = candidate;
                return true;
            }
        }

        action = default;
        return false;
    }

    /// <summary>Fixed API error codes for a rejected presence_mode in PATCH /config.</summary>
    public const string StopAuditPendingErrorCode = "emergency_stop_audit_pending";
    private const string StopAuditPendingMessage = "registro di audit in ritardo: lo stop resta attivo, riprova";
    public const string PresenceEmergencyErrorCode = "presence_emergency_via_emergency_stop";

    public const string PresenceInvalidErrorCode = "invalid_presence_mode";

    /// <summary>
    /// Applies a config patch after the policy decision. <paramref name="versionSource"/> / <paramref name="rolledBackFrom"/>
    /// only label the policy version (TASK-028) a direct, allowed change produces; they never influence the decision.
    /// </summary>
    public ConfigPatchResult PatchConfig(ConfigPatch patch, ActionOrigin origin, string correlationId, string versionSource = PolicyVersionSources.ConfigPatch, int? rolledBackFrom = null) =>
        TryRunAfterDeferredStopWrites(
            () => PatchLeavesStop(patch),
            () => PatchConfigLocked(patch, origin, correlationId, versionSource, rolledBackFrom),
            "patch_config",
            out var result)
            ? result
            : new ConfigPatchResult(null, null, StopAuditPendingMessage, ErrorCode: StopAuditPendingErrorCode);

    private ConfigPatchResult PatchConfigLocked(ConfigPatch patch, ActionOrigin origin, string correlationId, string versionSource, int? rolledBackFrom)
    {
        lock (_lock)
        {
            if (patch.Permissions is not null)
            {
                foreach (var name in patch.Permissions.Keys)
                {
                    if (!PermissionCatalog.Names.Contains(name))
                    {
                        return new ConfigPatchResult(null, null, $"permesso sconosciuto: {name}");
                    }
                }

                // DEC-040 punto 2 (RFC-008 R22): rifiutato prima di decisione o approvazione, per ogni origine.
                foreach (var (name, entry) in patch.Permissions)
                {
                    // On for every origin: owner_command_only would make it Off for the others (EffectiveState).
                    if (PermissionCatalog.NonDisableable.Contains(name)
                        && (entry is null || entry.State != PermissionToggle.On || entry.OwnerCommandOnly))
                    {
                        return new ConfigPatchResult(null, null, $"permesso non disattivabile: {name}");
                    }
                }
            }

            if (patch.PresenceMode is not null && !PresenceModes.TryParse(patch.PresenceMode, out _))
            {
                return string.Equals(patch.PresenceMode, PresenceModes.Emergency, StringComparison.Ordinal)
                    ? new ConfigPatchResult(null, null, "presence_mode emergency is entered only through emergency_stop", ErrorCode: PresenceEmergencyErrorCode)
                    : new ConfigPatchResult(null, null, "presence_mode must be one of work, focus, silent, private", ErrorCode: PresenceInvalidErrorCode);
            }

            var changesAutonomyMode = patch.AutonomyMode.HasValue && patch.AutonomyMode.Value != _config.AutonomyMode;
            var riskClass = changesAutonomyMode ? RiskClass.G3ControlledChange : RiskClass.G2ReversibleExperiment;

            // Configurazione = capacita' di Control Plane (RFC-008 §4.3): l'esito per
            // owner_command non dipende piu' da modalita' o perimetro (sempre allow,
            // vedi PolicyEngine); self_initiative/untrusted_content restano invece
            // soggetti al motore.
            var request = new PolicyEvaluationRequest
            {
                Origin = origin,
                Mode = _config.AutonomyMode,
                RiskClass = riskClass,
                Permission = PermissionState.On(inScope: true),
                Authority = _config.Authority,
                Capability = "config_change",
                IsConfigChange = true,
            };

            var decision = PolicyEngine.Decide(request);
            RecordDecision("patch_config", origin, decision, correlationId);

            // TASK-044a: a mode change that is not applied now is recorded for the autonomy history (the applied one is
            // recorded by ApplyConfigPatch, which also serves the approval replay). Enum labels only, never the patch text.
            if (changesAutonomyMode && decision.Decision != PolicyOutcome.Allow)
            {
                RecordModeChange(
                    origin,
                    _config.AutonomyMode,
                    patch.AutonomyMode!.Value,
                    decision.Decision == PolicyOutcome.RequireApproval ? AutonomyHistoryService.OutcomePending : AutonomyHistoryService.OutcomeDenied);
            }

            if (decision.Decision == PolicyOutcome.RequireApproval)
            {
                var approval = _approvals.Enqueue(
                    ApprovalKind.Approval,
                    resourceRef: "config:current",
                    resourceHash: CanonicalJson.Sha256Hex(EffectiveConfig()),
                    requestedBy: ActorLabel(origin),
                    reason: decision.Reason,
                    actionKind: "config.patch",
                    payloadJson: JsonSerializer.Serialize(patch, RyzhukJson.Options),
                    snapshotRequired: decision.SnapshotRequired);
                return new ConfigPatchResult(decision, null, ApprovalId: approval.Id);
            }

            if (decision.Decision != PolicyOutcome.Allow)
            {
                return new ConfigPatchResult(decision, null);
            }

            ApplyConfigPatch(patch, origin, correlationId, versionSource, rolledBackFrom: rolledBackFrom);
            PublishStatusEvent("rz.assistant.config_changed", origin, correlationId);
            return new ConfigPatchResult(decision, EffectiveConfig());
        }
    }

    /// <summary>Mutazione pura (nessun controllo di policy: gia' fatto dal chiamante, PatchConfig o la coda di approvazione). Estratta perche' la stessa patch va rieseguita dopo un'approvazione (T-016 requisito 6).</summary>
    private void ApplyConfigPatch(ConfigPatch patch, ActionOrigin origin, string correlationId, string versionSource, string? approvalId = null, int? rolledBackFrom = null)
    {
        var changesAutonomyMode = patch.AutonomyMode.HasValue && patch.AutonomyMode.Value != _config.AutonomyMode;
        if (changesAutonomyMode && patch.AutonomyMode == AutonomyMode.EmergencyStop)
        {
            // DEC-054: the one path that is not audit-first. Entering the stop must never wait for the ledger.
            EnterEmergencyStopFirst(patch, origin, correlationId, approvalId, rolledBackFrom);
            return;
        }

        var previousMode = PersistedMode();
        var fromMode = _config.AutonomyMode;

        // Commit first (config + policy version in one transaction): if it throws, neither the in-memory config nor
        // _preEmergencyMode has changed (fail closed: 500 policy_version_write_failed). Entering emergency_stop is the
        // documented exception (EnterEmergencyStopFirst); resume and every other path stay fail closed.
        var previousPresence = StoredPresence();
        CommitConfig(ApplyPatch(_config, patch), versionSource, origin, correlationId, approvalId, rolledBackFrom);

        // The flag follows the mode the instant the mode is committed: from here no mission turn or tool call may start.
        MirrorEmergencyStop();

        if (changesAutonomyMode && previousMode == AutonomyMode.EmergencyStop)
        {
            // Il proprietario ha scelto esplicitamente un'altra modalita' via
            // /config: niente da ripristinare piu' tardi con un /resume.
            _preEmergencyMode = null;
        }

        PersistRuntimeState();

        if (changesAutonomyMode)
        {
            RecordModeChange(origin, fromMode, patch.AutonomyMode!.Value);
        }

        var currentPresence = StoredPresence();
        if (currentPresence != previousPresence)
        {
            PublishPresenceChanged(previousPresence, currentPresence, origin, correlationId);
        }
    }

    /// <summary>
    /// DEC-054 (owner 2026-11-28), the named exception to "side effect before its audit": entering emergency_stop sets the mode in memory
    /// and the flag, kills the processes and pauses the missions FIRST; only then the mode is persisted (SQLite: config row, policy version,
    /// runtime state, still before the answer) and every audit record and event of the entry is queued, in the order the old code wrote them
    /// (policy version, processes killed, mission pauses, mode change, presence), to a background queue. A slow or failing ledger therefore
    /// neither delays nor undoes the stop: a failed write is logged and the assistant stays stopped. Must run under <c>_lock</c>.
    /// </summary>
    private void EnterEmergencyStopFirst(ConfigPatch patch, ActionOrigin origin, string correlationId, string? approvalId, int? rolledBackFrom)
    {
        var fromMode = _config.AutonomyMode;
        var previousMode = PersistedMode(); // the stored mode to restore after the stop, never the temporary recovery safe_mode
        var previousConfig = _config;
        var previousPresence = StoredPresence();
        var next = ApplyPatch(_config, patch);

        var commitWrites = new List<Action>();
        var effectWrites = new List<Action>();
        var tailWrites = new List<Action>();
        try
        {
            // 1. In memory and visible: the mode, the flag, the pre-emergency mode. Invalid stored row with no preserved copy: only the mode applies.
            _config = _recovery is { InvalidConfigCopyFailed: true } ? _config with { AutonomyMode = next.AutonomyMode } : next;
            _preEmergencyMode = previousMode;
            MirrorEmergencyStop();

            // 2. Running work stops. Their audit records and events are collected, not written.
            t_deferral = effectWrites;
            try
            {
                KillRunningProcessesAndPublish(origin, correlationId, CodingTaskCancellationRegistry.EmergencyStopReason);
            }
            catch (Exception ex)
            {
                _logger?.LogError("Emergency stop: processes could not be killed ({ExceptionType})", ex.GetType().Name);
            }

            PauseMissionsForEmergencyStop();

            // 3. Persistence (no audit I/O). A failing version write still leaves the stop applied and persisted best effort.
            t_deferral = commitWrites;
            try
            {
                CommitConfig(next, PolicyVersionSources.EmergencyStop, origin, correlationId, approvalId, rolledBackFrom, previousConfig);
            }
            catch (Exception ex)
            {
                ApplyEmergencyStopUnversioned(next, ex, origin, correlationId);
            }

            PersistRuntimeStateBestEffortWhen(true);

            // 4. The rest of the records, after the ones above.
            t_deferral = tailWrites;
            RecordModeChange(origin, fromMode, AutonomyMode.EmergencyStop);
            var currentPresence = StoredPresence();
            if (currentPresence != previousPresence)
            {
                AuditOrDefer(() => PublishPresenceChanged(previousPresence, currentPresence, origin, correlationId));
            }
        }
        finally
        {
            t_deferral = null;
            _deferredStopWrites.Enqueue([.. commitWrites, .. effectWrites, .. tailWrites]);
        }
    }

    /// <summary>
    /// TASK-044a: audits a committed mode change for the autonomy history. Best effort in every case: the change is already
    /// committed, so a failed audit write is only logged and never turns an applied change into an error (nor skips its notices).
    /// </summary>
    private void RecordModeChange(ActionOrigin origin, AutonomyMode from, AutonomyMode to, string outcome = AutonomyHistoryService.OutcomeApplied) =>
        AuditOrDefer(() =>
        {
            try
            {
                AutonomyHistoryService.Record(_audit, ActorLabel(origin), from, to, outcome);
            }
            catch (Exception ex)
            {
                _logger?.LogError("The autonomy history entry could not be written ({ExceptionType})", ex.GetType().Name);
            }
        });

    /// <summary>Emergency-stop exception of <see cref="EnterEmergencyStopFirst"/>: the stop takes effect even if persisting it (or its version) failed. Must run under <c>_lock</c>.</summary>
    private void ApplyEmergencyStopUnversioned(ConfigDto next, Exception failure, ActionOrigin origin, string correlationId)
    {
        // Invalid stored row with no preserved copy: only the mode is applied (the stop must still take effect). Any other part of
        // the patch is dropped, otherwise /resume would later see a mode-only difference and make it live with no policy version.
        _config = _recovery is { InvalidConfigCopyFailed: true } ? _config with { AutonomyMode = next.AutonomyMode } : next;
        MirrorEmergencyStop();
        LeaveRecoverySafeMode();
        _logger?.LogError("Emergency stop applied without a policy version ({ExceptionType}); persistence is best effort", failure.GetType().Name);
        if (_recovery is { InvalidConfigCopyFailed: true })
        {
            // The stored row is invalid and has no copy: it is not overwritten. The stop is persisted by the runtime state.
            _logger?.LogError("Emergency stop: the invalid stored config has no preserved copy and is left untouched");
        }
        else
        {
            try
            {
                _store.SaveConfigJson(JsonSerializer.Serialize(_config, RyzhukJson.Options));
            }
            catch (Exception ex)
            {
                _logger?.LogError("Emergency stop: config could not be persisted ({ExceptionType})", ex.GetType().Name);
            }
        }

        AuditOrDefer(() =>
        {
            try
            {
                // No values and no exception text: ids and the outcome only.
                _audit.Write(ActorLabel(origin), "policy.version_write_failed", outcome: "stop_applied_unversioned", reason: "emergency stop applied without a policy version", detail: $"source={PolicyVersionSources.EmergencyStop} correlation={correlationId}");
            }
            catch (Exception ex)
            {
                _logger?.LogError("Emergency stop: audit entry could not be written ({ExceptionType})", ex.GetType().Name);
            }
        });
    }

    /// <summary>Persists the runtime state; when <paramref name="bestEffort"/> (entering emergency_stop) a failure is logged by type only and never prevents the kill that follows.</summary>
    private void PersistRuntimeStateBestEffortWhen(bool bestEffort)
    {
        if (!bestEffort)
        {
            PersistRuntimeState();
            return;
        }

        try
        {
            PersistRuntimeState();
        }
        catch (Exception ex)
        {
            _logger?.LogError("Emergency stop: runtime state could not be persisted ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>
    /// POST /v1/assistant/policy/evaluate: valutazione a secco, nessun effetto, audit
    /// incluso. Modalita', permesso e autorita' vengono presi dalla configurazione
    /// corrente del servizio (mai dal chiamante): un dry-run riflette sempre lo stato
    /// reale. Se il runtime e' in paused, ogni capacita' che non sia del Control Plane
    /// e' negata a prescindere da cosa direbbe il motore (RFC-008 §4.3).
    /// </summary>
    public PolicyDecision EvaluatePolicy(PolicyRequest request, string correlationId)
    {
        var origin = request.Origin ?? ActionOrigin.OwnerCommandFrom(OriginChannel.AssistantOwnerSession);
        var decision = EvaluateForGate(origin, request.Capability, request.RiskClass, request.InScope, request.IrreversibleExternal, request.Destructive);

        _audit.Write(
            actor: ActorLabel(origin),
            action: "policy_evaluate",
            outcome: decision.Decision.ToString(),
            reason: decision.Reason,
            capability: decision.Capability ?? "",
            riskClass: decision.RiskClass?.ToString() ?? "",
            autonomyMode: decision.AutonomyMode?.ToString() ?? "",
            nodeId: decision.NodeId ?? "",
            detail: $"dry_run correlation={correlationId}");
        return decision;
    }

    /// <summary>
    /// Valuta un'azione con la configurazione corrente del servizio (modalita', permesso,
    /// autorita'), applicando anche la negazione da "paused" (RFC-008 §4.3), SENZA scrivere
    /// in audit: e' il chiamante (ControlPlaneGate, EvaluatePolicy) a farlo, con il
    /// contesto giusto (nome azione, correlation id, dry-run o esecuzione vera). T-016:
    /// esposto pubblico perche' e' il punto d'ingresso di ogni endpoint di registro
    /// (models/tools/mcp/permissions/policies/snapshots/nodes) che "calcola la decisione
    /// e agisce di conseguenza" (incarico, requisito 2).
    /// </summary>
    public PolicyDecision EvaluateForGate(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope, bool irreversibleExternal = false, bool destructive = false,
        StepTaint taint = StepTaint.None, IReadOnlyList<LabeledArgument>? arguments = null)
    {
        lock (_lock)
        {
            var engineRequest = new PolicyEvaluationRequest
            {
                Origin = origin,
                Mode = _config.AutonomyMode,
                RiskClass = riskClass,
                Permission = ResolvePermission(capability, origin.Type, inScope),
                Authority = _config.Authority,
                Capability = capability,
                IrreversibleExternal = irreversibleExternal,
                IsDestructive = destructive,
                Taint = taint,
                Arguments = arguments ?? [],
                OwnerRule = _ownerRules?.VerdictFor(capability),
            };

            return _state == AssistantState.Paused && !PolicyEngine.IsControlPlaneCapability(capability)
                ? PausedDenial(engineRequest)
                : PolicyEngine.Decide(engineRequest);
        }
    }

    /// <summary>
    /// PERMREAL1B (spec permessi-reali §4.1): "is this permission on and does the current mode allow it?" with the current configuration
    /// (same lock, same <see cref="ResolvePermission"/>, same owner rule as <see cref="EvaluateForGate"/>), denying when paused. Allow or Deny
    /// only, SENZA scrivere in audit: <c>PermissionCheck</c> audits the denials.
    /// </summary>
    public PolicyDecision CheckPermission(ActionOrigin origin, string capability, RiskClass riskClass, bool inScope)
    {
        lock (_lock)
        {
            var engineRequest = new PolicyEvaluationRequest
            {
                Origin = origin,
                Mode = _config.AutonomyMode,
                RiskClass = riskClass,
                Permission = ResolvePermission(capability, origin.Type, inScope),
                Authority = _config.Authority,
                Capability = capability,
                OwnerRule = _ownerRules?.VerdictFor(capability),
            };

            return _state == AssistantState.Paused
                ? PausedDenial(engineRequest)
                : PolicyEngine.CheckPermissionPrecondition(engineRequest);
        }
    }

    /// <summary>Etichetta attore per l'audit, da un'origine (ControlPlaneGate ne ha bisogno per il proprio Write).</summary>
    public static string ActorLabelFor(ActionOrigin origin) => ActorLabel(origin);

    private static PolicyDecision PausedDenial(PolicyEvaluationRequest request)
    {
        var snapshotRequired = request.IsDestructive
            || request.RiskClass is RiskClass.G3ControlledChange or RiskClass.G4CriticalAction
            || request.IsConfigChange;

        return PolicyDecision.Deny(request.Origin.Type, PolicyReasonText.PausedDenialReason) with
        {
            Capability = request.Capability,
            RiskClass = request.RiskClass,
            AutonomyMode = request.Mode,
            IrreversibleExternal = request.IrreversibleExternal,
            SnapshotRequired = snapshotRequired,
        };
    }

    /// <summary>
    /// Stato effettivo del permesso dalla configurazione corrente. Una capacita' che
    /// non e' nella matrice D8 (es. assistant_lifecycle, config_change) non ha un
    /// interruttore: il freno e' l'origine, non un permesso spegnibile (RFC-008 §4.3, §5).
    /// </summary>
    private PermissionState ResolvePermission(string capability, ActionOriginType origin, bool inScope)
    {
        if (!_config.Permissions.TryGetValue(capability, out var entry))
        {
            // Capability sconosciuta (non nella matrice D8): il motore la nega comunque
            // al passo 0.5 (PolicyEngine.Decide), prima di guardare questo stato. Off()
            // qui e' solo difensivo, non e' piu' lui a decidere (T-016, correzione del bug
            // "capability sconosciuta = on di default").
            return PermissionState.Off();
        }

        return PermissionCatalog.EffectiveState(entry, origin) == PermissionToggle.On
            ? PermissionState.On(inScope)
            : PermissionState.Off();
    }

    /// <summary>
    /// Ripristina la configurazione da uno snapshot (T-016, requisito 7): nessun controllo di policy qui, lo ha gia' fatto il chiamante (ControlPlaneGate su /rollback/{id}).
    /// A snapshot taken outside the stop leaves it, so it goes through the same barrier as every other exit (DEC-054): false when the stop's
    /// audit records were still pending after <see cref="DeferredStopWritesWait"/>; nothing was restored and the stop stays in force.
    /// </summary>
    public bool RestoreConfig(ConfigDto config) =>
        TryRunAfterDeferredStopWrites(
            () => _config.AutonomyMode == AutonomyMode.EmergencyStop && config.AutonomyMode != AutonomyMode.EmergencyStop,
            () =>
            {
                RestoreConfigLocked(config);
                return true;
            },
            "snapshot_restore",
            out _);

    private void RestoreConfigLocked(ConfigDto config)
    {
        lock (_lock)
        {
            // A snapshot is untrusted input here: "emergency" (never stored) keeps the current presence, any other
            // unknown value fails closed.
            var presence = PresenceModes.TryParse(config.PresenceMode, out var restored) ? restored
                : string.Equals(config.PresenceMode, PresenceModes.Emergency, StringComparison.Ordinal) ? StoredPresence()
                : PresenceModes.FailClosed;
            var previousPresence = StoredPresence();
            // Restore is owner-only (ControlPlaneGate on /rollback/{id}).
            var origin = ActionOrigin.OwnerCommandFrom(OriginChannel.LocalCli);
            var correlationId = Guid.NewGuid().ToString("n");
            var previousMode = PersistedMode();
            var wasStopped = _config.AutonomyMode == AutonomyMode.EmergencyStop;
            try
            {
                CommitConfig(config with { PresenceMode = PresenceModes.Label(presence) }, PolicyVersionSources.SnapshotRestore, origin, correlationId);
            }
            finally
            {
                // SECFIX1: a snapshot taken during a stop restores into the stop (and one taken outside it leaves it) whatever the commit managed
                // to do before failing: the stop's side effects follow the mode like they do for a PATCH (pre-emergency mode, kill, mission pause).
                if (!wasStopped && _config.AutonomyMode == AutonomyMode.EmergencyStop)
                {
                    EnterEmergencyStopAfterRestore(previousMode, origin, correlationId);
                }
                else if (wasStopped && _config.AutonomyMode != AutonomyMode.EmergencyStop)
                {
                    _preEmergencyMode = null;
                }
            }

            PersistRuntimeState();

            if (presence != previousPresence)
            {
                PublishPresenceChanged(previousPresence, presence, origin, correlationId);
            }
        }
    }

    /// <summary>Side effects of a restore that put the service into emergency_stop. Best effort and never throws: it runs in a finally, and the stop must not be lost to an unrelated failure.</summary>
    private void EnterEmergencyStopAfterRestore(AutonomyMode previousMode, ActionOrigin origin, string correlationId)
    {
        _preEmergencyMode = previousMode;
        try
        {
            KillRunningProcessesAndPublish(origin, correlationId, CodingTaskCancellationRegistry.EmergencyStopReason);
        }
        catch (Exception ex)
        {
            _logger?.LogError("Emergency stop: processes could not be killed after a restore ({ExceptionType})", ex.GetType().Name);
        }

        PersistRuntimeStateBestEffortWhen(true);
        PauseMissionsForEmergencyStop();
    }

    public IDisposable SubscribeEvents(out ChannelReader<EventEnvelope> reader) => _events.Subscribe(out reader);

    public AuditVerifyResult VerifyAudit() => _audit.Verify();

    private PolicyEvaluationRequest BuildLifecycleRequest(ActionOrigin origin) => new()
    {
        Origin = origin,
        Mode = _config.AutonomyMode,
        RiskClass = RiskClass.G1SafeOptimization,
        Permission = PermissionState.On(inScope: true),
        Authority = _config.Authority,
        Capability = "assistant_lifecycle",
    };

    private LifecycleResult AuditAndReturnConflict(string action, ActionOrigin origin, string reason)
    {
        _audit.Write(ActorLabel(origin), action, outcome: "conflict", reason: reason, autonomyMode: _config.AutonomyMode.ToString());
        return new LifecycleResult(Decision: null, Conflict: true, ConflictReason: reason);
    }

    private void RecordDecision(string action, ActionOrigin origin, PolicyDecision decision, string correlationId)
    {
        _audit.Write(
            actor: ActorLabel(origin),
            action: action,
            outcome: decision.Decision.ToString(),
            reason: decision.Reason,
            capability: decision.Capability ?? "",
            riskClass: decision.RiskClass?.ToString() ?? "",
            autonomyMode: decision.AutonomyMode?.ToString() ?? "",
            nodeId: decision.NodeId ?? "",
            detail: $"correlation={correlationId} snapshot_required={decision.SnapshotRequired}");
        _store.InsertDecision(action, decision);
    }

    private void PersistRuntimeState() => _store.SaveRuntimeState(_state, PersistedMode(), _preEmergencyMode);

    /// <summary>The autonomy mode was changed by a committed configuration: recovery safe mode (if any) ends and the crash counter restarts.</summary>
    private void LeaveRecoverySafeMode()
    {
        if (_recoveryStoredMode is null)
        {
            return;
        }

        _recoveryStoredMode = null;
        _recovery?.OwnerExitedSafeMode();
    }

    /// <summary>
    /// The single point where a new configuration is persisted and becomes the live one (TASK-028). When the effective
    /// stored policy values change, the new policy version is written in the SAME SQLite transaction as the config row
    /// (assistant.db): a failure throws <see cref="PolicyVersionWriteException"/> with the stored and the in-memory
    /// config untouched (fail closed). Audit and event are emitted only after the commit. Must run under <c>_lock</c>.
    /// </summary>
    private void CommitConfig(ConfigDto next, string source, ActionOrigin origin, string correlationId, string? approvalId = null, int? rolledBackFrom = null, ConfigDto? previous = null)
    {
        try
        {
            CommitConfigCore(next, source, origin, correlationId, approvalId, rolledBackFrom, previous);
        }
        finally
        {
            // SECFIX1: the post-commit audit/event can throw after _config was assigned; the flag follows the mode regardless.
            MirrorEmergencyStop();
        }
    }

    /// <param name="previous">The configuration <paramref name="next"/> replaces, when <c>_config</c> already holds the new mode (emergency stop entry, DEC-054); default <c>_config</c>.</param>
    private void CommitConfigCore(ConfigDto next, string source, ActionOrigin origin, string correlationId, string? approvalId = null, int? rolledBackFrom = null, ConfigDto? previous = null)
    {
        var before = previous ?? _config;
        if (_recovery is { InvalidConfigCopyFailed: true })
        {
            // The stored row is invalid and its preservation copy failed: committing would destroy the owner's only copy.
            // A change of the autonomy mode alone (including /resume out of emergency_stop) is runtime state and never
            // touches the row: it applies unversioned. Anything else would overwrite the row and stays refused.
            if (next != (before with { AutonomyMode = next.AutonomyMode }))
            {
                throw new InvalidConfigNotPreservedException();
            }

            ApplyModeOnlyChangeUnversioned(next, source, origin, correlationId, before);
            return;
        }

        // TASK-032b: while recovery safe mode is in force the stored side (config row, policy versions) keeps the owner's mode;
        // a committed change of the autonomy mode is the owner's explicit exit from it.
        var leavesRecovery = _recoveryStoredMode is not null && next.AutonomyMode != before.AutonomyMode;
        var previousStored = PersistedForm(before);
        var nextStored = leavesRecovery ? next : PersistedForm(next);
        var configJson = JsonSerializer.Serialize(nextStored, RyzhukJson.Options);
        var write = PolicyVersioning.TryBuild(previousStored, nextStored, source, origin, correlationId, approvalId, rolledBackFrom);
        if (write is null)
        {
            _store.SaveConfigJson(configJson);
            _config = next;
            if (leavesRecovery)
            {
                LeaveRecoverySafeMode();
            }

            return;
        }

        int version;
        try
        {
            version = _store.SaveConfigWithPolicyVersion(configJson, write);
        }
        catch (PolicyVersionWriteException)
        {
            AuditOrDefer(() => _audit.Write(ActorLabel(origin), "policy.version_write_failed", outcome: "error", reason: "policy version could not be persisted; config unchanged", detail: $"source={source} correlation={correlationId}"));
            throw;
        }

        _config = next;
        if (leavesRecovery)
        {
            LeaveRecoverySafeMode();
        }

        AuditOrDefer(() => PublishPolicyVersionCreated(version, write, origin, correlationId));
    }

    /// <summary>
    /// Mode-only change while the invalid stored row has no preserved copy: the in-memory mode changes, the row and the policy
    /// versions are not written (the runtime state persists the mode). Must run under <c>_lock</c>.
    /// </summary>
    private void ApplyModeOnlyChangeUnversioned(ConfigDto next, string source, ActionOrigin origin, string correlationId, ConfigDto before)
    {
        var leavesRecovery = _recoveryStoredMode is not null && next.AutonomyMode != before.AutonomyMode;
        _config = next;
        if (leavesRecovery)
        {
            LeaveRecoverySafeMode();
        }

        _logger?.LogWarning("Autonomy mode changed without a policy version: the invalid stored config has no preserved copy and is left untouched");
        AuditOrDefer(() => _audit.Write(ActorLabel(origin), "policy.version_write_failed", outcome: "applied_unversioned", reason: "invalid stored config has no preserved copy; mode change applied as runtime state only", detail: $"source={source} correlation={correlationId}"));
    }

    /// <summary>Audit + event carry ids only (version, source, changed rule ids), never the policy values: those are read through GET /policies/versions.</summary>
    private void PublishPolicyVersionCreated(int version, PolicyVersionWrite write, ActionOrigin origin, string correlationId)
    {
        var changedIds = string.Join(',', write.ChangedIds);
        _audit.Write(
            actor: ActorLabel(origin),
            action: "policy.version_created",
            outcome: "ok",
            reason: "policy version created",
            detail: $"version={version} source={write.Source} changed_ids={changedIds} correlation={correlationId}");

        var envelope = _events.BuildEnvelope(
            type: "rz.assistant.policy_version_created",
            subject: "ryzhuk-assistant/policies",
            data: new { version, source = write.Source, changed_ids = write.ChangedIds },
            actorType: origin.Type == ActionOriginType.OwnerCommand ? ActorType.Owner : ActorType.Ai,
            actorId: ActorLabel(origin),
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: correlationId);
        _events.Publish(envelope);
    }

    /// <summary>Newest first; <paramref name="before"/> returns only versions strictly older than it.</summary>
    public IReadOnlyList<PolicyVersionDto> ListPolicyVersions(int limit, int? before) =>
        _store.ListPolicyVersions(limit, before).Select(r => r.ToDto()).ToList();

    public PolicyVersionDto? GetPolicyVersion(int version) => _store.GetPolicyVersion(version)?.ToDto();

    /// <summary>
    /// TASK-028: rolls the three policy values back to what a stored version recorded, ONLY by sending a patch (the
    /// fields that differ) through <see cref="PatchConfig"/>: same policy decision, same approval rules, same emergency
    /// gating, no bypass. Rollback never enters or leaves emergency_stop (that stays with emergency stop / resume).
    /// </summary>
    public PolicyRollbackResult RollbackPolicyVersion(int version, ActionOrigin origin, string correlationId)
    {
        lock (_lock)
        {
            var target = _store.GetPolicyVersion(version);
            if (target is null)
            {
                AuditRollbackRequested(version, origin, "not_found", correlationId);
                return new PolicyRollbackResult(PolicyRollbackStatus.NotFound);
            }

            var targetValues = target.ToDto().Current;
            var currentValues = PolicyVersioning.Extract(_config);
            var emergency = RyzhukJson.EnumLabel(AutonomyMode.EmergencyStop);
            if (currentValues.AutonomyMode == emergency || targetValues.AutonomyMode == emergency)
            {
                AuditRollbackRequested(version, origin, "refused_emergency", correlationId);
                return new PolicyRollbackResult(PolicyRollbackStatus.EmergencyRefused);
            }

            var patch = PolicyVersioning.BuildRollbackPatch(currentValues, targetValues);
            if (patch is null)
            {
                AuditRollbackRequested(version, origin, "no_change", correlationId);
                return new PolicyRollbackResult(PolicyRollbackStatus.NoChange);
            }

            var result = PatchConfig(patch, origin, correlationId, PolicyVersionSources.Rollback, rolledBackFrom: version);
            AuditRollbackRequested(version, origin, result.Decision is { } decision ? RyzhukJson.EnumLabel(decision.Decision) : "invalid", correlationId);
            return new PolicyRollbackResult(PolicyRollbackStatus.Patched, result);
        }
    }

    private void AuditRollbackRequested(int targetVersion, ActionOrigin origin, string decision, string correlationId) =>
        _audit.Write(
            actor: ActorLabel(origin),
            action: "policy.rollback_requested",
            outcome: decision,
            reason: "policy rollback requested",
            detail: $"target_version={targetVersion} decision={decision} correlation={correlationId}");

    private void PublishStatusEvent(string type, ActionOrigin origin, string correlationId)
    {
        var envelope = _events.BuildEnvelope(
            type: type,
            subject: "ryzhuk-assistant/status",
            data: GetStatus(),
            actorType: origin.Type == ActionOriginType.OwnerCommand ? ActorType.Owner : ActorType.Ai,
            actorId: ActorLabel(origin),
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: correlationId);
        _events.Publish(envelope);
    }

    private void PublishPresenceChanged(PresenceMode previous, PresenceMode current, ActionOrigin origin, string correlationId)
    {
        _audit.Write(
            actor: ActorLabel(origin),
            action: "presence_changed",
            outcome: "ok",
            reason: "presence mode changed",
            detail: $"previous={PresenceModes.Label(previous)} current={PresenceModes.Label(current)} correlation={correlationId}");

        var envelope = _events.BuildEnvelope(
            type: "rz.assistant.presence_changed",
            subject: "ryzhuk-assistant/status",
            data: new { previous = PresenceModes.Label(previous), current = PresenceModes.Label(current), origin = RyzhukJson.EnumLabel(origin.Type) },
            actorType: origin.Type == ActionOriginType.OwnerCommand ? ActorType.Owner : ActorType.Ai,
            actorId: ActorLabel(origin),
            visibility: EventVisibility.Owner,
            risk: EventRisk.Low,
            correlationId: correlationId);
        _events.Publish(envelope);
    }

    /// <summary>
    /// Termina tutti i processi tracciati (tool locali in corso, server MCP stdio) e
    /// pubblica l'evento SSE dell'esito, sempre (anche 0 terminati: il canale resta
    /// osservabile). Chiamato da Stop() e dall'ingresso in emergency_stop via
    /// ApplyConfigPatch (T-016 revisione requisito 2 BLOCCANTE) e da Pause(). Annulla anche i task di
    /// coding-agent registrati (TASK-003c), dopo la terminazione dei processi tracciati, con
    /// <paramref name="codingTaskCancelReason"/> (il motivo che il task mostrera': stop, pausa o emergency_stop).
    /// </summary>
    private void KillRunningProcessesAndPublish(ActionOrigin origin, string correlationId, string codingTaskCancelReason)
    {
        // KillAll runs first: CancelAll invokes token callbacks synchronously, so a misbehaving
        // (blocking or throwing) callback must never delay or skip the process-tree kill.
        var killed = _processes.KillAll();
        var cancelledTasks = _codingTaskCancellation.CancelAll(codingTaskCancelReason);

        // Emergency stop entry (DEC-054): both run after the stop has taken effect; a failed audit write does not skip the event.
        AuditOrDefer(() => _audit.Write(
            actor: ActorLabel(origin),
            action: "processes_killed",
            outcome: "ok",
            reason: $"{killed} processo/i terminato/i",
            detail: $"correlation={correlationId} coding_tasks_cancelled={cancelledTasks}"));

        AuditOrDefer(() =>
        {
            var envelope = _events.BuildEnvelope(
                type: "rz.assistant.processes_killed",
                subject: "ryzhuk-assistant/processes",
                data: new { killed_count = killed },
                actorType: origin.Type == ActionOriginType.OwnerCommand ? ActorType.Owner : ActorType.Ai,
                actorId: ActorLabel(origin),
                visibility: EventVisibility.Owner,
                risk: EventRisk.Medium,
                correlationId: correlationId);
            _events.Publish(envelope);
        });
    }

    private static string ActorLabel(ActionOrigin origin) => origin.Type switch
    {
        ActionOriginType.OwnerCommand => "owner",
        ActionOriginType.SelfInitiative => "ryzhuk-assistant",
        ActionOriginType.UntrustedContent => "untrusted_content",
        _ => "unknown",
    };

    private static ConfigDto ApplyPatch(ConfigDto current, ConfigPatch patch)
    {
        var permissions = current.Permissions;
        if (patch.Permissions is not null)
        {
            var merged = new Dictionary<string, PermissionEntry>(permissions);
            foreach (var (name, entry) in patch.Permissions)
            {
                merged[name] = entry;
            }

            permissions = merged;
        }

        return current with
        {
            AutonomyMode = patch.AutonomyMode ?? current.AutonomyMode,
            Authority = current.Authority with
            {
                ConfirmIrreversibleExternal = patch.ConfirmIrreversibleExternal ?? current.Authority.ConfirmIrreversibleExternal,
                AsrMinConfidence = patch.AsrMinConfidence ?? current.Authority.AsrMinConfidence,
            },
            Permissions = permissions,
            // Already validated by PatchConfig (also for the approval replay); an unparsable value changes nothing.
            PresenceMode = PresenceModes.TryParse(patch.PresenceMode, out var presence) ? PresenceModes.Label(presence) : current.PresenceMode,
        };
    }
}
