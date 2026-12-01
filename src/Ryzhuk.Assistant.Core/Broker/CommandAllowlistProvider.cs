using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Punto unico di composizione (E-04) per la configurazione <c>command-allowlist</c>
/// 1.0: carica il file da <c>RYZHUK_ASSISTANT_COMMAND_ALLOWLIST</c> se impostata,
/// altrimenti da <c>&lt;dati&gt;/command-allowlist.json</c> (assente = nessun
/// repository governato, ogni comando negato: whitelist vuota di default, mai
/// permissiva per omissione). Tiene anche l'insieme dei cloni isolati (<see
/// cref="Worktree.IsolatedCloneManager"/>) registrati come attendibili, cosi' il
/// Broker sa quali radici possono ricevere comandi in sandbox.
/// </summary>
public sealed class CommandAllowlistProvider
{
    private readonly object _lock = new();
    private CommandAllowlistConfig _config;

    /// <summary>T-061f REVIEW3 R4 (MINORE): radici contrassegnate compromesse da <see cref="MarkCompromised"/> — non si azzera mai per quella radice (nessuna ri-registrazione la toglie da qui). Una missione il cui clone e' compromesso non deve poter eseguire NESSUN altro comando, in sandbox o no.</summary>
    private readonly HashSet<string> _compromisedRoots = new(StringComparer.Ordinal);

    /// <summary>
    /// T-061h (scoperto verificando requisito 1 con Docker reale, missioni che
    /// finivano "failed"): radici di CLONI isolati (<see
    /// cref="Worktree.IsolatedCloneManager"/>) registrati come attendibili PER IL
    /// GATE R4 di <see cref="IsTrustedForSandbox"/> — un clone isolato non ha MAI un
    /// file '.git' di redirezione da fissare/verificare (il suo '.git' e' una
    /// cartella completa e indipendente, vedi <see
    /// cref="Worktree.IsolatedCloneManager.CreateAsync"/>). Senza questa
    /// registrazione il gate R4 in <c>CommandBroker.ExecuteInSandboxAsync</c> ("OGNI
    /// comando in sandbox richiede un worktree registrato") negherebbe OGNI comando
    /// sandbox — git incluso, anche quando l'elenco lo dichiara "sandbox":
    /// "container" come vuole il requisito 2 — per una missione con clone isolato,
    /// che e' l'unico tipo di missione dopo T-061f (ADR-114: GitWorktreeManager e il
    /// suo meccanismo di gitdir/impronta '.git' sono stati rimossi, T-061i).
    /// </summary>
    private readonly HashSet<string> _trustedCloneRoots = new(StringComparer.Ordinal);

    public CommandAllowlistProvider(AssistantDataPaths paths)
    {
        var configPath = Environment.GetEnvironmentVariable("RYZHUK_ASSISTANT_COMMAND_ALLOWLIST")
            ?? Path.Combine(paths.RootDirectory, "command-allowlist.json");

        _config = File.Exists(configPath)
            ? CommandAllowlistLoader.Load(configPath)
            : new CommandAllowlistConfig { SchemaVersion = CommandAllowlistLoader.CurrentSchemaVersion, Repositories = [] };
    }

    /// <summary>Per i test: costruisce il provider direttamente da una configurazione in memoria, senza toccare il filesystem dei dati.</summary>
    public CommandAllowlistProvider(CommandAllowlistConfig config)
    {
        _config = config;
    }

    /// <summary>Tutti i repository configurati (T-061 IMPORTANTE I5: usato dalla riconciliazione degli worktree orfani all'avvio, che deve scorrerli tutti, non solo cercarne uno per id).</summary>
    public IReadOnlyList<CommandAllowlistRepository> Repositories
    {
        get
        {
            lock (_lock)
            {
                return _config.Repositories;
            }
        }
    }

    public bool TryGetRepository(string repositoryId, out CommandAllowlistRepository repo)
    {
        lock (_lock)
        {
            var found = _config.Repositories.FirstOrDefault(r => string.Equals(r.RepositoryId, repositoryId, StringComparison.Ordinal));
            repo = found!;
            return found is not null;
        }
    }

