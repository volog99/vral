using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ryzhuk.Assistant.Contracts;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Modello C# dello schema dati <c>rz.data.command_allowlist</c> 1.0-1.3 (T-061, RFC-020
/// §4, regola E-14 "regole come dati"): elenco comandi consentiti PER REPOSITORY, letto
/// da configurazione, mai costanti nel codice. Schema JSON registrato in
/// <c>docs/contracts/data/command-allowlist.schema.json</c> del sito (fonte primaria);
/// esempio in <c>docs/contracts/examples/command-allowlist.example.json</c>.
/// </summary>
public sealed record CommandAllowlistConfig
{
    [JsonPropertyName("schemaVersion")]
    public required string SchemaVersion { get; init; }

    [JsonPropertyName("repositories")]
    public required IReadOnlyList<CommandAllowlistRepository> Repositories { get; init; }
}

public sealed record CommandAllowlistRepository
{
    [JsonPropertyName("repositoryId")]
    public required string RepositoryId { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>Percorso reale del repository sorgente (copia di lavoro del proprietario) da cui il Worktree Manager crea i worktree. Facoltativo: un repository puo' comparire qui solo per governare i comandi di una missione che vi e' gia' legata altrimenti.</summary>
    [JsonPropertyName("sourcePath")]
    public string? SourcePath { get; init; }

    /// <summary>Schema 1.1 (T-061d, additivo — assente su un elenco 1.0): immagine del contenitore usata dai comandi di questo repository marcati <c>"sandbox": "container"</c>, fissata per DIGEST (mai un tag mobile), es. <c>"node@sha256:...".</c></summary>
    [JsonPropertyName("containerImage")]
    public string? ContainerImage { get; init; }

    /// <summary>Schema 1.1: nome del volume Docker per repository dove vive la cache delle dipendenze (mai la cartella utente del proprietario) — <c>null</c> = nessuna cache persistente tra missioni per questo repository.</summary>
    [JsonPropertyName("containerCacheVolume")]
    public string? ContainerCacheVolume { get; init; }

    /// <summary>Schema 1.1: percorso DENTRO il contenitore dove montare <see cref="ContainerCacheVolume"/> (es. <c>/home/mission/.local/share/pnpm/store</c>). Richiesto insieme a <see cref="ContainerCacheVolume"/>.</summary>
    [JsonPropertyName("containerCacheMountPath")]
    public string? ContainerCacheMountPath { get; init; }

    /// <summary>Schema 1.2 (additivo): variabili d'ambiente passate come <c>--env K=V</c> a ogni comando sandbox NON git di questo repository. Solo valori di test, MAI segreti: il loader rifiuta valori che corrispondono ai pattern di <see cref="SecretRedactor"/> e le chiavi riservate (<c>HOME</c>, <c>PATH</c>, <c>GIT_*</c>).</summary>
    [JsonPropertyName("containerEnvironment")]
    public IReadOnlyDictionary<string, string>? ContainerEnvironment { get; init; }

    /// <summary>Schema 1.2 (additivo): servizi (es. PostgreSQL) avviati accanto ai comandi che li dichiarano in <see cref="CommandAllowlistEntry.Services"/>, su una rete Docker interna per missione.</summary>
    [JsonPropertyName("containerServices")]
    public IReadOnlyList<CommandAllowlistService>? ContainerServices { get; init; }

    /// <summary>Schema 1.3 (additivo): cartelle di dipendenze (es. <c>node_modules</c>, <c>apps/api/node_modules</c>) — percorsi RELATIVI alla radice del clone — che ogni comando sandbox NON git di questo repository trova montate su un volume Docker nominato PER MISSIONE invece che sul clone dell'host (evita decine di migliaia di file attraverso il bind mount, lentissimo su Docker Desktop/9p). Regole in <see cref="ContainerVolumePathRules"/>.</summary>
    [JsonPropertyName("containerVolumePaths")]
    public IReadOnlyList<string>? ContainerVolumePaths { get; init; }

    [JsonPropertyName("commands")]
    public required IReadOnlyList<CommandAllowlistEntry> Commands { get; init; }
}

/// <summary>
/// Schema 1.3: regole di un percorso di <see cref="CommandAllowlistRepository.ContainerVolumePaths"/>,
/// usate dal loader e (difesa in profondita') da <see cref="DockerArgsBuilder"/>: relativo
/// alla radice del clone, separatore '/', componenti <c>[A-Za-z0-9._@+-]</c> senza <c>.</c>,
/// <c>..</c> o vuoti, nessun componente <c>.git</c> (maiuscole ignorate), al massimo
/// <see cref="MaxPaths"/> voci, niente duplicati ne' coppie padre/figlio.
/// </summary>
public static partial class ContainerVolumePathRules
{
    public const int MaxPaths = 20;

    private const int MaxLength = 200;

    [GeneratedRegex(@"^[A-Za-z0-9._@+-]+\z")]
    private static partial Regex ComponentPattern();

    /// <summary>Motivo del rifiuto di un singolo percorso, o <c>null</c> se valido.</summary>
    public static string? Problem(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "percorso vuoto";
        }

        if (path.Length > MaxLength)
        {
            return $"percorso piu' lungo di {MaxLength} caratteri";
        }

        if (path.StartsWith('/') || path.Contains('\\') || (path.Length >= 2 && path[1] == ':'))
        {
            return "atteso un percorso relativo alla radice del clone con separatore '/'";
        }

