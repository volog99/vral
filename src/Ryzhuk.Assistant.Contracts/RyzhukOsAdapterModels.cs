using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Corpo di POST /models/route sull'Adapter (T-018a2, RFC-009 §3.4) - stessi nomi
/// camelCase di `model_routing.RouteRequest` via `_parse_route_request` (server.py):
/// non lo stile snake_case di <see cref="RyzhukJson"/>, quindi ogni proprieta'
/// multi-parola porta un <see cref="JsonPropertyNameAttribute"/> esplicito.
/// </summary>
public sealed record RyzhukOsModelRouteRequest
{
    public required string Alias { get; init; }

    public required string Role { get; init; }

    public string? Risk { get; init; }

    [JsonPropertyName("dataClassification")]
    public string? DataClassification { get; init; }

    [JsonPropertyName("budgetUsd")]
    public string? BudgetUsd { get; init; }

    public string? Purpose { get; init; }
}

/// <summary>Risposta di POST /models/route sull'Adapter - stessi nomi camelCase di `_models_route` (server.py).</summary>
public sealed record RyzhukOsModelRouteResult
{
    [JsonPropertyName("selectedModel")]
    public required string SelectedModel { get; init; }

    [JsonPropertyName("fallbackModel")]
    public string? FallbackModel { get; init; }

    public required string Reason { get; init; }

    public double Confidence { get; init; }

    [JsonPropertyName("expectedCost")]
    public string? ExpectedCost { get; init; }

    public string? Provider { get; init; }

    [JsonPropertyName("costTier")]
    public string? CostTier { get; init; }

    public bool Free { get; init; }

    public string? Warning { get; init; }
}

/// <summary>Corpo di POST /context/build sull'Adapter (T-018a2, RFC-009 §3.3) - stessi nomi camelCase di `_run_context_build` (server.py).</summary>
public sealed record RyzhukOsContextBuildRequest
{
    public required string Query { get; init; }

    [JsonPropertyName("memoryScopes")]
    public IReadOnlyList<IReadOnlyList<string>>? MemoryScopes { get; init; }

    public IReadOnlyList<string>? Constraints { get; init; }

    [JsonPropertyName("tokenBudgetMax")]
    public int? TokenBudgetMax { get; init; }
}

/// <summary>Risposta di POST /context/build sull'Adapter: il run cosi' com'e', nessun campo reinventato lato assistente.</summary>
public sealed record RyzhukOsContextBuildResult
{
    public IReadOnlyDictionary<string, object?> Run { get; init; } = new Dictionary<string, object?>();
}

/// <summary>
/// Modelli tipizzati per TUTTI gli endpoint di `ryzhuk-os-adapter.openapi.yaml` (T-015,
/// requisito A.1): l'Assistant Service e' qui il CHIAMANTE (direzione opposta al proxy
/// del pannello, che chiama /v1/assistant/*). Nessuno di questi record viene esposto
/// as-is sull'API dell'assistente: sono lo strato di trasporto verso Ryzhuk OS.
/// </summary>
public sealed record RyzhukOsIdentityCard
{
    public required string Protocol { get; init; }

    public required string ProtocolVersion { get; init; }

    /// <summary>TASK-019c: every protocol version the peer supports (optional; older peers send only <see cref="ProtocolVersion"/>).</summary>
    [JsonPropertyName("protocolVersions")]
    public IReadOnlyList<string> ProtocolVersions { get; init; } = [];

    public required string RyzhukOsVersion { get; init; }

    public IReadOnlyList<string> Capabilities { get; init; } = [];
}

public sealed record RyzhukOsEmergencyIndicator
{
    /// <summary>null quando Ryzhuk OS non ha uno stato interrogabile davvero (mai inventato, vedi Reason).</summary>
    public bool? Active { get; init; }

    public string? Reason { get; init; }
}

public sealed record RyzhukOsEmergencySummary
{
    public required bool WritesBlocked { get; init; }

    public IReadOnlyDictionary<string, RyzhukOsEmergencyIndicator> Indicators { get; init; } =
        new Dictionary<string, RyzhukOsEmergencyIndicator>();
}

