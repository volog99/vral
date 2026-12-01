using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Observability;
using Ryzhuk.Assistant.Core.Policy;
using Ryzhuk.Assistant.Core.Registries;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Quarantine;
using Ryzhuk.Assistant.Core.RyzhukOs;
using Ryzhuk.Assistant.Core.Worktree;

namespace Ryzhuk.Assistant.Core.Missions;

/// <summary>
/// Motore di esecuzione di una missione (T-019b requisiti 2-4): un turno = una chiamata
/// a Ryzhuk OS (/models/chat) piu' l'esecuzione dei tool_calls richiesti, con checkpoint
/// SQLite (<see cref="MissionStore"/>) dopo OGNI turno — nessuno stato vive solo in
/// memoria fra un turno e l'altro, quindi la ripresa dopo un riavvio e' semplicemente
/// "rileggi il record e continua" (<see cref="ResumeAsync"/> non e' un percorso
/// speciale: e' lo stesso <see cref="ContinueAsync"/> di un turno normale).
///
/// Esecutore/revisore separati (requisito 4): l'esecutore propone tool_calls finche' non
/// risponde senza altri tool_calls ("penso di aver finito"); a quel punto il revisore
/// legge diff + esito dei passi eseguiti e decide approve/changes_requested. Regola
/// no-loop (AI_COST_ROUTING_AND_CLINE.md §4.2.4): al massimo 3 giri di revisione, poi
/// `awaiting_approval` — nessun rilancio a tempo indeterminato tra i due ruoli.
///
/// Composizione Microsoft Agent Framework (T-019b requisito 1): ogni turno costruisce un
/// <see cref="ChatClientAgent"/> (executor o reviewer, mai gli stessi due oggetti riusati
/// fra un turno e l'altro — coerente col resto della classe, "nessuno stato in memoria")
/// sopra <see cref="RyzhukOsChatClient"/> (IChatClient), con gli strumenti della missione
/// dichiarati come <see cref="AITool"/> del framework (<see cref="ExecutorAiTools"/>,
/// schema JSON derivato per riflessione dalla firma del delegato). NIENTE piu' chiamate
/// dirette a <see cref="RyzhukOsAdapterClient.ChatAsync"/> da qui: passano tutte da
/// RyzhukOsChatClient.GetResponseAsync (chiamato internamente da ChatClientAgent.RunAsync).
/// <see cref="ChatClientAgentOptions.UseProvidedChatClientAsIs"/> = true, DELIBERATAMENTE:
/// disabilita l'invocazione automatica dei tool che il framework applicherebbe di default,
/// perche' il contratto (requisito 2) richiede un checkpoint SQLite dopo OGNI tool_call
/// (<see cref="ExecuteToolCallAsync"/>, dispatch manuale invariato) — un ciclo automatico
/// del framework tool-call/risposta/tool-call dentro una singola RunAsync perderebbe quella
/// granularita' in caso di crash a meta'. Checkpoint/ripresa restano quindi quelli GIA'
/// esistenti di <see cref="MissionStore"/> (trascrizione JSON nel formato
/// <see cref="RyzhukOsChatMessage"/>, non nel formato di sessione del framework): il
/// framework NON offre un proprio meccanismo di persistenza che scriva nello stesso SQLite,
/// quindi qui si converte avanti e indietro a ogni turno (<see cref="ToAgentMessage"/>/
/// <see cref="ToWireMessage"/>) invece di adottare il suo.
/// </summary>
public sealed class MissionRunner
{
    private const int MaxReviewCycles = 3;
    /// <summary>
    /// Turni massimi per UNA esecuzione (difesa contro un ciclo senza uscita, non un criterio
    /// del contratto). Collaudo reale del 29/09: 40 turni bastavano appena a esplorare un
    /// monorepo e la missione finiva "failed" perdendo il lavoro. Ora predefinito 150,
    /// configurabile con RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN (10-1000), e al limite la
    /// missione va in PAUSA riprendibile (clone conservato), non in errore.
    /// </summary>
    public static int ResolveTurnsPerRun() =>
        int.TryParse(Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_MISSION_TURNS_PER_RUN"), out var turns) && turns is >= 10 and <= 1000
            ? turns
            : 150;
    private const string NotExecutedLimitText = "not executed: mission limit";
    private const int MaxToolOutputChars = 4000; // stesso limite di LocalTools (MaxOutputChars).
    private const int MaxFsSearchFilesScanned = 500;
    private const int MaxFsSearchMatches = 200;
    private static readonly string[] FsSearchSkipDirNames = [".git", "bin", "obj", "node_modules"];

    /// <summary>T-061 REVIEW2 N1 (BLOCCANTE): marcatore interno (mai visto dal modello/dal proprietario — intercettato e rimosso PRIMA di finire nella trascrizione, vedi il ciclo dei tool_call in <see cref="ContinueAsync"/>) che <see cref="ExecuteToolCallAsync"/> usa per segnalare che il Command Broker ha rilevato una manomissione del file '.git' del worktree: la missione va fermata (Failed), non trattata come un tool_call fallito da correggere.</summary>
    private const string SecurityIncidentPrefix = "\u0000SECURITY_INCIDENT\u0000";

    /// <summary>T-061 REVIEW2 N4 (IMPORTANTE): stesso meccanismo di <see cref="SecurityIncidentPrefix"/> per un comando 'network: "install"' negato perche' la missione ha modificato un manifest di dipendenze rispetto a BaseSha — la missione va in AwaitingApproval, non trattata come un tool_call fallito da correggere.</summary>
    private const string RequiresApprovalPrefix = "\u0000REQUIRES_APPROVAL\u0000";

    private readonly MissionStore _store;
    private readonly RyzhukOsAdapterClient _adapter;
    private readonly LocalTools _localTools;
    private readonly AuditLedger _audit;
    private readonly AssistantEventBus _events;
    private readonly MissionCancellationRegistry _cancellation;
    private readonly ICommandBroker _commandBroker;
    private readonly IWorktreeManager _worktrees;
    private readonly IMissionQuarantine _quarantine;
    private readonly ToolSelector _toolSelector;
    private readonly IMissionContextProvider _contextProvider;
    private readonly MissionLimitEnforcer _limits;
    private readonly CapabilityEmergencyStop _emergencyStop;
    private readonly IPermissionCheck _permissionCheck;
    private readonly StoredSecretRedaction _redaction;

    /// <summary>SECFIX1: pause reason of a mission halted by the emergency stop (the owner resumes it after leaving the stop).</summary>
    public const string EmergencyStopReason = "emergency_stop";
    private const string NotExecutedPauseText = "not executed: mission interrupted";
    private const string NotExecutedStopText = "not executed: emergency stop";

    public MissionRunner(MissionStore store, RyzhukOsAdapterClient adapter, LocalTools localTools, AuditLedger audit, AssistantEventBus events, MissionCancellationRegistry cancellation, ICommandBroker commandBroker, IWorktreeManager worktrees, IMissionQuarantine quarantine, IMissionContextProvider contextProvider, MissionLimitEnforcer limits, CapabilityEmergencyStop emergencyStop, IPermissionCheck permissionCheck, StoredSecretRedaction? redaction = null, ToolSelector? toolSelector = null)
    {
        _toolSelector = toolSelector ?? new ToolSelector();
        _redaction = redaction ?? StoredSecretRedaction.Default;
        _emergencyStop = emergencyStop;
        _permissionCheck = permissionCheck;
        _contextProvider = contextProvider;
        _limits = limits;
        _store = store;
        _adapter = adapter;
        _localTools = localTools;
        _audit = audit;
        _events = events;
        _cancellation = cancellation;
        _commandBroker = commandBroker;
        _worktrees = worktrees;
        _quarantine = quarantine;
    }

    /// <summary>
    /// Lease in-process per missione (T-061 IMPORTANTE I6, difesa in profondita'): il
    /// contratto e' gia' "un solo worker alla volta per missione" via
    /// <see cref="IMissionQueue.DequeueAsync"/> (marca "in carico" nella stessa
    /// transazione SQLite in cui legge), ma questo lock rende l'invariante VERO anche
    /// se un chiamante bypassasse la coda (un bug futuro, un test, un altro punto di
    /// ingresso): due chiamate concorrenti a <see cref="RunToCompletionAsync"/> per lo
    /// STESSO id non eseguono mai due turni in parallelo sullo stesso checkpoint.
    /// QUALFIX1 S6 (R6): the table is a set of the ids being run RIGHT NOW (never one semaphore per id for the process lifetime). The lease is
    /// try-acquire only (nobody ever waits on it), so there is no waiter that could still hold a removed entry: <c>TryAdd</c> is the atomic
    /// claim, and the owner alone removes its entry in <c>finally</c>, which cannot hand the lease to a second runner while the first still runs.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> MissionLeases = new(StringComparer.Ordinal);

    /// <summary>SECFIX1: true while a worker of this process runs the mission (it then pauses itself on the emergency stop; nobody else may write its record).</summary>
    /// <summary>QUALFIX1 S6 (R6) test seam: true while the lease table still holds an entry for the id (it must be empty once the run ended).</summary>
    internal static bool HasLeaseEntry(string missionId) => MissionLeases.ContainsKey(missionId);

    internal static bool IsLeased(string missionId) => MissionLeases.ContainsKey(missionId);

    /// <summary>Esegue la missione fino a uno stato terminale del turno corrente (completed/failed/paused/awaiting_approval/cancelled) o al tetto di sicurezza. Idempotente: rilanciata su una missione gia' in uno stato terminale non fa nulla (usato sia per l'avvio sia per la ripresa dopo riavvio, sia dal worker della coda — T-019b3 requisito 1/4).</summary>
    public async Task<MissionRecord> RunToCompletionAsync(string missionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!MissionLeases.TryAdd(missionId, 0))
        {
            // Un'altra esecuzione e' gia' in corso per questa missione (T-061 IMPORTANTE
            // I6): mai un secondo giro in parallelo sullo stesso checkpoint - si ritorna
            // lo stato attuale cosi' com'e', il chiamante lo rilegge con GET /missions/{id}.
            return _store.Get(missionId) ?? throw new InvalidOperationException($"missione non trovata: {missionId}");
        }

        // OBS1a: one trace per run of a mission; the model, executor and tool calls below are its child spans.
        using var trace = AssistantTelemetry.Start(SpanKinds.Mission, newTrace: true);
        AssistantTelemetry.Set(trace, SpanAttributes.SubjectId, missionId);
        using var usage = Budget.UsageScope.Enter(missionId); // OBS1b: paid calls below count against this mission
        try
        {
            var record = await RunToCompletionLockedAsync(missionId, ct).ConfigureAwait(false);
            AssistantTelemetry.Set(trace, SpanAttributes.Outcome, record.Status.ToString().ToLowerInvariant());
            return record;
        }
        finally
        {
            MissionLeases.TryRemove(missionId, out _);
        }
    }

