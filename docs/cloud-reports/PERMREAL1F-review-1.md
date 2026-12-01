# PERMREAL1F - revisione di sicurezza 1 (revisore-sicurezza)

Verdict: REQUEST_CHANGES
Head: 6fefefd

Ambito: `1a7bd4a..6fefefd` (src + tests). Spec permessi-reali: 4.1, 4.2 riga git_commit, 5, 6 D5/D7, 7, 8. Regole: `.claude/rules/security.md`.

## Bloccanti

1. [medio] Percorso host nell'audit di rifiuto della consegna - `src/Ryzhuk.Assistant.Core/Quarantine/MissionQuarantine.cs:209`.
   Scenario: con `git_commit` spento una missione consegna un ramo con commit nuovi (anche creati da uno script nel clone). Il rifiuto scrive
   `quarantine.git_commit_refused` con `detail = {"bundleHostPath":"<data root>/missions/<id>/bundle/<id>.bundle", ...}`: percorso assoluto della
   data dir (su Windows contiene il nome dell'account del proprietario) dentro un audit di RIFIUTO. Viola spec 8 ("Mai testo di memoria, percorsi o
   argomenti negli audit di rifiuto"), 4.1 (rifiuto: "mai testo, percorsi, argomenti") e il punto (d) del brief. Nessun test lo intercetta:
   `GitCommitPermissionTests.cs:290` controlla solo che il record esista.
   Fix: togliere `bundleHostPath` dal `detail` (restano `headsStarted`, `headsExitCode`; missione e repository sono gia' in `actor`/`nodeId`) e
   aggiungere al Theory `Mission_delivery_with_new_commits_refused_before_fetch_when_git_commit_off` un'asserzione che il `detail` del record
   `quarantine.git_commit_refused` non contiene `_root` ne' il nome del file bundle.

## Opzionali

2. [basso] Regola IL a granularita' di tipo - `tests/Ryzhuk.Assistant.Tests/Architecture/GitCommitIlRuleTests.cs:22` (allow-list per tipo) e
   l'asserzione "il tipo referenzia GitCommitGate" (per tipo, non per metodo). Riportare `CodingTaskService.Merge.cs:234` a `_gate.ClosedReason`
   lascia verdi entrambi i test IL (CodingTaskService referenzia ancora il gate nel percorso di promozione); lo prende solo il test di comportamento
   `CodingTaskMergeTests.Forward_merge_leaves_target_unchanged_when_git_commit_off`. Spec 7 chiede rosso architetturale per un nuovo chiamante che
   salta il controllo: allow-list per metodo (macchina a stati -> metodo async) oppure follow-up dichiarato.

## Verificato e sano

- (a) Commit coding task: controllo prima di `CommitAsync` (`CodingTaskService.cs:737-742`, Revert con `ErrorCode = git_commit_denied` visibile);
  ricontrollo obbligatorio (`Func<string?>` non nullo) subito prima dell'update-ref (`CodingTaskBranchCommitter.cs:213-216`; gate che lancia ->
  `git_commit_denied`, `ClosedReason` 253-263). Nessun altro movimento in avanti di ref nel repository sorgente: `DeleteRefAsync`/`DeleteBranchAsync`
  sono solo cancellazioni condizionate dell'annullamento. Audit `permission.denied` scritto da `PermissionCheck` (audit fallito -> resta negato).
- (b) Merge in avanti composto nei chiamanti (`CodingTaskService.Merge.cs:234,269-270`; `ExperimentService.Promotion.cs:308-310`), `GateReason`
  condiviso intatto (676). `CompleteRevertAsync` riceve solo `GateReason` (466-467): D5 rispettato, emergency stop controllato a 447 e prima del ref;
  audit D5 dichiarato (`git_commit_not_required_d5`). `PrepareAsync` e' sola lettura. Gli altri spostamenti di ref (CodingTaskTrustedGit su bare
  scratch, IsolatedCloneManager e ExperimentMeasurer sui cloni) non toccano il repository del proprietario.
- (c) `DeliverAsync`: il controllo e' chiamato da `DeliverAsync` stesso dopo il bundle verify e prima del fetch (nessun flag dal chiamante);
  list-heads via `SafeProcessRunner` con array di argomenti, `GitHardening`, timeout 60 s, cap di output. Parser rigoroso: una sola riga esatta
  `<BaseSha> refs/heads/<branch>`, hex minuscolo 40/64; tag, HEAD, peeled `^{}`, piu' ref, riga vuota, NUL, campo extra, id corto, input lungo
  rifiutati (13 casi testati); il lettore a coda da 1M caratteri non puo' ridurre un output a piu' righe a una sola riga. Bundle con unico ref =
  BaseSha ma oggetti in piu': il fetch li indicizza nel bare di quarantena come oggetti irraggiungibili, il diff base..ramo e' vuoto, il comando di
  import del proprietario trasferisce solo oggetti raggiungibili dal ref; inerti, nessun bypass. Consegna fallita/timeout di list-heads -> rifiuto.
- (d) `GitCommitGate`: G2, SelfInitiative, `inScope: true` (D7), fail closed su eccezione e su `IPermissionCheck` nullo (eccezione catturata);
  tabella delle modalita' testata col motore di produzione (locked, safe_mode, paused, emergency_stop negano; supervised consente); frase "spento"
  fissata; `git_commit` tolto dal marcatore e regola del marcatore verde; regola IL riusa `ProductionAssemblies/TypesOf/Owner/MethodTokens` di
  `MemoryStoreIlRuleTests` su tutti gli assembly di src, metodi giusti (CommitAsync del committer, CompleteAsync del merger; revert escluso per D5).
- (e) Test esistenti: solo cambio del nome marcato a `self_improve_experimental`, gate `static () => null` nei test del committer, classi `partial`,
  `git_commit_denied` nella lista dei codici solo-esito: nessuna asserzione indebolita. DI: costruttori pubblici con `IPermissionCheck` obbligatorio.

## Checklist del brief

- Default di produzione: ok (`Git_commit_follows_mode_table`, `Git_commit_on_changes_nothing` con `AddRyzhukAssistantCore`).
- Segreti assenti: n/a (nessun segreto); percorsi nell'audit di rifiuto: NON ok, finding 1.
- Failure path nega + audit: ok (`permission.denied`, `coding_task.promote`, `merge_blocked`, `quarantine.git_commit_refused`); audit fallito coperto da `PermissionCheck.WriteDenied`.
- Cancellazione/concorrenza: toggle tra controllo ed effetto ok (`Recheck_before_ref_move_stops_a_commit_turned_off_meanwhile`); altro n/a.
- Input strano: ok (`Bundle_heads_are_accepted_only_for_exactly_the_branch_at_the_base`).
- Audit filtrati per azione: ok.
- Rosso prima: ok secondo il rapporto (criterio 3 e' una guardia, provata per mutazione).
- Filtro senza test, guard-git (config, argomenti a runtime, cwd): n/a.

Classe da valutare per RECURRING-FINDINGS: percorso host nel `detail` di un audit di rifiuto aggiunto accanto a record di evidenza che lo contengono gia' (spec 8).
