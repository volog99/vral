namespace Ryzhuk.Assistant.Core.Broker;

/// <summary>
/// Rinforzo comune a OGNI invocazione di <c>git</c> lanciata dal Command Broker e dal
/// Worktree Manager (T-061, revisione di sicurezza B2): un <c>gitdir</c> malevolo (per
/// esempio via <see cref="PathScope"/> — ma qui si presume gia' passato quel controllo,
/// difesa in profondita') puo' abilitare esecuzione arbitraria tramite direttive di
/// configurazione lette da git stesso (<c>core.fsmonitor</c>, <c>core.hooksPath</c>,
/// <c>diff.external</c>, ...) prima ancora che il comando "innocuo" (<c>git status</c>,
/// <c>git diff</c>, ...) produca il suo output. Ogni chiamata git del Broker/Worktree
/// Manager passa quindi SEMPRE da <see cref="HardenArgs"/> (flag <c>-c</c> che
/// disattivano i meccanismi pericolosi) e <see cref="ExtraEnvironment"/> (variabili che
/// impediscono a git di leggere configurazione di sistema/globale dell'host).
/// </summary>
internal static class GitHardening
{
    private static readonly string[] DiffMachinerySubcommands = ["diff", "log", "show"];

    /// <summary>T-061 REVIEW3 R1 (BLOCCANTE): sottocomandi che possono ricorrere in un repository annidato (sottomodulo/gitlink) e leggerne la configurazione locale — <c>status</c> e <c>diff</c> sono quelli realmente invocati dal Broker/Worktree Manager su un worktree di missione.</summary>
    private static readonly string[] SubmoduleAwareSubcommands = ["status", "diff", "log", "show"];

    private static readonly object ConfigLock = new();

    /// <summary>
    /// T-061 REVIEW2 N6 / STAB5-a2: the private data folder of the host that launches git (<see
    /// cref="Storage.AssistantDataPaths.RootDirectory"/>) holds the empty files below, NEVER <c>%TEMP%</c> (shared between users on
    /// Linux: another local user could create those paths first, with their own content, and git would use them as the
    /// assistant's global config/hooks). Every caller passes ITS OWN host's folder: nothing is process-wide any more (the old
    /// first-caller-wins static gave a second host in the same process the first host's folder). An empty value is refused
    /// (fail closed, no fallback) before any file is touched.
    /// </summary>
    private static string RequireDataRoot(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        return dataRoot;
    }