    private async Task<MissionRecord> RunToCompletionLockedAsync(string missionId, CancellationToken ct)
    {
        // INCARICO MIS requisito 3: contesto del repository calcolato UNA volta per
        // esecuzione (avvio, ripresa dopo pausa/riavvio, worker della coda), mai
        // persistito nella trascrizione: alla ripresa si ricalcola sullo stato attuale
        // del worktree (deterministico, IMissionContextProvider).
        string? repositoryContext = null;
        var turnsPerRun = ResolveTurnsPerRun();
        for (var i = 0; i < turnsPerRun; i++)
        {
            var mission = _store.Get(missionId) ?? throw new InvalidOperationException($"missione non trovata: {missionId}");
            if (mission.Status is not (MissionStatus.Draft or MissionStatus.Running))
            {
                return mission;
            }

            // SECFIX1 (audit F1): the emergency stop is checked before EVERY turn, ahead of everything else (also on a mission reclaimed
            // after a restart): under the stop no model turn and no tool call starts, the mission is paused, resumable once the stop is left.
            if (_emergencyStop.IsActive)
            {
                return PauseForEmergencyStop(mission);
            }

            // PERMREAL1C: repo_read is re-checked before EVERY turn (also a mission created, queued or reclaimed before the owner switched
            // it off): off means no model turn and no tool call, the mission is paused with a reason the owner can read.
            if (RepoReadDenied(mission) is { } repoReadVerdict)
            {
                return PauseForRepoRead(mission, repoReadVerdict);
            }

            // T-019b3 requisito 3: punto sicuro fra un turno e l'altro — mai a meta' di un
            // comando (l'altro punto di controllo e' dentro ContinueAsync, fra un tool_call
            // e l'altro dello STESSO turno).
            if (_cancellation.TryConsume(missionId, out var target, out var reason))
            {
                return ApplyStop(mission, target, reason);
            }

            // TASK-044b1: the level 4 limits (budget, deadline, steps, review cycles) are checked BEFORE every turn, after the
            // owner's stop request (which wins) and before anything is built or sent: a hit pauses the mission fail closed.
            if (_limits.Enforce(mission) is { } limited)
            {
                PublishMissionEvent(limited, "rz.assistant.mission_paused", EventRisk.Medium);
                return limited;
            }

            repositoryContext ??= await BuildRepositoryContextAsync(mission, ct).ConfigureAwait(false);
            var next = await ContinueAsync(mission, repositoryContext, ct).ConfigureAwait(false);
            if (next.Status is not (MissionStatus.Draft or MissionStatus.Running))
            {
                return next;
            }
        }

        var stuck = _store.Get(missionId)!;
        var paused = stuck with
        {
            Status = MissionStatus.Paused,
            PauseReason = $"limite di {turnsPerRun} turni per esecuzione raggiunto senza uno stato terminale: controlla i passi e riprendi con /resume (il lavoro nel clone e' conservato)",
            UpdatedAt = Now(),
        };
        _store.AppendStep(paused.Id, paused.StepCount, "turn_limit", JsonSerializer.Serialize(new { turns = turnsPerRun }, RyzhukJson.Options));
        _store.Save(paused);
        _audit.Write(actor: $"assistant:mission:{paused.Id}", action: "mission.pause", outcome: "paused", reason: paused.PauseReason ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{paused.Id}");
        PublishMissionEvent(paused, "rz.assistant.mission_paused", EventRisk.Medium);
        return paused;
    }

    /// <summary>Contesto del repository (E-16, <see cref="IMissionContextProvider"/>): un errore del provider non ferma la missione — si prosegue senza contesto e lo si registra come passo.</summary>
    private async Task<string> BuildRepositoryContextAsync(MissionRecord mission, CancellationToken ct)
    {
        if (mission.RepositoryId is null)
        {
            return "";
        }

        try
        {
            return await _contextProvider.BuildAsync(mission, ct).ConfigureAwait(false) ?? "";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _store.AppendStep(mission.Id, mission.StepCount, "context_error", JsonSerializer.Serialize(new { error = ex.Message }, RyzhukJson.Options));
            return "";
        }
    }

    /// <summary>
    /// SECFIX1: pauses the mission at a safe point because the emergency stop is engaged. A pending owner request registered before the stop is
    /// consumed here so that it cannot fire again after the stop is left; an owner cancel still wins (cancelling only makes things safer).
    /// </summary>
    private MissionRecord PauseForEmergencyStop(MissionRecord mission)
    {
        if (_cancellation.TryConsume(mission.Id, out var target, out var requestedReason) && target == MissionStatus.Cancelled)
        {
            return ApplyStop(mission, target, requestedReason);
        }

        return ApplyStop(mission, MissionStatus.Paused, EmergencyStopReason);
    }

    /// <summary>The denying verdict when the mission has a repository and repo_read is denied now, else null.</summary>
    private PermissionVerdict? RepoReadDenied(MissionRecord mission)
    {
        if (mission.RepositoryId is null)
        {
            return null;
        }

        var verdict = RepoReadGate.CheckSelfInitiative(_permissionCheck, "mission.step", mission.Id);
        return verdict.Allowed ? null : verdict;
    }

    /// <summary>PERMREAL1C: pauses the mission at a safe point because repo_read is off (same shape as the emergency-stop pause: a step, an audit record <c>mission.pause</c>, the event).</summary>
    private MissionRecord PauseForRepoRead(MissionRecord mission, PermissionVerdict verdict)
    {
        // Like PauseForEmergencyStop: a pending owner request is consumed (an owner cancel wins, a pause is absorbed) so it cannot fire after the resume.
        if (_cancellation.TryConsume(mission.Id, out var target, out var requestedReason) && target == MissionStatus.Cancelled)
        {
            return ApplyStop(mission, target, requestedReason);
        }

        return ApplyStop(mission, MissionStatus.Paused, RepoReadGate.MissionPauseText(verdict));
    }

    /// <summary>The transcript so far plus a closed-text result for every tool call from <paramref name="firstPending"/> on, so a transcript stored mid-turn stays well formed.</summary>
    private static List<RyzhukOsChatMessage> WithPendingNotExecuted(List<RyzhukOsChatMessage> transcript, List<FunctionCallContent> calls, int firstPending, string text)
    {
        var result = new List<RyzhukOsChatMessage>(transcript);
        for (var i = firstPending; i < calls.Count; i++)
        {
            result.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = calls[i].CallId, Name = calls[i].Name, Content = text });
        }

