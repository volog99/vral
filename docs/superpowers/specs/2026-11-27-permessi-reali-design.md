# PERMREAL1 — Permessi applicati davvero

| Data | Stato | Origine | Si basa su |
|---|---|---|---|
| 2026-11-27 | approvata dal proprietario il 2026-11-27 (rev 3; risposte riferite dal coordinatore BATCH1127) | task PERMREAL1S (BATCH1127, DEC-050) | DEC-041 punto 2, DEC-042 (D6 "mai cancellare"), DEC-005, AUDITFIX1C (GAP-S2), RFC-008 §4-§5 |

Solo spec: nessun codice. Riuso: `docs/process/riuso/PERMREAL1S.md`. Fatti del codice letti su `task/BATCH1127`
(base `46768ef`); le righe sono quelle di quel commit e vanno riconfermate con `scripts/ref.ps1` a inizio slice.

## 1 Obiettivo

Ognuno degli 8 permessi del marcatore `PermissionCatalog.NotYetEnforced`
(`src/Ryzhuk.Assistant.Core/Policy/PermissionCatalog.cs:77-87`) e `governor_manage` ottiene un **punto di controllo
reale** proprio dove l'azione avviene, con test, e solo allora esce dal marcatore. Fino a quel momento il diniego
fail-closed di `PolicyEngine` (passo 0.6, `PolicyEngine.cs:97-102`) resta. Il pannello e la sincronizzazione verso
Ryzhuk OS smettono di mostrare "acceso" un permesso che in realtà è sempre negato.

Regola di onestà: un permesso esce dal marcatore **solo** se esiste un'operazione vera che protegge. Dove
l'operazione non esiste ancora (cancellazione file, browser, governor) il permesso resta nel marcatore e il pannello
dice "non ancora disponibile" (decisione D1).

## 2 Cosa esiste oggi

| Pezzo | Dove | Stato |
|---|---|---|
| Motore delle decisioni | `Policy/PolicyEngine.cs:29` `Decide(PolicyEvaluationRequest)`; passo 0.6 marcatore `:97-102`; emergency_stop `:113` | puro, nessun audit proprio |
| Domanda al motore con la config corrente | `Runtime/AssistantService.cs:896-919` `EvaluateForGate(origin, capability, risk, inScope, …)` (anche "paused") | senza audit: lo scrive il chiamante |
| Gate del Control Plane | `Runtime/ControlPlaneGate.cs:95-147` `ExecuteAsync(GateRequest, performNow)`: zona di fiducia, decisione, snapshot, coda approvazioni, audit allow/deny | usato dagli endpoint di registro |
| Gate degli esecutori | `Executors/ExecutorServiceCollectionExtensions.cs:86-90` `AssistantExecutorPolicyGate` | modello per un sito non-HTTP |
| Gate delle coding task | `CodingAgents/Tasks/CodingTaskGate.cs:74-86` `ICodingTaskGate.ClosedReason()` (stop di emergenza, safe_mode, paused; fail-closed) | non chiede il permesso D8 |
| Fiducia (zone) | `Security/Trust/ZoneDecision.cs:34` (Shadow=1), `ZoneRuleSet.cs:12` (default Shadow), `ControlPlaneGate.cs:157-195` `CheckZone` | Shadow = solo audit `trust.shadow` |
| Stop di emergenza delle capacità | `Capabilities/CapabilityEmergencyStop.cs:7` `IsActive` | ricontrollato nelle missioni |
| Marcatore e test di regola | `Architecture/NotYetEnforcedPermissionSourceRuleTests.cs` (scansione letterali, `governor_manage` esente per nome `:66-69`), `Policy/NotYetEnforcedPermissionTests.cs` | prova = letterale nel sorgente, non correttezza |
| Visibilità "acceso" | `Api/Endpoints/PermissionsEndpoints.cs:20` (GET `/permissions` = config grezza); `Graph/GraphService.cs:183-195` (nodo `permission:*` `idle` se On); `RyzhukOs/PermissionSyncService.cs:185-193` (invia `"on"` a Ryzhuk OS) | mostra "on" anche per gli 8 |

### Dove avviene oggi ciascuna azione