    /// <summary>
    /// Antepone al sottocomando le opzioni <c>-c</c> che neutralizzano i meccanismi di
    /// git che possono eseguire comandi esterni o leggere file scelti da configurazione
    /// (fsmonitor, hook, diff/pager esterni, ssh, protocolli di trasporto), poi, per i
    /// sottocomandi della "macchina diff" (<c>diff</c>/<c>log</c>/<c>show</c>, dove
    /// altrimenti sarebbero opzioni sconosciute), <c>--no-ext-diff --no-textconv</c>
    /// subito dopo il sottocomando.
    /// </summary>
    public static List<string> HardenArgs(string dataRoot, IReadOnlyList<string> args)
    {
        var overrides = ExecutionConfigOverrides(dataRoot);
        var hardened = new List<string>(args.Count + 14 + 2 * overrides.Count);
        foreach (var (key, value) in overrides)
        {
            hardened.Add("-c");
            hardened.Add(key + "=" + value);
        }

        hardened.AddRange(new[]
        {
            // T-061 REVIEW2 N1 (BLOCCANTE, punto (c) della correzione): un
            // '.gitattributes' del worktree ('diff=<driver>', 'filter=<driver>') non
            // esegue nulla di suo (i driver clean/smudge/diff sono definiti in
            // gitconfig, non nell'attributes file: con GIT_CONFIG_NOSYSTEM=1 + un
            // GIT_CONFIG_GLOBAL vuoto un nome di driver non configurato e' un no-op) —
            // 'core.attributesFile' pero' e' una chiave di CONFIGURAZIONE che potrebbe
            // far leggere a git un attributes file scelto dalla missione FUORI dal
            // worktree; azzerata qui, oltre a GIT_ATTR_NOSYSTEM=1 sotto (nessun
            // attributes file di sistema). '--no-ext-diff'/'--no-textconv' (gia' sotto,
            // per i sottocomandi diff) restano la difesa primaria contro i driver diff.
            "-c", "core.attributesFile=",
            // T-061 REVIEW3 R1 (BLOCCANTE): quando il worktree contiene un gitlink (voce
            // di indice in modo 160000 — sottomodulo gia' presente nel repository
            // sorgente, o creato dalla missione con 'git add <cartella>'), 'status'/'diff'
            // senza questa opzione RICORRONO nella sottocartella e vi caricano '.git' e
            // configurazione: quel '.git' annidato NON e' coperto dal montaggio in sola
            // lettura del solo '/work/.git' di primo livello (T-061 REVIEW2 N1), quindi un
            // contenitore in sandbox puo' scriverlo e far eseguire sull'host, all'host, i
            // driver di filtro/diff che vi definisce (stessa classe di B2, via un vettore
            // nuovo). Difesa primaria: mai ricorrere in un repository annidato.
            "-c", "diff.ignoreSubmodules=all",
            "-c", "submodule.recurse=false",
            "-c", "status.submoduleSummary=false",
            // T-061f requisito 2 (ADR-114): git di missione gira ORA anche nel
            // sandbox container, dove il processo (uid non privilegiato fisso,
            // DockerArgsBuilder.ContainerUser) non e' il proprietario dei file
            // montati (creati sull'host da un uid diverso) — senza questa eccezione
            // ogni comando fallirebbe con "detected dubious ownership in repository".
            // 'safe.directory=*' fidato QUI perche' il resto di questa lista (git-dir
            // esplicito, hooksPath/attributesFile vuoti, protocol.allow=never,
            // GIT_CONFIG_NOSYSTEM, diff.ignoreSubmodules) e' gia' la difesa primaria
            // contro l'RCE che la protezione "dubious ownership" previene altrove
            // (config/hook di un repository non fidato di cui non si e' proprietari);
            // innocuo sull'host, dove proprietario del worktree e processo coincidono.
            "-c", "safe.directory=*",
        });

        if (args.Count > 0)
        {
            hardened.Add(args[0]);
            if (DiffMachinerySubcommands.Contains(args[0], StringComparer.Ordinal))
            {
                hardened.Add("--no-ext-diff");
                hardened.Add("--no-textconv");
            }

            if (SubmoduleAwareSubcommands.Contains(args[0], StringComparer.Ordinal))
            {
                // Difesa in profondita' oltre ai '-c' sopra (T-061 REVIEW3 R1): opzione
                // esplicita del sottocomando stesso, non solo di configurazione.
                hardened.Add("--ignore-submodules=all");
            }

            for (var i = 1; i < args.Count; i++)
            {
                hardened.Add(args[i]);
            }
        }

        return hardened;
    }

    /// <summary>Antepone <c>--git-dir</c>/<c>--work-tree</c> ESPLICITI (T-061 B1): git non deve mai auto-scoprire il repository risalendo da <c>workTree</c> (dove risiede il file <c>.git</c> del worktree, scrivibile dagli strumenti fs.* di una missione) — <paramref name="gitDir"/> e' quello catturato e verificato dal Worktree Manager alla creazione, mai riletto dal filesystem del worktree a ogni comando.</summary>
    public static List<string> WithExplicitGitDir(string gitDir, string workTree, IReadOnlyList<string> args)
    {
        var result = new List<string>(args.Count + 2) { "--git-dir=" + gitDir, "--work-tree=" + workTree };
        result.AddRange(args);
        return result;
    }

    /// <summary>
    /// T-061f requisito 3 (ADR-114, <see cref="Quarantine.MissionQuarantine"/>): come
    /// <see cref="WithExplicitGitDir"/> ma SENZA <c>--work-tree</c> — per i comandi git
    /// dell'host sul repository di quarantena BARE (<c>init --bare</c>/<c>bundle
    /// verify</c>/<c>fetch</c>/<c>diff</c>): un repository bare non ha copia di lavoro,
    /// e il contratto vieta esplicitamente che questi comandi ne creino/usino una.
    /// </summary>
    public static List<string> WithExplicitBareGitDir(string gitDir, IReadOnlyList<string> args)
    {
        var result = new List<string>(args.Count + 1) { "--git-dir=" + gitDir };
        result.AddRange(args);
        return result;
    }