        foreach (var component in path.Split('/'))
        {
            if (component.Length == 0 || component is "." or "..")
            {
                return "componenti vuoti, '.' e '..' non ammessi";
            }

            if (string.Equals(component, ".git", StringComparison.OrdinalIgnoreCase))
            {
                return "'.git' non ammesso in nessun componente";
            }

            if (!ComponentPattern().IsMatch(component))
            {
                return "caratteri ammessi per componente: lettere, cifre, '.', '_', '@', '+', '-'";
            }
        }

        return null;
    }

    /// <summary>Motivo del rifiuto dell'elenco intero (numero, duplicati, sovrapposizioni padre/figlio), o <c>null</c> se valido. Confronto senza maiuscole/minuscole: su Windows/macOS 'Node_modules' e 'node_modules' sono la stessa cartella.</summary>
    public static string? ListProblem(IReadOnlyList<string> paths)
    {
        if (paths.Count > MaxPaths)
        {
            return $"al massimo {MaxPaths} percorsi (trovati {paths.Count})";
        }

        foreach (var path in paths)
        {
            if (Problem(path) is { } problem)
            {
                return $"'{path}': {problem}";
            }
        }

        for (var i = 0; i < paths.Count; i++)
        {
            for (var j = 0; j < paths.Count; j++)
            {
                if (i == j)
                {
                    continue;
                }

                if (string.Equals(paths[i], paths[j], StringComparison.OrdinalIgnoreCase))
                {
                    return $"'{paths[i]}': duplicato";
                }

                if (paths[j].StartsWith(paths[i] + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return $"'{paths[j]}' e' dentro '{paths[i]}' (sovrapposizione padre/figlio non ammessa)";
                }
            }
        }

        return null;
    }
}

/// <summary>Schema 1.2: servizio di supporto di un repository (un contenitore per missione, riusato dai comandi successivi, raggiungibile col nome <see cref="Name"/> sulla rete interna della missione).</summary>
public sealed record CommandAllowlistService
{
    /// <summary>Nome del servizio e alias di rete (<c>^[a-z][a-z0-9-]{0,30}$</c>).</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Immagine, stesse regole di <see cref="CommandAllowlistRepository.ContainerImage"/> (digest o ID immagine locale).</summary>
    [JsonPropertyName("image")]
    public required string Image { get; init; }

    /// <summary>Ambiente del servizio, stesse regole di <see cref="CommandAllowlistRepository.ContainerEnvironment"/>.</summary>
    [JsonPropertyName("environment")]
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>Comando eseguito con <c>docker exec</c> nel servizio fino a successo (exit 0) o timeout. Obbligatorio.</summary>
    [JsonPropertyName("readinessCommand")]
    public IReadOnlyList<string>? ReadinessCommand { get; init; }

    /// <summary>Tempo massimo di attesa della prontezza (5-300 s, default <see cref="DefaultReadinessTimeoutSeconds"/>).</summary>
    [JsonPropertyName("readinessTimeoutSeconds")]
    public int? ReadinessTimeoutSeconds { get; init; }

    public const int DefaultReadinessTimeoutSeconds = 60;
}

public sealed record CommandAllowlistEntry
{
    /// <summary>
    /// TASK-009 (additive, assistant-local; pending site registry): identifies this entry as a required check of a coding task.
    /// Grammar of a check id (<see cref="Ryzhuk.Assistant.Contracts.DevelopmentContractValidator.CheckCheckIds"/>), unique per repository.
    /// Only a literal, container-sandboxed entry without network can actually be used as a check (<see cref="RequiredCheckResolver"/>).
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("program")]
    public required string Program { get; init; }

    /// <summary>Argomenti attesi, in ordine. Token letterale = corrispondenza esatta; <c>"&lt;value&gt;"</c> = un argomento libero (rifiutato se contiene metacaratteri di shell); <c>"&lt;path&gt;"</c> = un argomento risolto e verificato dentro il worktree; <c>"&lt;enum:a|b|c&gt;"</c> = uno dei valori elencati.</summary>
    [JsonPropertyName("args")]
    public required IReadOnlyList<string> Args { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>Schema 1.1 (T-061d, additivo): <c>"container"</c> instrada questo comando a <see cref="IExecutionSandbox"/> invece che direttamente sull'host — <c>null</c>/assente = host (comportamento 1.0 invariato). Un programma in <see cref="ProgramsRequiringContainerSandbox"/> SENZA questo campo a <c>"container"</c> e' negato dal Matcher (ADR-113, chiude REVIEW-T061 B3): l'elenco vincola il programma, non cio' che esegue, quindi quei programmi non girano mai sull'host senza sandbox.</summary>
    [JsonPropertyName("sandbox")]
    public string? Sandbox { get; init; }

    /// <summary>Schema 1.1: <c>"install"</c> consente rete al contenitore (installazione dipendenze da lockfile, es. <c>pnpm install --frozen-lockfile</c>) — assente/altro valore = <c>--network none</c>. Senza effetto per i comandi che restano sull'host.</summary>
    [JsonPropertyName("network")]
    public string? Network { get; init; }

    /// <summary>Schema 1.2 (additivo): timeout di questa voce in secondi (5-3600), usato dal Command Broker quando la richiesta non porta un timeout proprio — assente = default 120 s.</summary>
    [JsonPropertyName("timeoutSeconds")]
    public int? TimeoutSeconds { get; init; }

    /// <summary>Schema 1.2 (additivo): nomi dei servizi (<see cref="CommandAllowlistRepository.ContainerServices"/>) avviati accanto a questo comando; il comando gira sulla rete interna della missione invece che con <c>--network none</c>. Incompatibile con <c>network: "install"</c>.</summary>
    [JsonPropertyName("services")]
    public IReadOnlyList<string>? Services { get; init; }
}

/// <summary>Nomi di programmi che eseguono codice DICHIARATO DAL REPOSITORY (script npm/pnpm, target MSBuild, <c>setup.py</c>/<c>conftest.py</c>, ...) — mai ammessi sull'host senza <c>"sandbox": "container"</c> (T-061d, ADR-113, chiude REVIEW-T061 B3: nessuna forma di argomenti puo' rendere sicura questa classe di comandi, l'elenco consentito vincola solo il PROGRAMMA lanciato). Elenco NON esaustivo (T-061 REVIEW2 N2: e' un elenco di ESCLUSIONE, distingue maiuscole/minuscole e non normalizza <c>.exe</c>/percorso — <c>make</c>, <c>bash</c>, <c>cargo</c>, <c>Dotnet</c>, <c>dotnet.exe</c>... lo aggirerebbero) — mantenuto solo per compatibilita' con <see cref="CommandAllowlistExampleTests"/>/documentazione; la decisione host/sandbox del Matcher usa ORA <see cref="ProgramsAllowedOnHost"/> (whitelist, invertita).</summary>
public static class ProgramsRequiringContainerSandbox
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "dotnet", "pnpm", "npm", "npx", "yarn", "node", "python", "python3", "pip", "pip3",
    };
}