public sealed record RyzhukOsGovernorSignals
{
    public bool TelemetryOk { get; init; }

    public bool LedgerOk { get; init; }

    public bool VerifierOk { get; init; }

    public string? VerifierReason { get; init; }
}

/// <summary>GET /state — riepilogo reale (RFC-008 §3.2). Campi extra non tipizzati (offices/workflows/models/tools/tasks) restano oggetti opachi: bastano al grafo/allo status, nessun bisogno di ridefinirne lo schema qui.</summary>
public sealed record RyzhukOsStateSummary
{
    public required string RyzhukOsVersion { get; init; }

    public IReadOnlyDictionary<string, object?> Health { get; init; } = new Dictionary<string, object?>();

    public required string GovernorMode { get; init; }

    public RyzhukOsGovernorSignals? GovernorSignals { get; init; }

    public IReadOnlyDictionary<string, string> GovernorModeByClass { get; init; } = new Dictionary<string, string>();

    public required RyzhukOsEmergencySummary Emergency { get; init; }

    public IReadOnlyDictionary<string, object?> Offices { get; init; } = new Dictionary<string, object?>();

    public IReadOnlyDictionary<string, object?> Workflows { get; init; } = new Dictionary<string, object?>();

    public IReadOnlyDictionary<string, object?> Models { get; init; } = new Dictionary<string, object?>();

    public IReadOnlyDictionary<string, object?> Tools { get; init; } = new Dictionary<string, object?>();

    public IReadOnlyDictionary<string, object?> Tasks { get; init; } = new Dictionary<string, object?>();

    /// <summary>Sempre false: Ryzhuk OS, se risponde, e' la fonte reale di se stesso (D9).</summary>
    public bool Mock { get; init; }
}

public sealed record RyzhukOsTaskRequest
{
    public required string Office { get; init; }

    public required string Title { get; init; }

    public string? Detail { get; init; }
}

public sealed record RyzhukOsTaskResult
{
    public IReadOnlyDictionary<string, object?> Task { get; init; } = new Dictionary<string, object?>();
}

public sealed record RyzhukOsProposalRequest
{
    public string? AgentName { get; init; }

    public required string Path { get; init; }

    public required string Search { get; init; }

    public required string Replace { get; init; }

    public string? Why { get; init; }

    public int Occurrences { get; init; } = 1;
}

public sealed record RyzhukOsProposalResult
{
    public IReadOnlyDictionary<string, object?> Proposal { get; init; } = new Dictionary<string, object?>();
}

// ----------------------------------------------------------- memoria condivisa (T-018b3a)

/// <summary>Un ricordo condiviso restituito da GET /memory/search sull'Adapter - stessi nomi camelCase di `assistant_adapter.search_shared_memory` (server.py). Un `secret` arriva gia' mascherato: <see cref="Text"/> non e' mai il testo vero in quel caso.</summary>
public sealed record RyzhukOsMemorySearchHit
{
    public required string Id { get; init; }

    public required string Level { get; init; }

    [JsonPropertyName("scopeId")]
    public required string ScopeId { get; init; }

    public string Title { get; init; } = "";

    public required string Text { get; init; }

    public required string Status { get; init; }

    public required string Sensitivity { get; init; }

    public double Score { get; init; }
}

/// <summary>Risposta di GET /memory/search sull'Adapter.</summary>
public sealed record RyzhukOsMemorySearchResult
{
    public IReadOnlyList<RyzhukOsMemorySearchHit> Results { get; init; } = [];

    [JsonPropertyName("commandId")]
    public string? CommandId { get; init; }
}

/// <summary>
/// Un candidato di POST /memory/propose sull'Adapter - stessi nomi camelCase di
/// `_curator_candidate` (server.py, RFC-009 §3.2): il curatore decide sempre, mai una
/// scrittura diretta da qui.
/// </summary>
public sealed record RyzhukOsMemoryCandidate
{
    public required string Level { get; init; }

    [JsonPropertyName("scopeId")]
    public required string ScopeId { get; init; }

    public required string Text { get; init; }

    public string? Title { get; init; }

    public double? Importance { get; init; }