    /// <summary>
    /// SECFIX1 F5, the ONE list of git configuration keys that can make git run a program (fsmonitor, hooks, external diff, ssh,
    /// pager, editor) or read an arbitrary file, with their safe values. <see cref="HardenArgs"/> renders them as <c>-c</c> options
    /// and <see cref="ConfigOverrideEnvironment"/> as <c>GIT_CONFIG_COUNT/KEY_i/VALUE_i</c> variables, which also protect git
    /// processes whose command line the assistant does not control (the Claude Code child and its allowed <c>git status</c>);
    /// environment configuration outranks the repository config, so a planted <c>.git/config</c> or <c>.GIT/config</c> cannot win.
    /// </summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> ExecutionConfigOverrides(string dataRoot) =>
    [
        new("core.fsmonitor", "false"),
        new("core.hooksPath", EmptyDirectorySecure(dataRoot)),
        new("diff.external", ""),
        new("core.pager", "cat"),
        new("core.sshCommand", ""),
        new("core.editor", "true"),
        new("protocol.allow", "never"),
        // 'log --show-signature' would run gpg.program; never ask for it.
        new("log.showSignature", "false"),
        // A gitlink must never be expanded: entering a nested repository would read its own (agent-writable) .git/config.
        new("diff.ignoreSubmodules", "all"),
        new("status.submoduleSummary", "false"),
    ];