        return result;
    }

    /// <summary>Applica una richiesta di pausa/annullamento (T-019b3 requisito 3) al primo punto sicuro: persiste, registra un passo e nell'audit, pubblica l'evento di dominio corrispondente.</summary>
    private MissionRecord ApplyStop(MissionRecord mission, MissionStatus target, string reason)
    {
        var stopped = mission with
        {
            Status = target,
            PauseReason = target == MissionStatus.Paused ? reason : mission.PauseReason,
            UpdatedAt = Now(),
        };
        // Stesso ordine del resto del motore (git.branch, tool_call, review_*): il passo si
        // registra PRIMA dello stato terminale che lo osserva da fuori (GET /missions/{id}),
        // cosi' chi vede lo stato aggiornato trova gia' il passo che lo spiega.
        _store.AppendStep(stopped.Id, stopped.StepCount, target == MissionStatus.Paused ? "pause_requested" : "cancel_requested", JsonSerializer.Serialize(new { reason }, RyzhukJson.Options));
        _store.Save(stopped);
        var action = target == MissionStatus.Paused ? "mission.pause" : "mission.cancel";
        var outcome = target == MissionStatus.Paused ? "paused" : "cancelled";
        _audit.Write(actor: $"assistant:mission:{stopped.Id}", action: action, outcome: outcome, reason: reason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{stopped.Id}");
        PublishMissionEvent(stopped, target == MissionStatus.Paused ? "rz.assistant.mission_paused" : "rz.assistant.mission_cancelled", EventRisk.Medium);
        return stopped;
    }

    /// <summary>Eventi di dominio delle missioni (T-019b3 requisito 5): stesso bus/envelope di <see cref="AssistantEventBus"/>/<see cref="AssistantService"/> — chi vorra' notifiche o il tray (T-064) si abbona qui, nessuna modifica al motore.</summary>
    private void PublishMissionEvent(MissionRecord mission, string type, EventRisk risk)
    {
        var envelope = _events.BuildEnvelope(
            type: type,
            subject: $"mission/{mission.Id}",
            data: MissionService.ToDto(mission),
            actorType: ActorType.Ai,
            actorId: $"assistant:mission:{mission.Id}",
            visibility: EventVisibility.Owner,
            risk: risk,
            correlationId: mission.Id);
        _events.Publish(envelope);
    }

    /// <summary>Un turno: crea il branch se non ancora fatto, poi una chiamata chat (executor o reviewer secondo la fase) ed esegue i tool_calls risultanti. Sempre persistito PRIMA di ritornare (checkpoint).</summary>
    private async Task<MissionRecord> ContinueAsync(MissionRecord mission, string repositoryContext, CancellationToken ct)
    {
        // T-019b3 requisito 5: "mission_started" al primo turno in assoluto (mai ripetuto
        // alla ripresa dopo pausa/riavvio). T-061: per una missione con RepositoryId,
        // BranchCreated e' gia' true PRIMA ancora del primo turno (il Worktree Manager
        // crea il branch alla creazione della missione, non qui) - usarlo come segnale di
        // "primo turno" lo renderebbe sempre falso, mai pubblicando l'evento. UpdatedAt
        // resta invece uguale a CreatedAt SOLO finche' nessun turno e' mai stato tentato
        // (ogni uscita di ContinueAsync, inclusi budget/kill-switch/errore, aggiorna
        // UpdatedAt prima di ritornare) - funziona per entrambi i percorsi, legacy e worktree.
        var isFirstTurn = mission.UpdatedAt == mission.CreatedAt;

        mission = mission with { Status = MissionStatus.Running, UpdatedAt = Now() };

        if (isFirstTurn)
        {
            PublishMissionEvent(mission, "rz.assistant.mission_started", EventRisk.Low);
        }

        // T-061 REVIEW2 N9 (MINORE, chiude B4 anche per un record legacy gia' nel
        // database prima che repository_id diventasse obbligatorio all'ingresso HTTP:
        // MissionService.Validate): un record ripreso/riaccodato senza RepositoryId
        // non esegue piu' nulla — il ramo legacy (LocalTools direttamente sulla
        // cartella di lavoro configurata) e' rimosso, non solo negato dentro
        // ExecuteToolCallAsync.
        if (mission.RepositoryId is null)
        {
            mission = mission with { Status = MissionStatus.Failed, Summary = "missione legacy senza repository_id: il percorso di esecuzione diretta sulla cartella di lavoro configurata non e' piu' supportato (T-061 REVIEW2 N9)", UpdatedAt = Now() };
            _store.Save(mission);
            PublishMissionEvent(mission, "rz.assistant.mission_failed", EventRisk.Medium);
            return mission;
        }

        // T-061f REVIEW3 R5 (MINORE): il ramo "crea/passa al branch qui, via
        // LocalTools" e' rimosso — codice morto irraggiungibile (vedi sopra: una
        // missione con RepositoryId nasce SEMPRE con BranchCreated=true, impostato dal
        // Worktree Manager alla creazione del worktree isolato, prima ancora del primo
        // turno; una missione senza RepositoryId e' gia' fallita qualche riga sopra,
        // N9) e pericoloso se mai raggiunto: git via LocalTools, senza --git-dir
        // esplicito ne' GitHardening, sulla cartella di lavoro configurata invece che
        // sul worktree isolato — esattamente il vettore di scoperta automatica B1/B2.

        var transcript = DeserializeTranscript(mission.TranscriptJson);
        if (transcript.Count == 0)
        {
            transcript.Add(SystemPrompt(mission));
            transcript.Add(new RyzhukOsChatMessage { Role = "user", Content = mission.Goal });
        }

        // T-019b requisito 5: sotto-compiti accodati da POST /runtime/tasks (mission_id) -
        // iniettati come messaggio utente al turno successivo, poi la coda si svuota.
        // Mai a meta' di un turno di revisione (il marcatore "review_request" deve
        // restare l'ultimo messaggio finche' il revisore non ha risposto, vedi sotto):
        // se il revisore e' in corso, il sotto-compito resta in coda e viene iniettato
        // al turno ANCORA successivo, quando la revisione si e' risolta.
        IReadOnlyList<string> queued = transcript.Count > 0 && transcript[^1].Role == "review_request" ? [] : _store.DrainSubTasks(mission.Id);
        if (queued.Count > 0)
        {
            foreach (var subtask in queued)
            {
                if (MissionDeferredResultSink.TryParseResult(subtask, out var deferredRunId, out var deferredData))
                {
                    // EXEC2: executor output is untrusted data: it enters as the output of a synthetic tool call, like any tool result, never as a user message.
                    var callId = "deferred-" + deferredRunId;
                    transcript.Add(new RyzhukOsChatMessage
                    {
                        Role = "assistant",
                        ToolCalls = [new RyzhukOsToolCall { Id = callId, Function = new RyzhukOsToolCallFunction { Name = MissionDeferredResultSink.SyntheticToolName, Arguments = JsonSerializer.Serialize(new { run = deferredRunId }, RyzhukJson.Options) } }],
                    });
                    transcript.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = callId, Name = MissionDeferredResultSink.SyntheticToolName, Content = Truncate(deferredData) });
                    continue;
                }

                transcript.Add(new RyzhukOsChatMessage { Role = "user", Content = "Sotto-compito accodato da POST /runtime/tasks: " + subtask });
            }

            _store.AppendStep(mission.Id, mission.StepCount, "subtask_enqueued", JsonSerializer.Serialize(new { subtasks = queued }, RyzhukJson.Options));
            mission = mission with { PendingSubTasks = [], TranscriptJson = SerializeTranscript(transcript), UpdatedAt = Now() };
            _store.Save(mission);
        }

        var isReviewTurn = transcript.Count > 0 && transcript[^1].Role == "review_request";
        var role = isReviewTurn ? "reviewer" : "executor";
        // "review_request" e' un marcatore interno (mai spedito cosi' com'e': tradotto sotto in un messaggio "user" vero prima della chiamata) - vedi BuildOutboundMessages.
        // Collaudo reale del 29/09: il revisore riceveva la trascrizione dell'esecutore
        // (compreso "Sei l'esecutore... usa gli strumenti") e rispondeva con finte chiamate
        // a strumenti invece che con un verdetto. Ora ha un proprio messaggio di sistema e
        // un fascicolo di prove (obiettivo, criteri, esiti dei comandi, diff).
        var outbound = isReviewTurn
            ? BuildReviewerMessages(mission, transcript, repositoryContext)
            : BuildOutboundMessages(transcript, repositoryContext);

        // T-019b requisito 1: composizione Microsoft Agent Framework, un agente per turno
        // (vedi il commento sulla classe sul perche' UseProvidedChatClientAsIs=true e sul
        // perche' il checkpoint resta quello di MissionStore). Il revisore non riceve MAI
        // gli strumenti della missione (solo l'esecutore, requisito 1 e test di
        // composizione) - legge solo il diff e decide approve/changes_requested.
        var chatClient = new RyzhukOsChatClient(_adapter) { DefaultRole = role, DefaultMissionId = mission.Id, DefaultBudgetEur = _limits.TryRemainingBudget(mission, out var remainingBudget) ? remainingBudget : 0m };
        var agentOptions = new ChatClientAgentOptions
        {
            Name = role,
            // EXEC2b: only the tools this step can need are declared (the reviewer gets none).
            ChatOptions = new ChatOptions { Tools = role == "executor" ? [.. SelectStepTools(mission, transcript)] : null },
            UseProvidedChatClientAsIs = true,
        };
        var agent = new ChatClientAgent(chatClient, agentOptions);

        // SECFIX1 (audit F1+F2): the model call and every tool call of the turn run on a token that the emergency stop also cancels (the
        // in-flight HTTP call, the process tree and the container are killed), and the flag is re-checked right before each of them.
        using var stopLink = _emergencyStop.LinkTo(ct);
        var runCt = stopLink.Token;
        if (_emergencyStop.IsActive)
        {
            return PauseForEmergencyStop(mission);
        }

        // OBS1 review fix: the owner's usage caps are pre-checked with a prompt estimate before the paid call (a hit pauses the mission and asks).
        if (_limits.PreCheckTurn(mission, EstimatePromptTokens(outbound)) is { } overCap)
        {
            PublishMissionEvent(overCap, "rz.assistant.mission_paused", EventRisk.Medium);
            return overCap;
        }

        AgentResponse agentResponse;
        try
        {
            var session = await agent.CreateSessionAsync(runCt).ConfigureAwait(false);
            agentResponse = await agent.RunAsync(outbound.Select(ToAgentMessage).ToList(), session, new ChatClientAgentRunOptions(new ChatOptions()), runCt).ConfigureAwait(false);
        }
        catch (Exception) when (_emergencyStop.IsActive && !ct.IsCancellationRequested)
        {
            // Includes the chat client wrapping the cancelled HTTP call into its own exception: under the stop any failure of the
            // in-flight call is the stop, not a model fault (the mission pauses with reason emergency_stop and resumes after the stop).
            return PauseForEmergencyStop(mission);
        }
        catch (RyzhukOsChatBudgetExceededException budgetEx)
        {
            mission = mission with { Status = MissionStatus.Paused, PauseReason = budgetEx.Message, UpdatedAt = Now() };
            _store.AppendStep(mission.Id, mission.StepCount, "budget_exceeded", JsonSerializer.Serialize(new { reason = mission.PauseReason }, RyzhukJson.Options));
            _store.Save(mission);
            _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.pause", outcome: "paused", reason: mission.PauseReason ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
            PublishMissionEvent(mission, "rz.assistant.mission_paused", EventRisk.Medium);
            return mission;
        }
        catch (RyzhukOsChatKillSwitchException killEx)
        {
            mission = mission with { Status = MissionStatus.Paused, PauseReason = killEx.Message, UpdatedAt = Now() };
            _store.AppendStep(mission.Id, mission.StepCount, "kill_switch", JsonSerializer.Serialize(new { reason = mission.PauseReason }, RyzhukJson.Options));
            _store.Save(mission);
            _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.pause", outcome: "paused", reason: mission.PauseReason ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
            PublishMissionEvent(mission, "rz.assistant.mission_paused", EventRisk.Medium);
            return mission;
        }
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            // QUALFIX1 (R7): the caller's token (host shutdown; the emergency stop was handled above) is not a model fault. The adapter wraps the
            // cancelled HTTP call in its own exception, so it is rethrown as the cancellation: the mission stays Running (resumable), not Paused.
            throw new OperationCanceledException("mission turn cancelled by the caller", ex, ct);
        }
        catch (Exception ex)
        {
            // Collaudo reale del 29/09: un errore del modello (provider non raggiungibile,
            // 502, richiesta rifiutata) faceva fallire la missione e il clone veniva
            // cancellato con il lavoro fatto. Ora la missione va in PAUSA con il motivo:
            // si riprende con /resume dopo aver corretto la causa, o si annulla.
            mission = mission with { Status = MissionStatus.Paused, PauseReason = $"chiamata al modello fallita: {ex.Message}", UpdatedAt = Now() };
            _store.AppendStep(mission.Id, mission.StepCount, "chat_error", JsonSerializer.Serialize(new { error = ex.Message }, RyzhukJson.Options));
            _store.Save(mission);
            _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.pause", outcome: "paused", reason: mission.PauseReason ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
            PublishMissionEvent(mission, "rz.assistant.mission_paused", EventRisk.Medium);
            return mission;
        }

        var lastMessage = agentResponse.Messages.Count > 0 ? agentResponse.Messages[^1] : new ChatMessage(ChatRole.Assistant, "");
        var costEur = agentResponse.AdditionalProperties is { } additionalProps && additionalProps.TryGetValue("cost_eur", out var costObj) && costObj is decimal costDecimal ? costDecimal : 0m;
        var spent = mission.SpentEur + costEur;
        // OBS1 review fix: the turn's tokens and cost count against the mission/day usage caps (checked before the next turn and tool call).
        _limits.RecordTurn(mission, agentResponse.Usage?.InputTokenCount ?? 0, agentResponse.Usage?.OutputTokenCount ?? 0, costEur);

        // SECFIX1: the stop engaged while the model answered. The answer is discarded unexecuted (no tool call, no review verdict, no diff);
        // only the cost already incurred is kept.
        if (_emergencyStop.IsActive)
        {
            return PauseForEmergencyStop(mission with { SpentEur = spent });
        }

        transcript.Add(ToWireMessage(lastMessage));

        var functionCalls = lastMessage.Contents.OfType<FunctionCallContent>().ToList();
        if (role == "executor" && functionCalls.Count > 0)
        {
            for (var callIndex = 0; callIndex < functionCalls.Count; callIndex++)
            {
                var fc = functionCalls[callIndex];

                // TASK-044b1: the limits are checked before EVERY tool call of the turn, the first included (the turn's cost is
                // already known, and the deadline may have passed during the chat call). Only the deadline and the budget can newly
                // be hit here (steps and review cycles were checked before the turn, so StepCount is deliberately not advanced).
                // The calls still to run are not executed; each gets a closed-text result so the stored transcript stays well formed.
                // SECFIX1: ahead of the limits, the emergency stop: no tool call starts under it (the pending calls get a closed-text result).
                if (_emergencyStop.IsActive)
                {
                    var stoppedTranscript = WithPendingNotExecuted(transcript, functionCalls, callIndex, NotExecutedStopText);
                    return PauseForEmergencyStop(mission with { TranscriptJson = SerializeTranscript(stoppedTranscript), SpentEur = spent, UpdatedAt = Now() });
                }

                // PERMREAL1C: repo_read again before each tool call (it may have been switched off since the turn started); the calls
                // still to run get a closed-text result so the stored transcript stays well formed.
                if (RepoReadDenied(mission) is { } deniedVerdict)
                {
                    var deniedTranscript = WithPendingNotExecuted(transcript, functionCalls, callIndex, NotExecutedPauseText);
                    return PauseForRepoRead(mission with { TranscriptJson = SerializeTranscript(deniedTranscript), SpentEur = spent, UpdatedAt = Now() }, deniedVerdict);
                }

                var limitedTranscript = WithPendingNotExecuted(transcript, functionCalls, callIndex, NotExecutedLimitText);

                var progressed = mission with { TranscriptJson = SerializeTranscript(limitedTranscript), SpentEur = spent, UpdatedAt = Now() };
                if (_limits.Enforce(progressed) is { } limitedMidTurn)
                {
                    PublishMissionEvent(limitedMidTurn, "rz.assistant.mission_paused", EventRisk.Medium);
                    return limitedMidTurn;
                }

                var call = new RyzhukOsToolCall { Id = fc.CallId, Function = new RyzhukOsToolCallFunction { Name = fc.Name, Arguments = JsonSerializer.Serialize(fc.Arguments, RyzhukJson.Options) } };
                bool ok;
                string detail;
                try
                {
                    (ok, detail) = await ExecuteToolCallAsync(mission, call, runCt).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_emergencyStop.IsActive && !ct.IsCancellationRequested)
                {
                    // The stop cancelled the tool call itself: recorded below like any interrupted call, then the mission pauses.
                    (ok, detail) = (false, NotExecutedStopText);
                }

                // SECFIX1 F7: a tool result (fs.read of a .env, command output) never reaches the transcript, the step payload, the audit
                // reason or the pause/failure summary unredacted; incomplete redaction stores a placeholder (fail closed).
                detail = _redaction.Text(detail);

                // T-061 REVIEW2 N1/N4: prima di tutto il resto — un incidente di
                // sicurezza (file .git del worktree manomesso) o un comando che
                // richiede l'approvazione del proprietario (manifest di dipendenze
                // modificato prima di un'installazione con rete) fermano subito il
                // turno con lo stato terminale giusto, invece di proseguire come se
                // fosse un tool_call fallito qualunque da far correggere all'esecutore.
                if (!ok && detail.StartsWith(SecurityIncidentPrefix, StringComparison.Ordinal))
                {
                    var reason = detail[SecurityIncidentPrefix.Length..];
                    transcript.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = call.Id, Name = call.Function.Name, Content = "comando negato: incidente di sicurezza, vedi il riepilogo della missione" });
                    mission = mission with { Status = MissionStatus.Failed, Summary = "Missione fermata per un incidente di sicurezza (T-061 REVIEW2 N1): " + reason, TranscriptJson = SerializeTranscript(transcript), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
                    _store.AppendStep(mission.Id, mission.StepCount, "security_incident", JsonSerializer.Serialize(new { reason }, RyzhukJson.Options));
                    _store.Save(mission);
                    _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.security_incident", outcome: "deny", reason: reason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
                    PublishMissionEvent(mission, "rz.assistant.mission_failed", EventRisk.High);
                    return mission;
                }

                if (!ok && detail.StartsWith(RequiresApprovalPrefix, StringComparison.Ordinal))
                {
                    var reason = detail[RequiresApprovalPrefix.Length..];
                    transcript.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = call.Id, Name = call.Function.Name, Content = "comando in attesa di approvazione del proprietario, vedi il riepilogo della missione" });
                    mission = mission with { Status = MissionStatus.AwaitingApproval, PauseReason = "T-061 REVIEW2 N4: " + reason, TranscriptJson = SerializeTranscript(WithPendingNotExecuted(transcript, functionCalls, callIndex + 1, NotExecutedPauseText)), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
                    _store.AppendStep(mission.Id, mission.StepCount, "requires_approval", JsonSerializer.Serialize(new { reason }, RyzhukJson.Options));
                    _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.requires_approval", outcome: "deny", reason: reason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
                    // T-061f requisito 3: la missione arriva ad awaiting_approval — consegna in
                    // quarantena (salva/pubblica l'evento anche in caso di fallimento -> Failed).
                    mission = await ApplyQuarantineAsync(mission, "rz.assistant.mission_awaiting_approval", ct, runCt).ConfigureAwait(false);
                    return mission;
                }

                // Collaudo reale del 29/09: un modello ha ripetuto 8 volte la stessa chiamata
                // negata. Al 3o fallimento identico (stesso strumento, stessi argomenti, stesso
                // esito) l'esecutore riceve un avviso esplicito; al 5o la missione va in pausa
                // con il motivo, invece di consumare passi e budget in un ciclo.
                var priorIdenticalFailures = ok ? 0 : CountPriorIdenticalFailures(transcript, call.Function.Name, call.Function.Arguments, detail);
                if (!ok && priorIdenticalFailures + 1 >= LoopPauseThreshold)
                {
                    var loopReason = $"ciclo rilevato: '{call.Function.Name}' fallita {priorIdenticalFailures + 1} volte con gli stessi argomenti e lo stesso esito ({(detail.Length <= 300 ? detail : detail[..300] + "…")})";
                    transcript.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = call.Id, Name = call.Function.Name, Content = detail });
                    mission = mission with { Status = MissionStatus.Paused, PauseReason = loopReason, TranscriptJson = SerializeTranscript(WithPendingNotExecuted(transcript, functionCalls, callIndex + 1, NotExecutedPauseText)), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
                    _store.AppendStep(mission.Id, mission.StepCount, "loop_detected", JsonSerializer.Serialize(new { name = call.Function.Name, arguments = call.Function.Arguments, reason = loopReason }, RyzhukJson.Options));
                    _store.Save(mission);
                    _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.pause", outcome: "paused", reason: loopReason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
                    PublishMissionEvent(mission, "rz.assistant.mission_paused", EventRisk.Medium);
                    return mission;
                }

                var toolContent = !ok && priorIdenticalFailures + 1 >= LoopWarningThreshold
                    ? detail + "\n" + LoopWarningText(priorIdenticalFailures + 1)
                    : detail;
                transcript.Add(new RyzhukOsChatMessage { Role = "tool", ToolCallId = call.Id, Name = call.Function.Name, Content = toolContent });
                _store.AppendStep(mission.Id, mission.StepCount, "tool_call", JsonSerializer.Serialize(new { name = call.Function.Name, arguments = call.Function.Arguments, ok, detail }, RyzhukJson.Options));
                _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.tool_call:" + call.Function.Name, outcome: ok ? "allow" : "deny",
                    reason: ok ? "" : detail, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}", detail: call.Function.Arguments);

                // SECFIX1: the stop engaged during the call (the command was killed): the tool result above is already recorded, the calls
                // still to run get a closed-text result and the mission pauses instead of going on with the turn.
                if (_emergencyStop.IsActive)
                {
                    var stoppedTranscript = WithPendingNotExecuted(transcript, functionCalls, callIndex + 1, NotExecutedStopText);
                    return PauseForEmergencyStop(mission with { TranscriptJson = SerializeTranscript(stoppedTranscript), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() });
                }

                // T-019b3 requisito 3: secondo punto sicuro, DENTRO lo stesso turno — fra un
                // tool_call e il successivo, mai a meta' dell'esecuzione di uno
                // (ExecuteToolCallAsync sopra e' gia' tornato: il comando e' concluso).
                if (_cancellation.TryConsume(mission.Id, out var midTurnTarget, out var midTurnReason))
                {
                    mission = mission with { TranscriptJson = SerializeTranscript(WithPendingNotExecuted(transcript, functionCalls, callIndex + 1, NotExecutedPauseText)), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
                    _store.Save(mission);
                    return ApplyStop(mission, midTurnTarget, midTurnReason);
                }

            }

            mission = mission with { TranscriptJson = SerializeTranscript(transcript), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
            _store.Save(mission);
            PublishMissionEvent(mission, "rz.assistant.mission_step", EventRisk.Low);
            return mission;
        }

        if (role == "executor")
        {
            // Nessun tool_call: l'esecutore segnala di aver finito - passa alla revisione (requisito 4).
            // SECFIX1 F7 (slice 4 review): the diff carries 3 context lines of tracked files, so a secret next to an edit would reach the
            // reviewer model, the transcript and Mission.Diff; MissionStore.Save redacts again (defence in depth).
            var diff = _redaction.Text(await ComputeDiffAsync(mission, ct).ConfigureAwait(false));
            transcript.Add(new RyzhukOsChatMessage { Role = "review_request", Content = diff });
            mission = mission with { TranscriptJson = SerializeTranscript(transcript), StepCount = mission.StepCount + 1, SpentEur = spent, Diff = diff, UpdatedAt = Now() };
            _store.AppendStep(mission.Id, mission.StepCount, "review_requested", JsonSerializer.Serialize(new { diff }, RyzhukJson.Options));
            _store.Save(mission);
            PublishMissionEvent(mission, "rz.assistant.mission_step", EventRisk.Low);
            return mission;
        }

        // role == "reviewer": verdetto nel content ("APPROVE" oppure "CHANGES_REQUESTED: <motivo>").
        var verdictText = lastMessage.Text ?? "";
        var (verdict, _) = ParseReviewVerdict(verdictText);
        if (verdict == ReviewVerdict.Approve)
        {
            mission = mission with
            {
                Status = MissionStatus.Completed,
                Summary = verdictText,
                TranscriptJson = SerializeTranscript(transcript),
                StepCount = mission.StepCount + 1,
                SpentEur = spent,
                UpdatedAt = Now(),
            };
            _store.AppendStep(mission.Id, mission.StepCount, "review_approved", JsonSerializer.Serialize(new { verdict = verdictText }, RyzhukJson.Options));
            _audit.Write(actor: $"assistant:mission:{mission.Id}", action: "mission.complete", outcome: "allow", reason: "revisore ha approvato", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{mission.Id}");
            // T-061f requisito 3: la missione arriva a completed — consegna in quarantena
            // (salva/pubblica l'evento anche in caso di fallimento -> Failed).
            mission = await ApplyQuarantineAsync(mission, "rz.assistant.mission_completed", ct, runCt).ConfigureAwait(false);
            return mission;
        }

        var cycles = mission.ReviewCycles + 1;
        if (cycles >= MaxReviewCycles)
        {
            mission = mission with
            {
                Status = MissionStatus.AwaitingApproval,
                PauseReason = $"revisore: {MaxReviewCycles} giri di modifica raggiunti senza approvazione (regola no-loop), serve decisione del proprietario. Ultimo verdetto: {verdictText}",
                ReviewCycles = cycles,
                TranscriptJson = SerializeTranscript(transcript),
                StepCount = mission.StepCount + 1,
                SpentEur = spent,
                UpdatedAt = Now(),
            };
            _store.AppendStep(mission.Id, mission.StepCount, "review_max_cycles", JsonSerializer.Serialize(new { verdict = verdictText }, RyzhukJson.Options));
            // T-061f requisito 3: la missione arriva ad awaiting_approval — consegna in
            // quarantena (salva/pubblica l'evento anche in caso di fallimento -> Failed).
            mission = await ApplyQuarantineAsync(mission, "rz.assistant.mission_awaiting_approval", ct, runCt).ConfigureAwait(false);
            return mission;
        }

        if (verdict == ReviewVerdict.Invalid)
        {
            // Verdetto illeggibile (ne' APPROVE ne' CHANGES_REQUESTED): nulla da correggere per
            // l'esecutore - si richiede di nuovo la revisione sullo stesso diff; il giro conta
            // comunque verso il tetto (niente cicli infiniti).
            transcript.Add(new RyzhukOsChatMessage { Role = "review_request", Content = mission.Diff ?? "" });
            mission = mission with { ReviewCycles = cycles, TranscriptJson = SerializeTranscript(transcript), StepCount = mission.StepCount + 1, SpentEur = spent, UpdatedAt = Now() };
            _store.AppendStep(mission.Id, mission.StepCount, "review_invalid_verdict", JsonSerializer.Serialize(new { verdict = verdictText, cycle = cycles }, RyzhukJson.Options));
            _store.Save(mission);
            PublishMissionEvent(mission, "rz.assistant.mission_step", EventRisk.Low);
            return mission;
        }

        // changes_requested, ancora entro il tetto: il feedback torna all'esecutore come un normale messaggio utente (mai come "review_request").
        transcript.Add(new RyzhukOsChatMessage { Role = "user", Content = "Il revisore ha richiesto modifiche: " + verdictText });
        mission = mission with
        {
            ReviewCycles = cycles,
            TranscriptJson = SerializeTranscript(transcript),
            StepCount = mission.StepCount + 1,
            SpentEur = spent,
            UpdatedAt = Now(),
        };
        _store.AppendStep(mission.Id, mission.StepCount, "review_changes_requested", JsonSerializer.Serialize(new { verdict = verdictText, cycle = cycles }, RyzhukJson.Options));
        _store.Save(mission);
        PublishMissionEvent(mission, "rz.assistant.mission_step", EventRisk.Low);
        return mission;
    }

    /// <summary>The tool-call entry used by the turn loop; internal (InternalsVisibleTo) so tests drive the production dispatch directly.</summary>
    internal async Task<(bool ok, string detail)> ExecuteToolCallAsync(MissionRecord mission, RyzhukOsToolCall call, CancellationToken ct)
    {
        // OBS1a: the tool name (checked against the known tools) and the outcome; never the arguments or the output.
        using var span = AssistantTelemetry.Start(SpanKinds.ToolCall);
        AssistantTelemetry.Set(span, SpanAttributes.ToolName, call.Function.Name);
        var result = await ExecuteToolCallCoreAsync(mission, call, ct).ConfigureAwait(false);
        AssistantTelemetry.Set(span, SpanAttributes.Outcome, result.ok ? "ok" : "error");
        return result;
    }

    private async Task<(bool ok, string detail)> ExecuteToolCallCoreAsync(MissionRecord mission, RyzhukOsToolCall call, CancellationToken ct)
    {
        JsonDocument argsDocument;
        try
        {
            argsDocument = JsonDocument.Parse(call.Function.Arguments);
        }
        catch (JsonException ex)
        {
            return (false, "argomenti del tool non validi (JSON): " + ex.Message);
        }

        // R9: the document owns pooled memory and every JsonElement below is only used before the awaited call returns.
        using (argsDocument)
        {
            return await ExecuteToolCallAsync(mission, call, argsDocument.RootElement, ct).ConfigureAwait(false);
        }
    }

    private async Task<(bool ok, string detail)> ExecuteToolCallAsync(MissionRecord mission, RyzhukOsToolCall call, JsonElement args, CancellationToken ct)
    {
        switch (call.Function.Name)
        {
            case "fs.write":
                {
                    var path = GetString(args, "path") ?? "";
                    var content = GetString(args, "content") ?? "";
                    return await MissionFileTools.WriteAsync(Resolver(mission), path, content, ct).ConfigureAwait(false);
                }

            case "fs.edit":
                {
                    // INCARICO MIS requisito 1: stessa via di fs.write (Resolver ->
                    // IsInMissionScope -> PathScope.IsWithin), stessa capacita' write_files.
                    var path = GetString(args, "path") ?? "";
                    var oldStr = GetString(args, "old_str") ?? "";
                    var newStr = GetString(args, "new_str") ?? "";
                    return await MissionFileTools.EditAsync(Resolver(mission), path, oldStr, newStr, GetBool(args, "replace_all"), ct).ConfigureAwait(false);
                }

            case "fs.read":
                {
                    var path = GetString(args, "path") ?? "";
                    return await MissionFileTools.ReadAsync(Resolver(mission), path, GetInt(args, "start_line"), GetInt(args, "end_line"), ct, _redaction.Text).ConfigureAwait(false);
                }

            case "fs.list":
                {
                    var path = args.TryGetProperty("path", out var p) ? p.GetString() ?? "." : ".";
                    if (!IsInMissionScope(mission, path, out var resolved))
                    {
                        return (false, $"percorso fuori dallo scope della cartella di lavoro della missione: {path}");
                    }

                    if (!Directory.Exists(resolved))
                    {
                        return (false, "directory non trovata: " + path);
                    }

                    // QUALFIX1 R8: capped listing (MaxListEntries + explicit truncated marker), after the scope check above.
                    return (true, MissionFileTools.ListDirectory(resolved));
                }

            case "fs.search":
                {
                    var query = args.TryGetProperty("query", out var q) ? q.GetString() ?? "" : "";
                    var path = args.TryGetProperty("path", out var p) ? p.GetString() ?? "." : ".";
                    if (string.IsNullOrEmpty(query))
                    {
                        return (false, "query obbligatoria");
                    }

                    if (!IsInMissionScope(mission, path, out var resolved))
                    {
                        return (false, $"percorso fuori dallo scope della cartella di lavoro della missione: {path}");
                    }

                    if (!Directory.Exists(resolved))
                    {
                        return (false, "directory non trovata: " + path);
                    }

                    // SECFIX1 F7: redact BEFORE the cut, so a token straddling the truncation point cannot survive as an unmatched fragment.
                    return (true, Truncate(_redaction.Text(SearchFiles(resolved, query))));
                }

            case "shell.run":
                {
                    var rawCommand = args.TryGetProperty("command", out var cmd) ? cmd.GetString() ?? "" : "";
                    var rawArgs = args.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                        ? a.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
                        : new List<string>();
                    var (command, cmdArgs) = NormalizeShellCommand(rawCommand, rawArgs);

                    // T-061 (RFC-020 §4 requisito 3): missione legata a un repository
                    // governato dal Command Broker (worktree isolato, RepositoryId
                    // presente) -> SOLO il Broker esegue, mai LocalTools direttamente.
                    // Comportamento precedente invariato quando RepositoryId e' assente
                    // (missione sulla cartella di lavoro diretta, MissionCommandAllowList).
                    if (mission.RepositoryId is not null)
                    {
                        var brokerResult = await _commandBroker.ExecuteAsync(new CommandExecutionRequest
                        {
                            RepositoryId = mission.RepositoryId,
                            WorktreePath = mission.WorkingFolder,
                            Program = command,
                            Arguments = cmdArgs,
                            BaseSha = mission.BaseSha,
                            ManifestFingerprintJson = mission.ManifestFingerprintJson,
                        }, ct).ConfigureAwait(false);

                        // T-061 REVIEW2 N1/N4: due esiti del Broker che NON sono un comando
                        // negato qualunque — il turno normale (ContinueAsync) li riconosce
                        // dal prefisso e ferma/mette in pausa la missione invece di
                        // rispedirli all'esecutore come un tool_call fallito da correggere.
                        if (brokerResult.SecurityIncident)
                        {
                            return (false, SecurityIncidentPrefix + brokerResult.DenyReason);
                        }

                        if (brokerResult.RequiresApproval)
                        {
                            return (false, RequiresApprovalPrefix + brokerResult.DenyReason);
                        }

                        if (!brokerResult.Allowed)
                        {
                            return (false, "comando negato dal Command Broker: " + brokerResult.DenyReason);
                        }

                        // Collaudo reale del 29/09: su un comando fallito il modello riceveva solo
                        // "errore: exit code 1" e non poteva capire COSA fosse fallito. Ora riceve
                        // anche la coda dell'output (gia' redatta e troncata dal Broker).
                        return (brokerResult.Success, brokerResult.Success ? brokerResult.OutputTail : FailedCommandDetail(brokerResult));
                    }

                    // T-061 REVIEW2 N9 (MINORE): il ramo legacy (missione senza
                    // RepositoryId, MissionCommandAllowList/LocalTools direttamente sulla
                    // cartella di lavoro configurata) e' rimosso — negato esplicitamente,
                    // mai piu' raggiungibile in pratica (repository_id e' obbligatorio
                    // all'ingresso HTTP dalla revisione B4/MissionService.Validate, e
                    // ContinueAsync fallisce ogni missione con RepositoryId nullo PRIMA di
                    // arrivare qui, vedi sopra) ma tenuto come difesa in profondita' per
                    // un record residuo nel database creato prima di B4.
                    return (false, "comando negato: missione senza repository_id, il percorso di esecuzione diretta sulla cartella di lavoro e' stato rimosso (T-061 REVIEW2 N9)");
                }

            default:
                return (false, "tool sconosciuto: " + call.Function.Name);
        }
    }

    /// <summary>Ricerca testuale ricorsiva (T-019b requisito 6, fs.search): case-insensitive, salta le cartelle rumorose (.git/bin/obj/node_modules), tetto sui file scansionati e sui risultati (nessuna garanzia di esaustivita' su alberi enormi — coerente col resto dei tool locali, che sono tutti a scopo limitato/troncati, non un motore di ricerca generico).</summary>
    private static string SearchFiles(string rootDir, string query)
    {
        var matches = new List<string>();
        var filesScanned = 0;
        foreach (var file in EnumerateSearchableFiles(rootDir))
        {
            if (filesScanned++ >= MaxFsSearchFilesScanned || matches.Count >= MaxFsSearchMatches)
            {
                break;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(file);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            var relative = Path.GetRelativePath(rootDir, file);
            for (var i = 0; i < lines.Length && matches.Count < MaxFsSearchMatches; i++)
            {
                if (lines[i].Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add($"{relative}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        return matches.Count == 0 ? "(nessuna corrispondenza)" : string.Join('\n', matches);
    }

    private static IEnumerable<string> EnumerateSearchableFiles(string rootDir)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> subDirs, files;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir);
                files = Directory.EnumerateFiles(dir);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                if (!IsLink(sub) && !FsSearchSkipDirNames.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
                {
                    stack.Push(sub);
                }
            }

            foreach (var file in files)
            {
                // A-013: a link (git stores symlinks) may point outside the mission scope that fs.read/fs.write enforce: never follow it.
                if (!IsLink(file))
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>True for symlinks/junctions and for entries whose attributes cannot be read (fail closed).</summary>
    private static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private MissionPathResolver Resolver(MissionRecord mission) => (string path, out string resolved) => IsInMissionScope(mission, path, out resolved);

    private static string? GetString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : v.GetRawText()) : null;

    /// <summary>Intero opzionale, tollerante: i modelli scrivono a volte i numeri come stringhe ("12").</summary>
    private static int? GetInt(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt32(out var n) => n,
            JsonValueKind.String when int.TryParse(v.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }

    private static bool GetBool(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v)
        && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b));

    private static string Truncate(string value) => value.Length <= MaxToolOutputChars ? value : value[..MaxToolOutputChars] + "…";

    /// <summary>
    /// Scope dei tool fs.* rispetto alla cartella di lavoro EFFETTIVA della missione
    /// (T-061): per una missione legata a un repository (worktree isolato,
    /// <see cref="MissionRecord.RepositoryId"/> presente) lo scope e' il worktree
    /// stesso (<see cref="PathScope.IsWithin"/>, sicuro sui link simbolici) - MAI gli
    /// <c>_allowedRealRoots</c> globali di <see cref="LocalTools"/> (workspace di
    /// default), che il worktree non attraversa mai. Comportamento precedente
    /// invariato quando RepositoryId e' assente (<see cref="LocalTools.IsInScopeRelativeTo"/>).
    /// </summary>
    private bool IsInMissionScope(MissionRecord mission, string path, out string resolved)
    {
        if (mission.RepositoryId is not null)
        {
            return MissionFileTools.TryResolveInWorktree(mission.WorkingFolder, path, out resolved);
        }

        return _localTools.IsInScopeRelativeTo(path, mission.WorkingFolder, out resolved);
    }

    /// <summary>
    /// T-061 IMPORTANTE I1: per una missione governata dal repository, il diff per il
    /// revisore/GET /missions/{id} NON passa piu' dall'elenco dei comandi consentiti
    /// (prima: <c>git show --stat -p HEAD</c> via il Command Broker — un solo commit,
    /// mai gli altri se la missione ne fa piu' di uno, "(nessun diff)" se
    /// <c>git show</c> non era nell'elenco) ma da <see
    /// cref="IWorktreeManager.ComputeDiffAsync"/>: un metodo interno indipendente
    /// dall'elenco, <c>git diff --no-ext-diff --no-textconv &lt;baseSha&gt;</c> (TUTTI i
    /// commit della missione insieme) piu' i file non tracciati.
    /// </summary>
    private async Task<string> ComputeDiffAsync(MissionRecord mission, CancellationToken ct)
    {
        // T-061 REVIEW2 N9 (MINORE): ramo legacy 'git show --stat -p HEAD' via
        // LocalTools rimosso — ogni missione ha ormai sempre un RepositoryId
        // (obbligatorio dalla revisione B4), ContinueAsync fallisce prima di questo
        // punto un record legacy residuo (vedi il controllo a inizio metodo).
        return await _worktrees.ComputeDiffAsync(mission.RepositoryId!, mission.WorkingFolder, mission.BaseSha, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// T-061f requisito 3 (ADR-114): invocata SEMPRE che un turno porti la missione a
    /// <c>awaiting_approval</c> o <c>completed</c> — unica uscita del clone isolato
    /// verso il repository del proprietario (<see cref="IMissionQuarantine"/>: bundle
    /// nel sandbox, verificato e importato in un repository di quarantena bare, mai il
    /// repository del proprietario). <paramref name="mission"/> deve gia' avere lo
    /// stato/transcript/step_count del turno corrente impostati (il chiamante ha gia'
    /// fatto <c>mission with { Status = ... }</c>) — persistenza/audit/evento sono
    /// SEMPRE fatti qui, il chiamante non deve piu' chiamare _store.Save/PublishMissionEvent
    /// per questa transizione.
    ///
    /// Successo (requisito 4/8): <see cref="MissionRecord.Diff"/> e <see
    /// cref="MissionRecord.ImportCommand"/> sono aggiornati dal repository di
    /// quarantena (mai piu' dal clone, "dopo la consegna"), stato invariato (rimane
    /// AwaitingApproval/Completed), <paramref name="successEventName"/> pubblicato.
    ///
    /// Fallimento (bundle manomesso/corrotto, sandbox non disponibile, repository di
    /// quarantena non raggiungibile...): la missione passa a <c>Failed</c> col motivo
    /// (requisito 3, ultima frase) — MAI una consegna incompleta o silenziosa.
    /// </summary>
    private async Task<MissionRecord> ApplyQuarantineAsync(MissionRecord mission, string successEventName, CancellationToken ct, CancellationToken runCt)
    {
        // SECFIX1: the delivery runs git, so the emergency stop is checked right before it and cancels it while it runs (runCt).
        if (_emergencyStop.IsActive)
        {
            return PauseForEmergencyStop(mission);
        }

        QuarantineDeliveryResult result;
        try
        {
            result = await _quarantine.DeliverAsync(mission.RepositoryId!, mission.Id, mission.Branch, mission.WorkingFolder, mission.BaseSha, runCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_emergencyStop.IsActive && !ct.IsCancellationRequested)
        {
            return PauseForEmergencyStop(mission);
        }

        var stepIndex = mission.StepCount;

        if (!result.Ok)
        {
            var failed = mission with { Status = MissionStatus.Failed, Summary = "Consegna in quarantena fallita (T-061f requisito 3): " + result.Error, StepCount = stepIndex + 1, UpdatedAt = Now() };
            _store.AppendStep(failed.Id, stepIndex, "quarantine_failed", JsonSerializer.Serialize(new { reason = result.Error }, RyzhukJson.Options));
            _store.Save(failed);
            _audit.Write(actor: $"assistant:mission:{failed.Id}", action: "mission.quarantine_failed", outcome: "deny", reason: result.Error ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{failed.Id}");
            PublishMissionEvent(failed, "rz.assistant.mission_failed", EventRisk.High);
            return failed;
        }

        var delivered = mission with { Diff = result.Diff, ImportCommand = result.ImportCommand, StepCount = stepIndex + 1, UpdatedAt = Now() };
        _store.AppendStep(delivered.Id, stepIndex, "quarantine_delivered", JsonSerializer.Serialize(new { quarantinePath = result.QuarantinePath, importCommand = result.ImportCommand }, RyzhukJson.Options));
        _store.Save(delivered);
        _audit.Write(actor: $"assistant:mission:{delivered.Id}", action: "mission.quarantine_delivered", outcome: "allow", reason: "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{delivered.Id}");
        PublishMissionEvent(delivered, successEventName, EventRisk.Medium);
        return delivered;
    }

    /// <summary>OBS1 review fix: a coarse prompt size for the usage pre-check, one token per four characters of the outbound messages (never below one).</summary>
    private static long EstimatePromptTokens(IReadOnlyList<RyzhukOsChatMessage> outbound)
    {
        long chars = 0;
        foreach (var message in outbound)
        {
            chars += message.Content?.Length ?? 0;
            if (message.ToolCalls is { } calls)
            {
                foreach (var call in calls)
                {
                    chars += call.Function.Arguments?.Length ?? 0;
                }
            }
        }

        return Math.Max(1, chars / 4);
    }

    /// <summary>Traduce il marcatore interno "review_request" nell'ultimo messaggio in un vero messaggio "user" (contenuto = diff) SOLO per la chiamata uscente: la trascrizione persistita conserva il marcatore (per sapere che questo e' un turno di revisione, vedi ContinueAsync).</summary>
    /// <summary>INCARICO MIS requisito 3: il contesto del repository si aggiunge al PRIMO messaggio di sistema solo nella chiamata uscente (esecutore e revisore ricevono la stessa trascrizione), mai nella trascrizione persistita.</summary>
    private static List<RyzhukOsChatMessage> BuildOutboundMessages(IReadOnlyList<RyzhukOsChatMessage> transcript, string repositoryContext)
    {
        var outbound = new List<RyzhukOsChatMessage>(transcript.Count);
        var contextInjected = string.IsNullOrEmpty(repositoryContext);
        foreach (var message in transcript)
        {
            if (!contextInjected && message.Role == "system")
            {
                outbound.Add(message with { Content = message.Content + "\n\n" + repositoryContext });
                contextInjected = true;
                continue;
            }

            outbound.Add(message.Role == "review_request"
                ? message with { Role = "user", Content = "Revisiona questo diff e rispondi con 'APPROVE' oppure 'CHANGES_REQUESTED: <motivo>'.\n\n" + message.Content }
                : message);
        }

        return outbound;
    }

    public enum ReviewVerdict { Approve, ChangesRequested, Invalid }

    /// <summary>
    /// Verdetto del revisore: la PRIMA riga che, tolti segni di formattazione (markdown,
    /// virgolette), inizia con APPROVE o CHANGES_REQUESTED decide; nessuna delle due =
    /// <see cref="ReviewVerdict.Invalid"/>. Pubblica per i test.
    /// </summary>
    public static (ReviewVerdict Verdict, string Reason) ParseReviewVerdict(string text)
    {
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('*', '#', '`', '>', '-', '_', '"', '\'', ' ').Trim();
            if (line.StartsWith("APPROVE", StringComparison.OrdinalIgnoreCase))
            {
                return (ReviewVerdict.Approve, "");
            }

            if (line.StartsWith("CHANGES_REQUESTED", StringComparison.OrdinalIgnoreCase))
            {
                var colon = line.IndexOf(':');
                return (ReviewVerdict.ChangesRequested, colon >= 0 ? line[(colon + 1)..].Trim() : "");
            }
        }

        return (ReviewVerdict.Invalid, "");
    }

    private const int MaxEvidenceItemChars = 800;
    private const int MaxEvidenceChars = 14_000;

    /// <summary>
    /// Messaggi del turno di revisione: un messaggio di sistema proprio del revisore (niente
    /// strumenti, formato del verdetto) con il contesto del repository, e un fascicolo di
    /// prove costruito dalla trascrizione - obiettivo, criteri, ogni chiamata dell'esecutore
    /// con il suo esito (coda troncata), il messaggio finale dell'esecutore e il diff.
    /// Pubblica per i test.
    /// </summary>
    public static List<RyzhukOsChatMessage> BuildReviewerMessages(MissionRecord mission, IReadOnlyList<RyzhukOsChatMessage> transcript, string repositoryContext)
    {
        var system = "Sei il REVISORE di una missione RYZHUK. Non hai strumenti: non puoi eseguire comandi ne' leggere file, non scrivere chiamate a strumenti in nessuna forma."
            + " Valuta SOLO le prove qui sotto (obiettivo, criteri, esiti reali dei comandi, diff). Approva se l'obiettivo e i criteri sono soddisfatti dalle prove;"
            + " chiedi modifiche se manca qualcosa o se un esito dimostra un problema, indicando esattamente cosa fare."
            + " Formato obbligatorio: la PRIMA riga e' 'APPROVE' oppure 'CHANGES_REQUESTED: <cosa correggere>'; poi, se serve, al massimo 10 righe di motivazione."
            + (string.IsNullOrEmpty(repositoryContext) ? "" : "\n\n" + repositoryContext);

        var calls = new Dictionary<string, RyzhukOsToolCall>(StringComparer.Ordinal);
        var evidence = new List<string>();
        string? lastExecutorText = null;
        string diff = "";
        // Dopo un "review_request" i messaggi assistant sono del revisore (verdetti), non
        // dell'esecutore, finche' non arriva un nuovo messaggio utente.
        var inReview = false;
        foreach (var message in transcript)
        {
            if (message.Role == "user")
            {
                inReview = false;
            }

            if (message.Role == "assistant" && !inReview)
            {
                if (message.ToolCalls is { Count: > 0 } toolCalls)
                {
                    foreach (var c in toolCalls)
                    {
                        calls[c.Id] = c;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(message.Content))
                {
                    lastExecutorText = message.Content;
                }
            }
            else if (message.Role == "tool" && message.ToolCallId is { } id && calls.TryGetValue(id, out var call))
            {
                var content = message.Content ?? "";
                var tail = content.Length <= MaxEvidenceItemChars ? content : "…" + content[^MaxEvidenceItemChars..];
                // A deferred answer is executor text, not the outcome of a command: the label sits outside the clipped part so truncation never drops it.
                var label = call.Function.Name == MissionDeferredResultSink.SyntheticToolName ? "esito (" + MissionDeferredResultSink.EvidenceLabel + ")" : "esito";
                evidence.Add($"- {call.Function.Name} {call.Function.Arguments}\n  {label}: {tail.Replace("\n", "\n  ")}");
            }
            else if (message.Role == "review_request")
            {
                diff = message.Content ?? "";
                inReview = true;
            }
        }

        // Budget: se le prove sono troppe restano le PIU' RECENTI (quelle che contano per il verdetto).
        var kept = new List<string>();
        var used = 0;
        for (var i = evidence.Count - 1; i >= 0 && used + evidence[i].Length <= MaxEvidenceChars; i--)
        {
            kept.Insert(0, evidence[i]);
            used += evidence[i].Length;
        }

        var body = new System.Text.StringBuilder();
        body.AppendLine("OBIETTIVO DELLA MISSIONE:").AppendLine(mission.Goal).AppendLine();
        if (mission.AcceptanceCriteria.Count > 0)
        {
            body.AppendLine("CRITERI DI ACCETTAZIONE:");
            foreach (var criterion in mission.AcceptanceCriteria)
            {
                body.Append("- ").AppendLine(criterion);
            }

            body.AppendLine();
        }

        body.AppendLine($"AZIONI DELL'ESECUTORE E LORO ESITI ({kept.Count} di {evidence.Count}, le piu' recenti):");
        body.AppendLine(kept.Count == 0 ? "(nessuna)" : string.Join("\n", kept)).AppendLine();
        body.AppendLine("MESSAGGIO FINALE DELL'ESECUTORE:").AppendLine(lastExecutorText ?? "(nessuno)").AppendLine();
        body.AppendLine("DIFF RISPETTO ALLA BASE:").AppendLine(string.IsNullOrWhiteSpace(diff) ? "(vuoto: nessun file modificato)" : diff).AppendLine();
        body.Append("Rispondi ora: prima riga APPROVE oppure CHANGES_REQUESTED: <cosa correggere>.");

        return
        [
            new RyzhukOsChatMessage { Role = "system", Content = system },
            new RyzhukOsChatMessage { Role = "user", Content = body.ToString() },
        ];
    }

    private static RyzhukOsChatMessage SystemPrompt(MissionRecord mission) => new()
    {
        Role = "system",
        Content = "Sei l'esecutore di una missione RYZHUK (RFC-008 §7). Task contract: " + (mission.TaskContract ?? "n/a")
            + ". Cartella di lavoro: " + mission.WorkingFolder + ". Branch: " + mission.Branch
            + ". Criteri di accettazione: " + string.Join("; ", mission.AcceptanceCriteria)
            + ". Usa solo i tool disponibili (fs.edit, fs.write, fs.read, fs.list, fs.search, shell.run con comandi consentiti: build/test/lint, git checkout/add/commit/status/diff/log/show)."
            + " Per modificare un file esistente usa fs.edit (sostituzione esatta di un pezzo unico, con qualche riga di contesto), non riscriverlo con fs.write; fs.write solo per file nuovi o riscritture complete."
            + " Per i file lunghi usa fs.read con start_line/end_line invece di leggerli interi; parti dal contesto del repository qui sotto, se presente."
            + " git push, git merge e il deploy non sono mai disponibili. Quando hai finito, rispondi senza altri tool_calls.",
    };

    /// <summary>
    /// Strumenti della missione come funzioni del framework (T-019b requisito 1): schema
    /// JSON derivato per riflessione dalla firma di ogni delegato (AIFunctionFactory), non
    /// piu' scritto a mano come nella versione con RyzhukOsToolDescriptorDto. Il corpo dei
    /// delegati non viene MAI eseguito dal framework (UseProvidedChatClientAsIs=true sulla
    /// classe disabilita l'invocazione automatica): servono solo a dichiarare nome/
    /// descrizione/schema al modello. L'esecuzione vera resta <see cref="ExecuteToolCallAsync"/>
    /// (dispatch manuale sulla FunctionCallContent ricevuta), unica implementazione — vedi
    /// il commento sulla classe.
    /// </summary>
    private IReadOnlyList<AITool> SelectStepTools(MissionRecord mission, IReadOnlyList<RyzhukOsChatMessage> transcript)
    {
        // The step text is the goal plus the latest messages (never the system prompt, which lists every tool name).
        var recent = transcript.Where(m => m.Role is "user" or "tool" or "assistant").TakeLast(3).Select(m => m.Content ?? "");
        var context = mission.Goal + "\n" + string.Join('\n', recent);
        var lastCalls = transcript.LastOrDefault(m => m.ToolCalls is { Count: > 0 })?.ToolCalls?.Select(c => c.Function.Name).ToList() ?? [];
        return _toolSelector.Select(ExecutorAiTools, context, lastCalls);
    }

    private static readonly IReadOnlyList<AITool> ExecutorAiTools =
    [
        AIFunctionFactory.Create(
            (string path, string old_str, string new_str, bool? replace_all) => NotInvokedByFramework(),
            "fs.edit", "Modifica un file ESISTENTE sostituendo il testo esatto 'old_str' con 'new_str' (percorso relativo). Da preferire a fs.write per ogni modifica: 'old_str' deve comparire una sola volta (includi qualche riga di contesto), altrimenti errore con il numero di occorrenze; 'replace_all'=true sostituisce tutte le occorrenze. Il fine riga del file (LF/CRLF) resta quello originale.", RyzhukJson.Options),
        AIFunctionFactory.Create(
            (string path, string content) => NotInvokedByFramework(),
            "fs.write", "Crea un file nuovo o lo riscrive per intero nella cartella di lavoro della missione (percorso relativo). Per modificare un file esistente usa fs.edit.", RyzhukJson.Options),
        AIFunctionFactory.Create(
            (string command, string[]? args) => NotInvokedByFramework(),
            "shell.run", "Esegue un comando dell'elenco consentito (build/test/lint, git checkout/add/commit/status/diff/log/show) nella cartella di lavoro della missione. 'command' e' SOLO il programma (es. \"git\"), 'args' gli argomenti uno per voce (es. [\"add\", \"hello.txt\"]).", RyzhukJson.Options),
        AIFunctionFactory.Create(
            (string path, int? start_line, int? end_line) => NotInvokedByFramework(),
            "fs.read", "Legge un file nella cartella di lavoro della missione (percorso relativo). Con 'start_line'/'end_line' (1-based, inclusivi) restituisce solo quelle righe, numerate, con il totale delle righe del file: usalo per i file lunghi (massimo 200 righe per chiamata). Senza intervallo restituisce il file intero, troncato a 4000 caratteri.", RyzhukJson.Options),
        AIFunctionFactory.Create(
            (string? path) => NotInvokedByFramework(),
            "fs.list", "Elenca i contenuti di una directory nella cartella di lavoro della missione (percorso relativo, default '.').", RyzhukJson.Options),
        AIFunctionFactory.Create(
            (string query, string? path) => NotInvokedByFramework(),
            "fs.search", "Cerca una stringa (case-insensitive) nei file sotto una directory della cartella di lavoro della missione (percorso relativo, default '.').", RyzhukJson.Options),
    ];

    /// <summary>
    /// Collaudo reale del 28/09: un modello locale ha chiamato shell.run con
    /// <c>command: "git add"</c> (programma e sottocomando nello stesso campo) e il
    /// Broker l'ha negato come "fuori elenco". Qui il primo token diventa il programma
    /// e gli altri precedono <paramref name="args"/>. Nessun allargamento dei permessi:
    /// l'elenco consentito del Broker (o MissionCommandAllowList) valuta sempre la forma
    /// normalizzata, esattamente come se il modello l'avesse scritta cosi'.
    /// </summary>
    /// <summary>Esito di un comando ammesso ma fallito: codice (o motivo) + coda dell'output redatta dal Broker.</summary>
    public static string FailedCommandDetail(CommandExecutionResult result)
    {
        var head = "errore: " + (result.DenyReason ?? $"exit code {result.ExitCode}");
        return string.IsNullOrWhiteSpace(result.OutputTail) ? head : head + "\n--- ultime righe dell'output ---\n" + result.OutputTail;
    }

    /// <summary>Al 3o fallimento identico consecutivo o no (stesso strumento, argomenti ed esito) l'esecutore riceve un avviso nel risultato dello strumento.</summary>
    public const int LoopWarningThreshold = 3;

    /// <summary>Al 5o fallimento identico la missione va in pausa con il motivo (mai un ciclo che consuma passi e budget).</summary>
    public const int LoopPauseThreshold = 5;

    public static string LoopWarningText(int failures) =>
        $"[RYZHUK] Questa stessa chiamata e' fallita {failures} volte con lo stesso esito: NON ripeterla. Cambia approccio (solo comandi dell'elenco consentito, argomenti diversi) oppure concludi rispondendo senza strumenti e spiega cosa manca. Alla {LoopPauseThreshold}a volta la missione va in pausa.";

    /// <summary>
    /// Quante volte, PRIMA di questa, la trascrizione contiene la stessa chiamata
    /// (strumento + argomenti, confrontati come JSON normalizzato) con un risultato
    /// che inizia con lo stesso esito <paramref name="detail"/> (l'avviso aggiunto in
    /// coda non cambia il confronto). Pubblica per i test.
    /// </summary>
    public static int CountPriorIdenticalFailures(IReadOnlyList<RyzhukOsChatMessage> transcript, string name, string arguments, string detail)
    {
        var target = NormalizeJson(arguments);
        var callsById = new Dictionary<string, (string Name, string Args)>(StringComparer.Ordinal);
        var count = 0;
        foreach (var message in transcript)
        {
            if (message.ToolCalls is { Count: > 0 } calls)
            {
                foreach (var c in calls)
                {
                    callsById[c.Id] = (c.Function.Name, NormalizeJson(c.Function.Arguments));
                }
            }
            else if (message.Role == "tool" && message.ToolCallId is { } id && callsById.TryGetValue(id, out var prior)
                && prior.Name == name && prior.Args == target && (message.Content ?? "").StartsWith(detail, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    private static string NormalizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "";
        }

        try
        {
            return System.Text.Json.Nodes.JsonNode.Parse(json)?.ToJsonString() ?? json;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    public static (string Program, List<string> Arguments) NormalizeShellCommand(string command, IReadOnlyList<string> args)
    {
        var tokens = (command ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return ("", args.ToList());
        }

        var normalized = new List<string>(tokens.Length - 1 + args.Count);
        normalized.AddRange(tokens.Skip(1));
        normalized.AddRange(args);
        return (tokens[0], normalized);
    }

    private static string NotInvokedByFramework() =>
        throw new InvalidOperationException("Gli strumenti della missione sono dichiarati al framework solo per lo schema JSON: l'esecuzione resta manuale (MissionRunner.ExecuteToolCallAsync), UseProvidedChatClientAsIs=true disabilita l'invocazione automatica - vedi il commento sulla classe.");

    /// <summary>Converte un messaggio della trascrizione (formato persistito, T-019b requisito 2) nel <see cref="ChatMessage"/> del framework per la chiamata in uscita. Speculare a <see cref="ToWireMessage"/>.</summary>
    private static ChatMessage ToAgentMessage(RyzhukOsChatMessage m)
    {
        if (m.Role == "tool")
        {
            return new ChatMessage(ChatRole.Tool, [new FunctionResultContent(m.ToolCallId ?? "", m.Content)]);
        }

        var contents = new List<AIContent>();
        if (!string.IsNullOrEmpty(m.Content))
        {
            contents.Add(new TextContent(m.Content));
        }

        if (m.ToolCalls is { Count: > 0 } calls)
        {
            foreach (var call in calls)
            {
                Dictionary<string, object?> args;
                try
                {
                    args = JsonSerializer.Deserialize<Dictionary<string, object?>>(call.Function.Arguments, RyzhukJson.Options) ?? [];
                }
                catch (JsonException)
                {
                    args = new Dictionary<string, object?> { ["_raw"] = call.Function.Arguments };
                }

                contents.Add(new FunctionCallContent(call.Id, call.Function.Name, args));
            }
        }

        var role = m.Role switch
        {
            "system" => ChatRole.System,
            "user" => ChatRole.User,
            "assistant" => ChatRole.Assistant,
            var other => new ChatRole(other),
        };

        return new ChatMessage(role, contents) { AuthorName = m.Name };
    }

    /// <summary>Converte il <see cref="ChatMessage"/> prodotto dall'agente nel formato persistito nella trascrizione (T-019b requisito 2). Speculare a <see cref="ToAgentMessage"/>.</summary>
    private static RyzhukOsChatMessage ToWireMessage(ChatMessage m)
    {
        var toolResult = m.Contents.OfType<FunctionResultContent>().FirstOrDefault();
        if (toolResult is not null)
        {
            return new RyzhukOsChatMessage { Role = "tool", ToolCallId = toolResult.CallId, Content = FormatFunctionResult(toolResult.Result) };
        }

        var calls = m.Contents.OfType<FunctionCallContent>()
            .Select(c => new RyzhukOsToolCall { Id = c.CallId, Function = new RyzhukOsToolCallFunction { Name = c.Name, Arguments = JsonSerializer.Serialize(c.Arguments, RyzhukJson.Options) } })
            .ToList();

        return new RyzhukOsChatMessage
        {
            Role = m.Role.Value,
            Content = string.IsNullOrEmpty(m.Text) ? null : m.Text,
            Name = m.AuthorName,
            ToolCalls = calls.Count > 0 ? calls : null,
        };
    }

    private static string FormatFunctionResult(object? result) => result switch
    {
        null => "",
        string s => s,
        _ => JsonSerializer.Serialize(result, RyzhukJson.Options),
    };

    private static List<RyzhukOsChatMessage> DeserializeTranscript(string json) =>
        string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<RyzhukOsChatMessage>>(json, RyzhukJson.Options) ?? [];

    private static string SerializeTranscript(IReadOnlyList<RyzhukOsChatMessage> transcript) =>
        JsonSerializer.Serialize(transcript, RyzhukJson.Options);

    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
}