| Permesso | Operazione reale oggi | Controllo oggi |
|---|---|---|
| `repo_read` | contesto repository delle missioni `Missions/MissionContextProvider.cs:31-86` (chiamato da `MissionRunner.cs:234`); auto-ispezione `CodingAgents/RepositorySelfInspection.cs:41` (GET `/self-inspection`, `Api/Endpoints/CodingAgentsEndpoints.cs:22-25`); `git show/log/diff` via `shell.run` (`MissionCommandAllowList.cs:20-23`) | solo "missions" alla creazione; nessuno per passo |
| `git_commit` | `CodingTaskService.cs:732` → `CodingTaskBranchCommitter.cs:64,115,201`; merge `CodingTaskBranchMerger.cs:144,275`; rollback esperimento `:362,458`; `git commit` in missione (`MissionRunner.cs:802` `shell.run`, ammesso da `MissionCommandAllowList.cs:22`) | approvazione del proprietario + `ICodingTaskGate`; in missione solo l'allowlist |
| `memory_read` | `Memory/MemoryService.cs` `List:71`, `ListRecords:87`, `ListArchived:113`, `Status:131`, `ListSnapshots:411`, `History:547`, `GetRecord:569`, `SearchRecordsAsync:595`, `Galaxy:671`, `Versions:699`, `SearchAsync:900`; blocco nel prompt `BuildPromptBlock:856`, `BuildPromptBlockAsync:938` | solo "origine = proprietario" (`Deny` `:1159-1175`) |
| `memory_write` | `Create:150`, `Update:221`, `Promote:283`, `RestoreSnapshot:425`, `RestoreArchived:455`, `Invalidate:525`, `RecordConfirmedProposal:718`, `SummarizeAsync:745`, `LearnFromOwnerMessage:812` | come sopra |
| `memory_delete` | `Archive:345`, `ArchiveConfirmed:384` (DELETE `/working-memory/{id}` archivia: DEC-042 D6) | come sopra |
| `self_improve_experimental` | `SelfImprovement/ExperimentService.cs:84` `Create`, `:129` `StartMeasure` | solo `ICodingTaskGate` |
| `delete_files` | **nessuna** operazione dell'assistente (i tool sono `fs.list/read/write/edit`, `shell.run`: `Registries/ToolRegistry.cs:66`); le `Delete` in Budget/Backup/Profile sono manutenzione interna | — |
| `browser_control` | **nessuna** (nessun codice browser; `Research/SafeWebFetcher.cs` è solo fetch HTTP sotto `network_access`) | — |
| `governor_manage` | **nessuna** chiamata al governor (ricerca nel codice: solo commenti, `Contracts/RyzhukOsAdapterModels.cs:333`); `ryzhuk_os_control` ha scope `ryzhuk_os:*:-governor` | `EffectiveState` lo spegne per ogni origine non proprietario |

`memory_search` e `memory_propose` (memoria condivisa, `MemoryEndpoints.cs`) sono già applicati e restano fuori.

## 3 Riuso