/// <summary>
/// T-061 REVIEW2 N2 (IMPORTANTE): elenco di AMMISSIONE (whitelist), non di esclusione —
/// solo i programmi qui possono girare sull'HOST senza <c>"sandbox": "container"</c>;
/// qualunque altro programma (<c>make</c>, <c>bash</c>, <c>cargo</c>, un interprete
/// futuro non ancora pensato, ...) richiede sempre il sandbox, anche se l'elenco
/// consentito lo ammettesse per la FORMA degli argomenti. Il confronto (vedi
/// <see cref="CommandAllowlistMatcher.NormalizeProgramName"/>) e' su nome
/// NORMALIZZATO — minuscole, senza <c>.exe</c>/<c>.cmd</c>/<c>.bat</c>/<c>.ps1</c>,
/// senza percorso — cosi' <c>Dotnet</c>/<c>dotnet.exe</c>/<c>C:\tools\dotnet.exe</c>
/// non aggirano la regola cambiando solo maiuscole/estensione/percorso.
/// </summary>
public static class ProgramsAllowedOnHost
{
    /// <summary>
    /// T-061h requisito 2 (ADR-114): VUOTO in produzione — dopo T-061f (clone isolato,
    /// requisito 1) ogni git di missione gira nel contenitore Docker come qualunque
    /// altro comando (<c>--network none</c>, immagine del repository che include
    /// git), le voci git dell'elenco dichiarano <c>"sandbox": "container"</c> (schema
    /// 1.1). Sull'host non resta NESSUN programma ammesso senza sandbox: un comando
    /// git della missione senza Docker e' negato come qualunque altro (mai piu' un
    ///'git status'/'git diff' diretto sull'host — chiudeva B1/B2/N1/R1 giro dopo
    /// giro perche' l'host eseguiva git su una cartella che il codice non fidato
    /// poteva scrivere: la correzione strutturale e' che l'host non esegue PIU' git
    /// dentro la copia di lavoro della missione, in nessuna forma). Gli UNICI git
    /// dell'host restano quelli fuori dalla cartella della missione: il clone
    /// iniziale/checkout (<see cref="Worktree.IsolatedCloneManager.CreateAsync"/>,
    /// sul repository del PROPRIETARIO, fidato, prima che codice non fidato esista)
    /// e <c>bundle verify</c>/<c>fetch</c>/<c>diff</c> sul repository di quarantena
    /// bare (<see cref="Quarantine.MissionQuarantine"/>, mai una copia di lavoro).
    /// </summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>Sottocomandi git mai consentiti a una missione, difesa in profondita' (T-061 requisito 3): negati anche se qualcuno li aggiungesse per errore in una configurazione <c>command-allowlist</c>.</summary>
public static class ForbiddenGitSubcommands
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "push", "merge", "remote", "fetch", "pull", "submodule", "clone",
    };
}

public static partial class CommandAllowlistLoader
{
    // T-061 REVIEW2 N3: stessa forma del pattern pubblicato in
    // docs/contracts/data/command-allowlist.schema.json — repository[:tag]@sha256:<64 hex>.
    // Schema 1.2: in alternativa, l'ID di un'immagine costruita in locale ('sha256:<64 hex>',
    // immutabile per costruzione). Mai un tag mobile.
    [GeneratedRegex(@"^([a-zA-Z0-9.\-_/]+(:[a-zA-Z0-9.\-_]+)?@)?sha256:[a-f0-9]{64}\z")]
    private static partial Regex ContainerImagePattern();

