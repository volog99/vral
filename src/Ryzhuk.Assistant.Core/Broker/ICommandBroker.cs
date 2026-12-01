namespace Ryzhuk.Assistant.Core.Broker;

public sealed record CommandExecutionRequest
{
    public required string RepositoryId { get; init; }

    /// <summary>Cartella di lavoro del comando: DEVE essere il worktree della missione (mai la copia di lavoro del proprietario).</summary>
    public required string WorktreePath { get; init; }

    public required string Program { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Id of the allowlist entry the caller resolved (TASK-009 required checks). When set, exactly that entry is executed: it must have
    /// this id and its program and arguments must be identical to the request's, otherwise the command is denied. Null keeps the
    /// usual match by command line.
    /// </summary>
    public string? EntryId { get; init; }

    /// <summary>T-061 REVIEW2 N4 (IMPORTANTE): SHA base della missione (<see cref="Missions.MissionRecord.BaseSha"/>). Non piu' usato dal controllo manifest (T-061f REVIEW3 R3: vedi <see cref="ManifestFingerprintJson"/>) — resta per il diff del revisore (<see cref="Worktree.IWorktreeManager.ComputeDiffAsync"/>) e altri usi futuri.</summary>
    public string? BaseSha { get; init; }

    /// <summary>T-061f requisito 5 (REVIEW3 R3, IMPORTANTE): impronta SHA-256 dei manifest/file di build della missione (<see cref="Missions.MissionRecord.ManifestFingerprintJson"/>, <see cref="Broker.ManifestFingerprint"/>), calcolata alla creazione della missione — usata dal Broker per verificare se sono stati modificati, aggiunti o tolti manifest prima di concedere rete a un comando <c>network: "install"</c>. Null/vuoto = nessuna baseline registrata: il Broker NEGA l'install (mai lo salta, R3 punto 3), a differenza del vecchio comportamento con <see cref="BaseSha"/> assente.</summary>
    public string? ManifestFingerprintJson { get; init; }
}

public sealed record CommandExecutionResult
{
    public required bool Allowed { get; init; }

    public required bool Success { get; init; }

    public int? ExitCode { get; init; }

    public required TimeSpan Duration { get; init; }

    /// <summary>Coda dell'output combinato (stdout + stderr), gia' redatto (segreti) e troncato.</summary>
    public string OutputTail { get; init; } = "";

    public string? DenyReason { get; init; }

    /// <summary>Riga di evidenza gia' formattata (requisito 4: programma, argomenti, codice di uscita, durata, coda dell'output redatta) — scritta anche nell'audit ledger dal Broker.</summary>
    public required string EvidenceLine { get; init; }

    /// <summary>T-061 REVIEW2 N1 (BLOCCANTE): true quando il Broker ha rilevato che il file <c>.git</c> del worktree non corrisponde piu' a quello catturato alla creazione (manomissione, tipicamente dal contenitore che monta l'intero worktree in scrittura) — il worktree e' gia' stato contrassegnato come non piu' attendibile (nessun git successivo verra' eseguito) e <see cref="Missions.MissionRunner"/> deve fermare la missione, non trattarlo come un comando fallito qualunque.</summary>
    public bool SecurityIncident { get; init; }

    /// <summary>T-061 REVIEW2 N4 (IMPORTANTE): true quando il Broker ha negato un comando <c>network: "install"</c> perche' la missione ha modificato manifest/lockfile rispetto a <c>BaseSha</c> — <see cref="Missions.MissionRunner"/> deve mettere la missione in attesa di approvazione del proprietario (motivo esplicito in <see cref="DenyReason"/>), non trattarlo come un comando fallito qualunque.</summary>
    public bool RequiresApproval { get; init; }

    /// <summary>TASK-009: the command's process (or container) actually started. False for every denial and for a sandbox that is not available.</summary>
    public bool Started { get; init; }

    /// <summary>TASK-009: the command started and was killed because its timeout elapsed (no exit code).</summary>
    public bool TimedOut { get; init; }

    /// <summary>TASK-009: the command started and was killed because the caller's token was cancelled (no exit code).</summary>
    public bool Cancelled { get; init; }

    /// <summary>TASK-009: false when secret redaction of the output did not finish in time; <see cref="OutputTail"/> is then only a placeholder, never the output.</summary>
    public bool RedactionComplete { get; init; } = true;
}

/// <summary>
/// Command Broker (T-061, RFC-020 §4 requisito 2): l'UNICO modo in cui una missione
/// esegue un comando di sistema. Elenco consentito per repository (<see
/// cref="CommandAllowlistConfig"/>, E-14 "regole come dati"), nessuna shell
/// intermedia, cartella vincolata al worktree, ambiente filtrato, output redatto,
/// Job Object per la terminazione dell'albero dei processi. <c>git push</c>, merge,
/// fetch, remote, clone restano vietati SEMPRE (difesa in profondita', indipendente
/// da cosa dice la configurazione).
/// </summary>
public interface ICommandBroker
{
    Task<CommandExecutionResult> ExecuteAsync(CommandExecutionRequest request, CancellationToken ct);

    /// <summary>Punto di estensione per T-060 (WorkOrder) e per l'integrazione con le missioni esistenti: risolve l'id di repository configurato il cui <c>sourcePath</c> (o una sua sotto-cartella/worktree nota) contiene <paramref name="realWorkingFolderPath"/>. Nessuna corrispondenza -> missione non legata a un repository governato da questo broker (fallback al comportamento precedente).</summary>
    bool TryResolveRepository(string realWorkingFolderPath, out string repositoryId);

    /// <summary>TASK-009: releases what the sandbox kept for <paramref name="worktreePath"/> (service containers, internal network, dependency volumes) once the caller is done with it. Default: nothing to release.</summary>
    Task ReleaseAsync(string worktreePath, CancellationToken ct) => Task.CompletedTask;
}