Si riusa solo codice del progetto, nessuna dipendenza nuova (dettaglio in `docs/process/riuso/PERMREAL1S.md`):
i passi di `PolicyEngine.DecideCore` e la configurazione di `AssistantService.EvaluateForGate` (nessun motore nuovo), `AssistantExecutorPolicyGate` (forma di una domanda di policy
iniettata), `ICodingTaskGate`/`gateClosedReason` del merger (punto già ricontrollato subito prima di muovere il ref),
`MemoryService.Deny` (forma dell'audit di rifiuto: azione, origine, correlation, mai il testo), test
`NotYetEnforcedPermissionTests` e la regola sorgente. Dal web solo idee: controllo nel punto di esecuzione e mai solo
nell'interfaccia (OWASP), ricontrollo dopo l'approvazione (OpenAI Agents SDK), fasi audit/warn/enforce (Kubernetes
PSA, Gatekeeper).

## 4 Progetto (rev 3, dopo le revisioni 1 e 2)

### 4.1 Due domande diverse: "chi decide" e "il permesso è acceso?"

La revisione 1 ha mostrato che chiedere `EvaluateForGate` in questi siti è sbagliato: in modalità `supervised`
(default, `AssistantService.cs:158`) ogni origine non proprietario riceve `RequireApproval`
(`PolicyEngine.cs:175-187`), quindi missioni ed esperimenti già approvati verrebbero sempre negati; in `manual` il
proprietario non potrebbe più scrivere memoria; in `sandbox` nessuna lettura. In tutti questi siti **chi decide** è
già stabilito a monte (missione creata dal gate "missions" via `ControlPlaneGate`; coding task e promozioni con
approvazione del proprietario salvata; pannello memoria = sessione del proprietario con controllo "solo
proprietario"). Al sito manca solo la domanda **"questo permesso è acceso e la modalità lo consente?"**.

Quindi una funzione pura nuova nel motore, che riusa i passi esistenti senza duplicarli:
`PolicyEngine.CheckPermissionPrecondition(PolicyEvaluationRequest)` → `PolicyDecision` (Allow o Deny), che condivide con
`DecideCore` i passi 0.5 capability sconosciuta, 0.6 marcatore, 1 permesso spento (con `EffectiveState`),
2 `emergency_stop`, 3/4 `locked`/`safe_mode` (solo G0). Solo nella precondizione si aggiungono: fuori scope
(`InScope=false` → nega), `untrusted_content` → nega; "paused" resta in `AssistantService` come per
`EvaluateForGate`. Queste aggiunte non toccano `DecideCore`. **Non** applica la tabella per origine di manual/supervised/
mission/sandbox (quella resta della decisione a monte). Rifattorizzare `DecideCore` in modo che chiami una funzione
privata comune per i passi condivisi, così non esistono due copie e nessuna decisione di `DecideCore` cambia.

`AssistantService.CheckPermission(origin, capability, risk, inScope)` la chiama con la configurazione corrente
(come `EvaluateForGate`, stesso lock). Il servizio di sito `IPermissionCheck` (file
`src/Ryzhuk.Assistant.Core/Policy/PermissionCheck.cs`) la avvolge: eccezione, capability vuota → nega; ogni
rifiuto scrive `permission.denied` (capability, azione, origine, modalità, motivo, correlation id; **mai** testo,
percorsi, argomenti); audit fallito → resta negato. Nessun parametro "già approvato" settabile dal chiamante.

Verdetto per modalità (permesso acceso, in scope):

| Modalità | G0 (letture) | G1-G2 (scritture, commit, esperimenti) |
|---|---|---|
| manual / supervised / mission / sandbox | consentito | consentito (la decisione a monte resta quella di oggi) |
| locked / safe_mode | consentito | negato |
| emergency_stop / paused | negato | negato |
| permesso off, fuori scope, nel marcatore | negato | negato |

### 4.2 Punti di controllo, uno per permesso

Origine per sito: endpoint HTTP → origine della richiesta (`TryParseOrigin`); missione → `SelfInitiative`
(`MissionRecord`, `MissionStore.cs:10`, non ha un campo origine; la precondizione non dipende dall'origine salvo
`untrusted_content`); coding task, esperimenti, sink interni → `SelfInitiative`. Siccome la precondizione non usa la
tabella per origine, queste scelte non cambiano l'esito con permesso acceso.

| Permesso | Siti di applicazione | Rischio | Test chiave |
|---|---|---|---|
| `repo_read` = "copiare o leggere un repository Ryzhuk nel lavoro dell'assistente" | i **punti di creazione** del clone o worktree: `IsolatedCloneManager.CreateAsync` (`Worktree/IsolatedCloneManager.cs:51`, worktree delle missioni con repository) e `CreateAtCommitAsync` (`:273`, coding task `CodingTaskRunner.cs:287`, misura esperimenti `ExperimentMeasurer.cs:91`); `MissionContextProvider.BuildAsync` (`MissionRunner.cs:234`); **ricontrollo prima di ogni turno della missione**, accanto al controllo dello stop di emergenza (`MissionRunner.cs:163-200`) e prima di ogni chiamata di tool (`:506`), così una missione già creata, in coda, in pausa o riagganciata all'avvio (`AssistantApiHost.cs:232-239`) si ferma quando il proprietario spegne il permesso; GET `/self-inspection` (`CodingAgentsEndpoints.cs:22-25`, 403) | G0 | con off nessun clone/worktree creato (fake), quindi nessun `fs.read/list/search` (`MissionRunner.cs:756-779`) né `git show/log/diff` possibile sul repo; contesto vuoto; endpoint 403; on → invariato |
| `git_commit` | (a) `CodingTaskService.cs:732` prima di `_committer.CommitAsync` e di nuovo subito prima del movimento del ref in `CodingTaskBranchCommitter.cs:200-212`; (b) merge in avanti: nei chiamanti `CodingTaskService.Merge.cs:233` e `ExperimentService.Promotion.cs:307`, componendo la funzione passata a `CompleteAsync` (`_gate.ClosedReason` / `GateReason`) con la precondizione, **non** dentro `GateReason` condiviso; (c) missione: **all'uscita fidata, non nel clone** (il clone è spazio non fidato: l'host non ci esegue git, ADR-114, `CommandBroker.cs:172-175`). L'unica uscita è la consegna in quarantena `IMissionQuarantine.DeliverAsync` (`Quarantine/MissionQuarantine.cs:42`, mostrata al proprietario in `MissionRunner.cs:1046-1062`): dopo il `bundle verify` dell'host e prima del fetch in quarantena, `DeliverAsync` stesso chiama `IPermissionCheck` (nessun flag calcolato prima dal chiamante); con `git_commit` negato legge l'intestazione del bundle verificato e accetta solo se contiene esattamente un ref e il suo id è `BaseSha`; ogni altro caso (ref mancante, tag, più ref) si rifiuta (nessun commit nuovo esce), con audit e motivo in missione. Nessun filtro argv in `MissionRunner` (`MissionCommandAllowList` non ha chiamanti vivi, `MissionRunner.cs:852-860`); un eventuale filtro va nel `CommandBroker` | G2 | ref invariato dopo rifiuto; un commit creato nel clone in qualunque modo (anche via `python`/`make`) non esce dalla consegna; rollback (`CompleteRevertAsync`) non bloccato (D5) ma ancora fermato da emergency stop |
| `memory_read` | `MemoryService`: tutte le letture, **compreso `List:71`** (oggi senza `Deny`); `BuildPromptBlock:856` / `BuildPromptBlockAsync:938` → blocco vuoto | G0 | test per ogni metodo pubblico di lettura; prompt senza memoria; audit senza testo |
| `memory_write` | `MemoryService` scritture (`Create:150`, `Update:221`, `Promote:283`, `RestoreSnapshot:425`, `RestoreArchived:455`, `Invalidate:525`, `RecordConfirmedProposal:718`, `SummarizeAsync:745`, `LearnFromOwnerMessage:812`) **e i sink che oggi scrivono diretti nello store**: `OwnerRequests/MemoryStoreRequestSink.cs:11`, `OpportunityExperiments/ExperimentAdapters.cs:39` → passano da un metodo di `MemoryService` | G1 | DB invariato dopo rifiuto; test architetturale: ogni metodo pubblico di `MemoryStore` (scritture **e** letture: `Insert`, `Archive`, `Restore*`, `Get*`, `List*`, `Search*`) chiamato solo da `MemoryService` o da un elenco chiuso e motivato (es. `MemoryRanker`, retention) |
| `memory_delete` | `Archive:345`, `ArchiveConfirmed:384` (archiviare = "cancellare", DEC-042 D6) | G2 | nessun archivio e nessuno snapshot creato se negato |
| `self_improve_experimental` | `ExperimentService.Create:84`, `StartMeasure:129`, dopo `_gate.ClosedReason()`, e di nuovo subito prima del clone che la misura crea in background (`ExperimentMeasurer.cs:91`); nuovo `ExperimentErrors.PermissionDenied` | G2 | off → nessun clone; promozione resta `self_improve_stable` |
| `delete_files`, `browser_control`, `governor_manage` | nessuna operazione oggi: restano o entrano nel marcatore (D1, D2) | — | regola sorgente |

Copertura completa (lezione della revisione: «controllo su un ingresso mentre altri scrittori o lettori dello stesso
deposito lo aggirano»): ogni slice aggiunge un test architetturale che elenca i chiamanti dei metodi dello store o
dell'operazione protetta (scansione sorgente, come `ProcessStartSourceRuleTests`) e fallisce su un chiamante nuovo
non passato dal controllo.

Scope: `IPermissionCheck` riceve `inScope` dal sito. Oggi non esiste un concetto di record "locked" né di ramo
protetto nel codice: `memory_delete` (`*:-locked`) e `git_commit` (`…:unprotected_branches`) passano `inScope: true`
e la spec lo dichiara (D7); `repo_read` è in scope solo per i repository registrati (`repositoryId` noto).

### 4.3 Visibilità (pannello e Ryzhuk OS)

- `GET /permissions`: risposta costruita con un DTO di lettura che aggiunge `enforced` ed `effective_state`
  (`on` | `off` | `not_enforced`); `PermissionEntry` (input della PATCH) non cambia.
- `GraphService.cs:191`: un nome nel marcatore ha stato `blocked`, etichetta "non ancora disponibile".
- `PermissionSyncService.cs:192`: verso Ryzhuk OS un nome nel marcatore parte `"off"`.
- La PATCH resta permessa; la risposta dice "salvato, non ancora applicato".

### 4.4 Modalità di fiducia Shadow / Enforce

La zona si valuta solo in `ControlPlaneGate.CheckZone` (`:157-195`); i nuovi siti chiedono la precondizione del
permesso D8, sempre applicata. In Shadow la zona continua a scrivere solo `trust.shadow`.

## 5 Slice (≤300 righe di diff ciascuna, dal rischio più basso)

| ID | Slice | Fatto quando (Given/When/Then) | Revisore |
|---|---|---|---|
| PERMREAL1A | Visibilità (DTO di lettura, grafo, sync) + `governor_manage` nel marcatore, esenzione per nome tolta | Dato un nome nel marcatore, quando leggo GET `/permissions`, grafo e payload di sync, allora vedo `not_enforced` / `blocked` / `"off"`; dato `governor_manage`, quando chiunque lo usa, allora nega con audit; regola sorgente verde senza esenzioni | `revisore-sicurezza` |
| PERMREAL1B | `CheckPermissionPrecondition` (rifattorizzazione di `DecideCore`, nessun cambio di decisione) + `IPermissionCheck` | Dati i test esistenti di `PolicyEngine`, quando rifattorizzo, allora tutti verdi; data la tabella §4.1, quando chiedo la precondizione per ogni modalità × G0/G2 × on/off/marcatore × paused, allora l'esito è quello della tabella; dato un errore o capability vuota, allora nega | `revisore-sicurezza` |
| PERMREAL1C | `repo_read` (creazione clone/worktree, contesto, `/self-inspection`) | Dato off, quando parte una missione con repository, una coding task o una misura, allora nessun clone, motivo visibile, audit; dato una missione già in corso, quando il proprietario spegne `repo_read`, allora il turno successivo non parte (missione ferma con motivo); dato on e modalità supervised, allora invariato | `revisore-sicurezza` |
| PERMREAL1D | `memory_read` (tutte le letture, `List` compreso, prompt) | Dato off, quando chiamo ogni metodo pubblico di lettura o la chat costruisce il prompt, allora nessun record e nessun testo; dato on in manual/supervised/sandbox, allora invariato | `revisore-sicurezza` |
| PERMREAL1E | `memory_write` + `memory_delete` + sink instradati in `MemoryService` + test architetturale sullo store | Dato write off, quando creo/modifico/imparo o un sink scrive, allora DB invariato; dato write off e due turni di chat nella stessa conversazione, allora l'avviso D6 compare una sola volta (al primo) e l'audit due volte; in una conversazione nuova l'avviso ricompare una volta; dato delete off, quando archivio, allora nessun archivio né snapshot; dato un nuovo chiamante di `MemoryStore.Insert` fuori da `MemoryService`, allora il test architetturale fallisce | `revisore-sicurezza` |
| PERMREAL1F | `git_commit` (coding task con ricontrollo prima del ref, merge in avanti nei chiamanti, confronto ref in missione) | Dato off, quando una coding task approvata fa commit o merge, allora ref invariato; quando una missione consegna un ramo con commit nuovi, allora la consegna è rifiutata prima del fetch in quarantena; quando il proprietario chiede un rollback, allora procede (D5) salvo emergency stop | `revisore-sicurezza` |
| PERMREAL1G | `self_improve_experimental` | Dato off, quando creo o misuro, allora nessun clone ed errore `permission_denied`; promozione invariata | `revisore-sicurezza` |
| (dopo) | `delete_files`, `browser_control`, `governor_manage` | escono dal marcatore con la task che crea l'operazione (D1, D2) | — |

Ogni slice: test rossi prima (uno per criterio), il nome esce dal marcatore nello stesso commit, gate
`scripts/verify.ps1 -Stage fast` + classi Slow toccate, revisione indipendente (DEC-005). Con permesso acceso il
comportamento non cambia in nessuna modalità salvo locked/safe_mode/emergency_stop (D4).

## 6 Decisioni del proprietario

Approvate il 2026-11-27: D1, D2, D3, D4, D5 («l'annulla passa»), D7 come proposte; D6 con la scelta del proprietario.


| # | Domanda | Proposta |
|---|---|---|
| D1 | `delete_files` e `browser_control` non hanno nessuna operazione: costruirla ora o lasciarli "non ancora disponibili"? | Lasciarli nel marcatore; il controllo nasce con la task che crea lo strumento (cancellazione solo verso cestino, catalogo `:31`) |
| D2 | `governor_manage` non ha chiamanti: va nel marcatore? | Sì, l'esenzione per nome sparisce; nessun effetto pratico oggi |
| D3 | I siti controllano solo "permesso acceso + modalità", non "chi decide" | Sì (§4.1): chi decide resta la decisione a monte di oggi; nessuna nuova coda di approvazioni |
| D4 | In locked/safe_mode il proprietario non scrive più memoria e non fa commit; in emergency_stop e in paused non legge nemmeno la memoria nel pannello (oggi può) | Accettare: è il significato delle modalità; le letture restano in locked/safe_mode |
| D5 | Il rollback approvato usa un commit: con `git_commit` spento si blocca? | No: un "annulla" approvato non si blocca mai per il permesso; resta fermato da emergency stop; audit dichiarato |
| D6 | Apprendimento automatico dalla chat con `memory_write` spento | **Deciso dal proprietario (2026-11-27), diverso dalla proposta:** l'apprendimento si ferma; l'assistente lo dice al proprietario **una sola volta per conversazione** (`conversationId` di `LearnFromOwnerMessage`), in italiano semplice: «Non sto imparando da questa conversazione perché il permesso “Scrivere in memoria” è spento. Puoi riaccenderlo in Permessi.»; mai a ogni turno; l'audit `permission.denied` resta uno per turno. Se il permesso viene riacceso e poi rispento nella stessa conversazione, l'avviso non si ripete |
| D7 | Scope `*:-locked` e `unprotected_branches` non hanno un concetto nel codice | Per ora `inScope: true` dichiarato; i concetti arrivano con task proprie |

## 7 Casi limite

- **Campo vuoto**: capability vuota → nega in `IPermissionCheck` (il motore salta 0.5/0.6 su vuoto). Id memoria vuoto
  → errore di validazione esistente, nessuna chiamata.
- **Origine sconosciuta**: `TryParseOrigin` risponde già 400; `untrusted_content` → precondizione nega.
- **Emergency stop** durante un'operazione lunga: ricontrollo subito prima dell'effetto (prima del ref nel committer,
  funzione passata a `CompleteAsync`, controllo alla consegna della missione).
- **Toggle cambiato fra controllo ed effetto**: ricontrollo immediatamente prima del ref o della scrittura.
- **paused** → nega (§4.1).
- **Sandbox mode**: la precondizione non nega (la decisione a monte resta `SandboxOnly` dove si applica oggi).
- **Shadow vs Enforce**: nessun effetto (§4.4).
- **Audit che fallisce** sul rifiuto → resta negato.
- **Commit fuori argv** (interprete, `make`): non conta come nasce, conta l'uscita: la consegna lo rifiuta (F).
- **Nuovo chiamante** dello store o dell'operazione che salta il controllo → test architetturale rosso.

## 8 Mai

- Mai togliere un nome dal marcatore senza un test che fallisce col controllo rimosso.
- Mai un controllo solo nel pannello o nel prompt: sempre nel punto di esecuzione del backend.
- Mai testo di memoria, percorsi o argomenti negli audit di rifiuto.
- Mai una scorciatoia "proprietario = sempre consentito" fuori dal Control Plane, mai un flag "già approvato" passato dal chiamante.
- Mai una dipendenza nuova per questo lavoro.

## 9 Fonti (sintesi)

R1 OWASP Authorization Cheat Sheet (negare per default, controllo a ogni richiesta, audit). R2 OWASP LLM06:2025
Excessive Agency (mediazione completa a valle, mai lasciare la decisione al modello). R4 documentazione permessi di
Claude Code (regole applicate dall'host, deny prima di allow). R5 OpenAI Agents SDK guardrails (controllo subito
prima dell'esecuzione e ricontrollo dopo l'approvazione). R7 Semantic Kernel function invocation filter (un solo
punto di passaggio; attenzione ai percorsi che lo aggirano). R8 Kubernetes Pod Security Admission e R9 Gatekeeper
(modi audit/warn/enforce). R10 CWE-367 TOCTOU. URL e licenze in `docs/process/riuso/PERMREAL1S.md`.
