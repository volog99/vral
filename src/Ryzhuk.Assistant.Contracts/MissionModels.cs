using System.Text.Json.Serialization;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Stato interno di una missione (T-019b requisito 2): piu' fine del `Mission.status`
/// dell'OpenAPI (planned/running/waiting_approval/blocked/done/cancelled/rolled_back,
/// RFC-008 §7) — quello resta la vista pubblica del pannello; questo e' lo stato del
/// motore che guida checkpoint/ripresa/revisione. <see cref="MissionDto"/> mappa questo
/// verso l'enum pubblico per /missions.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MissionStatus
{
    [JsonStringEnumMemberName("draft")]
    Draft,

    [JsonStringEnumMemberName("running")]
    Running,

    [JsonStringEnumMemberName("paused")]
    Paused,

    [JsonStringEnumMemberName("awaiting_approval")]
    AwaitingApproval,

    [JsonStringEnumMemberName("completed")]
    Completed,

    [JsonStringEnumMemberName("failed")]
    Failed,

    [JsonStringEnumMemberName("cancelled")]
    Cancelled,
}

/// <summary>Corpo di POST /missions (T-019b requisito 2; campi <see cref="RepositoryId"/>/<see cref="BaseRef"/> aggiunti in modo additivo da T-061, RFC-020 §4).</summary>
public sealed record MissionCreateRequest
{
    public required string Goal { get; init; }

    /// <summary>Riferimento/testo del task contract che ha originato la missione.</summary>
    public string? TaskContract { get; init; }

    /// <summary>Cartella di lavoro consentita (deve stare nello scope di LocalTools). Ignorata quando <see cref="RepositoryId"/> e' presente: la cartella di lavoro effettiva e' allora il worktree isolato creato da <c>IWorktreeManager</c>.</summary>
    public string WorkingFolder { get; init; } = "";

    public required string Branch { get; init; }

    public required decimal BudgetCapEur { get; init; }

    /// <summary>TASK-044b1: scadenza propria della missione (UTC). Null = default dei tetti globali (creazione + durata massima). Mai oltre il tetto globale del proprietario (<c>mission_limit_exceeds_cap</c>).</summary>
    public DateTimeOffset? DeadlineUtc { get; init; }

    /// <summary>TASK-044b1: numero massimo di passi della missione. Null = tetto globale.</summary>
    public int? MaxSteps { get; init; }

    /// <summary>TASK-044b1: numero massimo di giri di revisione. Null = tetto globale.</summary>
    public int? MaxReviewCycles { get; init; }

    public IReadOnlyList<string> AcceptanceCriteria { get; init; } = [];

    /// <summary>T-061 (RFC-020 §4): id di un repository configurato in <c>command-allowlist.json</c>. Se presente, la missione lavora in un <c>git worktree</c> isolato (branch <c>rz/&lt;id missione&gt;</c>) invece che sulla copia di lavoro del proprietario, ed esegue comandi solo attraverso il Command Broker.</summary>
    public string? RepositoryId { get; init; }

    /// <summary>Riferimento (branch/tag/commit) da cui creare il worktree quando <see cref="RepositoryId"/> e' presente. Default "main" se omesso.</summary>
    public string? BaseRef { get; init; }
}

/// <summary>Vista pubblica di una missione, per /missions (Mission dell'OpenAPI, RFC-008 §7, esteso con i campi del requisito 2).</summary>
public sealed record MissionDto
{
    public required string Id { get; init; }

    public required string Goal { get; init; }

    /// <summary>Stato pubblico OpenAPI: planned/running/waiting_approval/blocked/done/cancelled/rolled_back.</summary>
    public required string Status { get; init; }

    public AutonomyMode AutonomyMode { get; init; } = Ryzhuk.Assistant.Contracts.AutonomyMode.Mission;

    /// <summary>Stato interno del motore (T-019b requisito 2), per il Developer tab e per i test.</summary>
    public required MissionStatus EngineStatus { get; init; }

    public string? TaskContract { get; init; }

    public required string WorkingFolder { get; init; }

    public required string Branch { get; init; }

    /// <summary>T-061: id del repository governato dal Command Broker/Worktree Manager, se la missione lavora in un worktree isolato (null = comportamento precedente).</summary>
    public string? RepositoryId { get; init; }

    public required decimal BudgetCapEur { get; init; }

    public decimal SpentEur { get; init; }

    /// <summary>TASK-044b1: limiti propri della missione (null = tetto globale del proprietario). Solo lettura qui: si cambiano solo dall'endpoint riservato al proprietario (044b2).</summary>
    public string? DeadlineUtc { get; init; }

