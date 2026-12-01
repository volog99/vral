# Compiti di programmazione approvati (Claude Code headless in clone isolato) — design

**Data:** 2026-10-13 · **Stato:** bozza da approvare dal proprietario · **Task proposto:** TASK-003c
(NEXT.md passi MVP 9 e 10, più i follow-up L1–L3 di TASK-003b)
**Revisione 1 (2026-10-14):** applicata la security review indipendente (C1–C3, I1–I8, minori):
lancio di `claude.exe` nativo con `--restricted`, policy inline, build/test per compito **off di
default**, tripwire sull'host, v1 **solo patch** (niente bundle), approvazioni con hash server obbligatorio.

**Decisioni del proprietario (2026-10-13), vincolanti per questo design:**
1. Autenticazione: Claude Code usa il login NORMALE del proprietario (non setup-token, non API key).
2. Permessi: Claude Code può eseguire comandi, ma solo con allowlist esplicita (Bash `dotnet build/test`,
   `git status/diff/log/add/commit`, Read/Edit/Write/Glob/Grep); vietati WebFetch, WebSearch, `git push`;
   mai `--dangerously-skip-permissions` né `bypassPermissions`; cartella di lavoro = il clone.
3. Test: in v1 l'assistente NON esegue build/test automaticamente; il proprietario li esegue all'adozione.

> Nota: questo documento è input di progetto, non prova di implementazione. Le combinazioni di flag
> marcate **«da confermare sul PC»** vanno verificate sulla macchina del proprietario prima del merge.

## 1. Obiettivo e non-obiettivi