    /// <summary>T-061i: unico modo per registrare un clone come attendibile (T-061h) — nessun gitdir/impronta '.git' da fissare per un clone isolato (vedi <see cref="_trustedCloneRoots"/>): SOLO per il gate R4 di <see cref="IsTrustedForSandbox"/>.</summary>
    public void RegisterTrustedClone(string worktreeRealRoot)
    {
        lock (_lock)
        {
            _trustedCloneRoots.Add(worktreeRealRoot);
        }
    }

    /// <summary>T-061h: <see cref="Worktree.IsolatedCloneManager.CleanupAsync"/> lo chiama alla rimozione del clone (missione conclusa/fallita) — cosi' un comando arrivato in ritardo su un clone gia' ripulito trova <see cref="IsTrustedForSandbox"/> false, come per un worktree mai registrato.</summary>
    public void UnregisterTrustedClone(string worktreeRealRoot)
    {
        lock (_lock)
        {
            _trustedCloneRoots.Remove(worktreeRealRoot);
        }
    }

    /// <summary>
    /// T-061h: gate R4 usato da <c>CommandBroker.ExecuteInSandboxAsync</c> ("OGNI
    /// comando in sandbox richiede un worktree/clone REGISTRATO come attendibile,
    /// non solo 'non ancora contrassegnato compromesso'") — true per un clone
    /// isolato registrato da <see cref="RegisterTrustedClone"/> (<see
    /// cref="Worktree.IsolatedCloneManager"/>, T-061f) — MAI per una radice mai
    /// vista o derigistrata (missione pulita, clone compromesso: <see
    /// cref="MarkCompromised"/> derigistra).
    /// </summary>
    public bool IsTrustedForSandbox(string worktreeRealRoot)
    {
        lock (_lock)
        {
            return _trustedCloneRoots.Contains(worktreeRealRoot);
        }
    }

    /// <summary>T-061 REVIEW2 N1 / T-061f REVIEW3 R4: una missione il cui clone e' stato contrassegnato compromesso non deve piu' poter eseguire NESSUN comando, in sandbox o no, finche' la missione esiste. Aggiunge la radice all'insieme permanente <see cref="_compromisedRoots"/> (vedi <see cref="IsCompromised"/>, controllato dal Broker per OGNI comando) e rimuove la registrazione dal gate R4 (<see cref="IsTrustedForSandbox"/> nega da qui in avanti come difesa in profondita').</summary>
    public void MarkCompromised(string worktreeRealRoot)
    {
        lock (_lock)
        {
            _compromisedRoots.Add(worktreeRealRoot);
        }

        UnregisterTrustedClone(worktreeRealRoot);
    }

    /// <summary>T-061f REVIEW3 R4 (MINORE): true se <paramref name="worktreeRealRoot"/> e' stato contrassegnato compromesso da <see cref="MarkCompromised"/> in QUALUNQUE momento della vita del processo — a differenza di <see cref="TryGetTrustedGitDir"/> (registrazione), questo non torna mai a false per la stessa radice: il Broker lo controlla PRIMA di qualunque altra decisione (host o sandbox) cosi' un worktree compromesso resta bloccato per ogni comando finche' la missione esiste.</summary>
    public bool IsCompromised(string worktreeRealRoot)
    {
        lock (_lock)
        {
            return _compromisedRoots.Contains(worktreeRealRoot);
        }
    }

    public bool TryResolveRepository(string realPath, out string repositoryId)
    {
        lock (_lock)
        {
            foreach (var repo in _config.Repositories)
            {
                if (repo.SourcePath is not null && PathScope.TryResolveRealPath(Path.GetFullPath(repo.SourcePath), out var realSource) && IsWithinRoot(realSource, realPath))
                {
                    repositoryId = repo.RepositoryId;
                    return true;
                }
            }
        }

        repositoryId = "";
        return false;
    }

    private static bool IsWithinRoot(string root, string candidate) =>
        candidate.Equals(root, StringComparison.Ordinal) || candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