    [GeneratedRegex(@"^[A-Z_][A-Z0-9_]*\z")]
    private static partial Regex EnvironmentKeyPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,30}\z")]
    private static partial Regex ServiceNamePattern();

    /// <summary>Chiavi d'ambiente mai impostabili dalla configurazione: <c>HOME</c> e <c>PATH</c> le governa il sandbox, <c>GIT_*</c> cambierebbe il comportamento di git (vedi <see cref="GitHardening"/>).</summary>
    private static bool IsReservedEnvironmentKey(string key) =>
        key is "HOME" or "PATH" || key.StartsWith("GIT_", StringComparison.Ordinal);

    public static bool IsValidContainerImage(string image) => ContainerImagePattern().IsMatch(image);

    private static readonly Lazy<SecretRedactor?> DefaultSecretCheck = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Broker", "secret-patterns.json");
        return File.Exists(path) ? SecretRedactor.FromFile(path) : null;
    });

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]{1,62}\z")]
    private static partial Regex CacheVolumeNamePattern();

    /// <summary>T-061 REVIEW4 M2-rev4 (MINORE, difesa in profondita'): stesso profilo di <c>IsolatedCloneManager.SafeMissionIdPattern</c> (<c>IsSafeMissionId</c>) - <c>repositoryId</c> finisce sia in un percorso di filesystem (<see cref="Quarantine.MissionQuarantine.QuarantinePath"/>, <c>quarantine/&lt;repositoryId&gt;.git</c>) sia nel comando di import mostrato al proprietario (<c>git fetch "&lt;quarantinePath&gt;" ...</c>). Proviene dalla configurazione autorizzata dal proprietario (fidata, non iniettabile da un attaccante esterno), ma un valore con '/', '..' o '"' produrrebbe comunque path-traversal della cartella di quarantena o un comando malformato — validato qui, al caricamento, mai lasciato passare per fiducia implicita nella fonte.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex RepositoryIdPattern();


    /// <summary>Ultima versione emessa da questo Assistant (E-06: solo campi additivi rispetto a 1.0 — 1.1: <c>sandbox</c>/<c>network</c>/<c>containerImage</c>/<c>containerCacheVolume</c>/<c>containerCacheMountPath</c>; 1.2: <c>containerImage</c> anche come ID locale <c>sha256:...</c>, <c>timeoutSeconds</c>, <c>containerEnvironment</c>, <c>containerServices</c>, <c>services</c>; 1.3: <c>containerVolumePaths</c>).</summary>
    public const string CurrentSchemaVersion = "1.3";

    /// <summary>Versioni accettate in lettura: un elenco 1.0 (senza i campi container) resta valido — i comandi che eseguono codice del repository senza <c>sandbox</c> sono negati dal Matcher, non dal loader (compatibilita' dichiarata T-061d).</summary>
    private static readonly IReadOnlySet<string> SupportedSchemaVersions = new HashSet<string>(StringComparer.Ordinal) { "1.0", "1.1", "1.2", "1.3" };

    public static CommandAllowlistConfig Load(string path)
    {
        var json = File.ReadAllText(path);
        return Parse(json);
    }

    /// <param name="secretCheck">Redattore usato per rifiutare valori d'ambiente che sembrano segreti (schema 1.2) — <c>null</c> = pattern pubblicati copiati accanto all'eseguibile (<c>Broker/secret-patterns.json</c>).</param>
    public static CommandAllowlistConfig Parse(string json, SecretRedactor? secretCheck = null)
    {
        var config = JsonSerializer.Deserialize<CommandAllowlistConfig>(json, RyzhukJsonOptions)
            ?? throw new InvalidOperationException("configurazione command-allowlist vuota o non valida");

        if (!SupportedSchemaVersions.Contains(config.SchemaVersion))
        {
            throw new InvalidOperationException($"command-allowlist: versione schema non supportata '{config.SchemaVersion}' (attese {string.Join(", ", SupportedSchemaVersions)})");
        }

        // T-061 REVIEW2 N5 (IMPORTANTE, "unicita' del nome volume per repository"): lo
        // stesso volume Docker montato in scrittura da repository diversi permetterebbe
        // a una missione di alterare la cache di un altro repository — un nome duplicato
        // e' un errore di configurazione, mai caricato.
        var seenCacheVolumes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var repo in config.Repositories)
        {
            // T-061 REVIEW4 M2-rev4: 'repositoryId' finisce in un percorso di
            // filesystem (cartella di quarantena) e nel comando di import mostrato -
            // mai un valore con '/', '..', '"' o altri caratteri che ci finirebbero
            // dentro cosi' come sono, anche se la fonte (configurazione del
            // proprietario) e' fidata (difesa in profondita', stesso criterio di
            // IsSafeMissionId).
            if (!RepositoryIdPattern().IsMatch(repo.RepositoryId))
            {
                throw new InvalidOperationException($"command-allowlist: 'repositoryId' non valido (atteso ^[A-Za-z0-9][A-Za-z0-9._-]{{0,63}}$): '{repo.RepositoryId}'");
            }

            // T-061 REVIEW2 N3 (IMPORTANTE): immagine fissata per DIGEST (mai un tag
            // mobile come 'node:22' - il contenuto puo' cambiare senza che la
            // configurazione cambi), stessa forma dello schema JSON pubblicato
            // (docs/contracts/data/command-allowlist.schema.json).
            if (repo.ContainerImage is not null && !ContainerImagePattern().IsMatch(repo.ContainerImage))
            {
                throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}': 'containerImage' non fissata per digest sha256 valido: '{repo.ContainerImage}'");
            }

            // T-061 REVIEW2 N3: nome volume Docker valido (mai un percorso — niente '/',
            // '\', ':' — altrimenti 'docker run -v <valore>:<mountPath>'/--mount
            // potrebbe montare una cartella dell'HOST, es. la cartella utente del
            // proprietario, invece di un volume Docker nominato).
            if (repo.ContainerCacheVolume is not null)
            {
                if (!CacheVolumeNamePattern().IsMatch(repo.ContainerCacheVolume))
                {
                    throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}': 'containerCacheVolume' non e' un nome di volume Docker valido (niente '/', '\\', ':', deve rispettare ^[a-z0-9][a-z0-9_.-]{{1,62}}$): '{repo.ContainerCacheVolume}'");
                }

                if (!seenCacheVolumes.Add(repo.ContainerCacheVolume))
                {
                    throw new InvalidOperationException($"command-allowlist: 'containerCacheVolume' duplicato fra piu' repository (N5, mai condiviso): '{repo.ContainerCacheVolume}'");
                }
            }

            // T-061 REVIEW2 N3: percorso ASSOLUTO Linux dentro il contenitore, senza
            // ',' (romperebbe il quoting CSV di --mount, N7) ne' '..' (mai risalire
            // fuori dal punto di mount previsto).
            if (repo.ContainerCacheMountPath is not null
                && (!repo.ContainerCacheMountPath.StartsWith('/') || repo.ContainerCacheMountPath.Contains(',', StringComparison.Ordinal)
                    || repo.ContainerCacheMountPath.Contains('"', StringComparison.Ordinal) || repo.ContainerCacheMountPath.Contains("..", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}': 'containerCacheMountPath' non e' un percorso Linux assoluto valido: '{repo.ContainerCacheMountPath}'");
            }

            // Schema 1.2: ambiente e servizi del repository.
            ValidateEnvironment(repo.ContainerEnvironment, $"repository '{repo.RepositoryId}': 'containerEnvironment'", secretCheck);
            var serviceNames = ValidateServices(repo, secretCheck);

            // Schema 1.3: cartelle di dipendenze su volumi Docker per missione.
            if (repo.ContainerVolumePaths is not null && ContainerVolumePathRules.ListProblem(repo.ContainerVolumePaths) is { } volumeProblem)
            {
                throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}': 'containerVolumePaths' non valido: {volumeProblem}");
            }

            var seenCheckIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in repo.Commands)
            {
                if (entry.Sandbox is not null && entry.Sandbox != "container")
                {
                    throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}', comando '{entry.Program}': valore 'sandbox' non valido '{entry.Sandbox}' (atteso 'container' o assente)");
                }

                if (entry.Network is not null && entry.Network != "install")
                {
                    throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}', comando '{entry.Program}': valore 'network' non valido '{entry.Network}' (atteso 'install' o assente)");
                }

                // T-061f REVIEW3 R2 (IMPORTANTE): 'program' deve essere GIA' nella
                // forma normalizzata (minuscolo, senza estensione eseguibile, senza
                // percorso) — mai solo normalizzato silenziosamente per il confronto.
                // Prima di questa correzione il loader rifiutava solo un separatore
                // di percorso (il commento sopra diceva anche "estensione", ma il
                // codice non la controllava): una voce 'Git', 'git.exe' o 'GIT.EXE'
                // veniva caricata ed eseguita sull'host SENZA i controlli specifici di
                // git (sottocomandi vietati, opzioni globali, GitHardening/--git-dir),
                // perche' quei controlli confrontavano il programma per uguaglianza
                // ordinale con il letterale "git" mentre la whitelist
                // ProgramsAllowedOnHost normalizzava gia' — riaprendo di fatto B1/B2.
                var normalizedProgram = CommandAllowlistMatcher.NormalizeProgramName(entry.Program);
                if (!string.Equals(entry.Program, normalizedProgram, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"command-allowlist: repository '{repo.RepositoryId}': 'program' non e' nella forma normalizzata minuscolo/senza estensione/senza percorso (atteso '{normalizedProgram}'): '{entry.Program}'");
                }

                ValidateEntry12(repo, entry, serviceNames);
                ValidateCheckId(repo, entry, seenCheckIds);
            }
        }

        return config;
    }

    private static void ValidateCheckId(CommandAllowlistRepository repo, CommandAllowlistEntry entry, HashSet<string> seen)
    {
        if (entry.Id is null)
        {
            return;
        }

        var where = $"repository '{repo.RepositoryId}', comando '{entry.Program}'";
        var errors = new List<string>();
        DevelopmentContractValidator.CheckCheckIds([entry.Id], "id", errors);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'id' non valido (atteso ^[a-z0-9][a-z0-9._-]{{0,63}}$)");
        }

        if (!seen.Add(entry.Id))
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'id' duplicato nel repository: '{entry.Id}'");
        }
    }

    private static void ValidateEntry12(CommandAllowlistRepository repo, CommandAllowlistEntry entry, IReadOnlySet<string> serviceNames)
    {
        var where = $"repository '{repo.RepositoryId}', comando '{entry.Program}'";
        if (entry.TimeoutSeconds is { } timeout && (timeout < 5 || timeout > 3600))
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'timeoutSeconds' fuori intervallo 5-3600: {timeout}");
        }

        if (entry.Services is null)
        {
            return;
        }

        if (entry.Sandbox != "container")
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'services' richiede \"sandbox\": \"container\"");
        }

        if (entry.Network == "install")
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'services' e \"network\": \"install\" non sono combinabili (la rete dei servizi e' interna, senza uscita)");
        }

        if (string.Equals(entry.Program, "git", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"command-allowlist: {where}: 'services' non ammesso su una voce git");
        }

        foreach (var name in entry.Services)
        {
            if (!serviceNames.Contains(name))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: servizio '{name}' non dichiarato in 'containerServices'");
            }
        }
    }

    private static HashSet<string> ValidateServices(CommandAllowlistRepository repo, SecretRedactor? secretCheck)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var service in repo.ContainerServices ?? [])
        {
            var where = $"repository '{repo.RepositoryId}', servizio '{service.Name}'";
            if (!ServiceNamePattern().IsMatch(service.Name))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: 'name' non valido (atteso ^[a-z][a-z0-9-]{{0,30}}$)");
            }

            if (!names.Add(service.Name))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: nome duplicato in 'containerServices'");
            }

            if (!IsValidContainerImage(service.Image))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: 'image' non fissata per digest sha256 valido: '{service.Image}'");
            }

            ValidateEnvironment(service.Environment, $"{where}: 'environment'", secretCheck);

            if (service.ReadinessCommand is not { Count: > 0 } || service.ReadinessCommand.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: 'readinessCommand' obbligatorio (lista non vuota di stringhe non vuote)");
            }

            if (service.ReadinessTimeoutSeconds is { } t && (t < 5 || t > 300))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: 'readinessTimeoutSeconds' fuori intervallo 5-300: {t}");
            }
        }

        return names;
    }

    private static void ValidateEnvironment(IReadOnlyDictionary<string, string>? environment, string where, SecretRedactor? secretCheck)
    {
        if (environment is null || environment.Count == 0)
        {
            return;
        }

        var redactor = secretCheck ?? DefaultSecretCheck.Value
            ?? throw new InvalidOperationException($"command-allowlist: {where}: pattern dei segreti non disponibili (Broker/secret-patterns.json), impossibile verificare che i valori non siano segreti");

        foreach (var (key, value) in environment)
        {
            if (!EnvironmentKeyPattern().IsMatch(key))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: chiave non valida (atteso ^[A-Z_][A-Z0-9_]*$): '{key}'");
            }

            if (IsReservedEnvironmentKey(key))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: chiave riservata non impostabile (HOME, PATH, GIT_*): '{key}'");
            }

            if (value is null || value.IndexOfAny(['\n', '\r', '\0']) >= 0)
            {
                throw new InvalidOperationException($"command-allowlist: {where}: valore non valido per '{key}' (assente o con a capo/NUL)");
            }

            // Mai segreti nella configurazione: solo valori di test. Controllo sul valore
            // e sulla forma 'CHIAVE=valore' (pattern come 'password=...').
            if (!string.Equals(redactor.Redact(value), value, StringComparison.Ordinal)
                || !string.Equals(redactor.Redact($"{key}={value}"), $"{key}={value}", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"command-allowlist: {where}: il valore di '{key}' corrisponde a un pattern di segreto — mai segreti qui, solo valori di test");
            }
        }
    }

    private static readonly JsonSerializerOptions RyzhukJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}

