using System.Text.Json;
using Ryzhuk.Assistant.Contracts;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Autonomy;
using Ryzhuk.Assistant.Core.Broker;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Runtime;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Worktree;

namespace Ryzhuk.Assistant.Core.Missions;

public sealed record MissionValidationResult(bool Ok, string? Error, string? ResolvedWorkingFolder);

/// <summary>
/// Livello applicativo delle missioni (T-019b requisito 2/5): valida la richiesta,
/// crea il record e la esegue fino a uno stato terminale del turno. Gli endpoint
/// passano da qui, non direttamente da <see cref="MissionRunner"/>, cosi' la
/// validazione dello scope (requisito 3) e' garantita per ogni punto di ingresso,
/// non solo per l'HTTP.
/// </summary>
public sealed class MissionService
{
    private readonly MissionStore _store;
    private readonly AuditLedger _audit;
    private readonly IMissionQueue _queue;
    private readonly MissionCancellationRegistry _cancellation;
    private readonly CommandAllowlistProvider _allowlist;
    private readonly IWorktreeManager _worktrees;
    private readonly MissionLimitsStore _limits;
    private readonly TimeProvider _time;
    private readonly CapabilityEmergencyStop _emergencyStop;

    // SECFIX1: resume, reject, the commit point of create and PauseAllForEmergencyStop run one at a time, so a Running mission cannot be
    // saved and queued after the stop has swept the store (the flag is engaged before the sweep, and every writer checks it inside this gate).
    private readonly SemaphoreSlim _stopGate = new(1, 1);

    /// <summary>Test seam (InternalsVisibleTo): true while a resume/reject/create commit or the stop sweep holds the gate, so a test can wait for that state instead of sleeping.</summary>
    internal bool StopGateHeld => _stopGate.CurrentCount == 0;

    /// <summary>Test seam (InternalsVisibleTo): callers that asked for the stop gate and do not hold it yet, so a test can wait until a caller is really queued behind a busy gate instead of sleeping. Observation only, no behaviour.</summary>
    internal int StopGateWaiters => Volatile.Read(ref _stopGateWaiters);

    private int _stopGateWaiters;

