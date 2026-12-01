namespace Ryzhuk.Assistant.Core.Worktree;

public sealed record WorktreeHandle
{
    public required string RepositoryId { get; init; }

    public required string MissionId { get; init; }

    public required string Branch { get; init; }

    /// <summary>Percorso reale del worktree isolato: SOLO qui una missione tocca il filesystem del repository.</summary>
    public required string WorktreePath { get; init; }

    /// <summary>Percorso reale della copia di lavoro sorgente del proprietario: mai scritta direttamente da una missione.</summary>
    public required string SourceRepoPath { get; init; }

    /// <summary>
    /// SHA del commit da cui il worktree e' stato creato (T-061 IMPORTANTE I1),
    /// risolto da <c>baseRef</c> UNA VOLTA alla creazione (<c>git rev-parse</c> nel
    /// repository sorgente, prima di <c>git worktree add</c>): un riferimento simbolico
    /// come "main" puo' avanzare nel repository sorgente durante la missione, ma il
    /// diff per il revisore deve restare quello rispetto al punto di partenza REALE
    /// della missione, non a dove "main" si trova quando il revisore lo legge.
    /// </summary>
    public string? BaseSha { get; init; }

    /// <summary>T-061 REVIEW2 N1 (BLOCCANTE): il gitdir REALE catturato e verificato alla creazione dal vecchio Worktree Manager su <c>git worktree</c> (rimosso, ADR-114/T-061i) — persistito nel record della missione (<see cref="Missions.MissionRecord.GitDir"/>) cosi' restava disponibile per <c>--git-dir</c> esplicito anche dopo un riavvio del processo, non solo nella mappa in memoria di <see cref="Broker.CommandAllowlistProvider"/>. SEMPRE <c>null</c> per l'unico Worktree Manager rimasto (<see cref="IsolatedCloneManager"/>, T-061f): il clone isolato non ha un gitdir "reale" da un file di redirezione da catturare — vedi <see cref="IsolatedCloneManager.CreateAsync"/>.</summary>
    public string? GitDir { get; init; }

    /// <summary>
    /// T-061g requisito 2: impronta base dei manifest (<see
    /// cref="Broker.ManifestFingerprint.Compute"/>, gia' serializzata con <see
    /// cref="Broker.ManifestFingerprint.ToJson"/>) calcolata SUBITO dopo la creazione
    /// della copia di lavoro, prima di qualunque comando della missione — persistita
    /// nel record della missione (<see cref="Missions.MissionRecord.ManifestFingerprintJson"/>)
    /// cosi' <see cref="Broker.CommandBroker"/> ha sempre una baseline con cui
    /// confrontare prima di un comando <c>network: "install"</c> (senza baseline
    /// l'install resta negato, mai saltato — vedi <see cref="Broker.ManifestFingerprint"/>).
    /// </summary>
    public string? ManifestFingerprintJson { get; init; }
}

public sealed record WorktreeCreateResult
{
    public required bool Ok { get; init; }

    public WorktreeHandle? Handle { get; init; }

    public string? Error { get; init; }
}

/// <summary>
/// Worktree Manager (T-061, RFC-020 §4 requisito 1): ogni missione lavora in un
/// proprio <c>git worktree</c> su branch <c>rz/&lt;id&gt;</c>, creato da un
/// repository consentito (elenco configurato in <see
/// cref="Broker.CommandAllowlistConfig"/>, campo <c>sourcePath</c>) a partire da un
/// riferimento indicato. La copia di lavoro del proprietario (branch corrente, HEAD,
/// index) non viene MAI toccata: <c>git worktree add</c> non modifica il repository
/// principale se non per registrare il nuovo worktree in <c>.git/worktrees/</c>.
/// Pulizia a fine missione, salvo quando lo stato e' <c>awaiting_approval</c> (il
/// worktree resta per la revisione del proprietario). <c>git add .</c>/<c>-A</c> non
/// e' mai usato: <see cref="StageFilesAsync"/> accetta solo un elenco esplicito di
/// file toccati dagli strumenti della missione.
/// </summary>
public interface IWorktreeManager
{
    Task<WorktreeCreateResult> CreateAsync(string repositoryId, string missionId, string baseRef, CancellationToken ct);