    public double? Confidence { get; init; }

    public string? Sensitivity { get; init; }

    [JsonPropertyName("sourceKind")]
    public string? SourceKind { get; init; }

    [JsonPropertyName("sourceRef")]
    public string? SourceRef { get; init; }

    [JsonPropertyName("targetId")]
    public string? TargetId { get; init; }
}

public sealed record RyzhukOsMemoryProposeRequest
{
    public required IReadOnlyList<RyzhukOsMemoryCandidate> Candidates { get; init; }
}

/// <summary>
/// Esito di POST /memory/propose sull'Adapter: stessa forma di
/// `memory_curator.curate_candidates` (saved/queued/discardedDuplicates/lockedSkipped/
/// errors) - ogni elemento resta un dizionario opaco (stesso stile di
/// <see cref="RyzhukOsTaskResult"/>/<see cref="RyzhukOsProposalResult"/>), nessuno schema
/// duplicato lato assistente per una forma che varia per esito.
/// </summary>
public sealed record RyzhukOsMemoryProposeOutcome
{
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Saved { get; init; } = [];

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Queued { get; init; } = [];

    [JsonPropertyName("discardedDuplicates")]
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> DiscardedDuplicates { get; init; } = [];

    [JsonPropertyName("lockedSkipped")]
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> LockedSkipped { get; init; } = [];

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Errors { get; init; } = [];
}

public sealed record RyzhukOsMemoryProposeResult
{
    public required RyzhukOsMemoryProposeOutcome Result { get; init; }

    [JsonPropertyName("commandId")]
    public string? CommandId { get; init; }
}

public sealed record RyzhukOsAuditResult
{
    public IReadOnlyDictionary<string, object?> Audit { get; init; } = new Dictionary<string, object?>();

    public string? CommandId { get; init; }
}

// ----------------------------------------------------------- permessi (RFC-008 §5)

/// <summary>
/// Lo stato di un permesso nel corpo di <c>PUT /permissions</c> sull'Adapter - stato
/// (on/off) + scope (RFC-008 §5: "ogni permesso ha due proprieta'"). Lo scope resta
/// informativo/lato Assistant: Ryzhuk OS applica solo lo stato (<c>assistant_adapter.py</c>,
/// <c>_requested_state</c>).
/// </summary>
public sealed record RyzhukOsPermissionEntryDto
{
    public required string State { get; init; }

    public IReadOnlyList<string> Scope { get; init; } = [];
}

/// <summary>Corpo di <c>PUT /permissions</c>: la matrice D8 dell'Assistant, per nome di permesso.</summary>
public sealed record RyzhukOsPermissionSyncRequest
{
    public required IReadOnlyDictionary<string, RyzhukOsPermissionEntryDto> Permissions { get; init; }
}

/// <summary>
/// Risposta di <c>PUT</c>/<c>GET /permissions</c>: i livelli EFFETTIVI applicati in
/// <c>permissions.py</c> per l'agente <c>ryzhuk-assistant</c> - chiavi = capacita' di
/// Ryzhuk OS (es. "comandi", "memoria"), non i nomi D8 dell'Assistant: gia' tradotti
/// dalla mappa fissa lato Ryzhuk OS.
/// </summary>
public sealed record RyzhukOsPermissionLevelsDto
{
    public IReadOnlyDictionary<string, string> Permissions { get; init; } = new Dictionary<string, string>();
}

public sealed record RyzhukOsPermissionDiffEntry
{
    public required string Before { get; init; }

    public required string Requested { get; init; }

    public required string After { get; init; }
}

/// <summary>Risposta di <c>PUT /permissions</c>: i livelli applicati, il diff, i permessi accettati-ma-senza-capacita'-equivalente e quelli bloccati (sempre e solo governor_manage).</summary>
public sealed record RyzhukOsPermissionSyncResult
{
    [System.Text.Json.Serialization.JsonRequired]
    public IReadOnlyDictionary<string, string> Applied { get; init; } = new Dictionary<string, string>();

    [System.Text.Json.Serialization.JsonRequired]
    public IReadOnlyDictionary<string, RyzhukOsPermissionDiffEntry> Diff { get; init; } =
        new Dictionary<string, RyzhukOsPermissionDiffEntry>();