**Obiettivo.** Il proprietario scrive un prompt di programmazione per il repository dell'assistente.
Nulla parte senza una sua approvazione. Dopo l'approvazione, `claude -p` gira in un clone isolato.
Il risultato (diff, file toccati, durata, uso/costo, codice d'uscita) finisce in quarantena.
L'adozione richiede una seconda approvazione e produce solo una patch da applicare a mano (v1: niente bundle).
L'assistente non fa mai merge automatico e non promuove mai modifiche a se stesso senza approvazione.

**Non-obiettivi (v1):**
- nessun merge, push o `git apply` automatico; la patch si mostra e non si esegue mai;
- nessun bundle git in v1: l'adozione consegna solo `result.patch` (§3.7);
- nessuna esecuzione automatica di build/test da parte dell'assistente (decisione 3); anche a
  Claude, `dotnet build/test` è permesso solo se il compito ha il flag «consenti build/test»,
  **spento di default** (§4, conferma del proprietario attesa);
- un solo repository: quello dell'assistente; altri repository restano fuori ambito;
- un solo provider: Claude Code. `OpenAiCodexAdapter` resta fail-closed
  (`approved_worktree_runner_not_configured`, `CodingAgentCliAdapter.cs:173-196`);
- nessuna esecuzione parallela: al massimo un compito alla volta;
- nessun uso del ciclo executor/reviewer delle missioni (motivo al §3);
- nessuna dipendenza da Docker (spesso spento sul PC del proprietario).

## 2. Flusso e stati

```
POST /coding-tasks ──► [PendingApproval] ──deny──► [Denied]
                          │ approve (hash ok)      └─ scadenza 24h ─► [Expired]
                          ▼
                       [Queued] ──cancel / emergency stop──► [Cancelled]
                          │ worker (1 alla volta)
                          ▼
                 [Preparing]: ricontrollo hash + stop, clone al baseSha, snapshot tripwire
                          ▼
                 [Running]: claude.exe -p --restricted (Job Object, timeout, token di annullamento)
                          │ esito: fallito, timeout, annullato ──► [Failed] / [TimedOut] / [Cancelled]
                          ▼  (Job vuoto, TerminateAndWait)
                 [Collecting]: tripwire, scansione albero, trusted.git, staging, result.patch
                          ▼                             (tripwire scattato ► Quarantined, promozione bloccata)
                 [Quarantined] ──POST /promote──► [PromotionPending] ──deny──► [Quarantined]
                          │                             │ approve (hash patch+tree+base ok)
                          ▼                             ▼
                    (scarto manuale)              [Adopted]: solo patch copiata in quarantena,
                     [Discarded]                  comando di import MOSTRATO, mai eseguito
```

Transizioni chiave:
- `PendingApproval → Queued` avviene SOLO nel gestore di approvazione, con compare-and-set atomico (§4.8).
- `Queued → Preparing` solo nel worker in background; l'emergency stop viene ricontrollato qui.
- Un compito vuoto (nessun file cambiato) termina in `Quarantined` con `patch_empty = true` e nessuna promozione possibile.
- Al riavvio dell'host, i compiti in `Queued/Preparing/Running/Collecting` diventano `Failed`
  (`host_restarted`): un compito in coda **non** riparte da solo, serve un nuovo invio e una nuova
  approvazione. La pulizia usa una radice propria `<data>/coding-tasks/<ct-id>/` con id `ct-…`
  (§3.4): `ReconcileOrphansAsync` delle missioni cancella `<missions>/*/repo`
  (`IsolatedCloneManager.cs:488-522`) e non deve toccare questi compiti, né viceversa.
- Uno sweep periodico porta a `Expired` le approvazioni di esecuzione e di promozione scadute (24 h).

## 3. Componenti

### 3.1 Cosa si riusa e cosa no

| Esistente | Riuso | Note |
|---|---|---|
| `ApprovalsService` (`Approvals/ApprovalsService.cs:51,60,68-98,108-158,160-178`) | sì, con 4 modifiche | `RegisterHandler("coding_task.run")`, `RegisterHashProvider("coding_task"/"coding_task_patch")`, promozione con `ApprovalKind.Promotion` (`ApprovalItem.cs:6`). Modifiche: (a) per i tipi `coding_task*` hash server **obbligatorio** (non null) e uguale allo stored; un `current_hash` del client deve coincidere **anche** lui, non sostituisce il controllo (oggi `currentHash ?? freshHash`, riga 129); (b) claim condizionale `UPDATE … WHERE state='pending'` **prima** del gestore; (c) hook di deny che fa CAS `PendingApproval→Denied`; (d) il provider di hash viene preso sotto `_lock` ma **invocato fuori** (oggi gira dentro il lock, 190-193, e un git lento bloccherebbe tutte le approvazioni) |
| `/approvals/{id}/approve|deny` (`Api/Endpoints/ApprovalsEndpoints.cs:23-61,63+,87`) | sì | origine `OwnerCommand` obbligatoria, `current_hash`, 409 su HashMismatch |
| `IsolatedCloneManager.CreateAsync` (`Worktree/IsolatedCloneManager.cs:51-245`) | sì, con nuovo overload | funziona senza Docker (git hardened sull'host, 280-281), ma usa `clone --branch <baseRef>` (117), che **non accetta uno SHA**, e `rev-parse` (91) e `clone` sono due letture separate (il ref può muoversi in mezzo). Overload `CreateAtCommitAsync(root, id, approvedBaseSha)`: clone di `main`, `checkout --detach <approvedBaseSha>`, verifica `rev-parse HEAD == approvedBaseSha` altrimenti `base_mismatch`; reflog purged (hardened reflog expire --expire=now --all) per evitare leak del percorso sorgente nei `.git/logs`; **niente** `RegisterTrustedClone` (233), che servirebbe solo al sandbox delle missioni |
| `IsolatedCloneManager.CleanupAsync` | sì | pulizia del clone; la riconciliazione è propria (radice separata, §2) |
| `IsolatedCloneManager.ComputeDiffAsync` (375-400) e `MissionQuarantine.DeliverAsync` (`Quarantine/MissionQuarantine.cs:94,141-162`) | **no** | eseguono git nel sandbox: con `DeniedSandbox` falliscono (`DependencyInjection.cs:172-177`) |
| `SafeProcessRunner.RunAsync` (`Broker/SafeProcessRunner.cs:36,82-88,97-98,106-112`) | sì, con estensione | serve uno stdin limitato (§3.3) |
| `CodingAgentExecutableResolver` + `CodingAgentLaunchPlanner.Plan` (`CodingAgents/CodingAgentLaunch.cs:~121-147`) | solo per i probe | i compiti **non** risolvono da PATH e **non** passano mai da `cmd.exe`: usano un percorso `claude.exe` configurato e verificato (§3.4) |
| `CodingAgentTaskRequestValidator` (limiti a righe 9-48) | sì | timeout ≤ 15 min, prompt ≤ 20 000, output ≤ 100 000 |
| `CodingAgentTaskRequest/Result`, `ICodingAgentProviderAdapter.RunTaskAsync` (`CodingAgentContracts.cs:54-100`) | sì | `ClaudeCodeAdapter` implementa davvero `RunTaskAsync` solo in modalità `ApprovedCodeChange` |
| `CapabilityEmergencyStop` (`Capabilities/CapabilityEmergencyStop.cs:7-13`) | sì, con evento | è solo in memoria, non notifica nessuno e si azzera al riavvio. Si aggiunge un evento `Changed`; il worker controlla anche `AutonomyMode` (EmergencyStop/Paused/Offline) a ogni transizione |
| `AssistantService` stop/emergency (`Runtime/AssistantService.cs:252,345`) | sì, con hook | oggi `/stop` uccide solo `RunningProcessRegistry`, e `SafeProcessRunner` non vi registra i processi (`SafeProcessRunner.cs:19-21`): si aggiunge la chiamata a `CodingTaskWorker.CancelAll(reason)` |
| `MissionCancellationRegistry` (38 righe) | **no** | è cooperativo tra un passo e l'altro; serve un CTS per compito che uccide subito il processo |
| `MissionRunner` (ciclo LLM executor/reviewer) | **no** | è il ciclo di chat di Ryzhuk OS con tool via CommandBroker + sandbox Docker; Claude Code ha già il suo ciclo agentico. Riusarlo duplicherebbe due agenti e porterebbe in v1 la dipendenza da Docker |
| `MissionStore` (`Missions/MissionStore.cs:96-120`) | **no** | lo schema (`goal`, `task_contract`, `mission_steps`) è legato al ciclo a passi. Tabella nuova `coding_tasks` nello stesso database, con migrazione `EnsureColumn` (148+) |
| `AuditLedger.Write`, `SecretRedactor`, evento `rz.assistant.*` | sì | audit di ogni transizione |

### 3.2 Nuovi tipi (Core, `CodingAgents/Tasks/`)

```csharp
public enum CodingTaskStatus { PendingApproval, Queued, Preparing, Running, Collecting, Quarantined,
    PromotionPending, Adopted, Discarded, Denied, Expired, Failed, TimedOut, Cancelled }

public sealed record CodingTaskRecord(string Id, string Prompt, string RepositoryId, string BaseSha,
    CodingAgentProvider Provider, CodingTaskLimits Limits, CodingTaskStatus Status, string? ErrorCode,
    string RunApprovalId, string? PromotionApprovalId, string? PatchSha256, long? PatchBytes,
    int? FilesChanged, int? ExitCode, TimeSpan? Duration, long? InputTokens, long? OutputTokens,
    decimal? EstimatedCostUsd, int? NumTurns, string? ResultExcerpt, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CodingTaskLimits(TimeSpan Timeout, int MaxTurns, decimal? MaxBudgetUsd,
    long MaxPatchBytes, int MaxFilesChanged, bool AllowBuildTest = false);  // nel payload con hash

// CodingTaskRecord ha anche: string ResourceHash, string? WriteTreeId,
// IReadOnlyList<string> SensitiveFlags, string? TripwireFindings
internal sealed class CodingTaskTripwire { Snapshot Take(); IReadOnlyList<string> Compare(Snapshot before); }

public interface ICodingTaskStore {          // SQLite, tabella coding_tasks
    void Insert(CodingTaskRecord r);
    CodingTaskRecord? Get(string id);
    IReadOnlyList<CodingTaskRecord> List(int limit);
    bool TryTransition(string id, CodingTaskStatus from, CodingTaskStatus to,
        Func<CodingTaskRecord, CodingTaskRecord>? mutate = null);   // compare-and-set: UPDATE ... WHERE status=@from
}

public sealed class CodingTaskService {      // facciata usata dagli endpoint
    CodingTaskRecord Submit(string prompt, string requestedBy);    // valida, risolve baseSha, Enqueue approvazione
    bool Cancel(string id);
    CodingTaskRecord RequestPromotion(string id);                  // Enqueue ApprovalKind.Promotion
}

public sealed class CodingTaskWorker : BackgroundService { }       // Channel<string> + SemaphoreSlim(1)
internal sealed class CodingTaskTrustedGit { }                     // trusted.git, staging, patch
internal static class CodingTaskEnvironment { }                    // ambiente solo per questo provider (§4.4)
internal static class ClaudeCodeTaskSettings { }                   // genera claude-settings.json
internal static class ClaudeCodeResultParser { }                   // parse JSON di --output-format json
```

### 3.3 Estensione di `SafeProcessRunner`

Il nuovo parametro opzionale `string? standardInput = null` resta limitato a 20 000 caratteri.
Viene scritto in UTF-8 senza BOM, **dopo** `WindowsProcessJob.CreateAndAssign`, con un task asincrono
concorrente alla lettura di stdout/stderr (evita lo stallo della pipe). Poi stdin si chiude.
Con `null` il comportamento attuale (chiusura immediata, righe 82-88) resta identico.
`ICodingAgentProcessExecutor.RunAsync` (`CodingAgentProcessAbstractions.cs:7-17`) riceve
`standardInput` e `extraEnvironment`. I probe esistenti continuano a passare `null`.

Altre tre estensioni, attive solo per i compiti:
- `requireJob: true`: oggi su Windows, se `WindowsProcessJob.CreateAndAssign` (riga 85) fallisce,
  l'esecuzione prosegue senza Job; per i compiti il processo viene ucciso e l'esito è `Failed`
  (`job_assignment_failed`);
- limiti del Job: memoria per Job (es. 4 GB) e numero di processi attivi (es. 64);
- `TerminateAndWait` del Job prima di uscire, così in `Collecting` nessun processo figlio sta
  ancora scrivendo nel clone (il Job deve risultare vuoto).

### 3.4 Preparazione (stato `Preparing`)

0. Si ricontrollano l'hash del record (il payload salvato deve dare ancora lo stesso `ResourceHash`),
   l'emergency stop e `AutonomyMode`. Se uno dei controlli non passa, il compito si ferma prima di
   creare qualsiasi cosa.
1. **Radice separata:** `<data>/coding-tasks/<ct-id>/`, con `repo/` e `empty-gitconfig` (file vuoto
   per `GIT_CONFIG_GLOBAL`). `CreateAtCommitAsync` (§3.1) crea il clone al `approvedBaseSha` in
   modalità detach, poi `checkout -b ct/<id>`, `remote remove origin` e la verifica `base_mismatch`.
   Solo v1: il `sourcePath` reale deve coincidere con la radice di `RepositoryRootLocator`,
   altrimenti l'esito è `repository_not_self`.
2. **Eseguibile:** un percorso assoluto configurato (mai PATH, mai `cmd.exe`). Sul PC del proprietario
   lo shim `claude.cmd` (v2.1.287) inoltra a un binario nativo:
   `%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe`.
   - Il percorso va scritto espanso nella configurazione e deve essere drive-rooted, senza reparse
     point lungo il cammino.
   - Il proprietario fissa lo SHA-256 e la versione attesi. All'avvio si calcola l'hash con l'handle
     aperto in `FileShare.Read` (nessuno può riscrivere il file fino al lancio); se non coincide,
     l'esito è `cli_binary_untrusted`.
   - Versione e hash finiscono nell'audit.
   - Dopo un aggiornamento di Claude Code, il proprietario ri-fissa l'hash. È voluto: un binario
     cambiato non deve partire in silenzio.
3. **Snapshot tripwire** (§4, C3) preso subito prima del lancio.
4. `trusted.git` **non** si crea qui ma solo in `Collecting`, a Job vuoto (I5).

### 3.5 Esecuzione (stato `Running`)

Lancio diretto di `claude.exe` (nessun `cmd.exe`). Gli argomenti passano tramite `ArgumentList`
(quoting gestito da .NET). Tutti i token sono costanti o generati dall'assistente; nessuno proviene
dal prompt.

```
-p --output-format json --restricted --tools Read Edit Write Glob Grep Bash
--safe-mode --strict-mcp-config --permission-mode dontAsk --permission-prompts none
--settings <JSON inline> --max-turns <N> --no-session-persistence --disable-slash-commands
[--max-budget-usd <B>] [--model <m>]
```

- **`--restricted` è obbligatorio** (senza valore). Con `--restricted`, Claude Code:
  - toglie Bash/PowerShell/WebFetch se non sono nominati in `--tools` (multivalore, separato da spazi);
  - ignora le impostazioni user/project/local e carica solo quelle gestite più `--settings`;
  - confina i tool di file alla cartella di lavoro;
  - rifiuta il bypass e protegge le scritture su impostazioni e git.
  Per questo **non** si passa `--setting-sources`.
  - Con `AllowBuildTest = false` (default) `Bash` resta nominato solo per i `git` di sola lettura qui sotto.
  - `PowerShell` non è nominato e ha anche una regola deny.
- **Policy inline** (nessun file da manomettere). Il JSON in `--settings` è generato dall'assistente:
  ```json
  { "permissions": { "defaultMode": "dontAsk",
      "allow": ["Read(./**)", "Edit(./**)", "Write(./**)", "Glob(./**)", "Grep(./**)",
                "Bash(git status)", "Bash(git diff)", "Bash(git log)"],
      "deny":  ["WebFetch", "WebSearch", "Agent", "PowerShell", "Bash(git push*)",
                "Edit(./.git/**)", "Write(./.git/**)", "Edit(./.claude/**)", "Write(./.claude/**)",
                "Read(~/.claude/**)", "Read(~/.ssh/**)", "Read(//<data-root>/**)"] } }
  ```
  - Le regole Bash sono **esatte**, senza `*` finale.
  - Con `AllowBuildTest = true` si aggiungono solo `Bash(dotnet build --no-restore)` e
    `Bash(dotnet test --no-build)`.
  - Restano fuori `dotnet build` semplice, perché il restore apre la rete (vedi C3), e
    `git add`/`git commit`. Una regola esatta `git commit -m` non corrisponde mai a un comando
    con messaggio; una a prefisso accetterebbe testo libero. La raccolta fa da sé lo staging,
    quindi il commit non serve.
  - Se in futuro restasse un file di impostazioni, va reso di sola lettura e il suo hash va
    confrontato all'avvio e alla fine (`settings_tampered`).
- Il prompt passa **solo su stdin** (§3.3). **Da confermare sul PC** che `claude -p` senza prompt
  come argomento legga stdin, e che con `--restricted` l'autenticazione del login normale funzioni.
- `WorkingDirectory` = il clone; ambiente come in §4.4. Non si usa `--bare`: non usa l'OAuth
  dell'abbonamento (decisione 1).

### 3.6 Raccolta (stato `Collecting`)

Precondizione: Job vuoto (§3.3). Poi, in ordine:

1. **Tripwire** (§4, C3): confronto con lo snapshot. Qualsiasi differenza dà `host_tamper_suspected`:
   il compito va in `Quarantined` con promozione **bloccata** e un avviso rosso.
2. **Scansione** del clone, **senza seguire i link** e con un limite di voci (es. 20 000) e di tempo
   (es. 30 s). Rifiuto con `path_escape` per:
   - reparse point, symlink e junction;
   - **hard link** (numero di link > 1).
   Rifiuto con `nested_repository` per:
   - varianti di `.git` (`.GIT`, `git~1`, `.git.`, `.git ` con punto o spazio finale), confrontate
     senza distinzione di maiuscole;
   - gitfile (`.git` come file), `.gitmodules` e gitlink nell'indice.
   Rifiuto con `scan_limit_exceeded` se si superano voci o tempo.
3. **`trusted.git`** in `<data>/coding-tasks/<ct-id>/trusted.git`, creato **adesso**:
   `init --bare` e fetch di `approvedBaseSha` dal sorgente (repo fidato).
   - Il suo `config` è generato dall'assistente (`core.hooksPath` = cartella vuota,
     `core.fsmonitor=false`, `core.attributesFile` vuoto, nessun `filter.*`). Prima di **ogni** git
     sull'host viene confrontato byte per byte con quello atteso, altrimenti `trusted_git_tampered`.
   - Non si usano `-c filter.*` vuoti: un filtro non definito non esiste, ma un config manomesso sì.
4. Staging: `read-tree <approvedBaseSha>` sull'indice trusted (così i file ignorati ma tracciati
   restano corretti), poi `add -A`. Gli argomenti si costruiscono con
   `WithExplicitGitDir(gitDir, workTree, GitHardening.HardenArgs(args))`, nello stesso ordine di
   `MissionQuarantine.cs:251` e `GitHardening.cs:99-113` (`--no-ext-diff --no-textconv`, submodule
   ignorati). L'ambiente è hardened (`GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL`=file vuoto,
   `GIT_NO_REPLACE_OBJECTS=1`). Il `.git` del clone non viene **mai** usato.