    /// <summary>
    /// <c>git add &lt;file1&gt; &lt;file2&gt; ...</c> — MAI <c>git add .</c>/<c>-A</c>. Rifiuta un elenco vuoto o che contiene <c>"."</c>, <c>"-A"</c>, <c>"*"</c>, o un percorso fuori dal worktree.
    /// <para>
    /// T-061 REVIEW4 R2-rev4 (decisione presa): NESSUN chiamante di produzione oggi —
    /// una missione fa staging/commit SOLO via <c>shell.run</c> -&gt; <c>CommandBroker</c>
    /// (git in elenco con <c>"sandbox": "container"</c>, vedi <see
    /// cref="Broker.CommandAllowlistConfig"/> e l'esempio di contratto), l'unico canale
    /// esposto al modello (vedi il prompt in <c>MissionRunner</c>: "git checkout/add/
    /// commit/status/diff/log/show" via <c>shell.run</c>). Mantenuto (non rimosso)
    /// come primitiva di staging ALTERNATIVA gia' sicura (path scope, niente cartelle/
    /// gitlink, niente <c>git add .</c>/-A, gira nel sandbox come ogni altro git di
    /// missione post-creazione) e gia' testata — punto
    /// di estensione per un futuro tool dedicato (es. <c>git.stage</c>) che non debba
    /// passare per il Matcher dell'allowlist testuale; "predisporre non anticipare"
    /// (EXTENSIBILITY_STANDARD.md §1): nessun rischio nel tenerla, non e' raggiungibile
    /// da nessun input di missione finche' nulla la chiama.
    /// </para>
    /// </summary>
    Task<(bool Ok, string Detail)> StageFilesAsync(WorktreeHandle handle, IReadOnlyList<string> relativeFilePaths, CancellationToken ct);

    Task CleanupAsync(WorktreeHandle handle, bool keep, CancellationToken ct);

    /// <summary>
    /// Riconciliazione all'avvio del processo (T-061 IMPORTANTE I5): un worktree puo'
    /// restare su disco/registrato in <c>git worktree list</c> se il processo e'
    /// terminato (crash) fra la sua creazione e la sua pulizia, prima che il checkpoint
    /// corrispondente fosse salvato. Confronta, per ogni repository configurato con
    /// <c>sourcePath</c>, l'elenco reale dei worktree GESTITI da questo Worktree
    /// Manager (sotto la propria cartella dati, mai il repository sorgente stesso o
    /// worktree creati da altri strumenti) con <paramref name="expectedActiveWorktreePaths"/>
    /// (i percorsi reali attesi per le missioni non ancora terminali, incluso
    /// <c>awaiting_approval</c> — quelle il worktree lo tengono deliberatamente) e
    /// rimuove il resto. Ritorna quanti ne ha rimossi.
    /// </summary>
    Task<int> ReconcileOrphansAsync(IReadOnlyCollection<string> expectedActiveWorktreePaths, CancellationToken ct);

    /// <summary>
    /// Diff della missione (T-061 IMPORTANTE I1): NON dall'elenco dei comandi
    /// consentiti (il revisore vedeva solo cio' che <c>command-allowlist.json</c>
    /// permetteva, es. <c>git show --stat -p HEAD</c> - un solo commit, mai gli altri,
    /// e senza <c>--no-ext-diff</c>/<c>--no-textconv</c> poteva invocare un
    /// <c>diff.external</c>/<c>textconv</c> configurato nel worktree), ma da un metodo
    /// interno del Worktree Manager: <c>git diff --no-ext-diff --no-textconv
    /// &lt;baseSha&gt;</c> (working tree rispetto allo SHA base registrato alla
    /// creazione, copre TUTTI i commit della missione insieme, non uno alla volta) piu'
    /// l'elenco e il contenuto (troncato) dei file NON tracciati (uno
    /// <c>fs.write</c> mai seguito da <c>git add</c> non comparirebbe in nessun diff
    /// altrimenti). <paramref name="baseSha"/> assente (missione precedente a I1, mai
    /// registrato) -> stringa che lo dice esplicitamente, mai un diff silenziosamente
    /// vuoto o sbagliato.
    /// </summary>
    Task<string> ComputeDiffAsync(string repositoryId, string worktreePath, string? baseSha, CancellationToken ct);

    /// <summary>
    /// T-061 REVIEW2 N1 (BLOCCANTE): ri-registra come attendibile, all'avvio del
    /// processo, il gitdir persistito di una missione non ancora terminale (la
    /// registrazione in memoria non sopravvive a un riavvio) — rivalida il gitdir
    /// contro il repository sorgente e ricattura l'impronta del file '.git' corrente.
    /// True se la ri-registrazione e' riuscita (worktree e gitdir ancora coerenti).
    /// <paramref name="sourceRepoPath"/> e' il <c>sourcePath</c> di configurazione (non
    /// necessariamente gia' risolto sul percorso reale: risolto qui).
    /// </summary>
    bool Reattach(string repositoryId, string worktreeRealRoot, string sourceRepoPath, string gitDir);
}