    [System.Text.Json.Serialization.JsonRequired]
    public IReadOnlyList<string> Unmapped { get; init; } = [];

    [System.Text.Json.Serialization.JsonRequired]
    public IReadOnlyList<string> Blocked { get; init; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("commandId")]
    public string? CommandId { get; init; }
}

/// <summary>Corpo `{"inbox": {...}}` di una `PendingApproval` (202) su `POST /tasks` (self_initiative).</summary>
public sealed record RyzhukOsInboxItem
{
    public IReadOnlyDictionary<string, object?> Inbox { get; init; } = new Dictionary<string, object?>();
}

// ------------------------------------- profili dei modelli locali (T-041b, RFC-011 §3.2)

/// <summary>
/// I parametri di generazione di un profilo (`data/local-model-profile.schema.json`,
/// gruppo "generation") - stessi nomi snake_case del contratto, convertiti dalla
/// naming policy di default di <see cref="RyzhukJson"/> (nessun attributo esplicito
/// necessario: <c>NumCtx</c> -&gt; <c>num_ctx</c> ecc.). <see cref="Think"/> resta
/// opaco: il contratto lo dichiara bool|"low"|"medium"|"high", un'unione che questo
/// lato non ha bisogno di validare (solo Ryzhuk OS lo fa).
/// </summary>
public sealed record RyzhukOsLocalModelProfileGeneration
{
    public double? Temperature { get; init; }

    public double? TopP { get; init; }

    public int? TopK { get; init; }

    public double? MinP { get; init; }

    public int? NumCtx { get; init; }

    public int? NumPredict { get; init; }

    public double? RepeatPenalty { get; init; }

    public int? RepeatLastN { get; init; }

    public int? Seed { get; init; }

    public IReadOnlyList<string>? Stop { get; init; }

    public object? Think { get; init; }

    public string? Format { get; init; }

    /// <summary>Members of the contract this record does not model (kept so a read-then-forward never drops them).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? ExtensionData { get; init; }
}

/// <summary>I limiti di un profilo (gruppo "limits" del contratto) - stessa convenzione di nomi di <see cref="RyzhukOsLocalModelProfileGeneration"/>.</summary>
public sealed record RyzhukOsLocalModelProfileLimits
{
    public int? MaxInputTokens { get; init; }

    public int? MaxOutputTokens { get; init; }

    public double? TimeoutS { get; init; }

    public int? ParallelRequests { get; init; }

    public string? KeepAlive { get; init; }

    public double? VramMaxGb { get; init; }

    public int? MaxCallsPerHour { get; init; }

    public int? MaxTokensPerDay { get; init; }

    /// <summary>Allowed time windows <c>HH:MM-HH:MM</c>; empty = always. Part of the contract, so it must survive a round trip.</summary>
    public IReadOnlyList<string>? AllowedHours { get; init; }

    /// <summary>Members of the contract this record does not model (kept so a read-then-forward never drops them).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? ExtensionData { get; init; }
}

/// <summary>
/// Un profilo di modello locale (RFC-011 §3.1, T-040): fonte UNICA Ryzhuk OS
/// (<c>data/local_models/{id}.json</c>, letto/scritto SOLO tramite l'Adapter, T-041b
/// requisito 1). Solo i campi che l'Assistant usa davvero sono tipizzati
/// (<see cref="Generation"/>/<see cref="Limits"/>, il collegamento a
/// <c>ModelRegistry</c>, T-041b requisito 2); identita'/ruoli/istruzioni/regole/qualita'
/// restano dizionari opachi - Ryzhuk OS e' l'unico che li valida e li applica, qui si
/// mostrano/inoltrano cosi' come sono, mai reinterpretati.
/// </summary>
public sealed record RyzhukOsLocalModelProfile
{
    public required string Id { get; init; }

    public required string OllamaTag { get; init; }

    public int Revision { get; init; }

    public string? SchemaVersion { get; init; }

    public string? Digest { get; init; }

    public string? Origin { get; init; }

    public string? License { get; init; }

