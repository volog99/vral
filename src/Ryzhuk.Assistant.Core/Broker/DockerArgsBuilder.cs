namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Costruisce gli argomenti ESATTI di <c>docker run</c> per una <see
/// cref="SandboxExecutionRequest"/> (T-061d, criteri di accettazione: "test unitari con
/// un finto docker, argomenti costruiti esattamente come richiesto"). Funzione pura —
/// nessun processo avviato qui — cosi' i test la esercitano direttamente sull'elenco
/// restituito, senza dipendere da un demone Docker reale.
/// </summary>
public static class DockerArgsBuilder
{
    /// <summary>2 CPU / 2 GiB / 512 processi: tetto prudente per una build/test di missione singola — non configurabile per repository in questo giro (nessun caso d'uso concreto lo richiede ancora, regola "predisporre non anticipare" di EXTENSIBILITY_STANDARD.md §1).</summary>
    public const string CpuLimit = "2";
    public const string MemoryLimit = "2g";
    public const string PidsLimit = "512";

    /// <summary>T-061h requisito 1: valore di ripiego SOLO per una chiamata che non passa esplicitamente <see cref="ContainerUserPolicy"/> (retrocompatibilita' dei test esistenti) — il punto di composizione di produzione (<c>DependencyInjection.cs</c>) calcola SEMPRE <see cref="ContainerUserResolver.Resolve()"/> e lo passa a <see cref="DockerSandbox"/>, mai questa costante direttamente.</summary>
    public const string ContainerUser = ContainerUserPolicy.FallbackUser;

    /// <summary>Percorso fisso della copia di lavoro DENTRO il contenitore Linux: il percorso
    /// dell'host (su Windows <c>C:\...</c>) non e' un percorso valido in un contenitore Linux,
    /// quindi si monta sempre qui (<c>--mount type=bind</c>, che accetta anche i percorsi
    /// Windows senza ambiguita' sui due punti) e si lavora da qui.</summary>
    public const string ContainerWorkDir = "/work";

    /// <summary>T-061f requisito 3 (ADR-114): percorso fisso DENTRO il contenitore per <see cref="SandboxExecutionRequest.OutputDirectory"/> — deliberatamente un mount diverso da <see cref="ContainerWorkDir"/> (vedi il commento su <see cref="SandboxExecutionRequest.OutputDirectory"/>).</summary>
    public const string ContainerOutputDir = "/mission-output";

    /// <summary>T-061 REVIEW2 N7 (MINORE): caratteri che romperebbero il parsing CSV del valore <c>--mount</c> di Docker (<c>,</c> separa le coppie chiave=valore, <c>"</c> apre un quoting CSV, <c>=</c> e' gia' il separatore chiave/valore) — un percorso che li contiene ci finirebbe dentro cosi' com'e' e altererebbe/aggiungerebbe opzioni di mount non previste (sonda P3 della revisione). Rifiutato a priori invece di provare a fare il quoting CSV (piu' semplice, nessuna ambiguita' su come Docker lo interpreta).</summary>
    private static readonly char[] MountUnsafeChars = [',', '"', '='];

    private static bool HasMountUnsafeChar(string value) => value.IndexOfAny(MountUnsafeChars) >= 0;