    /// <summary>
    /// <c>GIT_CONFIG_COUNT</c> plus <c>GIT_CONFIG_KEY_i</c>/<c>GIT_CONFIG_VALUE_i</c> for every <see cref="ExecutionConfigOverrides"/> entry, and <c>GIT_OPTIONAL_LOCKS=0</c>.
    /// <paramref name="allowPlainDiff"/> leaves out <c>diff.external=</c>: an empty external diff makes EVERY plain <c>git diff</c> fail
    /// (exit 128), which the Claude Code child needs to run; it is only safe there because that child reads a host-owned git
    /// directory with no <c>diff.*</c> section at all (<see cref="CodingAgentTaskEnvironment"/>). The assistant's own git keeps it and
    /// passes <c>--no-ext-diff</c>.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> ConfigOverrideEnvironment(string dataRoot, bool allowPlainDiff = false)
    {
        var overrides = ExecutionConfigOverrides(dataRoot)
            .Where(entry => !allowPlainDiff || !string.Equals(entry.Key, "diff.external", StringComparison.Ordinal))
            .ToList();
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_COUNT"] = overrides.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["GIT_OPTIONAL_LOCKS"] = "0",
        };
        for (var i = 0; i < overrides.Count; i++)
        {
            var index = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + index] = overrides[i].Key;
            environment["GIT_CONFIG_VALUE_" + index] = overrides[i].Value;
        }

        return environment;
    }

    /// <summary>Variabili d'ambiente aggiuntive (mai rimosse dal filtro generico — vedi <see cref="SafeProcessRunner"/>): impediscono a git di leggere configurazione/attributi di sistema/globale dell'host e di aprire un prompt interattivo bloccante.</summary>
    public static IReadOnlyDictionary<string, string> ExtraEnvironment(string dataRoot) => new Dictionary<string, string>(ConfigOverrideEnvironment(dataRoot), StringComparer.Ordinal)
    {
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_CONFIG_GLOBAL"] = EmptyGlobalConfigFileSecure(dataRoot),
        ["GIT_TERMINAL_PROMPT"] = "0",
        // T-061 REVIEW2 N1 punto (c): nessun file '.gitattributes' di sistema (stesso
        // principio di GIT_CONFIG_NOSYSTEM per la configurazione) — vedi il commento
        // su 'core.attributesFile' sopra sul perche' l'attributes file del WORKTREE
        // non e' di per se' un vettore di esecuzione con la configurazione isolata.
        ["GIT_ATTR_NOSYSTEM"] = "1",
        // T-061h (scoperto verificando requisito 1 con Docker reale): con
        // GIT_CONFIG_NOSYSTEM/GIT_CONFIG_GLOBAL sopra, 'git commit' non ha PIU'
        // nessuna identita' autore/committer da leggere (ne' file di configurazione,
        // ne' /etc/passwd per un uid 1000 senza voce nel contenitore) — falliva con
        // "Author identity unknown" ancora prima del fix del permesso del contenitore
        // (mascherato dall'errore di permesso su 'git add', T-061g requisito 1).
        // Identita' fissa e dichiarata (mai quella dell'host/del proprietario): ogni
        // commit di missione e' fatto DALL'ASSISTANT per conto della missione, non da
        // una persona.
        ["GIT_AUTHOR_NAME"] = "Ryzhuk Assistant",
        ["GIT_AUTHOR_EMAIL"] = "mission@ryzhuk.local",
        ["GIT_COMMITTER_NAME"] = "Ryzhuk Assistant",
        ["GIT_COMMITTER_EMAIL"] = "mission@ryzhuk.local",
    };

    private const int MaxFsAttempts = 5;

    /// <summary>
    /// Runs a filesystem step, retrying a bounded number of times when the directory vanishes underneath it (another
    /// process/test deleting the same data root between our create and our use). Self-healing, never silent: after
    /// <see cref="MaxFsAttempts"/> failures the exception propagates, so git is NOT launched without hardening (fail closed).
    /// </summary>
    private static T RetryFs<T>(Func<T> step)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return step();
            }
            catch (Exception ex) when (attempt < MaxFsAttempts && ex is DirectoryNotFoundException or IOException)
            {
                Thread.Sleep(attempt * 5);
            }
        }
    }

    /// <summary>T-061 REVIEW2 N6: cartella vuota per gli hook, dentro la cartella dati dell'Assistant, permessi ristretti all'utente corrente (Unix: 0700) — creata E verificata a ogni chiamata (mai solo "se non esiste": un contenuto/permesso alterato dopo la prima creazione non passerebbe piu' inosservato). Auto-ripristinante e fail-closed (vedi <see cref="RetryFs{T}"/>).</summary>
    private static string EmptyDirectorySecure(string dataRoot) => EnsureEmptyHooksDirectory(dataRoot);

    /// <summary>Testable core of <see cref="EmptyDirectorySecure"/> with an explicit data root; <paramref name="afterCreate"/> lets a test simulate the root being deleted between creation and verification.</summary>
    internal static string EnsureEmptyHooksDirectory(string dataRoot, Action? afterCreate = null)
    {
        RequireDataRoot(dataRoot);
        lock (ConfigLock)
        {
            var hardeningDir = Path.Combine(dataRoot, "git-hardening");
            var dir = Path.Combine(hardeningDir, "empty-hooks");
            return RetryFs(() =>
            {
                Directory.CreateDirectory(dir);
                afterCreate?.Invoke();
                afterCreate = null;
                Directory.CreateDirectory(dir);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(hardeningDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }

                // Verificata prima dell'uso (N6): deve restare VUOTA — qualunque voce al suo
                // interno (un hook scritto da qualcun altro prima che l'Assistant la creasse,
                // o rimasta da un uso precedente) e' un git hook potenzialmente eseguibile.
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    if (Directory.Exists(entry))
                    {
                        Directory.Delete(entry, recursive: true);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }

                return dir;
            });
        }
    }

    /// <summary>T-061 REVIEW2 N6: file di configurazione globale vuoto, dentro la cartella dati dell'Assistant, permessi ristretti (Unix: 0600) — riscritto vuoto E verificato a ogni chiamata (mai solo "se non esiste"). Auto-ripristinante e fail-closed.</summary>
    private static string EmptyGlobalConfigFileSecure(string dataRoot)
    {
        RequireDataRoot(dataRoot);
        lock (ConfigLock)
        {
            return RetryFs(() =>
            {
                Directory.CreateDirectory(Path.Combine(dataRoot, "git-hardening"));
                var path = Path.Combine(dataRoot, "git-hardening", "empty-gitconfig");
                File.WriteAllText(path, "");
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                return path;
            });
        }
    }
}