5. `write-tree` (si salva `WriteTreeId`), poi
   `diff --cached --binary --no-renames <approvedBaseSha> --output=<root>/result.patch`.
   Il diff si scrive su file e non sullo stdout limitato. Se la patch supera `MaxPatchBytes`, o
   l'output è stato troncato, l'esito è `patch_too_large`, mai una patch parziale.
6. **Segnalazioni sensibili (I7):** si marcano, senza bloccare:
   - file sotto `.claude/**`, `CLAUDE.md`/`AGENTS.md`, `.gitattributes`, `Directory.Build.*`;
   - `*.csproj`/`*.targets`/`*.props` con `<Target`/`<Exec`/`<UsingTask`;
   - `scripts/**`;
   - `src/**/Approvals/`, `Broker/`, `CodingAgents/`, `Safety/`;
   - hunk binari e corrispondenze di `SecretRedactor`.
   Le segnalazioni vanno nel record, nel `reason` dell'approvazione di promozione e nel pannello.
7. **Stdout:** si analizza l'**ultimo oggetto JSON completo**. Si leggono `result` (estratto ≤ 4 000
   caratteri, redatto, testo non fidato), `total_cost_usd`, `usage`, `duration_ms`, `num_turns` e
   `is_error`. Anche stderr viene redatto prima di salvarlo. Se `is_error` vale true o il codice
   d'uscita non è 0, l'esito è `Failed` (`agent_reported_error`), con la patch comunque ispezionabile.