    /// <param name="archiveLabel">T-061g requisito 1: <see cref="DockerArchiveLabel"/> dell'archivio dati che avvia il contenitore — porta l'etichetta <c>rz-archive=&lt;archiveLabel&gt;</c> cosi' <see cref="DockerOrphanCleanup"/> puo' rimuovere all'avvio SOLO i contenitori del proprio archivio, mai quelli di un'altra istanza/test in esecuzione in parallelo.</param>
    /// <param name="containerUser">T-061h requisito 1: <c>--user</c> del contenitore — SEMPRE <see cref="ContainerUserResolver.Resolve()"/> dal punto di composizione di produzione (mai calcolato qui); ripiego <see cref="ContainerUser"/> (1000:1000) SOLO per i test/chiamate esistenti che non lo passano.</param>
    /// <param name="serviceNetwork">Schema 1.2: rete Docker interna della missione (<see cref="BuildNetworkCreateArgs"/>) — obbligatoria quando la richiesta dichiara <see cref="SandboxExecutionRequest.Services"/>, sostituisce <c>none</c>.</param>
    /// <param name="missionVolumes">Schema 1.3: volumi di missione (<see cref="DockerSandbox.MissionVolumeName"/>) da montare sopra le cartelle di dipendenze del clone — solo per un comando NON git (<see cref="SandboxExecutionRequest.ProtectGitDirectoryReadOnly"/> vero), altrimenti errore.</param>
    public static IReadOnlyList<string> BuildRunArgs(SandboxExecutionRequest request, string containerName, string archiveLabel, string containerUser = ContainerUser, string? serviceNetwork = null, IReadOnlyList<MissionVolumeMount>? missionVolumes = null)
    {
        missionVolumes ??= [];
        if (missionVolumes.Count > 0 && !request.ProtectGitDirectoryReadOnly)
        {
            throw new InvalidOperationException("i volumi delle cartelle di dipendenze non si montano mai su un comando git");
        }

        foreach (var volume in missionVolumes)
        {
            if (ContainerVolumePathRules.Problem(volume.RelativePath) is { } problem)
            {
                throw new InvalidOperationException($"percorso del volume di missione non valido '{volume.RelativePath}': {problem}");
            }

            if (HasMountUnsafeChar(volume.VolumeName))
            {
                throw new InvalidOperationException($"nome del volume di missione non utilizzabile in un mount Docker: {volume.VolumeName}");
            }
        }

        if (request.Services.Count > 0 && request.AllowNetwork)
        {
            throw new InvalidOperationException("servizi e rete di installazione non sono combinabili nello stesso comando");
        }

        if (request.Services.Count > 0 && string.IsNullOrEmpty(serviceNetwork))
        {
            throw new InvalidOperationException("comando con servizi senza la rete interna della missione");
        }

        if (HasMountUnsafeChar(request.WorkingDirectory))
        {
            throw new InvalidOperationException($"percorso del worktree non utilizzabile in un mount Docker (contiene ',', '\"' o '='): {request.WorkingDirectory}");
        }

        if (!string.IsNullOrEmpty(request.CacheVolumeName) && HasMountUnsafeChar(request.CacheVolumeName))
        {
            throw new InvalidOperationException($"nome del volume cache non utilizzabile in un mount Docker (contiene ',', '\"' o '='): {request.CacheVolumeName}");
        }

        if (!string.IsNullOrEmpty(request.CacheMountPath) && HasMountUnsafeChar(request.CacheMountPath))
        {
            throw new InvalidOperationException($"percorso di mount della cache non utilizzabile in un mount Docker (contiene ',', '\"' o '='): {request.CacheMountPath}");
        }

        if (!string.IsNullOrEmpty(request.OutputDirectory) && HasMountUnsafeChar(request.OutputDirectory))
        {
            throw new InvalidOperationException($"percorso della cartella di output non utilizzabile in un mount Docker (contiene ',', '\"' o '='): {request.OutputDirectory}");
        }

        var args = new List<string>
        {
            "run",
            "--rm",
            "--name", containerName,
            // T-061 REVIEW2 N8 (MINORE): etichetta stabile per trovare/fermare TUTTI i
            // contenitori di missione all'avvio del processo (orfani rimasti da un
            // crash precedente, che altrimenti continuerebbero a scrivere in un
            // worktree nel frattempo rimosso) — vedi DockerOrphanCleanup.
            "--label", "rz-mission=" + containerName,
            // T-061g requisito 1: etichetta SEPARATA per l'archivio dati che ha avviato
            // questo contenitore (vedi DockerOrphanCleanup) — 'rz-mission' da sola
            // identifica solo IL CONTENITORE, mai l'istanza che l'ha lanciato.
            "--label", "rz-archive=" + archiveLabel,
            "--network", request.Services.Count > 0 ? serviceNetwork! : request.AllowNetwork ? "bridge" : "none",
            "--user", containerUser,
            "--cpus", CpuLimit,
            "--memory", MemoryLimit,
            "--pids-limit", PidsLimit,
            "--cap-drop", "ALL",
            "--security-opt", "no-new-privileges",
            "--mount", $"type=bind,source={request.WorkingDirectory},target={ContainerWorkDir}",
        };

        // T-061 REVIEW2 N1 (BLOCCANTE): sovramonta '.git' del clone in SOLA LETTURA
        // (i mount Docker successivi vincono sullo stesso target) — per OGNI comando
        // sandbox NON-git (es. 'dotnet build'), cosi' il suo &lt;Exec&gt; (codice non
        // fidato della missione) non puo' MAI scrivere dentro '.git' (config/hook/
        // oggetti), quale che sia il driver di filtro/diff che dichiarerebbe (T-061j
        // scenario (c): difesa strutturale, indipendente da GitHardening). Per un
        // comando 'git' vero, invece (ADR-114, unico Worktree Manager e' il CLONE
        // ISOLATO — IsolatedCloneManager, '.git' e' una cartella completa che git deve
        // poter scrivere per davvero), questo mount e' assente: la protezione e'
        // GitHardening.HardenArgs su ogni invocazione.
        if (request.ProtectGitDirectoryReadOnly)
        {
            args.Add("--mount");
            args.Add($"type=bind,source={GitFilePath(request.WorkingDirectory)},target={ContainerWorkDir}/.git,readonly");
        }

        // Schema 1.3: cartelle di dipendenze (es. node_modules) su volumi Docker per
        // missione, montati DOPO il clone e il suo '.git' (vincono sul bind mount): i
        // loro file non passano mai dal bind mount dell'host (lentissimo via 9p su
        // Docker Desktop) e non compaiono nel clone.
        foreach (var volume in missionVolumes)
        {
            args.Add("--mount");
            args.Add($"type=volume,source={volume.VolumeName},target={ContainerWorkDir}/{volume.RelativePath}");
        }

        if (!string.IsNullOrEmpty(request.CacheVolumeName) && !string.IsNullOrEmpty(request.CacheMountPath))
        {
            // T-061 REVIEW2 N5 (IMPORTANTE): sola lettura per build/test — solo le voci
            // 'network: "install"' (dove la cache viene davvero scritta, es. 'pnpm
            // install'/'dotnet restore') montano scrivibile. Una build/test che
            // scrivesse nella cache condivisa potrebbe alterarla per le missioni
            // successive dello stesso repository (evidenza "test verdi" falsata).
            args.Add("--mount");
            args.Add($"type=volume,source={request.CacheVolumeName},target={request.CacheMountPath}" + (request.AllowNetwork ? "" : ",readonly"));
        }

        // T-061f requisito 3 (ADR-114): mount SEPARATO per il bundle di consegna (vedi
        // il commento su SandboxExecutionRequest.OutputDirectory) — mai lo stesso mount
        // del worktree, cosi' l'host legge il bundle da una cartella che il resto della
        // missione non controlla come parte del clone/.git.
        if (!string.IsNullOrEmpty(request.OutputDirectory))
        {
            args.Add("--mount");
            args.Add($"type=bind,source={request.OutputDirectory},target={ContainerOutputDir}");
        }

        args.Add("-w");
        args.Add(ContainerWorkDir);

        // HOME scrivibile per un uid senza voce in /etc/passwd (pnpm, dotnet e pip scrivono
        // la propria configurazione li'): mai la cartella utente del proprietario.
        if (!request.Environment.ContainsKey("HOME"))
        {
            args.Add("--env");
            args.Add("HOME=/tmp");
        }

        // Ambiente SOLO dichiarato (requisito T-061d: "nessuna variabile dell'host tranne
        // quelle dichiarate") — mai '-e NOME' senza valore, che erediterebbe la
        // variabile del processo host che lancia 'docker run' se presente.
        foreach (var (key, value) in request.Environment.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            args.Add("--env");
            args.Add($"{key}={value}");
        }

        args.Add(request.Image);
        args.Add(request.Program);
        foreach (var arg in request.Arguments)
        {
            args.Add(arg);
        }

        return args;
    }