/// <summary>
/// Verifica un comando (programma + argomenti) contro l'elenco consentito di UN
/// repository. Whitelist, non blacklist: qualunque comando o forma di argomenti non
/// elencata e' negata con motivo esplicito (requisito 2, "elenco consentito ... nessuna
/// shell intermedia, nessuna concatenazione").
/// </summary>
public static class CommandAllowlistMatcher
{
    private static readonly char[] ShellMetacharacters = [';', '&', '|', '`', '\n', '\r', '$', '<', '>', '\0'];

    /// <summary>Opzioni globali di git rifiutate a priori a una missione (revisione T-061 M6): possono cambiare il gitdir/work-tree effettivo (<c>--git-dir</c>, <c>--work-tree</c>, <c>-C</c>) o eseguire codice/leggere file scelti dalla missione (<c>-c &lt;chiave&gt;=&lt;valore&gt;</c>, <c>--exec-path</c>) — nessun pattern dell'elenco le prevede, ma un elenco mal scritto (letterale di troppo) non deve bastare ad aggirarle.</summary>
    private static readonly string[] ForbiddenGitGlobalOptions = ["-c", "-C", "--exec-path", "--git-dir", "--work-tree"];

    public static bool IsAllowed(CommandAllowlistRepository repo, string program, IReadOnlyList<string> args, string worktreeRealRoot, out string reason, out IReadOnlyList<string> pathArgsResolved) =>
        IsAllowed(repo, program, args, worktreeRealRoot, out reason, out pathArgsResolved, out _);