### 3.7 Promozione (stato `Adopted`) — v1 solo patch

Si sceglie la **sola patch**: è più semplice e toglie commit-tree, bundle e la verifica
«bundle == patch».
- Hash di promozione = SHA-256(byte di `result.patch` ‖ `WriteTreeId` ‖ `approvedBaseSha`).
  > Nota (supersede, step 6 implementato): `CodingTaskHashing.PromotionHash` non concatena i byte nudi; calcola
  > SHA-256 su un tag di dominio (`rz.coding_task.promotion.v1`) seguito da patch, `WriteTreeId` e `approvedBaseSha`,
  > ciascuno preceduto dalla propria lunghezza (8 byte little-endian), così nessun byte può spostarsi fra parti adiacenti
  > senza cambiare l'impronta. Vale l'implementazione; la riga sopra resta come descrizione di principio.
- Il gestore legge la patch **una sola volta** in memoria (limite `MaxPatchBytes`), ne calcola
  l'hash e scrive **gli stessi byte** in `<data>/quarantine/coding-tasks/<id>/result.patch`.
- L'API mostra il comando `git apply --index result.patch`, che non viene mai eseguito.
- Il clone si cancella dopo l'adozione o lo scarto; `trusted.git` viene cancellato con lo scarto.

## 4. Sicurezza

