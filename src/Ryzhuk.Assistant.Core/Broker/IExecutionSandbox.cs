namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>Richiesta di esecuzione di un comando DENTRO un sandbox di sistema operativo (T-061d, ADR-113, chiude REVIEW-T061 B3: l'elenco consentito vincola il PROGRAMMA lanciato, non cio' che quel programma esegue al suo interno — <c>dotnet build</c> su un <c>.csproj</c> riscritto puo' eseguire codice arbitrario; nessuna correzione lato Command Broker/allowlist puo' chiudere questo vettore, serve isolamento del processo intero).</summary>
public sealed record SandboxExecutionRequest
{
    /// <summary>Immagine fissata per DIGEST (mai un tag mobile: <c>node:22</c> puo' cambiare contenuto, <c>node:22@sha256:...</c> no) — dichiarata per repository nella configurazione <c>command-allowlist</c> 1.1.</summary>
    public required string Image { get; init; }

    /// <summary>Percorso reale del worktree della missione: SOLA copia montata in lettura/scrittura — mai la cartella utente del proprietario, mai altre missioni.</summary>
    public required string WorkingDirectory { get; init; }

    public required string Program { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public required TimeSpan Timeout { get; init; }

    /// <summary>True SOLO per le voci dell'elenco marcate <c>"network": "install"</c> (installazione dipendenze da lockfile) — false per build/test, dove il contenitore gira con <c>--network none</c>.</summary>
    public bool AllowNetwork { get; init; }

    /// <summary>Nome del volume Docker per repository dove vive la cache delle dipendenze (mai la cartella utente del proprietario): <c>null</c> = nessuna cache montata per questo comando.</summary>
    public string? CacheVolumeName { get; init; }

    /// <summary>Percorso DENTRO il contenitore dove montare <see cref="CacheVolumeName"/> (es. <c>/home/mission/.local/share/pnpm/store</c>) — richiesto quando <see cref="CacheVolumeName"/> non e' <c>null</c>.</summary>
    public string? CacheMountPath { get; init; }

    /// <summary>Variabili d'ambiente dichiarate ESPLICITAMENTE per questo comando — MAI l'ambiente dell'host (che <c>docker run</c> non eredita comunque senza <c>-e VAR</c> senza valore, ma qui si e' espliciti per chiarezza e per il test unitario sugli argomenti).</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// T-061 REVIEW2 N1 / T-061f (ADR-114): true (default) sovramonta '.git' del
    /// worktree/clone in SOLA LETTURA (<see cref="DockerArgsBuilder"/>) sul mount
    /// principale — impedisce a un comando sandbox NON-git (es. 'dotnet build', il cui
    /// &lt;Exec&gt; e' codice non fidato della missione, T-061d/ADR-113) di scriverci
    /// qualunque cosa (config/hook/oggetti), difesa STRUTTURALE indipendente da <see
    /// cref="GitHardening"/> (T-061j scenario (c): utile anche contro un driver di
    /// filtro/diff con nome arbitrario, che HardenArgs non puo' azzerare a priori).
    /// False SOLO per un comando 'git' vero (<see
    /// cref="CommandBroker.ExecuteInSandboxAsync"/>): sul CLONE ISOLATO (<see
    /// cref="Worktree.IsolatedCloneManager"/>, unico Worktree Manager da ADR-114) '.git'
    /// e' una cartella completa e indipendente che git deve poter scrivere per davvero
    /// (index/objects/refs di 'add'/'commit'/...) — la protezione per quei comandi resta
    /// <see cref="GitHardening"/> (nessuna redirezione verso il repository del
    /// proprietario esiste piu' da proteggere in questo modo).
    /// </summary>
    public bool ProtectGitDirectoryReadOnly { get; init; } = true;

    /// <summary>
    /// T-061f requisito 3 (ADR-114, <see cref="Quarantine.MissionQuarantine"/>): cartella
    /// dell'HOST (dentro la cartella dati della missione, MAI dentro <see
    /// cref="WorkingDirectory"/>/<c>.git</c>) montata in lettura/scrittura a <see
    /// cref="DockerArgsBuilder.ContainerOutputDir"/> — dove il sandbox scrive il <c>git
    /// bundle</c> del branch <c>rz/&lt;id&gt;</c> per la consegna. Separata dal mount
    /// principale (<see cref="WorkingDirectory"/>) apposta: il bundle e' un'uscita della
    /// missione verso l'host, non parte del clone che il codice non fidato controlla —
    /// tenerlo in un mount a se' rende ovvio, anche solo leggendo gli argomenti di
    /// <c>docker run</c>, che l'host legge SOLO da li' il file che poi verifica/importa,
    /// mai dal clone stesso. <c>null</c> = nessun mount di output (comandi che non
    /// producono un bundle).
    /// </summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Schema 1.2: servizi da avviare (o riusare) accanto al comando sulla rete Docker interna della missione — vuoto = nessun servizio, rete come prima (<c>none</c>/<c>bridge</c>). Mai insieme a <see cref="AllowNetwork"/>.</summary>
    public IReadOnlyList<SandboxServiceSpec> Services { get; init; } = [];

    /// <summary>Schema 1.3: percorsi relativi alla radice del clone (<see cref="CommandAllowlistRepository.ContainerVolumePaths"/>) montati su volumi Docker nominati PER MISSIONE invece che sul clone dell'host. Vuoto per i comandi git (che non devono vederli) e quando il repository non ne dichiara; ignorato se <see cref="ProtectGitDirectoryReadOnly"/> e' falso (comando git).</summary>
    public IReadOnlyList<string> VolumePaths { get; init; } = [];
}

/// <summary>Schema 1.2: servizio di supporto (es. PostgreSQL) di una richiesta sandbox, copiato da <see cref="CommandAllowlistService"/>.</summary>
public sealed record SandboxServiceSpec
{
    /// <summary>Nome e alias di rete del servizio.</summary>
    public required string Name { get; init; }