    public static bool IsAllowed(CommandAllowlistRepository repo, string program, IReadOnlyList<string> args, string worktreeRealRoot, out string reason, out IReadOnlyList<string> pathArgsResolved, out int firstPathArgIndex) =>
        IsAllowed(repo, program, args, worktreeRealRoot, out reason, out pathArgsResolved, out firstPathArgIndex, out _);

    /// <summary><paramref name="matchedEntry"/> (T-061d): la voce dell'elenco che ha ammesso il comando — il Command Broker la usa per sapere se instradare a <see cref="IExecutionSandbox"/> (<c>Sandbox == "container"</c>) e se consentire rete al contenitore (<c>Network == "install"</c>).</summary>
    public static bool IsAllowed(CommandAllowlistRepository repo, string program, IReadOnlyList<string> args, string worktreeRealRoot, out string reason, out IReadOnlyList<string> pathArgsResolved, out int firstPathArgIndex, out CommandAllowlistEntry? matchedEntry) =>
        IsAllowed(repo, program, args, worktreeRealRoot, entryId: null, out reason, out pathArgsResolved, out firstPathArgIndex, out matchedEntry);

    /// <summary>
    /// As above, but with <paramref name="entryId"/> set (TASK-009) only the entry carrying exactly that id can admit the command, and
    /// only when its program and arguments are identical to the request's: a second entry with the same command line (for example with
    /// other services) never takes its place. A missing id or a different command line is a denial.
    /// </summary>
    public static bool IsAllowed(CommandAllowlistRepository repo, string program, IReadOnlyList<string> args, string worktreeRealRoot, string? entryId, out string reason, out IReadOnlyList<string> pathArgsResolved, out int firstPathArgIndex, out CommandAllowlistEntry? matchedEntry)
    {
        pathArgsResolved = [];
        firstPathArgIndex = -1;
        matchedEntry = null;

        // T-061f REVIEW3 R2 (IMPORTANTE): riconosce git tramite la STESSA funzione di
        // normalizzazione usata da ProgramsAllowedOnHost (NormalizeProgramName) — mai
        // un confronto ordinale col solo letterale "git": un programma richiesto come
        // "Git", "git.exe" o "GIT.EXE" deve restare soggetto ai controlli specifici di
        // git (sottocomandi vietati, opzioni globali) qui sotto, difesa in profondita'
        // anche per un'eventuale voce dell'elenco caricata da una versione precedente
        // del loader (vedi CommandAllowlistLoader.Parse, che ora rifiuta comunque
        // simili voci al caricamento).
        if (string.Equals(NormalizeProgramName(program), "git", StringComparison.Ordinal))
        {
            // M6: il sottocomando e' il primo token che non e' un'opzione globale —
            // MAI semplicemente args[0], altrimenti 'git -c x=y push' o 'git -C /x
            // status' aggirerebbero il controllo sul sottocomando guardando solo la
            // prima posizione. Le opzioni globali stesse sono negate qui: nessun
            // pattern dell'elenco le prevede comunque (i letterali sono confrontati
            // per posizione esatta), ma il rifiuto esplicito e' la difesa primaria,
            // non un effetto collaterale della forma degli argomenti.
            var subIndex = 0;
            while (subIndex < args.Count && args[subIndex].StartsWith('-'))
            {
                var opt = args[subIndex];
                var optName = opt.IndexOf('=') is var eq && eq >= 0 ? opt[..eq] : opt;
                if (ForbiddenGitGlobalOptions.Contains(optName, StringComparer.Ordinal))
                {
                    reason = $"opzione globale git non consentita a una missione: {opt}";
                    return false;
                }

                subIndex++;
            }

            var sub = subIndex < args.Count ? args[subIndex] : "";
            if (ForbiddenGitSubcommands.Names.Contains(sub))
            {
                reason = $"git {sub}: mai consentito a una missione (push/merge/remoto/fetch/pull/clone vietati, RFC-020 §4 requisito 3)";
                return false;
            }
        }

        var candidates = repo.Commands
            .Where(c => string.Equals(c.Program, program, StringComparison.Ordinal)
                && (entryId is null
                    || (string.Equals(c.Id, entryId, StringComparison.Ordinal) && c.Args.SequenceEqual(args, StringComparer.Ordinal))))
            .ToList();
        if (candidates.Count == 0)
        {
            reason = entryId is null
                ? $"comando fuori elenco consentito per il repository '{repo.RepositoryId}': {program}"
                : $"nessuna voce '{entryId}' dell'elenco per il repository '{repo.RepositoryId}' corrisponde esattamente al comando richiesto: {program}";
            return false;
        }

        var resolvedPaths = new List<string>();
        var firstWhyNot = "";
        foreach (var candidate in candidates)
        {
            resolvedPaths.Clear();
            if (TryMatch(candidate.Args, args, worktreeRealRoot, resolvedPaths, out var whyNot, out var candidateFirstPathIndex))
            {
                // T-061 REVIEW2 N2 (IMPORTANTE, sostituisce la vecchia lista di
                // esclusione ProgramsRequiringContainerSandbox): un programma DEVE
                // essere nell'elenco di AMMISSIONE ProgramsAllowedOnHost (confronto sul
                // nome NORMALIZZATO: minuscole, senza .exe/.cmd/.bat/.ps1, senza
                // percorso) per girare sull'host senza sandbox — QUALUNQUE programma,
                // 'git' COMPRESO (T-061h requisito 2: in produzione
                // ProgramsAllowedOnHost e' vuoto, quindi git di missione richiede
                // SEMPRE 'sandbox: "container"' sulla voce che lo ammette — un
                // 'git status'/'add'/'commit' senza quella chiave nella configurazione
                // e' negato a runtime, vedi R2-rev4/docs/contracts/examples/
                // command-allowlist.example.json), una corrispondenza sulla FORMA
                // degli argomenti non basta. Non e' un fallimento del matcher in se': si tratta questa voce
                // come "non valida per questo scopo" e si prova la prossima (un'altra
                // voce per lo stesso programma potrebbe dichiarare il sandbox
                // correttamente).
                if (!ProgramsAllowedOnHost.Names.Contains(NormalizeProgramName(program)) && candidate.Sandbox != "container")
                {
                    whyNot = $"'{program}' non e' nell'elenco dei programmi ammessi sull'host (T-061 REVIEW2 N2): richiede \"sandbox\": \"container\" nella voce dell'elenco - questa voce non lo dichiara";
                    if (firstWhyNot.Length == 0)
                    {
                        firstWhyNot = whyNot;
                    }

                    continue;
                }

                pathArgsResolved = resolvedPaths;
                firstPathArgIndex = candidateFirstPathIndex;
                matchedEntry = candidate;
                reason = "";
                return true;
            }

            if (firstWhyNot.Length == 0)
            {
                firstWhyNot = whyNot;
            }
        }

        reason = $"argomenti fuori dalla forma consentita per '{program}' nel repository '{repo.RepositoryId}'" + (firstWhyNot.Length > 0 ? $" ({firstWhyNot})" : "");
        return false;
    }