Premessa: i confini reali sono il clone separato, l'uscita solo come patch, le due approvazioni con
hash e la revisione del proprietario. Allowlist, `--restricted` e tripwire sono guard-rail, non un
sandbox: Claude Code gira **sull'host, come il proprietario**.

| # | Minaccia | Mitigazione | Rischio residuo |
|---|---|---|---|
| 4.1 | Prompt injection (dal repo, da file letti, dal risultato) | WebFetch/WebSearch negati; nessun MCP (`--strict-mcp-config`, `--safe-mode`); risultato trattato come testo non fidato, redatto, mai eseguito | Codice malevolo nella patch: lo fermano solo le segnalazioni (I7) e la revisione |
| 4.2 | Hook, impostazioni e agenti del repo (`.claude/`, CLAUDE.md, `.mcp.json`) e impostazioni utente | `--restricted` ignora le impostazioni user/project/local; `--safe-mode` disattiva hook, CLAUDE.md, skill, plugin, MCP, agenti e comandi custom; policy solo inline; `Agent` negato (niente sottoagenti in v1) | Le impostazioni gestite (managed) si applicano sempre: sono del proprietario |
| 4.3 | Fuga da comandi | `--tools` esplicito; `dontAsk`; regole Bash **esatte**; build/test solo con flag per compito (default off); niente `git push/add/commit`; clone senza `origin` | Vedi C3 qui sotto |
| 4.4 | Ambiente e credenziali | `CodingAgentTaskEnvironment`: allowlist (`ProcessEnvironmentAllowlist.cs:22-48`) + USERPROFILE/HOME **reali** (solo per questo provider, per `%USERPROFILE%\.claude\.credentials.json` e `~/.claude.json`) + `NoDefaultCurrentDirectoryInExePath=1`, `DISABLE_AUTOUPDATER=1` (da confermare sul PC), `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL`=file vuoto, identità git fissa (`GIT_AUTHOR_*`/`GIT_COMMITTER_*` = «Ryzhuk coding task»); rimossi `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN`; APPDATA/LOCALAPPDATA no, salvo prova sul PC con test | Vedi C3 |
| 4.5 | Fuga dal percorso | `--restricted` confina i tool di file al clone; regole `./**`; deny su `~/.claude`, `~/.ssh` e sulla radice dati; scansione con hard link e varianti `.git`; git solo su `trusted.git` con config verificato | Il codice di build (se abilitato) scrive dove vuole |
| 4.6 | Processo fuori controllo | Job Object obbligatorio (`requireJob`), limiti memoria/processi, timeout ≤ 15 min, `--max-turns`, un compito alla volta, CTS per compito. L'emergency stop di capability è solo in memoria, senza notifica, azzerato al riavvio: per questo si aggiunge l'evento `Changed`, il controllo di `AutonomyMode` a ogni transizione e l'aggancio di `/stop` ed emergency stop di `AssistantService` (252, 345) a `CancelAll` | Fughe dal Job via WMI, schtasks o COM (vedi C3) |
| 4.7 | Costo | `--max-budget-usd` (stima client), `--max-turns`, timeout, una sola esecuzione | Stima; consuma quota del piano |
| 4.8 | Approvazioni concorrenti e corse | Claim `WHERE state='pending'` prima del gestore; il gestore fa solo CAS `PendingApproval→Queued` e accoda; il deny fa CAS `→Denied`; un cancel in `PendingApproval` risolve anche l'approvazione; lo sweep fa scadere entrambe | Nessuno noto |
| 4.9 | Payload o `main` cambiati prima dell'approvazione | Hash = SHA-256(prompt, repoId, `approvedBaseSha`, provider, limiti incluso `AllowBuildTest`). Per `coding_task*` l'hash **server** è obbligatorio, non null e uguale; un `current_hash` del client che si limita a ripetere lo stored non basta più (oggi `currentHash ?? freshHash`, `ApprovalsService.cs:129`, sostituisce il controllo). L'hash del record si ricontrolla anche a `Queued→Preparing` | — |
| 4.10 | Auto-modifica senza approvazione | Nessun apply/merge/push; promozione legata a patch+tree+base; promozione bloccata se scatta un tripwire; l'agente autore non può cambiare il proprio gate (AGENTS.md) | Il proprietario applica una patch malevola non vista: segnalazioni I7 |
| 4.11 | Interfaccia | Le route mutanti `/coding-tasks*` richiedono origine `OwnerCommand` come `ApprovalsEndpoints`, quindi nessun tool LLM può inviare compiti; il pannello usa solo `textContent`; `/patch` con `X-Content-Type-Options: nosniff` e bearer; gli eventi portano solo id, stato ed errore | — |

**C3 — rischio residuo delle decisioni 1 e 2, detto con precisione.** Quando `AllowBuildTest` è attivo,
`dotnet build/test` esegue codice MSBuild/test che Claude può scrivere, **come il proprietario e
sull'host**. Quel codice può:
- leggere il bearer token e i segreti DPAPI dell'assistente (stesso utente) e **auto-approvarsi**
  chiamando l'API locale;
- scrivere direttamente il DB delle approvazioni e `trusted.git`;
- fare commit nel repository sorgente;
- esfiltrare `~/.claude/.credentials.json` via rete (il deny di WebFetch non blocca la rete dei
  processi; con `--no-restore` si chiude il restore NuGet, ma un task `Exec` può aprire connessioni);
- uscire dal Job Object con WMI, schtasks o COM.