    public static IReadOnlyList<string> BuildKillArgs(string containerName) => ["kill", containerName];

    /// <summary>Schema 1.2: limiti di un contenitore di servizio (es. PostgreSQL di test).</summary>
    public const string ServiceCpuLimit = "1";
    public const string ServiceMemoryLimit = "1g";
    public const string ServicePidsLimit = "256";

    /// <summary>Schema 1.2: rete Docker INTERNA della missione (<c>--internal</c>: nessuna uscita verso internet), con le etichette usate da <see cref="DockerSandbox.ReleaseAsync"/> e <see cref="DockerOrphanCleanup.CleanupNetworksAsync"/>.</summary>
    public static IReadOnlyList<string> BuildNetworkCreateArgs(string networkName, string archiveLabel) =>
        ["network", "create", "--internal", "--label", "rz-archive=" + archiveLabel, "--label", "rz-mission=" + networkName, networkName];

    /// <summary>Schema 1.3: crea il volume di missione di una cartella di dipendenze, con le etichette usate da <see cref="DockerSandbox.ReleaseAsync"/> (<c>rz-mission</c>) e da <see cref="DockerOrphanCleanup.CleanupVolumesAsync"/> (<c>rz-archive</c>).</summary>
    public static IReadOnlyList<string> BuildVolumeCreateArgs(string volumeName, string missionKey, string archiveLabel) =>
        ["volume", "create", "--label", "rz-archive=" + archiveLabel, "--label", "rz-mission=" + missionKey, volumeName];