    public required string Image { get; init; }

    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public required IReadOnlyList<string> ReadinessCommand { get; init; }

    public required TimeSpan ReadinessTimeout { get; init; }
}

/// <summary>Esito dell'esecuzione in sandbox — stessa forma di <see cref="SafeProcessResult"/> (T-061) piu' <see cref="DockerArgs"/> per l'evidenza (requisito 4: immagine, digest, argomenti, esito, durata).</summary>
/// <param name="ServiceDockerArgs">Schema 1.2: argomenti Docker dei passi di preparazione eseguiti per QUESTA richiesta (creazione rete, avvio servizi, prove di prontezza; schema 1.3: creazione dei volumi di missione e loro chown) — per l'evidenza/audit, redatti come <see cref="DockerArgs"/>. Vuoto quando non c'e' nessun passo.</param>
public sealed record SandboxExecutionResult(bool Started, int? ExitCode, string Stdout, string Stderr, TimeSpan Duration, string? Error, IReadOnlyList<string> DockerArgs, IReadOnlyList<IReadOnlyList<string>>? ServiceDockerArgs = null);

/// <summary>
/// Porta (E-02, standard di estensibilita' <c>EXTENSIBILITY_STANDARD.md</c>) per l'esecuzione
/// di un comando dentro un sandbox di sistema operativo. Oggi due adapter: <see
/// cref="DockerSandbox"/> (Docker disponibile) e <see cref="DeniedSandbox"/> (fail-closed
/// quando non lo e'), scelti nell'UNICO punto di composizione (E-04,
/// <c>DependencyInjection.cs</c>). Punto di estensione: un sandbox diverso (Windows
/// Sandbox, AppContainer, VM) si aggiunge con un nuovo adapter, senza toccare il
/// Command Broker.
/// </summary>
public interface IExecutionSandbox
{
    Task<SandboxExecutionResult> RunAsync(SandboxExecutionRequest request, CancellationToken ct);

    /// <summary>Schema 1.2: rilascia le risorse della missione legate a <paramref name="workingDirectory"/> (servizi e rete interna; schema 1.3: volumi delle cartelle di dipendenze). Predefinito: nulla da rilasciare.</summary>
    Task ReleaseAsync(string workingDirectory, CancellationToken ct) => Task.CompletedTask;
}