    private async Task EnterStopGateAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _stopGateWaiters);
        try
        {
            await _stopGate.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _stopGateWaiters);
        }
    }

    private void EnterStopGate()
    {
        Interlocked.Increment(ref _stopGateWaiters);
        try
        {
            _stopGate.Wait();
        }
        finally
        {
            Interlocked.Decrement(ref _stopGateWaiters);
        }
    }

    /// <summary>
    /// T-061 revisione B4: il costruttore non prende piu' <c>LocalTools</c> — il
    /// percorso legacy che lo usava (missione direttamente sulla cartella di lavoro
    /// configurata, senza worktree) e' stato rimosso da <see cref="Validate"/>.
    /// T-061 IMPORTANTE I6: nessun riferimento a <see cref="MissionRunner"/> qui —
    /// TUTTI i giri (create/resume/reject) passano dalla coda (<see cref="IMissionQueue"/>),
    /// mai una chiamata diretta a <see cref="MissionRunner.RunToCompletionAsync"/> dalla
    /// richiesta HTTP.
    /// </summary>
    public MissionService(MissionStore store, AuditLedger audit, IMissionQueue queue, MissionCancellationRegistry cancellation, CommandAllowlistProvider allowlist, IWorktreeManager worktrees, MissionLimitsStore limits, TimeProvider time, CapabilityEmergencyStop emergencyStop)
    {
        _emergencyStop = emergencyStop;
        _store = store;
        _audit = audit;
        _queue = queue;
        _cancellation = cancellation;
        _allowlist = allowlist;
        _worktrees = worktrees;
        _limits = limits;
        _time = time;
    }

    public MissionValidationResult Validate(MissionCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Goal))
        {
            return new MissionValidationResult(false, "goal obbligatorio", null);
        }

        if (string.IsNullOrWhiteSpace(request.Branch))
        {
            return new MissionValidationResult(false, "branch obbligatorio", null);
        }

        if (request.BudgetCapEur <= 0)
        {
            return new MissionValidationResult(false, "budget_cap_eur deve essere positivo", null);
        }

        // TASK-044b1: level 4 needs the owner's global caps. No readable caps = no new mission (fail closed), and a
        // mission limit above a cap is refused. The codes are closed-set; the endpoint maps a failed validation to 4xx.
        if (!_limits.TryRead(out var caps))
        {
            return new MissionValidationResult(false, MissionLimitCodes.Level4LimitsUnavailable, null);
        }

        var limitsError = MissionLimitsEvaluator.Validate(
            new MissionLimitRequest(request.BudgetCapEur, request.DeadlineUtc, request.MaxSteps, request.MaxReviewCycles), caps, _time.GetUtcNow());
        if (limitsError is not null)
        {
            return new MissionValidationResult(false, limitsError, null);
        }

        // T-061 (RFC-020 §4 requisito 3, revisione di sicurezza B4): repository_id
        // OBBLIGATORIO — ogni missione lavora in un worktree isolato governato dal
        // Command Broker, mai piu' direttamente sulla cartella di lavoro configurata
        // (che in produzione e' spesso la copia di lavoro del proprietario). Il
        // percorso legacy senza repository_id (LocalTools/MissionCommandAllowList,
        // elenco troppo permissivo: 'python -c', 'npx <pkg>', 'git checkout -- .' su
        // quella cartella) e' rimosso dal punto di ingresso HTTP: 4xx qui, prima
        // ancora del Control Plane Gate.
        if (string.IsNullOrWhiteSpace(request.RepositoryId))
        {
            return new MissionValidationResult(false, "repository_id obbligatorio: una missione lavora sempre in un worktree isolato governato dal Command Broker (T-061, revisione di sicurezza B4)", null);
        }

        // T-061 (RFC-020 §4): missione legata a un repository governato dal Worktree
        // Manager - niente WorkingFolder preesistente da validare qui: il worktree
        // isolato viene creato in CreateAsync, DOPO aver generato l'id missione
        // (branch rz/<id>). Basta verificare che il repository sia in elenco.
        return _allowlist.TryGetRepository(request.RepositoryId, out _)
            ? new MissionValidationResult(true, null, null)
            : new MissionValidationResult(false, $"repository_id non in elenco consentito: {request.RepositoryId}", null);
    }

    /// <summary>POST /missions, POST /runtime/tasks (T-019b3 requisito 2): crea il record gia'
    /// in <c>running</c> e lo accoda (<see cref="IMissionQueue"/>) — risponde SUBITO, senza
    /// aspettare l'esecuzione. Il turno vero e proprio (<see cref="MissionRunner.RunToCompletionAsync"/>)
    /// gira fuori dalla richiesta HTTP, nel worker della coda (<see cref="MissionQueueWorker"/>).</summary>
    public async Task<MissionRecord> CreateAsync(MissionCreateRequest request, string? resolvedWorkingFolder, CancellationToken ct)
    {
        // SECFIX1: under the stop nothing is cloned, stored or queued (the endpoint answers 409 emergency_stop_active).
        RefuseUnderEmergencyStop(null, "create");
        var now = DateTimeOffset.UtcNow.ToString("O");
        var id = "mission-" + Guid.NewGuid().ToString("n")[..12];

        string workingFolder;
        string branch;
        string? baseSha = null;
        string? gitDir = null;
        string? manifestFingerprintJson = null;
        var branchCreated = false;

        if (!string.IsNullOrWhiteSpace(request.RepositoryId))
        {
            // T-061: worktree isolato invece della copia di lavoro del proprietario -
            // creato QUI (non in MissionRunner.ContinueAsync) cosi' il primo turno
            // parte gia' con BranchCreated=true e non tenta mai un 'git checkout -b'
            // diretto su una cartella arbitraria.
            var created = await _worktrees.CreateAsync(request.RepositoryId!, id, request.BaseRef ?? "main", ct).ConfigureAwait(false);
            if (!created.Ok || created.Handle is null)
            {
                var failedRecord = new MissionRecord
                {
                    Id = id,
                    Goal = request.Goal,
                    TaskContract = request.TaskContract,
                    WorkingFolder = request.WorkingFolder,
                    Branch = request.Branch,
                    RepositoryId = request.RepositoryId,
                    BudgetCapEur = request.BudgetCapEur,
                    SpentEur = 0m,
                    AcceptanceCriteria = request.AcceptanceCriteria,
                    Status = MissionStatus.Failed,
                    Summary = "impossibile creare il worktree isolato: " + created.Error,
                    TranscriptJson = "[]",
                    BranchCreated = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                _store.Save(failedRecord);
                return failedRecord;
            }

            workingFolder = created.Handle.WorktreePath;
            branch = created.Handle.Branch;
            baseSha = created.Handle.BaseSha;
            gitDir = created.Handle.GitDir;
            // T-061g requisito 2: impronta base dei manifest calcolata dal Worktree
            // Manager alla creazione (IsolatedCloneManager.CreateAsync) — persistita
            // subito nel record, cosi' CommandBroker ha sempre una baseline con cui
            // confrontare prima del primo comando 'network: "install"' della missione.
            manifestFingerprintJson = created.Handle.ManifestFingerprintJson;
            branchCreated = true;
        }
        else
        {
            workingFolder = resolvedWorkingFolder ?? throw new InvalidOperationException("resolvedWorkingFolder obbligatorio quando RepositoryId non e' impostato");
            branch = request.Branch;
        }

        var record = new MissionRecord
        {
            Id = id,
            Goal = request.Goal,
            TaskContract = request.TaskContract,
            WorkingFolder = workingFolder,
            Branch = branch,
            RepositoryId = request.RepositoryId,
            BaseSha = baseSha,
            GitDir = gitDir,
            ManifestFingerprintJson = manifestFingerprintJson,
            BudgetCapEur = request.BudgetCapEur,
            SpentEur = 0m,
            DeadlineUtc = request.DeadlineUtc?.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            MaxSteps = request.MaxSteps,
            MaxReviewCycles = request.MaxReviewCycles,
            AcceptanceCriteria = request.AcceptanceCriteria,
            Status = MissionStatus.Running,
            TranscriptJson = "[]",
            StepCount = 0,
            ReviewCycles = 0,
            BranchCreated = branchCreated,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // The stop may have engaged while the clone was made: the record is then stored paused and not queued (its clone must stay releasable).
        // The clone already exists: the request token must not abandon it here (the hold is short and synchronous), so the gate is awaited without it.
        await EnterStopGateAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_emergencyStop.IsActive)
            {
                var paused = record with { Status = MissionStatus.Paused, PauseReason = MissionRunner.EmergencyStopReason };
                _store.Save(paused);
                _audit.Write(actor: $"assistant:mission:{id}", action: "mission.pause", outcome: "paused", reason: MissionRunner.EmergencyStopReason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{id}");
                return paused;
            }

            _store.Save(record);
            await _queue.EnqueueAsync(record.Id, CancellationToken.None).ConfigureAwait(false);
            return record;
        }
        finally
        {
            _stopGate.Release();
        }
    }

    /// <summary>POST /runtime/tasks con mission_id (T-019b requisito 5): accoda davvero un sotto-compito, non solo concettualmente — <see cref="MissionRunner"/> lo inietta nella trascrizione come messaggio utente al turno successivo e svuota la coda. Null se la missione non esiste; l'errore su una missione gia' in uno stato terminale e' responsabilita' del chiamante (qui si accoda comunque: verra' ripreso solo se il proprietario poi la riprende).</summary>
    public MissionRecord? EnqueueSubTask(string missionId, string goal)
    {
        return _store.AppendSubTask(missionId, goal, DateTimeOffset.UtcNow.ToString("O")) ? _store.Get(missionId) : null;
    }

    public MissionRecord? Get(string id) => _store.Get(id);

    /// <summary>GET /missions/{id} (T-019b requisito 3): dettaglio con i passi eseguiti (tool call con esito, checkpoint di revisione/pausa), non solo il riepilogo di <see cref="ToDto"/>.</summary>
    public MissionDto? GetDetail(string id)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        var steps = _store.ListSteps(id).Select(s => new MissionStepDto { StepIndex = s.StepIndex, Kind = s.Kind, DetailJson = s.DetailJson, At = s.At }).ToList();
        return ToDto(mission) with { Steps = steps };
    }

    public IReadOnlyList<MissionRecord> List() => _store.ListAll();

    /// <summary>QUALFIX1 S6 (R12): bounded newest-first page for GET /missions; <see cref="List"/> stays unbounded for internal callers.</summary>
    public Page<MissionRecord> ListPage(PageRequest page) => _store.ListPage(page);

    /// <summary>POST /missions/{id}/cancel (T-019b3 requisito 3): su una missione ancora
    /// <c>draft</c>/<c>paused</c>/<c>awaiting_approval</c> nessuna esecuzione e' in corso —
    /// si annulla subito, come prima. Su <c>running</c> la missione gira nel worker della
    /// coda: qui si registra solo la richiesta (<see cref="MissionCancellationRegistry"/>),
    /// che il motore applica al primo punto sicuro fra un passo e l'altro (mai a meta' di
    /// un comando) — il chiamante rilegge lo stato con GET /missions/{id}.</summary>
    /// <summary>T-061: a missione finita (completata, fallita, annullata) il worktree isolato
    /// si rimuove; in <c>awaiting_approval</c> resta per la revisione. Il branch <c>rz/&lt;id&gt;</c>
    /// con i commit resta nel repository sorgente: e' il risultato da rivedere e unire.
    /// Mai un'eccezione verso il chiamante: un errore di pulizia finisce nell'audit.</summary>
    public async Task ReleaseWorktreeIfTerminalAsync(string id, CancellationToken ct)
    {
        var mission = _store.Get(id);
        if (mission is null || string.IsNullOrWhiteSpace(mission.RepositoryId) || !mission.BranchCreated)
        {
            return;
        }

        if (mission.Status is not (MissionStatus.Completed or MissionStatus.Failed or MissionStatus.Cancelled))
        {
            return;
        }

        if (!_allowlist.TryGetRepository(mission.RepositoryId!, out var repo) || string.IsNullOrWhiteSpace(repo.SourcePath)
            || !Directory.Exists(mission.WorkingFolder))
        {
            return;
        }

        var handle = new WorktreeHandle
        {
            RepositoryId = mission.RepositoryId!,
            MissionId = mission.Id,
            Branch = mission.Branch,
            WorktreePath = mission.WorkingFolder,
            SourceRepoPath = repo.SourcePath!,
        };
        try
        {
            await _worktrees.CleanupAsync(handle, keep: false, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _audit.Write(actor: $"assistant:mission:{id}", action: "worktree.cleanup", outcome: "error",
                reason: "pulizia del worktree non riuscita: " + ex.Message, capability: "execute_commands",
                autonomyMode: "mission", nodeId: $"mission:{id}");
        }
    }

    /// <summary>The stop request still waiting for the runner on this mission, if any (null when none).</summary>
    public (MissionStatus Target, string Reason)? PendingStop(string id) => _cancellation.TryPeek(id, out var target, out var reason) ? (target, reason) : null;

    /// <summary>Withdraws a pending stop only if it is exactly this one (a ticket's own pause); true when withdrawn.</summary>
    public bool WithdrawPendingStop(string id, MissionStatus target, string reason) => _cancellation.TryWithdraw(id, target, reason);

    public async Task<MissionRecord?> CancelAsync(string id, CancellationToken ct = default)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        if (mission.Status is MissionStatus.Completed or MissionStatus.Failed or MissionStatus.Cancelled)
        {
            return mission;
        }

        if (mission.Status == MissionStatus.Running)
        {
            _cancellation.RequestStop(id, MissionStatus.Cancelled, "annullata dal proprietario");
            return _store.Get(id);
        }

        var cancelled = mission with { Status = MissionStatus.Cancelled, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
        _store.Save(cancelled);
        // The release is not tied to the request token: a client that disconnects must not leave the worktree half removed.
        await ReleaseWorktreeIfTerminalAsync(id, CancellationToken.None).ConfigureAwait(false);
        return cancelled;
    }

    /// <summary>
    /// Ripresa dopo un riavvio o dopo una pausa (requisito 2, criterio di accettazione;
    /// T-061 IMPORTANTE I6): rilancia il motore da dove il checkpoint SQLite l'ha
    /// lasciato — ma SOLO accodando (<see cref="IMissionQueue"/>), MAI chiamando
    /// <see cref="MissionRunner.RunToCompletionAsync"/> direttamente da qui (dalla
    /// richiesta HTTP): quella chiamata diretta e' esattamente il bug corretto da I6 —
    /// un <c>resume</c> su una missione che il <see cref="MissionQueueWorker"/> sta GIA'
    /// eseguendo avviava un SECONDO giro in parallelo sullo stesso checkpoint. Accodare
    /// e' idempotente (<see cref="IMissionQueue.EnqueueAsync"/>) e passa dallo stesso
    /// lease "in carico" del worker, quindi non puo' mai succedere due volte. Accettato
    /// SOLO da <c>paused</c> (criterio esplicito I6: <c>draft</c> si avvia gia' da solo
    /// alla creazione — accodata in <see cref="CreateAsync"/> — e <c>running</c>/uno
    /// stato terminale non "riprendono": nessuna operazione, si ritorna lo stato
    /// attuale). La ripresa dopo un riavvio del processo (missioni ancora "running" nel
    /// record ma senza worker attivo) e' gestita separatamente all'avvio dell'host
    /// (<c>AssistantApiHost.Build</c>, non da questo metodo).
    /// </summary>
    public async Task<MissionRecord?> ResumeAsync(string id, CancellationToken ct)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        if (mission.Status != MissionStatus.Paused)
        {
            return mission;
        }

        await EnterStopGateAsync(ct).ConfigureAwait(false);
        try
        {
            RefuseUnderEmergencyStop(mission, "resume");
            var resumed = mission with { Status = MissionStatus.Running, PauseReason = null, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
            _store.Save(resumed);
            await _queue.EnqueueAsync(id, ct).ConfigureAwait(false);
            return resumed;
        }
        finally
        {
            _stopGate.Release();
        }
    }

    /// <summary>
    /// Resumes a paused mission only if its pause is still the expected one: the mission is re-read INSIDE the stop gate and resumed only when it is
    /// still paused with a reason that starts with <paramref name="expectedReasonPrefix"/>. A pause the owner took over in the meantime stays as it is.
    /// True only when THIS call performed the resume.
    /// </summary>
    public async Task<bool> TryResumeAsync(string id, string expectedReasonPrefix, CancellationToken ct)
    {
        await EnterStopGateAsync(ct).ConfigureAwait(false);
        try
        {
            if (_store.Get(id) is not { Status: MissionStatus.Paused, PauseReason: { } reason } mission
                || !reason.StartsWith(expectedReasonPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            RefuseUnderEmergencyStop(mission, "resume");
            var resumed = mission with { Status = MissionStatus.Running, PauseReason = null, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
            _store.Save(resumed);
            await _queue.EnqueueAsync(id, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _stopGate.Release();
        }
    }

    /// <summary>POST /missions/{id}/pause (T-019b3 requisito 3): su <c>running</c> la
    /// missione gira nel worker della coda — si registra la richiesta di stop
    /// (<see cref="MissionCancellationRegistry"/>), applicata dal motore al primo punto
    /// sicuro fra un passo e l'altro (mai a meta' di un comando). Su <c>draft</c> (non
    /// ancora accodata/avviata) si mette in pausa subito come prima; gli altri stati
    /// (paused/awaiting_approval/terminale) restano invariati — nessuna esecuzione in corso
    /// da fermare.</summary>
    public MissionRecord? Pause(string id, string? reason = null, bool yieldToPendingStop = false)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        if (mission.Status == MissionStatus.Running)
        {
            var requested = reason ?? "messa in pausa dal proprietario";
            if (yieldToPendingStop)
            {
                // A blocker ticket never overwrites a stop the owner already requested (pause or cancel): null tells the caller it owns nothing.
                return _cancellation.TryRequestStop(id, MissionStatus.Paused, requested) ? _store.Get(id) : null;
            }

            _cancellation.RequestStop(id, MissionStatus.Paused, requested);
            return _store.Get(id);
        }

        var ownerReason = reason ?? "messa in pausa dal proprietario";
        if (mission.Status == MissionStatus.Paused && !yieldToPendingStop
            && mission.PauseReason is { } current && current.StartsWith(OwnerRequests.OwnerRequestService.PauseReasonPrefix, StringComparison.Ordinal)
            && !ownerReason.StartsWith(OwnerRequests.OwnerRequestService.PauseReasonPrefix, StringComparison.Ordinal))
        {
            // An owner pause on a mission a blocker ticket paused takes the pause over: the ticket can no longer resume it. The takeover runs inside
            // the stop gate with a fresh read, like a resume, so neither can overwrite the other from a stale record.
            EnterStopGate();
            try
            {
                if (_store.Get(id) is { Status: MissionStatus.Paused, PauseReason: { } held } fresh
                    && held.StartsWith(OwnerRequests.OwnerRequestService.PauseReasonPrefix, StringComparison.Ordinal))
                {
                    var taken = fresh with { PauseReason = ownerReason, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
                    _store.Save(taken);
                    _audit.Write(actor: $"assistant:mission:{id}", action: "mission.pause", outcome: "owner_takeover", reason: ownerReason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{id}");
                    return taken;
                }
            }
            finally
            {
                _stopGate.Release();
            }

            // The mission moved on while the gate was awaited (resumed, or taken over already): decide again on its current state.
            return Pause(id, reason, yieldToPendingStop);
        }

        if (mission.Status != MissionStatus.Draft)
        {
            return mission;
        }

        var paused = mission with { Status = MissionStatus.Paused, PauseReason = reason ?? "messa in pausa dal proprietario prima dell'avvio", UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
        _store.Save(paused);
        _audit.Write(actor: $"assistant:mission:{id}", action: "mission.pause", outcome: "paused", reason: paused.PauseReason ?? "", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{id}");
        return paused;
    }

    /// <summary>POST /missions/{id}/approve (T-019b requisito 3; with <paramref name="expectedContentSha256"/> the approve only applies to the content the zone check authorized, else <see cref="MissionContentChangedException"/>): awaiting_approval -> completed, decisione esplicita del proprietario dopo il limite di giri di revisione. No-op (stato invariato) se la missione non e' in awaiting_approval.</summary>
    public async Task<MissionRecord?> ApproveAsync(string id, string? expectedContentSha256 = null, CancellationToken ct = default)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        if (mission.Status != MissionStatus.AwaitingApproval)
        {
            return mission;
        }

        RefuseUnderEmergencyStop(mission, "approve");
        var summary = "Approvata manualmente dal proprietario" + (string.IsNullOrEmpty(mission.PauseReason) ? "" : " — " + mission.PauseReason);
        var approved = mission with { Status = MissionStatus.Completed, Summary = summary, PauseReason = null, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
        if (expectedContentSha256 is null)
        {
            _store.Save(approved);
        }
        else if (!string.Equals(ContentHash.Sha256Hex(ApprovalContentJson(mission)), expectedContentSha256, StringComparison.Ordinal) || !_store.TryApprove(approved, mission.UpdatedAt))
        {
            // The content authorized is not the content stored now (TRUST10B2): the hash is checked here and the write is conditional on the very row that was hashed.
            throw new MissionContentChangedException();
        }

        _audit.Write(actor: $"assistant:mission:{id}", action: "mission.approve", outcome: "allow", reason: "approvazione manuale del proprietario", capability: "missions", autonomyMode: "mission", nodeId: $"mission:{id}", detail: DecisionTiming.FormatIso(mission.UpdatedAt, _time.GetUtcNow()));
        await ReleaseWorktreeIfTerminalAsync(id, CancellationToken.None).ConfigureAwait(false);
        return approved;
    }

    /// <summary>
    /// POST /missions/{id}/reject (T-019b requisito 3): awaiting_approval -> un nuovo
    /// giro dell'esecutore con la nota del proprietario come feedback (stesso canale
    /// del feedback "changes_requested" del revisore), contatore dei giri di revisione
    /// azzerato (il proprietario concede un nuovo giro pieno, non consuma quello gia'
    /// esaurito) — poi di nuovo failed/awaiting_approval/completed a seconda di come va
    /// quel giro, come un turno normale. No-op se la missione non e' in
    /// awaiting_approval. T-061 IMPORTANTE I5/I6: come <see cref="ResumeAsync"/>, il
    /// giro successivo si ACCODA (<see cref="IMissionQueue"/>), mai una chiamata diretta
    /// a <see cref="MissionRunner.RunToCompletionAsync"/> dalla richiesta HTTP — quella
    /// chiamata diretta e' il motivo per cui, prima, un crash/riavvio a meta' di questo
    /// giro lasciava il worktree isolato mai rilasciato (solo <see
    /// cref="MissionQueueWorker"/> chiama <see cref="ReleaseWorktreeIfTerminalAsync"/>
    /// alla fine di un giro).
    /// </summary>
    public async Task<MissionRecord?> RejectAsync(string id, string note, CancellationToken ct)
    {
        var mission = _store.Get(id);
        if (mission is null)
        {
            return null;
        }

        if (mission.Status != MissionStatus.AwaitingApproval)
        {
            return mission;
        }

        await EnterStopGateAsync(ct).ConfigureAwait(false);
        try
        {
            RefuseUnderEmergencyStop(mission, "reject");
            var transcript = string.IsNullOrEmpty(mission.TranscriptJson)
                ? new List<RyzhukOsChatMessage>()
                : JsonSerializer.Deserialize<List<RyzhukOsChatMessage>>(mission.TranscriptJson, RyzhukJson.Options) ?? [];
            transcript.Add(new RyzhukOsChatMessage { Role = "user", Content = "Il proprietario ha rifiutato la missione con questa nota: " + note + ". Correggi e richiedi di nuovo la revisione." });

            var reopened = mission with
            {
                Status = MissionStatus.Running,
                PauseReason = null,
                ReviewCycles = 0,
                TranscriptJson = JsonSerializer.Serialize(transcript, RyzhukJson.Options),
                UpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
            };
            _store.Save(reopened);
            _audit.Write(actor: $"assistant:mission:{id}", action: "mission.reject", outcome: "allow", reason: note, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{id}", detail: DecisionTiming.FormatIso(mission.UpdatedAt, _time.GetUtcNow()));

            await _queue.EnqueueAsync(id, ct).ConfigureAwait(false);
            return reopened;
        }
        finally
        {
            _stopGate.Release();
        }
    }

    /// <summary>
    /// SECFIX1 (audit F1+F2), a deliberate choice: while the emergency stop is engaged resume, approve and reject are REFUSED (the endpoints answer
    /// 409 <c>emergency_stop_active</c>) instead of being accepted and queued. Accepting would let the owner's click quietly change state while the
    /// system is halted (approve completes a mission and releases its clone; resume/reject put work back on the queue). The owner leaves the stop
    /// first (DELETE /emergency-stop), then resumes explicitly. Every refusal is audited (<c>mission.emergency_stop_refused:*</c>) and leaves the
    /// mission untouched. Cancel and pause stay allowed: they only make things safer.
    /// </summary>
    private void RefuseUnderEmergencyStop(MissionRecord? mission, string action)
    {
        if (!_emergencyStop.IsActive)
        {
            return;
        }

        var subject = mission is null ? "assistant:missions" : $"assistant:mission:{mission.Id}";
        _audit.Write(actor: subject, action: "mission.emergency_stop_refused:" + action, outcome: "deny", reason: "emergency stop attivo", capability: "missions", autonomyMode: "mission", nodeId: mission is null ? "missions" : $"mission:{mission.Id}");
        throw new CapabilityEmergencyStopException();
    }

    /// <summary>
    /// SECFIX1: called by AssistantService when the emergency stop engages. Pauses every draft/running mission that no worker of this process
    /// holds (one a worker holds pauses itself at its next check, and its in-flight call is cancelled by the stop). Idempotent; returns the count.
    /// <paramref name="deferAudit"/> (DEC-054, emergency stop entry only) receives each mission's audit write instead of it running here.
    /// </summary>
    public int PauseAllForEmergencyStop(Action<Action>? deferAudit = null)
    {
        EnterStopGate();
        try
        {
            var paused = 0;
            foreach (var mission in _store.ListAll())
            {
                if (mission.Status is not (MissionStatus.Draft or MissionStatus.Running) || MissionRunner.IsLeased(mission.Id))
                {
                    continue;
                }

                _store.AppendStep(mission.Id, mission.StepCount, "pause_requested", JsonSerializer.Serialize(new { reason = MissionRunner.EmergencyStopReason }, RyzhukJson.Options));
                _store.Save(mission with { Status = MissionStatus.Paused, PauseReason = MissionRunner.EmergencyStopReason, UpdatedAt = DateTimeOffset.UtcNow.ToString("O") });
                var missionId = mission.Id;
                void WriteAudit() => _audit.Write(actor: $"assistant:mission:{missionId}", action: "mission.pause", outcome: "paused", reason: MissionRunner.EmergencyStopReason, capability: "missions", autonomyMode: "mission", nodeId: $"mission:{missionId}");
                if (deferAudit is null)
                {
                    WriteAudit();
                }
                else
                {
                    deferAudit(WriteAudit); // DEC-054: the stop entry writes its audit records after the work is stopped
                }

                paused++;
            }

            return paused;
        }
        finally
        {
            _stopGate.Release();
        }
    }

    // One fixed option set: the same mission always gives the same text, so the same hash (TRUST10B2). Not RyzhukJson.Options, which may change for other reasons.
    private static readonly System.Text.Json.JsonSerializerOptions ApprovalContentOptions = new() { WriteIndented = false };

    /// <summary>The content an owner approves for a mission: its public DTO as JSON with fixed options. The zone text and the approve compare-and-swap both hash this.</summary>
    public static string ApprovalContentJson(MissionRecord m) => System.Text.Json.JsonSerializer.Serialize(ToDto(m), ApprovalContentOptions);

    public static MissionDto ToDto(MissionRecord m) => new()
    {
        Id = m.Id,
        Goal = m.Goal,
        Status = ToPublicStatus(m.Status),
        EngineStatus = m.Status,
        TaskContract = m.TaskContract,
        WorkingFolder = m.WorkingFolder,
        Branch = m.Branch,
        BudgetCapEur = m.BudgetCapEur,
        SpentEur = m.SpentEur,
        DeadlineUtc = m.DeadlineUtc,
        MaxSteps = m.MaxSteps,
        MaxReviewCycles = m.MaxReviewCycles,
        AcceptanceCriteria = m.AcceptanceCriteria,
        StepCount = m.StepCount,
        ReviewCycles = m.ReviewCycles,
        PauseReason = m.PauseReason,
        Diff = m.Diff,
        ImportCommand = m.ImportCommand,
        Summary = m.Summary,
        CreatedAt = m.CreatedAt,
        UpdatedAt = m.UpdatedAt,
    };

    /// <summary>Mappa lo stato interno (requisito 2) sull'enum pubblico di Mission (RFC-008 §7, contracts/assistant-control.openapi.yaml, T-019b requisito 4: aggiunta additiva di "paused" e "failed" — draft->planned, running->running, paused->paused, awaiting_approval->waiting_approval, completed->done, failed->failed, cancelled->cancelled).</summary>
    private static string ToPublicStatus(MissionStatus status) => status switch
    {
        MissionStatus.Draft => "planned",
        MissionStatus.Running => "running",
        MissionStatus.Paused => "paused",
        MissionStatus.AwaitingApproval => "waiting_approval",
        MissionStatus.Completed => "done",
        MissionStatus.Failed => "failed",
        MissionStatus.Cancelled => "cancelled",
        _ => "failed",
    };
}