    public int? MaxSteps { get; init; }

    public int? MaxReviewCycles { get; init; }

    public IReadOnlyList<string> AcceptanceCriteria { get; init; } = [];

    public int StepCount { get; init; }

    public int ReviewCycles { get; init; }

    public string? PauseReason { get; init; }

    public string? Diff { get; init; }

    /// <summary>T-061f requisito 8: comando che il proprietario esegue, dal proprio repository (mai automatico), per importare il branch consegnato dopo che la missione e' arrivata a awaiting_approval/completed: <c>git fetch "&lt;quarantena&gt;" rz/&lt;id&gt;:rz/&lt;id&gt;</c>. Null finche' nessuna consegna in quarantena e' ancora riuscita.</summary>
    public string? ImportCommand { get; init; }

    public string? Summary { get; init; }

    public required string CreatedAt { get; init; }

    public required string UpdatedAt { get; init; }

    /// <summary>Passi eseguiti (T-019b requisito 3, dettaglio di GET /missions/{id}): tool_call con esito, git.branch, review_requested/approved/changes_requested, budget_exceeded/kill_switch, subtask_enqueued. Solo su GET /missions/{id} (null, quindi omesso dal JSON, su GET /missions per non appesantire l'elenco).</summary>
    public IReadOnlyList<MissionStepDto>? Steps { get; init; }
}

/// <summary>Un passo della missione per il dettaglio di GET /missions/{id} (T-019b requisito 3).</summary>
public sealed record MissionStepDto
{
    public required int StepIndex { get; init; }

    public required string Kind { get; init; }

    /// <summary>JSON del dettaglio, gia' serializzato da MissionRunner (nome/argomenti/esito del tool, motivo della pausa, verdetto del revisore...): passato cosi' com'e', non ri-decodificato, cosi' il Developer tab vede esattamente cosa e' stato scritto nel checkpoint.</summary>
    public required string DetailJson { get; init; }

    public required string At { get; init; }
}

// ------------------------------------------------------------------------------
// Chat verso Ryzhuk OS (T-019a, POST /api/assistant-adapter/v1/models/chat):
// formato in stile OpenAI Chat Completions (T-019b, testo dell'incarico).
// ------------------------------------------------------------------------------

public sealed record RyzhukOsChatMessage
{
    public required string Role { get; init; }

    public string? Content { get; init; }

    /// <summary>Richiesto quando Role == "tool": id della tool_call a cui questo messaggio risponde.</summary>
    public string? ToolCallId { get; init; }

    public string? Name { get; init; }

    public IReadOnlyList<RyzhukOsToolCall>? ToolCalls { get; init; }
}

public sealed record RyzhukOsToolCall
{
    public required string Id { get; init; }

    public string Type { get; init; } = "function";

    public required RyzhukOsToolCallFunction Function { get; init; }
}

public sealed record RyzhukOsToolCallFunction
{
    public required string Name { get; init; }

    /// <summary>JSON serializzato degli argomenti (come in OpenAI Chat Completions).</summary>
    public required string Arguments { get; init; }
}

public sealed record RyzhukOsToolDescriptorDto
{
    public string Type { get; init; } = "function";

    public required RyzhukOsToolFunctionDto Function { get; init; }
}

public sealed record RyzhukOsToolFunctionDto
{
    public required string Name { get; init; }

    public required string Description { get; init; }

    public object? Parameters { get; init; }
}

public sealed record RyzhukOsChatRequest
{
    public required IReadOnlyList<RyzhukOsChatMessage> Messages { get; init; }

    public IReadOnlyList<RyzhukOsToolDescriptorDto>? Tools { get; init; }

    /// <summary>Nome modello esplicito, oppure ruolo (es. "executor", "reviewer") da instradare lato Ryzhuk OS.</summary>
    public string? Model { get; init; }

    public string? Role { get; init; }

    public string? MissionId { get; init; }

    public decimal? BudgetEur { get; init; }
}

public sealed record RyzhukOsChatUsage
{
    public int PromptTokens { get; init; }

    public int CompletionTokens { get; init; }
}

public sealed record RyzhukOsChatResponse
{
    public required RyzhukOsChatMessage Message { get; init; }

    public RyzhukOsChatUsage? Usage { get; init; }

    public decimal? CostEur { get; init; }

    public string? Model { get; init; }
}

/// <summary>Corpo di errore atteso su 402 (tetto di spesa superato) e altri errori applicativi di /models/chat.</summary>
public sealed record RyzhukOsChatErrorBody
{
    public string? Error { get; init; }

    public string? Reason { get; init; }
}