    public bool Enabled { get; init; }

    public IReadOnlyDictionary<string, object?> Roles { get; init; } = new Dictionary<string, object?>();

    public RyzhukOsLocalModelProfileGeneration Generation { get; init; } = new();

    public IReadOnlyDictionary<string, object?>? Instructions { get; init; }

    public RyzhukOsLocalModelProfileLimits Limits { get; init; } = new();

    public IReadOnlyDictionary<string, object?>? Rules { get; init; }

    public IReadOnlyDictionary<string, object?>? Quality { get; init; }

    public string? CreatedAt { get; init; }

    public string? UpdatedAt { get; init; }

    /// <summary>Members of the contract this record does not model (kept so a read-then-forward never drops them).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? ExtensionData { get; init; }
}

/// <summary>Risposta di <c>GET /local-models/profiles</c> sull'Adapter.</summary>
public sealed record RyzhukOsLocalModelProfileListResult
{
    public IReadOnlyList<RyzhukOsLocalModelProfile> Profiles { get; init; } = [];
}

/// <summary>Risposta di <c>GET /local-models/profiles/{id}</c> sull'Adapter.</summary>
public sealed record RyzhukOsLocalModelProfileGetResult
{
    public required RyzhukOsLocalModelProfile Profile { get; init; }
}

/// <summary>Risposta di <c>PUT /local-models/profiles/{id}</c> sull'Adapter.</summary>
public sealed record RyzhukOsLocalModelProfilePutResult
{
    public required RyzhukOsLocalModelProfile Profile { get; init; }

    [JsonPropertyName("commandId")]
    public string? CommandId { get; init; }
}

/// <summary>
/// Esito di ogni chiamata del client verso l'Adapter (T-015, requisito A.1: "niente
/// eccezioni non gestite"): <see cref="Unreachable"/> copre rete assente/timeout/5xx,
/// <see cref="Blocked"/> il 423 (emergenza attiva su Ryzhuk OS, D7), <see cref="Denied"/>
/// il 401/403 (token peer errato o origine non fidata), <see cref="ClientError"/> un 400/404
/// inatteso. Mai un'eccezione che risale al chiamante.
/// </summary>
public enum RyzhukOsAdapterOutcome
{
    Ok,
    Unreachable,
    Blocked,
    Denied,
    ClientError,

    /// <summary>402 su POST /models/chat (T-019b): tetto di spesa della missione superato.</summary>
    BudgetExceeded,
}

public sealed record RyzhukOsAdapterResult<T>
{
    public required RyzhukOsAdapterOutcome Outcome { get; init; }

    public T? Value { get; init; }

    public int? StatusCode { get; init; }

    public string? Error { get; init; }

    public bool IsOk => Outcome == RyzhukOsAdapterOutcome.Ok;

    public static RyzhukOsAdapterResult<T> Ok(T value, int statusCode) => new() { Outcome = RyzhukOsAdapterOutcome.Ok, Value = value, StatusCode = statusCode };

    public static RyzhukOsAdapterResult<T> Failure(RyzhukOsAdapterOutcome outcome, string error, int? statusCode = null) =>
        new() { Outcome = outcome, Error = error, StatusCode = statusCode };
}

/// <summary>Stato della replica dell'audit verso Ryzhuk OS (T-015, requisito A.2), esposto in GET /status.</summary>
public sealed record AuditReplicaStatusDto
{
    public required int Queued { get; init; }

    public string? LastSentAt { get; init; }

    public string? LastError { get; init; }

    /// <summary>Envelopes dropped because they could not be queued for replication since the process started (explicit audit gap; 0 = none).</summary>
    public int EnqueueFailures { get; init; }

    /// <summary>Exception TYPE name of the last enqueue failure (never a message or payload); null when there was none.</summary>
    public string? LastEnqueueError { get; init; }

    /// <summary>Exceptions that escaped one round of the replication send loop since the process started (0 = none).</summary>
    public int SendFailures { get; init; }

    /// <summary><c>send_loop: &lt;ExceptionType&gt;</c> of the last send-loop failure (never a message); null when there was none.</summary>
    public string? LastSendError { get; init; }
}