Anche senza build/test, Claude Code stesso gira come il proprietario con il profilo reale.
Mitigazioni:
1. flag per compito **spento di default**, incluso nell'hash approvato;
2. regole Bash esatte;
3. **tripwire** prima/dopo, che danno `host_tamper_suspected` e bloccano la promozione:
   - HEAD, refs, indice, `hooks/` e `config` del repository sorgente;
   - `~/.claude/settings.json`, `~/.claude.json`, file del token dell'assistente;
   - approvazioni create o risolte durante l'esecuzione;
   - numero di voci in Startup e di attività pianificate dell'utente.

I tripwire **rilevano, non prevengono**. Un sandbox reale (quello nativo di Claude Code su Windows,
se esiste, o una VM) è una domanda aperta (§10).

**Deviazione da T-061f, da sottoporre a security review.** Con Docker spento, il git del coordinatore
gira sull'host, ma solo su un `trusted.git` creato a Job vuoto, con config verificato byte per byte e
hardening completo. Il work-tree resta non fidato e passa prima dalla scansione.

## 5. Limiti

| Limite | Valore v1 | Fonte |
|---|---|---|
| Prompt | 1–20 000 caratteri | validator esistente |
| Timeout | default 10 min, max 15 min | validator esistente |
| Output stdout analizzato | ≤ 100 000 caratteri (coda) | validator + `BoundedTailReader` |
| Turni | `--max-turns 40` | nuovo |
| Budget | `--max-budget-usd 2` (configurabile, opzionale) | nuovo |
| Patch | ≤ 2 MB, ≤ 200 file | nuovo (`patch_too_large`) |
| Concorrenza | 1 compito in esecuzione, coda ≤ 5 | nuovo (`queue_full`) |
| Scadenza approvazione | 24 h (default di `Enqueue`) | esistente |
| Estratto risultato salvato | ≤ 4 000 caratteri redatti | nuovo |
| Scansione clone | ≤ 20 000 voci, ≤ 30 s | nuovo (`scan_limit_exceeded`) |
| Job Object | memoria ≤ 4 GB, ≤ 64 processi attivi | nuovo |
| Build/test di Claude | off (flag per compito) | nuovo |

## 6. API e pagina

Tutte le route sono nel gruppo di `CodingAgentsEndpoints.cs:14-25`, dietro bearer del proprietario:

| Metodo | Route | Effetto |
|---|---|---|
| POST | `/coding-tasks` | `{ "prompt": "...", "allow_build_test": false }` → 202 + record `PendingApproval` + id approvazione |
| GET | `/coding-tasks` | ultimi 50 compiti (senza prompt completo) |
| GET | `/coding-tasks/{id}` | dettaglio, file cambiati, costo, estratto risultato |
| GET | `/coding-tasks/{id}/patch` | `text/plain`, solo in `Quarantined/PromotionPending/Adopted` |
| POST | `/coding-tasks/{id}/cancel` | annulla da `PendingApproval/Queued/Preparing/Running` |
| POST | `/coding-tasks/{id}/promote` | da `Quarantined` → crea l'approvazione `Promotion` |
| POST | `/coding-tasks/{id}/discard` | da `Quarantined` → `Discarded`, pulizia |

Approva/nega passano dalle route esistenti `/approvals/{id}/approve|deny` (origine `OwnerCommand`).
Anche le route mutanti qui sopra (POST) verificano l'origine `OwnerCommand` come `ApprovalsEndpoints`
(403 altrimenti): nessun tool LLM o canale non proprietario può creare, annullare o promuovere
compiti. `/patch` risponde con `X-Content-Type-Options: nosniff`; il pannello inserisce prompt,
risultato e patch solo con `textContent`. Gli eventi `rz.assistant.coding_task_changed` portano solo
id, stato e codice errore.
Gli enum vanno serializzati come stringhe (NEXT.md segnala che provider e availability oggi escono
come numeri: va corretto per questi tipi nuovi).