    private static bool TryMatch(IReadOnlyList<string> pattern, IReadOnlyList<string> actual, string worktreeRealRoot, List<string> resolvedPaths, out string whyNot, out int firstPathArgIndex)
    {
        whyNot = "";
        firstPathArgIndex = -1;
        if (pattern.Count != actual.Count)
        {
            whyNot = "numero di argomenti diverso";
            return false;
        }

        for (var i = 0; i < pattern.Count; i++)
        {
            var token = pattern[i];
            var value = actual[i];

            if (token == "<value>")
            {
                if (HasShellMetacharacter(value))
                {
                    whyNot = $"argomento '{value}' contiene un carattere non consentito (tentativo di iniezione)";
                    return false;
                }

                // B5: un '<value>' libero non deve mai poter essere un'OPZIONE per il
                // programma reale (es. 'git diff --output=/etc/passwd' su un pattern
                // 'git diff <value>' scriverebbe fuori dal worktree; git interpreta
                // qualunque token che comincia per '-' come opzione, mai come valore
                // letterale, indipendentemente da come questo matcher lo classifica).
                if (value.StartsWith('-'))
                {
                    whyNot = $"argomento '{value}' inizia con '-': verrebbe interpretato come opzione, non consentito";
                    return false;
                }

                continue;
            }

            if (token == "<path>")
            {
                if (HasShellMetacharacter(value))
                {
                    whyNot = $"argomento '{value}' contiene un carattere non consentito (tentativo di iniezione)";
                    return false;
                }

                // B5: stesso motivo di '<value>' sopra — un percorso che comincia per
                // '-' (es. '--pathspec-from-file=/etc/hostname', '--chmod=+x') non e'
                // mai risolto come percorso dal programma reale, e' un'opzione: la
                // verifica PathScope.IsWithin sotto lo tratterebbe erroneamente come un
                // nome di file innocuo relativo al worktree, che e' esattamente il
                // varco sfruttato dalla revisione (B5).
                if (value.StartsWith('-'))
                {
                    whyNot = $"argomento percorso '{value}' inizia con '-': verrebbe interpretato come opzione, non consentito";
                    return false;
                }

                if (!PathScope.IsWithin(worktreeRealRoot, worktreeRealRoot, value, out var resolved))
                {
                    whyNot = $"argomento percorso '{value}' fuori dal worktree";
                    return false;
                }

                resolvedPaths.Add(resolved);
                if (firstPathArgIndex < 0)
                {
                    firstPathArgIndex = i;
                }

                continue;
            }

            if (token.StartsWith("<enum:", StringComparison.Ordinal) && token.EndsWith('>'))
            {
                var options = token[6..^1].Split('|', StringSplitOptions.RemoveEmptyEntries);
                if (!options.Contains(value, StringComparer.Ordinal))
                {
                    whyNot = $"argomento '{value}' non tra i valori consentiti ({token})";
                    return false;
                }

                continue;
            }

            if (!string.Equals(token, value, StringComparison.Ordinal))
            {
                whyNot = $"argomento '{value}' diverso dal letterale atteso '{token}'";
                return false;
            }
        }

        return true;
    }

    private static bool HasShellMetacharacter(string value) => value.IndexOfAny(ShellMetacharacters) >= 0 || value.Contains("$(", StringComparison.Ordinal);

    private static readonly string[] StrippedProgramExtensions = [".exe", ".cmd", ".bat", ".ps1"];

    /// <summary>T-061 REVIEW2 N2: minuscole, senza percorso (solo il nome del file), senza una delle estensioni Windows comuni per un eseguibile — cosi' <c>Dotnet</c>, <c>dotnet.exe</c> e <c>C:\tools\dotnet.exe</c> normalizzano tutti a <c>dotnet</c> per il confronto con <see cref="ProgramsAllowedOnHost"/>.</summary>
    internal static string NormalizeProgramName(string program)
    {
        var name = program;
        var lastSlash = name.LastIndexOfAny(['/', '\\']);
        if (lastSlash >= 0)
        {
            name = name[(lastSlash + 1)..];
        }

        name = name.ToLowerInvariant();
        foreach (var ext in StrippedProgramExtensions)
        {
            if (name.EndsWith(ext, StringComparison.Ordinal))
            {
                name = name[..^ext.Length];
                break;
            }
        }

        return name;
    }
}
