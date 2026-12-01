using System.Text.Json;
using Ryzhuk.Assistant.Core.Audit;
using Ryzhuk.Assistant.Core.Capabilities;
using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>Implementazione di <see cref="ICommandBroker"/> (T-061, RFC-020 §4 requisito 2). Vedi il commento dell'interfaccia per le garanzie.</summary>
public sealed class CommandBroker : ICommandBroker
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);
    private const int MaxOutputChars = 4000;

    private readonly CommandAllowlistProvider _allowlist;
    private readonly SecretRedactor _redactor;
    private readonly AuditLedger _audit;
    private readonly IExecutionSandbox _sandbox;
    private readonly string _dataRoot;

    private readonly CapabilityEmergencyStop? _emergencyStop;

    public CommandBroker(CommandAllowlistProvider allowlist, SecretRedactor redactor, AuditLedger audit, AssistantDataPaths paths, IExecutionSandbox? sandbox = null, CapabilityEmergencyStop? emergencyStop = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _dataRoot = paths.RootDirectory;
        _emergencyStop = emergencyStop;
        _allowlist = allowlist;
        _redactor = redactor;
        _audit = audit;
        // T-061d: opzionale con default fail-closed (mai null-forgiving verso l'host) -
        // i test esistenti di CommandBrokerTests non esercitano 'dotnet'/'pnpm'/'python'
        // (in ProgramsRequiringContainerSandbox) e non hanno bisogno di un sandbox reale;
        // il punto di composizione (DependencyInjection.cs) inietta sempre l'adapter
        // scelto da DockerAvailability.
        _sandbox = sandbox ?? new DeniedSandbox("nessun sandbox container configurato per questo Command Broker");
    }

    public bool TryResolveRepository(string realWorkingFolderPath, out string repositoryId) =>
        _allowlist.TryResolveRepository(realWorkingFolderPath, out repositoryId);

    public Task ReleaseAsync(string worktreePath, CancellationToken ct) =>
        PathScope.TryResolveRealPath(Path.GetFullPath(worktreePath), out var realRoot)
            ? _sandbox.ReleaseAsync(realRoot, ct)
            : Task.CompletedTask;

    public async Task<CommandExecutionResult> ExecuteAsync(CommandExecutionRequest request, CancellationToken ct)
    {
        if (_emergencyStop is null)
        {
            return await ExecuteCoreAsync(request, ct).ConfigureAwait(false);
        }

        // SECFIX1 (audit F2): no command starts while the emergency stop is engaged, and one already running (host process tree or sandbox
        // container) is cancelled by the stop through the same token path as a cancelled mission: SafeProcessRunner kills the tree, the
        // sandbox runner kills the container. Denied before any other decision, audited like every other broker denial.
        if (_emergencyStop.IsActive)
        {
            return Deny(request, "emergency stop attivo: nessun comando viene avviato finche' non viene tolto");
        }

        using var link = _emergencyStop.LinkTo(ct);
        return await ExecuteCoreAsync(request, link.Token).ConfigureAwait(false);
    }

    private async Task<CommandExecutionResult> ExecuteCoreAsync(CommandExecutionRequest request, CancellationToken ct)
    {
        if (!_allowlist.TryGetRepository(request.RepositoryId, out var repo))
        {
            return Deny(request, $"repository non in elenco (nessuna configurazione command-allowlist per '{request.RepositoryId}')");
        }

        if (!PathScope.TryResolveRealPath(Path.GetFullPath(request.WorktreePath), out var worktreeRealRoot) || !Directory.Exists(worktreeRealRoot))
        {
            return Deny(request, "worktree della missione inesistente o irraggiungibile");
        }

        // T-061f REVIEW3 R4 (MINORE): un worktree gia' contrassegnato compromesso
        // resta bloccato per OGNI comando, host o sandbox, finche' la missione esiste
        // — PRIMA di qualunque altra decisione (persino prima del Matcher: un
        // comando altrimenti ammesso non deve MAI ripartire su una copia di lavoro
        // gia' manomessa). Controllo separato dalla registrazione
        // (TryGetTrustedGitDir/VerifyGitFileUnchanged sotto): MarkCompromised
        // derigistra il worktree, ma prima di questa correzione un comando in
        // sandbox non passava affatto dal controllo di registrazione e ripartiva
        // libero — vedi CommandAllowlistProvider.IsCompromised.
        if (_allowlist.IsCompromised(worktreeRealRoot))
        {
            var deniedCompromised = Deny(request, "worktree contrassegnato come compromesso da un'esecuzione precedente (T-061f REVIEW3 R4): nessun comando ammesso, host o sandbox, finche' la missione esiste");
            return deniedCompromised with { SecurityIncident = true };
        }

        if (!CommandAllowlistMatcher.IsAllowed(repo, request.Program, request.Arguments, worktreeRealRoot, request.EntryId, out var denyReason, out _, out _, out var matchedEntry))
        {
            return Deny(request, denyReason);
        }

        // T-061d/ADR-113: la voce ammessa richiede il sandbox container - instrada a
        // IExecutionSandbox invece che sull'host (SafeProcessRunner diretto). Manca
        // l'immagine dichiarata sul repository = configurazione incompleta, negato con
        // motivo esplicito PRIMA di provare a eseguire (mai un'immagine indovinata).
        if (matchedEntry?.Sandbox == "container")
        {
            if (string.IsNullOrWhiteSpace(repo.ContainerImage))
            {
                return Deny(request, $"repository '{repo.RepositoryId}': nessuna 'containerImage' dichiarata per i comandi in sandbox (schema command-allowlist 1.1)");
            }

            // T-061f REVIEW3 R4 (MINORE): OGNI comando in sandbox richiede un
            // clone REGISTRATO come attendibile dal Worktree Manager — non solo "non
            // ancora contrassegnato compromesso". Un clone mai registrato, gia'
            // pulito, o derigistrato da MarkCompromised non deve mai ricevere un
            // nuovo comando in sandbox.
            if (!_allowlist.IsTrustedForSandbox(worktreeRealRoot))
            {
                return Deny(request, "worktree/clone non registrato come attendibile dal Worktree Manager: nessuna esecuzione in sandbox su un worktree/clone non registrato (T-061f REVIEW3 R4)");
            }

            // T-061 REVIEW2 N4 (IMPORTANTE): 'network: "install"' da' rete piena al
            // contenitore durante l'installazione delle dipendenze — "da lockfile" non
            // significa "senza codice del repository": pnpm/pip/dotnet possono
            // eseguire script/target dichiarati nei file che la missione stessa puo'
            // avere modificato. Se l'impronta dei manifest e' cambiata rispetto alla
            // baseline registrata alla creazione della missione, il comando NON parte:
            // la missione deve passare da un'approvazione esplicita del proprietario.
            //
            // T-061f REVIEW3 R3 (IMPORTANTE): sostituisce il vecchio controllo via
            // 'git status'/'git diff' (FindChangedManifestFileAsync, rimosso) con
            // ManifestFingerprint — SOLA lettura di file, mai git: vede anche i
            // manifest coperti da .gitignore (R3 punto 1, es. i *.props/*.targets che
            // MSBuild genera in obj/ durante il restore), confronta i nomi senza
            // distinzione di maiuscole (R3 punto 2) e, punto centrale del requisito,
            // MAI salta il controllo — senza impronta base registrata per la
            // missione, l'install e' negato (fail-closed), non semplicemente ignorato
            // come accadeva prima quando BaseSha mancava (R3 punto 3).
            if (matchedEntry.Network == "install")
            {
                if (string.IsNullOrWhiteSpace(request.ManifestFingerprintJson))
                {
                    var denied = Deny(request, $"'{request.Program}' richiede rete di installazione ma nessuna impronta dei manifest e' registrata per questa missione (T-061f REVIEW3 R3): install negato, mai saltato — serve l'approvazione esplicita del proprietario");
                    return denied with { RequiresApproval = true };
                }

                IReadOnlyDictionary<string, string> baseline;
                try
                {
                    baseline = ManifestFingerprint.FromJson(request.ManifestFingerprintJson);
                }
                catch (JsonException)
                {
                    var denied = Deny(request, $"'{request.Program}' richiede rete di installazione ma l'impronta dei manifest registrata per la missione e' illeggibile: install negato, mai saltato — serve l'approvazione esplicita del proprietario");
                    return denied with { RequiresApproval = true };
                }

                var current = ManifestFingerprint.Compute(worktreeRealRoot);
                var changedFiles = ManifestFingerprint.Diff(baseline, current);
                if (changedFiles.Count > 0)
                {
                    var denied = Deny(request, $"'{request.Program}' richiede rete di installazione ma la missione ha modificato manifest/file di build rispetto alla base (T-061f REVIEW3 R3): {string.Join(", ", changedFiles)} — serve l'approvazione esplicita del proprietario prima di eseguire l'installazione con rete");
                    return denied with { RequiresApproval = true };
                }
            }

            return await ExecuteInSandboxAsync(request, repo, matchedEntry, worktreeRealRoot, ct).ConfigureAwait(false);
        }

        // T-061i (ADR-114, GitWorktreeManager e il suo meccanismo di gitdir/impronta
        // '.git' rimossi): nessun git di missione gira piu' sull'host in nessuna
        // forma — l'unico Worktree Manager e' il clone isolato (IsolatedCloneManager),
        // che richiede sempre "sandbox": "container" per ogni voce 'git' dell'elenco
        // (il Matcher nega gia' una voce 'git' senza quel campo, dato che
        // ProgramsAllowedOnHost e' vuoto in produzione — vedi il ramo sopra, che
        // intercetta quindi SEMPRE un 'git' ammesso). Difesa in profondita': se un
        // 'git' arrivasse comunque qui, negato, mai eseguito con l'auto-scoperta del
        // gitdir (il vettore B1/B2 che ha portato alla correzione strutturale).
        if (string.Equals(request.Program, "git", StringComparison.Ordinal))
        {
            return Deny(request, "esecuzione 'git' sull'host non consentita (ADR-114): ogni git di missione gira nel sandbox container, mai direttamente sull'host");
        }

        var execArgs = request.Arguments;
        IReadOnlyDictionary<string, string>? extraEnv = null;
        var timeout = ResolveTimeout(request, matchedEntry);
        // T-061 IMPORTANTE I3: HOME/USERPROFILE del processo lanciato dal Broker
        // reindirizzate a una cartella dedicata FUORI dal worktree (mai committata,
        // mai vista da fs.*), sorella del worktree stesso — cosi' ogni missione ha la
        // propria, senza condivisione fra worktree diversi dello stesso repository.
        var missionHome = worktreeRealRoot + ".home";
        Directory.CreateDirectory(missionHome);
        var result = await SafeProcessRunner.RunAsync(request.Program, execArgs, worktreeRealRoot, timeout, ct, extraEnv, missionHomeDirectory: missionHome).ConfigureAwait(false);

        return BuildAllowedResult(request, worktreeRealRoot, result, ct, sandboxImage: null, sandboxDockerArgs: null);
    }

    /// <summary>T-061d/ADR-113: instrada a <see cref="IExecutionSandbox"/> invece che sull'host — stesso pipeline di redazione/evidenza/audit di <see cref="ExecuteAsync"/> a valle (<see cref="BuildAllowedResult"/>), con immagine/argomenti Docker in piu' nel dettaglio audit (requisito 4).</summary>
    private async Task<CommandExecutionResult> ExecuteInSandboxAsync(CommandExecutionRequest request, CommandAllowlistRepository repo, CommandAllowlistEntry matchedEntry, string worktreeRealRoot, CancellationToken ct)
    {
        // T-061f requisito 2 (ADR-114): una voce 'git' dell'elenco marcata "sandbox":
        // "container" (schema 1.1, il modo dichiarativo raccomandato ora che ogni git
        // di missione gira in sandbox) passa da QUI, non dal ramo host piu' sotto —
        // stesso irrigidimento di GitHardening di ogni altro git del Broker (mai rete,
        // anche se la voce dichiarasse per errore 'network: "install"': git non
        // installa dipendenze), '.git' scrivibile (clone isolato, mai un worktree).
        var isGit = string.Equals(request.Program, "git", StringComparison.Ordinal);
        var timeout = ResolveTimeout(request, matchedEntry);
        // Schema 1.2: ambiente e servizi dichiarati sul repository valgono solo per i
        // comandi NON git (git resta irrigidito, senza rete, con il solo ambiente di
        // GitHardening).
        var services = isGit || matchedEntry.Services is null
            ? []
            : matchedEntry.Services
                .Select(name => (repo.ContainerServices ?? []).First(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
                .Select(s => new SandboxServiceSpec
                {
                    Name = s.Name,
                    Image = s.Image,
                    Environment = s.Environment ?? new Dictionary<string, string>(StringComparer.Ordinal),
                    ReadinessCommand = s.ReadinessCommand!,
                    ReadinessTimeout = TimeSpan.FromSeconds(s.ReadinessTimeoutSeconds ?? CommandAllowlistService.DefaultReadinessTimeoutSeconds),
                })
                .ToList();
        var sandboxRequest = new SandboxExecutionRequest
        {
            Image = repo.ContainerImage!,
            WorkingDirectory = worktreeRealRoot,
            Program = request.Program,
            Arguments = isGit ? GitHardening.HardenArgs(_dataRoot, request.Arguments) : request.Arguments,
            Timeout = timeout,
            AllowNetwork = !isGit && matchedEntry.Network == "install",
            CacheVolumeName = repo.ContainerCacheVolume,
            CacheMountPath = repo.ContainerCacheMountPath,
            Environment = isGit ? GitHardening.ExtraEnvironment(_dataRoot) : repo.ContainerEnvironment ?? new Dictionary<string, string>(StringComparer.Ordinal),
            ProtectGitDirectoryReadOnly = !isGit,
            Services = services,
            // Schema 1.3: cartelle di dipendenze su volumi di missione, MAI per git
            // (git non deve vederle; sono gitignored).
            VolumePaths = isGit ? [] : repo.ContainerVolumePaths ?? [],
        };

        var sandboxResult = await _sandbox.RunAsync(sandboxRequest, ct).ConfigureAwait(false);
        var result = new SafeProcessResult(sandboxResult.Started, sandboxResult.ExitCode, sandboxResult.Stdout, sandboxResult.Stderr, sandboxResult.Duration, sandboxResult.Error);

        return BuildAllowedResult(request, worktreeRealRoot, result, ct, sandboxImage: repo.ContainerImage, sandboxDockerArgs: sandboxResult.DockerArgs, sandboxServiceDockerArgs: sandboxResult.ServiceDockerArgs);
    }

    /// <summary>Timeout della richiesta se presente, altrimenti quello della voce dell'elenco (schema 1.2 <c>timeoutSeconds</c>), altrimenti <see cref="DefaultTimeout"/>.</summary>
    private static TimeSpan ResolveTimeout(CommandExecutionRequest request, CommandAllowlistEntry? matchedEntry) =>
        request.Timeout ?? (matchedEntry?.TimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : DefaultTimeout);

    /// <summary>Pipeline comune (T-061 requisito 4, T-061d) a un comando AMMESSO dal Matcher, eseguito sull'host o in sandbox: redazione a blocchi, troncamento a coda, evidenza, scrittura audit. <paramref name="sandboxImage"/>/<paramref name="sandboxDockerArgs"/> non nulli SOLO per l'esecuzione in sandbox (evidenza: immagine per digest + argomenti Docker esatti, redatti).</summary>
    private CommandExecutionResult BuildAllowedResult(CommandExecutionRequest request, string worktreeRealRoot, SafeProcessResult result, CancellationToken ct, string? sandboxImage, IReadOnlyList<string>? sandboxDockerArgs, IReadOnlyList<IReadOnlyList<string>>? sandboxServiceDockerArgs = null)
    {
        var combinedOutput = result.Stdout + (string.IsNullOrEmpty(result.Stderr) ? "" : "\n[stderr] " + result.Stderr);
        // T-061 IMPORTANTE I2: redazione a blocchi (mai un'unica regex su un testo che
        // puo' arrivare fino a 2*maxOutputChars) con RegexMatchTimeoutException
        // catturata PER BLOCCO (SecretRedactor.LoadPatterns imposta gia' un timeout di
        // 1s per pattern) — se anche un solo blocco non finisce in tempo, l'output non
        // e' fidato (potrebbe contenere un segreto non redatto): si scarta e si
        // restituisce un segnaposto, MAI il testo parzialmente/non redatto.
        var redaction = _redactor.RedactChunked(combinedOutput);
        var success = result.Started && result.ExitCode == 0;
        string tail;
        string outcome;
        string? redactionDenyReason;
        if (!redaction.Complete)
        {
            tail = "[OUTPUT NON DISPONIBILE: la redazione dei segreti non e' terminata entro il timeout di sicurezza — scartato per prudenza]";
            outcome = "redazione non completata";
            redactionDenyReason = "redazione dei segreti non completata entro il timeout di sicurezza";
        }
        else
        {
            tail = Truncate(redaction.Text);
            outcome = success ? "allow" : "deny";
            redactionDenyReason = result.Error;
        }

        // T-061 MINOR M4: gli argomenti possono portare un segreto legittimo (es. un
        // <value> che e' un token passato come argomento a un comando consentito) -
        // prima finivano in chiaro nell'evidenza/nell'audit anche quando l'OUTPUT del
        // comando veniva redatto correttamente. Stessa redazione dell'output, sugli
        // argomenti.
        var redactedArgsJoined = _redactor.Redact(string.Join(' ', request.Arguments));
        // T-061d requisito 4: evidenza del sandbox (immagine per digest + argomenti
        // 'docker run' ESATTI, redatti come qualunque altro argomento) quando il
        // comando e' passato dal contenitore - assente per un comando eseguito
        // sull'host (sandboxImage null).
        // Schema 1.2: i passi Docker dei servizi (rete, avvio, prontezza) redatti allo
        // stesso modo, prima del comando.
        var serviceSteps = sandboxServiceDockerArgs is { Count: > 0 }
            ? sandboxServiceDockerArgs.Select(step => step.Select(a => _redactor.Redact(a)).ToList()).ToList()
            : null;
        var servicesPrefix = serviceSteps is not null
            ? " services=\"" + string.Join(" ; ", serviceSteps.Select(step => string.Join(' ', step))) + "\""
            : "";
        var sandboxPrefix = sandboxImage is not null
            ? $"[sandbox image={sandboxImage}{servicesPrefix} docker=\"{_redactor.Redact(string.Join(' ', sandboxDockerArgs ?? []))}\"] "
            : "";
        var evidenceLine = $"{sandboxPrefix}{request.Program} {redactedArgsJoined} | exit={FormatExitCode(result)} durata={result.Duration.TotalMilliseconds:F0}ms | {tail}";

        // T-061 MINOR M5: "outcome" per un comando AMMESSO dall'elenco ma fallito
        // all'esecuzione (exit code != 0) era registrato come "deny" - indistinguibile,
        // leggendo l'audit, da un comando rifiutato dalla policy (vedi Deny() sotto,
        // che usa "deny" per un motivo diverso: mai eseguito). "allow" copre "il Broker
        // lo ha ammesso ed e' partito"; l'esito (successo/fallimento) resta nel dettaglio
        // (exitCode) e nella reason, mai nel campo outcome.
        var auditOutcome = outcome == "redazione non completata" ? outcome : "allow";

        // "evidenza sempre scritta" (I2): questo _audit.Write non e' condizionale a
        // success/redaction.Complete — copre anche il caso "redazione non completata".
        _audit.Write(
            actor: $"assistant:broker:{request.RepositoryId}",
            action: "broker.exec:" + request.Program,
            outcome: auditOutcome,
            reason: outcome == "redazione non completata" ? redactionDenyReason! : (success ? "" : result.Error ?? $"exit code {result.ExitCode}"),
            capability: "execute_commands",
            autonomyMode: "mission",
            nodeId: $"worktree:{worktreeRealRoot}",
            detail: JsonSerializer.Serialize(new
            {
                program = request.Program,
                args = request.Arguments.Select(a => _redactor.Redact(a)).ToList(),
                exitCode = result.ExitCode,
                commandSucceeded = success,
                durationMs = result.Duration.TotalMilliseconds,
                outputTail = tail,
                outputTruncated = result.Started && (redaction.Complete) && (result.Stdout.Length + result.Stderr.Length > tail.Length),
                redactionComplete = redaction.Complete,
                sandboxImage,
                sandboxDockerArgs = sandboxDockerArgs?.Select(a => _redactor.Redact(a)).ToList(),
                sandboxServiceDockerArgs = serviceSteps,
            }));

        return new CommandExecutionResult
        {
            Allowed = true,
            Success = redaction.Complete && success,
            ExitCode = result.ExitCode,
            Duration = result.Duration,
            OutputTail = tail,
            DenyReason = redaction.Complete ? result.Error : redactionDenyReason,
            EvidenceLine = evidenceLine,
            Started = result.Started,
            // A started command without an exit code was killed (SafeProcessRunner): by the caller's token or by its timeout.
            Cancelled = result.Started && result.ExitCode is null && ct.IsCancellationRequested,
            TimedOut = result.Started && result.ExitCode is null && !ct.IsCancellationRequested,
            RedactionComplete = redaction.Complete,
        };
    }

    private CommandExecutionResult Deny(CommandExecutionRequest request, string reason)
    {
        // T-061 MINOR M4: come nel ramo consentito, gli argomenti negati possono
        // comunque portare un segreto (es. un tentativo di iniezione con un token
        // incollato) - redatti anche qui, mai in chiaro nell'evidenza/audit.
        var redactedArgs = request.Arguments.Select(a => _redactor.Redact(a)).ToList();
        var evidenceLine = $"{request.Program} {string.Join(' ', redactedArgs)} | NEGATO: {reason}";
        _audit.Write(
            actor: $"assistant:broker:{request.RepositoryId}",
            action: "broker.exec:" + request.Program,
            outcome: "deny",
            reason: reason,
            capability: "execute_commands",
            autonomyMode: "mission",
            nodeId: $"worktree:{request.WorktreePath}",
            detail: JsonSerializer.Serialize(new { program = request.Program, args = redactedArgs, denied = true, reason }));

        return new CommandExecutionResult
        {
            Allowed = false,
            Success = false,
            Duration = TimeSpan.Zero,
            DenyReason = reason,
            EvidenceLine = evidenceLine,
        };
    }

    private static string FormatExitCode(SafeProcessResult result) => result.ExitCode?.ToString() ?? (result.Error ?? "n/d");

    /// <summary>Troncamento per l'evidenza/il campo restituito alla missione: tiene la CODA (T-061 IMPORTANTE I2, coerente con <see cref="Runtime.BoundedTailReader"/> a monte) — le righe piu' recenti sono in genere le piu' utili per capire come un comando e' finito, non le prime.</summary>
    private static string Truncate(string value) => value.Length <= MaxOutputChars ? value : "…" + value[^MaxOutputChars..];
}