**Pagina `/assistant`**, nuova sezione «Compiti di programmazione approvati». Il pannello ha un campo
prompt e il pulsante «Invia per approvazione»; la tabella mostra stato, durata, costo stimato e file
cambiati; i pulsanti sono «Approva esecuzione», «Nega», «Annulla», «Vedi patch», «Chiedi adozione»,
«Approva adozione», «Scarta». La casella «Consenti a Claude build e test (rischioso)» è spenta di
default e mostra il rischio C3. Le segnalazioni sensibili (I7) e un tripwire scattato («Possibile
manomissione dell'host: adozione bloccata») compaiono in evidenza. Etichette di stato:

| Stato | Etichetta | Spiegazione mostrata |
|---|---|---|
| PendingApproval | In attesa di approvazione | Nulla è stato eseguito. |
| Queued | In coda | Approvato, parte appena il compito precedente finisce. |
| Preparing | Preparazione clone | Copia isolata del repository in corso. |
| Running | In esecuzione | Claude Code lavora nel clone; puoi annullarlo. |
| Collecting | Raccolta risultato | Calcolo della patch. |
| Quarantined | In quarantena | La patch è pronta da rivedere; nulla è stato applicato. |
| PromotionPending | Promozione in attesa | Serve la tua approvazione per preparare l'adozione. |
| Adopted | Patch pronta | Applicala tu con il comando mostrato, poi esegui build e test. |
| Denied / Expired | Negato / Scaduto | Nessuna esecuzione. |
| Failed / TimedOut / Cancelled | Fallito / Tempo scaduto / Annullato | Vedi il codice errore. |
| Discarded | Scartato | Clone e patch rimossi. |

## 7. Errori e stati

| Codice | Stato finale | Causa |
|---|---|---|
| `emergency_stop_active` | Cancelled | stop attivo a submit, all'avvio o durante l'esecuzione |
| `assistant_paused` | Cancelled (task in esecuzione); rifiuto 409 | Pause ha annullato un compito in esecuzione (processi terminati); i compiti in coda restano trattenuti e partono dopo Resume |
| `assistant_not_running` | Cancelled (compiti in coda) | Stop, Offline o Error annullano i compiti in coda |
| `cancelled_by_owner` | Cancelled | `/cancel` |
| `timeout` | TimedOut | `SafeProcessRunner` timeout (106-112) |
| `executable_not_found` | Failed | percorso `claude.exe` configurato assente |
| `cli_binary_untrusted` | Failed | SHA-256/versione diversi da quelli fissati |
| `job_assignment_failed` | Failed | `CreateAndAssign` nullo con `requireJob` |
| `repository_not_self` / `repository_not_allowed` | Failed | §3.4 |
| `clone_failed` / `base_mismatch` | Failed | clone fallito o HEAD ≠ `approvedBaseSha` |
| `hash_changed` | Failed | ricontrollo a `Queued→Preparing` |
| `scan_limit_exceeded` / `scan_failed` | Failed | §3.6: limite raggiunto o eccezione durante la scansione |
| `trusted_git_tampered` / `trusted_git_failed` | Failed | §3.6: config modificato oppure operazione git su trusted fallita |
| `settings_tampered` | Failed | solo se si torna a un file di impostazioni |
| `gitlink_changed` | Failed | §3.6: un gitlink (submodulo) modificato nella patch |
| `host_tamper_suspected` | Quarantined, promozione bloccata | tripwire §4 (C3) |
| `agent_exit_nonzero` / `agent_reported_error` | Failed | codice d'uscita ≠ 0 o `is_error` |
| `agent_output_unparseable` | Failed | JSON assente o troncato (output oltre il limite) |
| `path_escape` / `nested_repository` | Failed | scansione §3.6 |
| `patch_too_large` | Failed | §5 |
| `host_restarted` | Failed | riconciliazione all'avvio (anche da `Queued`) |
| `queue_full` | rifiuto 429 | §5 |
| `invalid_state` | rifiuto 409 | transizione non ammessa |

Ogni transizione scrive l'audit (`coding_task.submit|approve|start|finish|cancel|promote|adopt|discard`)
e pubblica `rz.assistant.coding_task_changed`. Prompt e risultato non entrano nell'audit:
ci vanno solo hash e lunghezze.

## 8. Prove richieste (xUnit, con processo fittizio: nessun `claude` reale, nessun Docker)

Un `FakeCodingAgentProcessExecutor` registra eseguibile, argomenti, ambiente, stdin e cartella di
lavoro, e simula esito, durata e scritture nel clone. Un repository git temporaneo fa da sorgente.

**Approvazione e corse**
1. **Approvazione negata**: deny → `Denied`, executor mai chiamato, nessun clone creato.
2. **Hash cambiato**: commit su `main` dopo il submit → approve 409, anche quando il client manda come
   `current_hash` lo stored (eco); executor mai chiamato. Hash server null → 409.
3. **Doppio approve concorrente** → un solo avvio. **Deny e approve in corsa** → nessuna esecuzione.
   **Cancel e poi approve** → l'approvazione è già risolta, nessuna esecuzione.
4. **Scadenza** delle approvazioni di esecuzione e di promozione → `Expired`, nessuna azione.
5. **Origine non proprietario** sulle route mutanti `/coding-tasks*` → 403.

**Ciclo di vita e arresto**
6. **Timeout** → `TimedOut`, Job terminato, clone ripulito.
7. **Emergency stop**:
   - capability stop durante `Running` → `Cancelled` tramite l'evento `Changed`;
   - `AutonomyMode` EmergencyStop/Paused e `/stop` uccidono un `Running`;
   - stop attivo al submit → rifiuto; stop attivo in coda → il compito non parte mai.
8. **Annullamento** in `Queued` e in `Running`. **Riavvio** con compito `Queued` → `Failed`
   (`host_restarted`), non eseguito.
9. **Assegnazione al Job fallita** (seam simulato) → processo ucciso, `Failed` (`job_assignment_failed`).
10. **Eseguibile mancante** → `executable_not_found`; **hash del binario diverso** → `cli_binary_untrusted`.
11. **Output oltre il limite** → coda limitata, `agent_output_unparseable`; con più oggetti JSON su
    stdout si analizza l'ultimo completo; stderr salvato redatto.

**Raccolta**
12. **Fuga dal percorso**: junction/symlink → `path_escape`; **hard link** → `path_escape`; `.git`
    annidato e varianti `.GIT`, `git~1`, `.git.`, gitfile, `.gitmodules` → `nested_repository`;
    troppe voci → `scan_limit_exceeded`.
13. **Patch troncata o troppo grande** → `patch_too_large`, nessuna patch parziale salvata.
14. **read-tree**: un file ignorato ma tracciato e non modificato non compare nella patch; uno
    cancellato sì.
15. **Config di trusted.git manomesso** (filtro aggiunto prima di `add`) → `trusted_git_tampered`,
    nessun filtro eseguito (il filtro di prova scrive un file marcatore che non deve esistere).
16. **Base sbagliata**: `main` sorgente spostato tra approvazione e clone → il clone è comunque a
    `approvedBaseSha`, e un HEAD diverso dà `base_mismatch`.
17. **Tripwire**: il finto agente scrive in `.git/refs` del sorgente o crea un'approvazione durante
    l'esecuzione → `host_tamper_suspected`, `/promote` rifiutato.
18. **Segnalazioni sensibili**: modifiche a `.claude/settings.json`, `Directory.Build.props`,
    `src/.../Approvals/x.cs` e un hunk binario compaiono in `SensitiveFlags` e nel reason della promozione.

**Promozione e confini**
19. **Nessun merge automatico**: dopo `Adopted` il sorgente ha HEAD, indice e albero identici; nessun
    `git apply/am/merge/push/commit` tra i comandi; il comando di import è solo testo.
20. **Hash della patch**: patch modificata su disco dopo `/promote` → approvazione 409; i byte copiati in
    quarantena sono identici a quelli usati per l'hash.
21. **Ambiente**: presenti USERPROFILE/HOME reali, `NoDefaultCurrentDirectoryInExePath=1`,
    `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL` vuoto. Assenti `ANTHROPIC_API_KEY`,
    `ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN`, APPDATA, LOCALAPPDATA e variabili non in allowlist.
22. **Argomenti**:
    - presenti `--restricted`, `--tools` seguito esattamente da `Read Edit Write Glob Grep Bash`,
      `--permission-mode dontAsk` e `--safe-mode`;
    - assenti `--setting-sources`, `--dangerously-skip-permissions`, `bypassPermissions`, `--bare`
      e il testo del prompt;
    - eseguibile = il `claude.exe` configurato, mai `cmd.exe`;
    - prompt su stdin.
23. **Policy inline**:
    - deny su WebFetch, WebSearch, Agent, PowerShell, `Bash(git push*)`, `Read(~/.claude/**)` e
      sulla radice dati;
    - nessuna regola Bash con `*` finale tra le allow;
    - le regole `dotnet` ci sono solo con `AllowBuildTest = true`, che cambia l'hash.
24. **Pannello**: un prompt/risultato contenente `<script>` viene mostrato come testo (`textContent`);
    `/patch` risponde con `nosniff`.
25. **SafeProcessRunner stdin**: 20 000 caratteri con stdout abbondante → nessuno stallo; `null` =
    comportamento attuale (regressione).
26. **Codex**: `OpenAiCodexAdapter.RunTaskAsync` resta `approved_worktree_runner_not_configured`.

Prove manuali sul PC (non nel gate):
- esecuzione reale con il login normale e `--restricted`;
- lettura del prompt da stdin;
- effetto di `DISABLE_AUTOUPDATER`;
- tool Bash con Git Bash.

## 9. Decisioni del proprietario e rischi accettati

| Decisione | Come la applica il design | Rischio accettato |
|---|---|---|
| 1. Login normale | Solo per questo provider passano USERPROFILE/HOME reali; niente `--bare`; variabili API key rimosse | Claude Code, e ogni processo che lancia, gira come il proprietario e può leggere l'intero profilo, `~/.claude/.credentials.json` compreso |
| 2. Comandi con allowlist | `claude.exe` nativo con `--restricted` + `--tools` esplicito, `dontAsk`, regole Bash esatte, policy inline, sottoagenti negati, mai bypass | Con build/test attivo, il codice MSBuild/test scritto da Claude gira sull'host come il proprietario. Può leggere il bearer token e i segreti DPAPI e auto-approvarsi, scrivere il DB delle approvazioni e `trusted.git`, fare commit nel repository sorgente, esfiltrare credenziali in rete e uscire dal Job via WMI/schtasks/COM. I tripwire rilevano ma non prevengono |
| **Build/test per compito** | Flag `AllowBuildTest` nel payload con hash, **default off**; con on solo `dotnet build --no-restore` e `dotnet test --no-build` | **Da confermare dal proprietario**: la decisione 2 lo prevedeva sempre attivo; questo design lo tiene spento salvo scelta esplicita per singolo compito |
| 3. Nessun test automatico | L'assistente non lancia build/test; l'adozione mostra solo il comando | Una patch che non compila arriva fino al proprietario |
| Docker spesso spento | Git del coordinatore sull'host, solo su `trusted.git` creato a Job vuoto con config verificato | Deviazione da T-061f: serve security review |
| v1 solo patch | Niente bundle o commit-tree | Il proprietario applica la patch a mano con `git apply --index` |

## 10. Domande aperte

1. **Binario nativo**: lo shim `claude.cmd` (v2.1.287) inoltra a
   `%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe`, che si lancia
   direttamente. Il percorso sta in una cartella scrivibile dal proprietario, e quindi da qualsiasi
   processo dello stesso utente: basta l'hash fissato, o si preferisce l'installazione nativa
   ufficiale in un percorso dedicato?
2. **Sandbox nativo di Claude Code su Windows**: esiste ed è utilizzabile con `--restricted`? Se sì,
   sarebbe il primo vero confine per build/test e andrebbe valutato prima di attivare `AllowBuildTest`.
3. **Build/test**: confermi «off di default, attivabile per singolo compito»?
4. **APPDATA/Git Bash**: sul PC servono APPDATA o `CLAUDE_CODE_GIT_BASH_PATH` per far partire il
   tool Bash? Se sì, vanno aggiunti a `CodingAgentTaskEnvironment` con un test dedicato.

## Appendice — follow-up TASK-003b (L1–L3): lavoro che resta davvero

Verificato su `src/Ryzhuk.Assistant.Core/CodingAgents/RepositorySelfInspection.cs`:

- **L1 (non fatto).** `Exists` viene ancora chiamato prima di `IsReparsePoint` in `ReadSmallText` (706),
  `FindInPackedRefs` (664), commondir (633) e gitdir (606). Basta invertire l'ordine:
  `LocalPathGuard.IsReparsePoint` (`Safety/LocalPathGuard.cs:47-55`) restituisce true anche per un
  file inesistente (fail-closed). Prova: una junction al posto di `.git`/packed-refs viene rifiutata
  senza seguirla.
- **L2 (non fatto).** `FindInPackedRefs` (662-699) controlla `FileInfo.Length > MaxPackedRefsChars`
  (56) e il contatore `consumed` esiste già (677-685). Il buco reale: `ReadLine` mette in memoria
  un'intera riga sovradimensionata **prima** del controllo, e il file può crescere tra il controllo
  della lunghezza e la lettura. Va letto in un buffer limitato a cap+1 (rifiuto se si riempie) e
  diviso in righe da quello.
- **L3 (non fatto).** `ReadSafe` (265-290) alloca `MaxFileBytes + 1` per ogni file: va dimensionato
  `min(length, MaxFileBytes) + 1`. `FindTargetFramework` (446-470) rilegge `Directory.Build.props`
  per ogni progetto: va messo in cache per esecuzione. Manca la documentazione sulle unità mappate:
  una nota in `docs/AI-CODING-AGENT-INTEGRATION.md`, sezione self-inspection.

Questi tre punti sono indipendenti dal runner e possono andare in una fetta separata e piccola dello
stesso task, prima del lavoro sul runner.