    /// <summary>Punto di montaggio del volume nel contenitore di servizio che lo rende scrivibile.</summary>
    public const string VolumeInitMountPoint = "/v";

    /// <summary>
    /// Schema 1.3: contenitore di servizio che rende il volume appena creato scrivibile
    /// dall'utente del contenitore (<see cref="ContainerUserPolicy.ContainerUser"/>): un
    /// volume nuovo nasce di root. Gira come root ma esegue SOLO <c>chown</c> fisso sul
    /// volume (nessun codice della missione, nessun mount del clone), senza rete, con
    /// la sola capacita' CHOWN.
    /// </summary>
    public static IReadOnlyList<string> BuildVolumeChownArgs(string volumeName, string containerName, string missionKey, string archiveLabel, string image, string containerUser) =>
    [
        "run",
        "--rm",
        "--name", containerName,
        "--label", "rz-mission=" + missionKey,
        "--label", "rz-archive=" + archiveLabel,
        "--network", "none",
        "--user", "0",
        "--cap-drop", "ALL",
        "--cap-add", "CHOWN",
        "--security-opt", "no-new-privileges",
        "--mount", $"type=volume,source={volumeName},target={VolumeInitMountPoint}",
        "--entrypoint", "chown",
        image,
        containerUser,
        VolumeInitMountPoint,
    ];

    /// <summary>Schema 1.2: contenitore di un servizio, avviato in background sulla rete interna con alias = nome del servizio. Ambiente SOLO dichiarato, mai ereditato.</summary>
    public static IReadOnlyList<string> BuildServiceRunArgs(SandboxServiceSpec service, string containerName, string networkName, string archiveLabel)
    {
        var args = new List<string>
        {
            "run",
            "-d",
            "--name", containerName,
            "--label", "rz-mission=" + networkName,
            "--label", "rz-archive=" + archiveLabel,
            "--label", "rz-service=" + service.Name,
            "--network", networkName,
            "--network-alias", service.Name,
            "--restart", "no",
            "--cpus", ServiceCpuLimit,
            "--memory", ServiceMemoryLimit,
            "--pids-limit", ServicePidsLimit,
            "--security-opt", "no-new-privileges",
        };

        foreach (var (key, value) in service.Environment.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            args.Add("--env");
            args.Add($"{key}={value}");
        }

        args.Add(service.Image);
        return args;
    }

    /// <summary>Schema 1.2: prova di prontezza di un servizio (<c>docker exec</c>, nessuna shell).</summary>
    public static IReadOnlyList<string> BuildServiceReadinessArgs(string containerName, IReadOnlyList<string> readinessCommand) =>
        ["exec", containerName, .. readinessCommand];

    /// <summary>T-061k (diagnosi CI windows-latest, run 36469593716): MAI <c>Path.Combine</c> qui — su Windows unisce con '\' (separatore di <see cref="Path.DirectorySeparatorChar"/>), producendo un valore di mount misto ('/home/.../mission-1\.git') che non combacia col resto del percorso ne' con quanto Docker si aspetta per un bind Linux. Concatenazione a '/' esplicita: stesso separatore usato per <see cref="ContainerWorkDir"/> e accettato da Docker Desktop anche per i percorsi Windows (<c>C:\...</c>), indipendentemente dal sistema operativo host che esegue l'Assistant.</summary>
    private static string GitFilePath(string workingDirectory) => workingDirectory.TrimEnd('/', '\\') + "/.git";
}

/// <summary>Schema 1.3: un volume di missione e la cartella di dipendenze (relativa alla radice del clone) su cui si monta.</summary>
public sealed record MissionVolumeMount(string VolumeName, string RelativePath);
