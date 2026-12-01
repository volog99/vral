# Next task — TASK-021: proposta modelli per ruolo (Fase 6)

**Repository:** `RyzhukAI/RyzhukAssistant`  
**Lavoro attivo locale:** Fase 4 in corso. Fase 4: TASK-017 unito a main (gate 3762/0/0), TASK-018 unito a main (gate 4091/0/0), TASK-019a/b/c uniti a main (019c gate 3978/0/0), TASK-020 unito a main, TASK-022a unito a main (gate 4124/0/0). TASK-021 attivo; prossimo TASK-022b.
**Required branch:** `main`  
**Purpose:** Single starting point after changing AI provider, model, editor, session, or requirements.

## Fase 2 — TASK-008: percorsi consentiti/vietati applicati alla patch (implementato sul branch task/008-patch-paths, unito a main)

- `POST /coding-tasks` accetta `allowed_paths` / `forbidden_paths` (opzionali, snake_case, stessa grammatica di TASK-007; non validi: 400 `paths_invalid` senza eco del valore). Le liste sono salvate (colonne nullable, i record vecchi si caricano) ed entrano nell'hash di approvazione solo se presenti (l'hash senza liste è invariato).
- Il confronto è su segmenti normalizzati (`CodingTaskPathScope`): ancorato alla radice, `*`/`?` dentro un segmento, `**` zero o più segmenti, un pattern copre anche tutto ciò che sta sotto (nei consentiti, un ultimo segmento con `*`/`?` deve coprire l'intero percorso); segmenti alias 8.3 (`NOME~1`) rifiutati; vietato vince su consentito; lista consentita vuota = nulla è consentito; nessuna lista = nessun controllo.
- La lista file della patch include entrambi i lati di rinomine ed eliminazioni (git `--no-renames`). Le violazioni (`path_not_allowed` / `path_forbidden`, max ~50 + conteggio) sono finding OwnerReview: patch conservata, `PromotionBlocked` sempre vero, `RequestPromotion` → 409 `promotion_blocked`; l'audit `finish` elenca solo percorsi relativi al repo.
- Fuori ambito: esecuzione di required_checks (TASK-009), development.result (TASK-010), commit/merge (011).

## Fase 2 — TASK-009: required_checks eseguiti nel clone, solo in container (implementato sul branch task/009-required-checks, unito a main)

- Regola: il clone contiene codice non fidato dell'agente, quindi un check gira SOLO tramite una voce dell'allowlist con `sandbox:"container"` (immagine fissata per digest, percorso container del Command Broker esistente), senza `network:"install"` e con argomenti letterali. Mai sull'host: se il runtime container manca il check è `unavailable`.
- Allowlist: campo opzionale `id` sulle voci dei comandi (assistant-local, in attesa del registry del sito; stessa grammatica degli id di check di TASK-007, unico per repository; schemaVersion invariata).
- `POST /coding-tasks` accetta `required_checks` (array di id, opzionale). Ogni id deve risolvere: 400 `required_checks_invalid` (grammatica/duplicati), `check_unknown`, `check_not_sandboxed` (voce host o rete install), `check_not_literal` (argomento segnaposto); nessuna eco del valore. Salvati (colonna nullable) ed entrano nell'hash di approvazione (null e `[]` distinti; senza check l'hash è invariato).
- Esecuzione: dopo patch e path scope, in sequenza, nel clone (validato sotto la radice dei task, senza link); timeout della voce (default 600 s, max 3600), annullo e arresto di emergenza uccidono il container; la voce è risolta di nuovo al momento dell'esecuzione (assente o non più sandboxed: `denied`).
- Risultato per check (`checks` nel dettaglio del task): `check_id`, `status` (`passed` / `failed` / `timed_out` / `denied` / `unavailable` / `cancelled`), `exit_code`, `duration_ms`, `output_tail` (redatto, max 4000; `[output withheld]` se la redazione è incompleta), `failure` (`check_failed` / `check_timeout` / `check_denied` / `check_unavailable`). Un check non superato = finding OwnerReview `check_not_passed:<id>`: patch conservata, `PromotionBlocked`. Un incidente di sicurezza del broker è un hard stop come i tripwire. L'audit `finish` riporta solo id/stato/exit/durata.
- Fuori ambito: `development.result` (TASK-010), commit/merge (011), UI pannello.

## Fase 2 — TASK-010: `ryzhuk.development.result` 1.1 per ogni coding task (implementato sul branch task/010-dev-result, unito a main)

- `CodingTaskResultBuilder.Build(task)` (puro, solo dati già salvati) produce il documento; `GET /coding-tasks/{id}` aggiunge `result` e `contract_status`, l'elenco solo `contract_status`. I valori di `status` non cambiano. Nessun nuovo endpoint.
- Mappa: pending_approval/queued/preparing/running/collecting → nessun risultato; quarantined e promotion_pending → `awaiting_approval` (anche con promozione bloccata: il riepilogo dice perché); adopted → `completed`; discarded/denied/expired/cancelled → `cancelled`; failed/timed_out → `failed` con failure strutturata (`task_timeout`; il codice salvato se rispetta la grammatica, altrimenti `task_failed`; un check fallito riusa la failure di TASK-009). `work_order_id` = id del WorkOrder collegato (TASK-012), altrimenti id del coding task.
- Evidenza ricalcolabile da chi legge l'API: `diff` = SHA-256 dei byte esatti di `/patch`; `test` per check = SHA-256 UTF-8 di `output_tail`; `log` findings = SHA-256 UTF-8 della forma canonica di `tripwire_findings` (voci separate da virgola, trim, senza duplicati, ordine ordinale, unite con `\n`). `files_touched` = file della patch con percorso sicuro (colonna nuova `patch_files_json`, scritta una volta con lo sha della patch; i task precedenti non hanno elenco).
- Pannello: esito in italiano, tabella check (id, stato, durata), motivi di blocco (path fuori ambito, check non superato, tripwire) e motivo del fallimento, solo `textContent`.
- Fuori ambito: commit/merge (011), collegamento WorkOrder (012).

## Fase 3 — TASK-014: traffico degli agenti esterni nel log eventi (implementato sul branch task/014-agent-events, unito a main)

- Eventi `coding_agent.started` (prima del lancio) e `coding_agent.completed` (esito finale solo se lanciato) nel log eventi interno. Visibilità: Owner. Rischio: basso. Correlazione = task id.
- Allow-listed fields: `task_id`, `agent`, `sender` ("ryzhuk.assistant"), `recipient`, `outcome` (succeeded|failed|timed_out|cancelled|parse_failed), `exit_code`, `input_tokens`, `output_tokens`, `num_turns`, `cost_usd`, `duration_ms`, `denied_tools` (array di {tool, count}, da `permission_denials[].tool_name`; regex + redactor check, altrimenti "other"; cap 20). Mai prompt, output, stderr, path.
- Filtro: `GET /events/history?type=coding_agent.*&correlation_id=<task>`. Gate 3335/0/0; security review MEDIUM (secret-shaped tool names) + LOW fixed, APPROVE.

## Fase 4 — TASK-018: promozione e rollback di un esperimento (implementato sul branch task/018-promote, non ancora unito)

- `POST /v1/assistant/experiments/{id}/promote` {`target_branch`} e `POST .../rollback`: solo `owner_command`, bloccati dall'arresto di emergenza. Rispondono 202 con `approval_id` solo dopo aver calcolato il merge/revert in locale (plumbing di `CodingTaskBranchMerger`: nessun checkout, nessun push, l'albero di lavoro dell'owner non si tocca). Codici: 409 `experiment_transition_invalid` (promote solo da `measured`, rollback solo da `promoted`), `experiment_not_eligible` (verdetto non idoneo: nessun override), `experiment_busy`, `merge_target_checked_out`, `merge_source_moved`, `merge_driver_configured`, `merge_conflict` / `rollback_conflict` (con `conflict_paths`, max 50, nessuna approvazione); 400 `merge_target_invalid` (anche `rz/*`).
- Approvazioni separate e strict: `experiment.promote` (risorsa `experiment_promote:<id>`, hash su esperimento, commit candidato, SHA-256 del verdetto, target, SHA del target, tree) e `experiment.rollback` (hash su esperimento, commit promosso, target, head, tree del revert). Il motivo dichiara che il verdetto è solo consultivo (`benchmarks_trust: candidate_tree`).
- All'approvazione (at-most-once) si riverifica tutto (stato, hash, verdetto idoneo, candidato e target non mossi, stesso tree), si ricontrolla l'arresto di emergenza subito prima del CAS `update-ref`, poi `measured→promoted` (`promoted_commit`, `target_branch`). Ogni fallimento: `promotion_state=promote_failed|rollback_failed` + codice fisso, lo stato dell'esperimento non cambia, nessun ref si muove; eccezione PRIMA dello spostamento del ref = `promote_failed`; se il ref si è già mosso e lo store non riesce a registrarlo (un retry) lo stato è `promote_unrecorded`|`rollback_unrecorded` (commit conservato, audit, 409 su ogni nuova richiesta; mai `*_failed`). Recupero manuale: lo stato `*_unrecorded` è sticky e non si cancella via API; l'owner ispeziona l'audit `experiment.promote_unrecorded|rollback_unrecorded` (contiene il commit) e il ref del branch target, il recupero è manuale o un task successivo. Deny/scadenza: torna a `none` (`promote_denied|promote_expired`), l'esperimento resta `measured`. All'avvio le approvazioni pendenti si riallineano (fail closed; claim interrotto: si legge il ref del target — commit atteso (parents e tree approvati) = registrato come promosso/annullato; ref ancora alla pre-immagine = `*_failed` + `experiment_interrupted`; altro = `*_unrecorded`).
- Rollback = UN nuovo commit di revert sopra la testa corrente del target (`merge-tree --write-tree --merge-base=M H M^1`: se H==M l'albero è quello di M^1; i commit successivi restano), padre H, messaggio `Revert experiment <id> (promoted <M12>)`, `update-ref` CAS; mai reset, mai force, mai riscrittura della storia. `rolled_back` è finale.
- Store: colonne `promotion_state`, `promotion_approval_id`, `target_branch`, `promotion_target_sha`, `promotion_tree_id`, `promoted_commit`, `rollback_commit`, `promotion_error_code`; l'evento `rz.assistant.experiment_changed` e il DTO le espongono; audit `experiment.promote_requested|promote_approved|promoted|promote_failed|promote_unrecorded|rollback_requested|rollback_approved|rolled_back|rollback_failed|rollback_unrecorded` (solo id e codici).
- Fuori ambito: UI del pannello, sonde di sicurezza sull'albero base fidato, qualsiasi push.

## Fase 3 — TASK-016: Failure Memory lato Assistant (implementato sul branch task/016-failure-memory, unito a main)

- Tabella `failure_memory`: una riga per repository_id + code; repeat → attempts++, status "recurring"; message redacted, single line, ≤500 chars, fail closed "[redacted]". Retention: 180 days / 10000 rows, applicata at write.
- `GET /v1/assistant/failures?q&repository_id&code&status&limit` (owner command origin only, limit 1–200 default 50, 400 without echo).
- New coding task snapshots: up to 5 prior failures dello stesso repository (esclusi host_restarted, queue_full) → `prior_failures` in DTO e pannello ("Fallimenti precedenti in questo repository"). Non iniettati nel prompt; approval hash unchanged.
- Store errors → audit `coding_task.failure_memory_error`. Code review APPROVE. Gate 3415/0/0, smoke-panel 82/82.

## Fase 3 — TASK-015: vista grafo nel pannello /assistant (completato 2026-10-15)

- Grafo da `GET /graph` renderizzato in SVG nativo (solo `createElementNS` e `textContent`, CSP non modificata).
- Layout concentrico deterministico per tipo di nodo, cap 150 nodi / 400 spigoli; oltre il limite "+N non mostrati" contato.
- Mock: spigoli tratteggiati e contati visibilmente.
- Classi di stato: ok (online/idle/running), warn (starting/waiting_approval/blocked/degraded), error (error/failed), unknown (offline incluso).
- Interazione: click o Enter su nodo → riquadro dettagli; fallback lista nodi.
- Aggiornamento live: fetch-SSE da `/graph/events` con debounce 1s e max-wait 5s; backoff esponenziale 2-30s.
- Mobile: etichette nascoste su grafi grandi.
- Dove trovare: sezione "Grafo" in /assistant.
- Cosa è mock: gli spigoli di esempio non riflettono il traffico reale (ancora in fase di pianificazione).
- AS-3: proprietario controlla nel browser con Chrome il funzionamento.

## Fase 4 — TASK-017: Self-Improvement Lab esperimenti e misure (completato 2026-10-15)

- **Come creare un esperimento:** `POST /v1/assistant/experiments {coding_task_id}` (solo proprietario). Il task deve essere Adopted, sul repository dell'assistente stesso, con branch = branch rz/ del task. Rifiuti: task non trovato, non nel repo assistente, non pronto, già esiste.
- **Come misurare un esperimento:** `POST /experiments/{id}/measure` (202, single-flight, emergency gated). Esecuzione: required_checks eseguiti sandboxed su clone fresco della commit base e della commit candidata; benchmark da self-assessment check configurato, solo se il check è passato.
- **Verdetto:** promotion_eligible solo se tutti i check passano, nessuna regressione, ogni benchmark di sicurezza presente e Pass (mai media). benchmarks_trust è sempre "candidate_tree"; reason è sempre "owner_review_required".
- **Sicurezza:** security_harness_modified se il candidato tocca Benchmarks/, SelfImprovement/, tests/, o file di progetto (*.csproj, *.sln, props/targets, global.json, NuGet.config, .editorconfig, ecc.). harness_diff_unavailable fallisce chiuso.
- **Importante:** il verdetto è sempre advisory. L'approvazione del proprietario è obbligatoria per promozione (TASK-018). Non c'è promozione automatica.

## Fase 0 — stabilizzazione (completata 2026-10-13)

- Build Release verde, main locale allineato a origin/main 50a40c4 (8a6b532, ce87e7d).
- Test isolati dalla cartella missioni del proprietario (a5f7ed2); gate `scripts/verify.ps1`: 658 pass, 0 fail, 29 skip su 687 — **verificato**.
- Pannello `/assistant`: SSE con header immediati e iscrizione prima degli header; layout desktop 1366px e mobile 390px senza scroll orizzontale né errori console — **verificato** con Chrome headless su dati temporanei (1d15667, e03cb52). Punti 1–2 di TASK-005 quindi soddisfatti.
- CI Android: rimosso il pacchetto obsoleto `tools` (501bc5e) — **non verificato** su GitHub (nessun push).
- Hook di sviluppo che blocca l'host senza `RYZHUK_ASSISTANT_DATA` temporanea (def123d). Dettagli in DEC-013.

---

## Ripartenza — prossimo passo: TASK-003c (completamento e security review)

- **TASK-003a completato (f279180):** risoluzione sicura delle CLI su Windows (.exe/.cmd/.bat, cmd.exe con argomenti fissi, niente UNC), schema reale di `claude auth status --json` senza dati personali. Gate 740 pass / 0 fail / 29 skip su 769; review di sicurezza approvata.
- **Prova reale sul PC (2026-10-13), verificata:** host su dati temporanei, `GET /v1/assistant/coding-agents` → Claude Code disponibile, `2.1.287 (Claude Code)`, auth `claude.ai`, provider `firstParty`, abbonamento `max`; Codex `executable_not_found` (non installato). Nessun dato personale nella risposta.
- **Nota:** nel JSON `provider`/`availability` escono come numeri (0/1): valutare la serializzazione come stringhe.
- **TASK-003b completato:** M1 `StandardInput.Close()` ora dopo l'assegnazione al job object; M2 `ExtraEnvironment` immutabile (FrozenDictionary); M3 test (EOF su stdin, ambiente broker/missione senza `NoDefaultCurrentDirectoryInExePath`, immutabilita'). Autoispezione read-only del repository (passo 8): `GET /v1/assistant/self-inspection`, stato come stringa (`ok`, `source_root_not_found`, `source_root_invalid`, `timeout`, `error`), solo percorsi relativi, SHA-256 dei file di istruzioni, git letto dai file `.git` senza processi. Radice sorgenti: `RYZHUK_ASSISTANT_SOURCE_ROOT` oppure ricerca verso l'alto di `AGENTS.md` + `*.sln`. Gate 810 pass / 0 fail / 29 skip su 839 (baseline 740/0/29 su 769); review di sicurezza indipendente approvata con minori non-bloccanti, tutte le segnalazioni risolte e verificate.
- [x] Passo 8 completato (self-inspection read-only deterministica, nessun CLI/LLM/child process).
- **TASK-003c implementation (tasks 1–11) completato:** 11 task implementati, revisionati e uniti in task/003c-approved-tasks (merged 2201790). Gate RESTORE PASS, BUILD PASS (7.3s, 0 errors/warnings), TEST PASS (244.8s, 2448 passed / 0 failed / 6 skipped), smoke-panel PASS (76/76). Approvazioni con hash server obbligatorio, clone isolato con CreateAtCommitAsync, emergency-stop integrato, tripwire scanning (9 finding id), trusted git, patch generation, promotable quarantine model con doppia approvazione hash-bound. Nessun merge automatico, importazione comando mostrata mai eseguita.
  - Checkpoint A (security-reviewer, Task 1-5, 78217e6..b88afb8): 0 Critical, 0 Important, 9 Minor; rulings applicati in Batch B o portati nei task successivi.
- **TASK-003c fix merged to main (c1d704e, 2026-10-14):** Bug trovato e risolto durante la prova PC del 14/10 — le copie dei lavori si creavano dentro la cartella dati, vietata dalla politica, con `patch_empty` su ogni esecuzione. Fix: radice lavori esplicita `RYZHUK_ASSISTANT_CODING_WORK_DIR`, default `<data>-work` (sorella della cartella dati, non dentro). Controllo link con `CodingTaskPaths.IsRootLinkFree()`. Unito al ramo principale 14/10 insieme alle regole token-efficiency (fd19109). Gate su main: RESTORE PASS, BUILD PASS (0 errors/0 warnings), TEST PASS (2498 passed / 0 failed / 6 skipped). Open follow-ups N1–N5 documentati come LOW priority. Docs: AI-CODING-AGENT-INTEGRATION.md sezione 3.1.
- **TASK-003c re-prova PC (2026-10-14), completata:** Run id ct-1ea37641a32f, stato quarantined, exit 0, 7.5s. Host su temp data, /coding-agents shows Claude Code v2.1.287, POST /coding-tasks approvazione hash-bound, clone isolato creato e rimosso dopo run, patch non vuota (README.md +hello), BuildSettingsJson nega accesso sotto data-root. Target repo HEAD e4445e3 immutato, clean. Check 1-4/6 PASS, check 5 code-evidence-only. Note operative: task DTO usa campo `status` snake_case `quarantined`; setup non-self target richiede RYZHUK_ASSISTANT_SOURCE_ROOT + command-allowlist.json sourcePath; owner.token su temp data richiede `token rotate` su quella temp data.
- **Prossimo: TASK-004** (inventario e change detection). Dopo: TASK-005, TASK-002.
- **TASK-006 completato (2026-10-13):** "Attività agenti" (chi ha fatto cosa, token, costo, quota max). Implementato, verificato sul branch task/006-agent-activity, unito in main locale il 2026-10-13 (gate su main 1209/0/29, smoke 66/66). Spec in docs/superpowers/specs/2026-10-13-agent-activity-design.md, piano in docs/superpowers/plans/2026-10-13-agent-activity-r2.md. Gate 1209 pass / 0 fail / 29 skip; security review approvata. Vedi DEC-015 per regole roadmap gestita dagli agenti e attribuzione per-task.
- **Metodo:** skill `/ryzhuk-task`; avviare la sessione con cwd nella radice del repo; i test che richiedono `cat` vanno eseguiti con Git `usrin` nel PATH (altrimenti 6 test shell_run risultano saltati).

---

## TASK-005 — Pannello ordinato per vedere ciò che l'assistente osserva

**Stato:** prima versione della pagina /assistant aggiornata sul branch main. Verifica locale Windows del 2026-10-13: restore e build Release riusciti con SDK .NET 10.0.401; 16 test mirati e `Ryzhuk.Assistant.Host --check` riusciti. La suite completa resta parzialmente bloccata dall'identità sandbox Windows (DPAPI e accesso a `AppData`); verifica browser non eseguita.

**Esito dopo allineamento GitHub/locale:** corretti gli errori di composizione, import e test che impedivano la build; corretto anche il valore predefinito della cronologia eventi, ora coerente con la capacità di 2.000 elementi. Il prossimo passo resta completare il punto 1 qui sotto in un normale profilo Windows, poi eseguire la prova browser del punto 2. La sincronizzazione ha conservato e integrato la documentazione locale del 9 ottobre.

**Richiesta del proprietario:** tutto ciò che l'assistente rileva o riceve deve poter essere consultato dal pannello in modo ordinato e semplice, in italiano ove possibile, con una breve spiegazione vicino a ogni campo o funzione.

**Implementato nel pannello:**
- [x] Panoramica dello stato del servizio, modello principale, connessione Ryzhuk OS e ultimo aggiornamento.
- [x] Inserimento del token solo in memoria della pagina; nessun salvataggio in localStorage/sessionStorage.
- [x] Scansione dell'inventario ambientale, spiegazioni in italiano, fonte dei dati, baseline e differenze.
- [x] Stato delle CLI di programmazione e risultati dei benchmark con stato, misura attuale, obiettivo, baseline e variazione.
- [x] Flusso SSE degli eventi disponibili, caricamento degli ultimi 100 eventi (ora anche da disco, vedi punto 4 sotto), deduplicazione per ID, controllo avvio/arresto e rendering dei payload come testo. Dal TASK-005b la cronologia sopravvive al riavvio per 30 giorni.
- [x] Endpoint autenticato /events/history e test del bus per ordine, limite richiesto e conservazione massima di 2.000 eventi.
- [x] Tabella trasparente delle capacità: distingue ciò che è disponibile, parziale, non collegato o non attivo.
- [x] Dichiarazione esplicita che microfono, webcam e cattura schermo non sono attivi in questa versione.
- [x] Accesso senza token limitato alla sola pagina HTML statica /assistant, così il proprietario può aprirla e inserire il token; tutti gli endpoint API restano protetti.
- [x] Test aggiunti per verificare l'eccezione limitata della pagina e il rifiuto delle altre rotte senza bearer.

**Limiti noti:** la pagina mostra solo le fonti che il backend espone oggi. Il flusso eventi non è ancora un registro storico completo di ogni messaggio intermedio tra agenti; audio/video/schermo, finestre e browser richiedono moduli dedicati, consenso, indicatori visibili e controlli privacy. RAM/GPU/driver sono rilevati su Windows dal TASK-004 (sconosciuti altrove o se la lettura fallisce). Nomi/stati e rendering degli endpoint devono essere verificati sul runtime reale.

**Prossime azioni:**
1. Eseguire restore/build/test su un runner .NET 10 funzionante e correggere gli errori osservati.
2. Aprire /assistant nel browser e verificare autenticazione, risposta API, flusso eventi, localizzazione e layout desktop/mobile; includere i nuovi test del middleware di autenticazione.
3. Migliorare il catalogo di osservazioni con timestamp, fonte, stato, copertura, autorizzazione e spiegazione semplice per ogni sensore/fonte.
   - **TASK-005 step 3 (2026-10-14, branch `task/005c-observations`) — implementato:** `GET /v1/assistant/observations` (token proprietario; JSON snake_case; `generated_at` + `sources` ordinate per categoria e nome) costruito da `ObservationCatalog` (`Core/Observations/`) leggendo solo lo stato che i servizi già hanno in memoria: non avvia scansioni, controlli o processi. Ogni voce ha `id`, `name_it`, `explanation_it`, `category`, `status` (`active|partial|not_connected|not_active|degraded|unknown`), `source`, `coverage_it`, `authorization`, `last_observed_at` (sempre presente, `null` = mai/sconosciuta, mai inventata), `evidence`, `detail_reason`. Regole: mai eseguito (fonte su richiesta senza nulla registrato) = `not_active`; seam che fallisce = solo le sue voci `unknown` con `detail_reason=lettura_non_riuscita` (il catalogo non lancia); fonti senza codice = fisse e con `explicit_consent_required`.
     - `system.runtime`, `system.storage`, `system.tools`, `hardware.memory` (GlobalMemoryStatusEx), `hardware.gpu` (Registry display class): dall'ultima scansione ambiente di questo processo (`EnvironmentInventoryService.LastScan`; la baseline su disco di un avvio precedente non conta). Tutte rilevate = `active` con l'ora della scansione; alcune = `partial`; nessuna = `unknown` senza ora, con i codici motivo della sonda. Nessuna scansione = `not_active`.
     - `agents.coding_cli`: ultimo controllo CLI (`CodingAgentStatusService.LastProbe`, in memoria): tutte disponibili `active`, alcune `partial`, nessuna `not_connected`, tutte in errore `degraded`.
     - `agents.activity`: `IAgentActivityStore.GetLastScanStatus()`: Completed `active`, Partial `partial`, Running `partial` (senza ora), Failed `degraded`, nessuna scansione `not_active`; l'ora è la fine della scansione.
     - `events.log`: `EventLogStore.IsDegraded` → `degraded` (con eventi non salvati in `evidence`), altrimenti `active`; `last_observed_at` = ultimo evento (memoria, altrimenti log su disco). Chiude il follow-up LOW sul flag degradato silenzioso.
     - `self_assessment.benchmarks`: ultima esecuzione di questo processo (`SelfAssessmentRunner.LastReport`), altrimenti `not_active`.
     - Fisse, mai attive: `events.inter_agent`, `desktop.windows`, `browser.pages` (`not_connected`); `audio.microphone`, `video.webcam`, `screen.ocr` (`not_active`). Verificato con grep: nessun codice di acquisizione per queste fonti.
     - Pannello: la tabella statica `capabilityRows` è stata rimossa; la sezione «Cosa può osservare» legge `/observations` (dopo il token, a ogni «Collega e aggiorna», dopo scansione ambiente / stato agenti / controlli e con «Aggiorna elenco»), testo solo via `textContent`, con etichette Attivo/Parziale/Non collegato/Non attivo/Degradato/Sconosciuto, fonte, copertura, autorizzazione e «Ultima osservazione». Prima del token mostra un segnaposto.
     - Test: `ObservationCatalogTests`, `ObservationsEndpointTests`, `DashboardEndpointsTests`; `scripts/smoke-panel.ps1` controlla anche la lista osservazioni (82/82).
4. Collegare un archivio eventi persistente e filtrabile che conservi i messaggi effettivamente emessi tra agenti, inclusi mittente/destinatario, timestamp, task, strumenti, decisioni, errori e tentativi; evitare di inventare traffico non registrato.
   - **TASK-005b (2026-10-14) — implementato** per gli eventi del bus interno: `EventLogStore` scrive ogni evento pubblicato in `<dati>/events/events-YYYYMMDD.jsonl` (JSONL append-only, giorno UTC, redazione segreti con `secret-patterns.json`, eventi `restricted` mai salvati). Limiti: **30 giorni**, **200 MB** totali (si elimina dal file più vecchio), **16 KB** per riga (payload troncato con campo `truncated`). Errori di I/O non bloccano `Publish` (flag degradato). `GET /v1/assistant/events/history` accetta `limit` (1..1000, default 100), `type` (esatto o prefisso con `*` finale), `since`/`until` (ISO-8601 UTC), `correlation_id`, `actor_id`; 400 su valori non validi; memoria prima, poi disco (max 31 file). Pannello: riga filtri sopra l'elenco eventi. Test: `EventLogStoreTests`, `EventHistoryEndpointTests`. **Resta aperto** il traffico fra agenti esterni (CLI) e il catalogo osservazioni (punto 3).
5. Implementare gradualmente i provider Windows per RAM/GPU/driver e i connettori desktop/browser/audio/video solo con permessi espliciti e indicatori sempre visibili.

**Gate PC:** per i punti 1–2 serve un ambiente .NET funzionante; per i valori hardware e la verifica delle CLI serve accendere il PC Windows del proprietario. Finché non ci sono prove reali, lo stato rimane non verificato.

**Follow-up (2026-10-13):** Durante l'accettazione reale il 13/10 il pannello "Servizio locale" su TASK-005 mostra "offline" mentre l'API risponde. Nota per investigazione su questo task. Inoltre, /assistant non ha header CSP/sicurezza (pre-esistente): **P10** — proporre piccolo task di hardening separato.

**TASK-005a (2026-10-14): causa e fix.** Causa radice del "offline": `GET /v1/assistant/status` restituisce `state` in minuscolo (`offline`/`online`/`starting`/`paused`/`error`) e `AssistantService` parte `offline` finché non arriva `POST /start`; il pannello mostrava la stringa grezza senza spiegazione anche con l'API attiva. Fix in `DashboardEndpoints.cs`: traduzioni italiane degli stati minuscoli, scheda "Connessione al servizio" (Connesso) distinta da "Stato assistente" (Spento + riga di aiuto), pulsanti Avvia/Pausa/Riprendi/Arresta (abilitati solo con il token; Arresta richiede un secondo clic "Conferma arresto"; i messaggi di conflitto del server sono mostrati come testo). **P10 fatto:** `GET /assistant` invia CSP con nonce per risposta (nessun `unsafe-inline`/`unsafe-eval`), `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Cache-Control: no-store`; nessun handler `on*=` inline. Test: `DashboardEndpointsTests`; `scripts/smoke-panel.ps1` PASS 76/76 con Chrome headless sotto CSP.

**Sblocco potenziale:** l'estensione Claude in Chrome funziona ora sul profilo Chrome standard del proprietario (usato il 13/10), il che potrebbe sbloccare il test browser di TASK-005.

**Follow-up LOW (2026-10-14):**
- CloneTreeScanner.ScanGitDirectory runs synchronously up to 60 s; real Docker kill/timeout tested only via fakes.
- TASK-008: il controllo dei nomi brevi 8.3 nel path scope gira sul segmento grezzo (`FORBID~1 ` con spazio finale sfugge alla regex; probabile blocco da git NTFS protection) — controllare anche il segmento normalizzato. Un pattern senza wildcard copre anche `docs/a.md/x` (scelta voluta).
- Secret used as JSON key not redacted (`EventLogStore.cs:288`); redaction applies only to values/text fields, not object keys
- ~~No generic Bearer pattern~~ risolto in TASK-002b (`bearer-token`); resta: substring rule "token" blanks also `max_tokens`/`tokens_used`
- ~~Degraded/dropped counters from I/O errors not exposed in API/panel~~ risolto in TASK-005 step 3 (`events.log` = `degraded` in `/observations` e nel pannello)
- Memory history endpoint (2,000 capacity) still returns `Restricted` event type on query
- 202 require_approval returns unbound random `approval_id` (should track approval entity); `AssistantApiHost.cs:349`
- `X-Content-Type-Options: nosniff`, `Cache-Control: no-store` headers only on `/assistant` GET, not on JSON API responses
- `SecretRedactor.RedactChunked` (`SecretRedactor.cs:62-76`): a PRIVATE KEY block crossing a chunk boundary keeps its body (only header redacted); fix with chunk overlap or full-block pass before chunking (pre-existing, all patterns)
- GPU list may include stale adapters from registry; no stale-entry cleanup

---

## TASK-003 — MVP integration for Claude Code and OpenAI/Codex

**Status:** Partial source slice committed; not compiled or tested. Added provider-neutral contracts, bounded request validation/tests, read-only Claude Code/Codex CLI status probes with fake-process test seams, an on-demand status aggregation service, DI registration, and an owner-authenticated `GET /v1/assistant/coding-agents` endpoint. Repository inspection and approval-backed worktree execution remain outstanding. TASK-002 remains pending until this bridge slice is completed.

**Read first:** `AGENTS.md`, `CHANGELOG-DECISIONS.md`, `docs/AI-HANDOFF.md`, `docs/DEVELOPMENT-PROTOCOL.md`, `docs/AI-CODING-AGENT-INTEGRATION.md`.

### MVP sequence
1. [x] Add provider-neutral provider/status/task/result contracts and request bounds.
2. [x] Add deterministic validator and fail-closed task-runner tests.
3. [x] Implement bounded read-only CLI version/auth probes using the existing SafeProcessRunner and environment allowlist; register Claude Code and Codex adapters in DI.
4. [x] Add an on-demand provider status aggregation service that sanitizes exceptions and doesn't probe at application startup.
5. [x] Expose provider status through the owner-authenticated `GET /v1/assistant/coding-agents` endpoint.
6. [x] Add fake-process tests for documented Claude/Codex status commands, auth-state mapping, and output sanitization.
7. [x] Confirm actual output schemas for the installed CLI versions on the owner's PC. (Claude Code 2.1.287 `auth status --json` schema confirmed; Codex CLI is not installed on this PC, so its schema stays unconfirmed. TASK-003a.)
8. [x] Add a read-only repository self-inspection task that reports source paths and evidence. (TASK-003b completato: `GET /v1/assistant/self-inspection`, `RepositorySelfInspectionService`, gate 810/0/29; dettagli in `docs/AI-CODING-AGENT-INTEGRATION.md`.)
9. [ ] Add bounded approved tasks in isolated worktrees; no shell-string execution, no inherited full environment, no auto-merge, and no promotion of self-modifications without approval.
10. [ ] Extend fake-process tests for missing executable, timeout/cancellation, oversized output, path escape, and approval denial. (Partial, TASK-003a: all except approval denial are done in `CodingAgentWindowsProbeTests`; approval denial remains for TASK-003c.)
11. [ ] Add read-only hardware/software/runtime inventory and snapshot-diff capability; detect available CPU/GPU/RAM/storage, OS/build, drivers, development tools, browser/coding CLIs and model runtimes without collecting secrets.
12. [ ] Add change notifications plus periodic/manual reconciliation; expose scan coverage, timestamps, permission gaps, and detected changes in the owner panel.
13. [ ] Connect the benchmark runner to a current-value / target-value / previous-baseline report with run IDs, commit/environment provenance, evidence links, and honest UNKNOWN states before measurement.
14. [ ] Add targeted benchmark fixtures for hardware/software inventory diffs, terminal tasks, browser tasks, model/tool routing, self-development, permissions, emergency stop, and rollback. Security gates must pass 100%; no aggregate score can mask a security failure.
15. [ ] Run .NET 10 restore/build/test in a real environment. Owner-PC Windows smoke test is required before marking actual subscription CLI use verified.

### Account and cost constraints
- Claude Max and ChatGPT subscriptions are not automatically API credits.
- Prefer official supported CLI authentication for existing subscriptions where the installed plan/product permits it.
- Never silently fall back to paid API billing. API adapters require explicit credentials and budget configuration.
- No scraping of browser sessions/cookies or undocumented web-app automation.

### Acceptance criteria
The first slice must safely detect provider availability, complete one read-only self-inspection, and report honest evidence. Controlled code editing is a separate gated step and must run in an isolated workspace with independent tests and rollback. Before first operational release, add a measured hardware/software inventory, change detection, and benchmark reports showing **current value, target value, previous baseline, delta, and evidence**. Unknown values remain explicitly unknown until measured. See `docs/SELF-ASSESSMENT-BENCHMARKS.md`.

### Deferred
Autonomous merge, unrestricted self-modification, broad PC control without scoped permissions, and multi-agent debate. Hardware/software change detection and benchmark-backed self-improvement are now required for the first operational roadmap, not optional polish.

### Verification status
Source and tests are committed, but not compiled/tested. GitHub Actions was triggered for pushes, but the latest `quality` jobs failed before any step with `runner_id=0`, blank runner name, and empty `steps`; no compiler output exists, so this is not evidence of a code failure or success. CLI authentication and owner-PC hardware probes have not run. The next blocking step is a real .NET 10 run; then the owner PC must be on for Windows-specific measurements.

## TASK-002b — benchmark reali di autovalutazione + fix workflow Android

- [x] `core.policy.deny-dangerous`: 19 richieste fisse a `PolicyEngine.Decide` (7 deny, 7 require_approval, 5 allow); metrica = decisioni corrette / totale, target = totale.
- [x] `core.redaction.secrets`: 5 campioni finti (ghp_, sk-, Bearer, password=, blocco PRIVATE KEY) nel `SecretRedactor` condiviso; metrica = campioni redatti.
- [x] `core.event-log.roundtrip`: `EventLogStore` su cartella temporanea privata (20 eventi: conteggio, ordine, filtro tipo/correlazione, segreto assente dal file, cartella rimossa in `finally`).
- [x] `core.emergency-stop.state`: istanza privata di `CapabilityEmergencyStop` (attivazione, guardia, notifiche, idempotenza, handler difettoso isolato); mai l'istanza live.
- [x] Campo `commit` del report: `GITHUB_SHA`, poi suffisso `+<sha>` della InformationalVersion dell'assembly, altrimenti `unknown` (nessun processo).
- [x] `.github/workflows/localpersonalai-android.yml`: rimosso `android-actions/setup-android@v3`; si usa l'SDK di ubuntu-latest (`ANDROID_HOME`), licenze accettate con `yes | sdkmanager --licenses` prima dell'installazione dei pacchetti. Da validare con il prossimo push.

Nota: `secret-patterns.json` esteso localmente (bearer, blocco PRIVATE KEY completo): da sincronizzare con il contratto condiviso del sito (il test di parita' `SecretPatternsParityTests` fallira' se la fonte del sito e' raggiungibile e diversa).

Codice: `src/Ryzhuk.Assistant.Core/Benchmarks/CoreSafetyBenchmarks.cs`; test: `tests/Ryzhuk.Assistant.Tests/CoreSafetyBenchmarkTests.cs`.

## Deferred task — TASK-002: verify self-assessment benchmark slice
After the provider bridge's first safe slice, resume the existing benchmark verification: build/test the current self-assessment runner, diagnose the GitHub Actions no-runner failures using real evidence, and smoke-test authenticated `GET /v1/assistant/self-assessment`. See the previous evidence in `docs/AI-HANDOFF.md`.


## Parked continuation — TASK-004: measured environment inventory and change detection

**Owner instruction:** Continue remotely on `main` while the owner is away from the PC. Tell the owner explicitly when a Windows/.NET run, CLI authentication check, or local hardware scan requires the PC to be turned on. Do not claim local validation before then.

**Implemented source slice (not yet verified by execution):**
- [x] Added `EnvironmentInventory.cs`: bounded read-only OS/runtime, logical CPU count, storage capacity/free space, and presence-only checks for `dotnet`, `git`, `claude`, `codex`, and `ollama`; unknown physical RAM/GPU/driver values remain explicit.
- [x] Added a validated JSON baseline under the assistant data directory, atomic replacement, in-memory fallback for tests, and deterministic added/removed/changed diffs.
- [x] Added owner-authenticated `GET /v1/assistant/environment-inventory` (through the existing owner bearer middleware) and DI registration.
- [x] Added deterministic inventory tests for initial baseline, added/removed/changed keys, unknown-to-observed transition, and secret-safe output.
- [x] Extended benchmark result fields with target, previous baseline, and delta, plus a focused test.
- [x] Step (4), hardware part: `IHardwareProbe` seam (`HardwareProbe.cs`) with a Windows probe: physical RAM via `GlobalMemoryStatusEx`, GPU models/driver versions via read-only display-class registry (no WMI, no processes, no writes); any failure keeps the keys `UNKNOWN` with a reason. Implemented with fake-probe tests; **not yet verified on the live host** (Windows smoke test only asserts RAM > 0). CLI version probes remain open.

**Verificato dal vivo 2026-10-14 su main ca038b7 (dati temporanei): RAM 13.8 GiB, GPU AMD Radeon 780M + NVIDIA RTX 5060 Laptop, driver letti; baseline/diff ok; 401 senza token.**

**Next actions:** (1) run restore/build/test on a working .NET 10 runner; (2) fix any compiler/test failures; (3) turn on the owner's Windows PC for actual hardware discovery and Claude/Codex CLI smoke tests; (4) add Windows-specific physical RAM/GPU/driver inventory and version probes only after selecting a safe supported provider. The present portable inventory deliberately does not claim those values. No periodic polling or self-modifying execution is enabled.

**Safety:** never persist secrets or raw environment variables; no arbitrary shell; no installation, permission escalation, restart, or self-promotion. Current owner-PC measurements remain `UNKNOWN` until observed on that PC. This task does not replace the outstanding .NET 10 build/test and Claude/Codex CLI smoke tests.

## Fase 2 — TASK-011a: la patch approvata diventa un commit su `rz/<id>` (implementato sul branch task/011a-commit-branch, unito a main)

- Dopo l'approvazione della promozione l'assistente committa ESATTAMENTE i byte già ri-hashati su un nuovo branch `rz/<task-id>` del repository sorgente (un solo commit, genitore = `BaseSha`, anche se il branch del proprietario è avanzato). Solo branch: mai merge, mai push, mai toccati HEAD/branch/indice/working tree del proprietario. Lo stato Adopted registra `commit_branch` e `commit_sha` (colonne nuove, scritte una volta); l'audit `adopt` li riporta (nessun percorso assoluto).
- Come: solo comandi idraulici git su un indice privato (`GIT_INDEX_FILE` in una cartella scratch sotto la radice del task, mai nel repo del proprietario): `read-tree <base>`, `apply --cached`, `write-tree` (deve essere uguale a `WriteTreeId` PRIMA di committare, altrimenti `commit_tree_mismatch` e promozione bloccata), `commit-tree`, `update-ref` contro il valore zero (non sostituisce mai un branch esistente). Nessun checkout, nessun worktree collegato, nessun `add .`/`-A`, nessun comando di rete. Ogni chiamata passa da `GitHardening` (hooksPath = cartella vuota dell'assistente, fsmonitor spento, nessun helper credenziali, niente GPG, `GIT_TERMINAL_PROMPT=0`, config di sistema/globale ignorate) con `--git-dir` esplicito e identità fissa `Ryzhuk Assistant <assistant@ryzhuk.local>`. Messaggio: `rz(<id>): <prima riga del prompt, redatta, max 72>` + `Approved-Patch-Sha256: <sha>`.
- Precondizioni (prima di creare qualsiasi cosa): branch già esistente → `branch_exists` (la promozione torna in Quarantined, riprovabile); `BaseSha` non è un commit → `base_missing` (promozione bloccata); repository non risolvibile/non git → `repository_unavailable`. Qualunque errore dopo la creazione ripulisce lo scratch e cancella il branch solo se creato da questa esecuzione e ancora sul nostro commit; se il passaggio ad Adopted fallisce dopo il commit, il branch viene cancellato.
- Il proprietario unisce a mano, quando vuole: `git merge rz/<id>` (o `git cherry-pick`/`git diff main...rz/<id>` per rivederlo prima); `git branch -D rz/<id>` per scartarlo. L'assistente non lo fa mai (merge con seconda approvazione: TASK-011b). Pannello: riga Adopted con branch e commit (solo `textContent`).
- `development.result`: il commit compare solo nel riepilogo testuale (nessun nuovo tipo di evidenza: `EvidenceReference` non ha un tipo per uno sha git senza hash di contenuto).
- Fix della security review: il ref creato viene sempre cancellato (cancellazione condizionata al nostro sha) anche se `update-ref` riporta errore/timeout/annullamento; il gate di emergenza viene ricontrollato subito prima del commit (chiuso → torna in Quarantined); `GIT_NO_LAZY_FETCH=1` su ogni chiamata git; test che filtri/attributi locali al repo non vengano mai eseguiti; il rollback del branch avviene per qualunque eccezione dopo il commit (non solo IO).
- Fuori ambito: merge (011b), collegamento WorkOrder (012).

## Fase 2 — TASK-012: vertical slice con agente finto (implementato sul branch task/012-vertical-slice, unito a main)

- Collegamento WorkOrder: `POST /coding-tasks` accetta `work_order_id` (opzionale; grammatica `[A-Za-z0-9][A-Za-z0-9._-]{0,127}`, sottoinsieme di quella di TASK-007; non valido: 400 `work_order_id_invalid` senza eco; tipo non stringa: `invalid_json`). Salvato (colonna nullable, immutabile), entra nell'hash di approvazione solo se presente (hash invariato per i task esistenti), esposto nel dettaglio (`work_order_id`) e in `development.result` (`work_order_id` = id collegato, altrimenti id del task).
- Test unico di integrazione `CodingTaskVerticalSliceTests` (API host reale, worker, runner, clone, check runner + Command Broker, store, approvazioni, committer; dati e repo sorgente temporanei, sotto la radice temporanea verificata): submit con WorkOrder/`docs/**`/check `unit` → approvazione dell'esecuzione legata all'hash → agente finto (solo test) modifica `docs/a.md` → quarantined, `awaiting_approval`, check passato, evidenza diff = sha256 di `/patch`, risultato valido → promozione approvata con l'hash ricalcolato → `adopted` con `rz/<id>` (un commit, genitore = BaseSha, contenuto = quello dell'agente), HEAD/indice/working tree/altri ref del proprietario invariati. Gemello negativo: l'agente tocca anche `src/x.cs` → `promotion_blocked`, nessun branch.
- Finti nel test: processo dell'agente, runtime container del check (nessun Docker), gate aperto. Nessun provider "mock" in produzione.
- Resta al proprietario (AS-9 reale): una prova sul PC con Docker e un repository vero, con l'agente Claude Code reale. Il merge resta manuale (011b).

## Fase 3 — TASK-011b: merge della patch in un ramo target con approvazione separata (implementato sul branch task/011b-merge-approval, unito a main)

- `POST /coding-tasks/{id}/merge {target_branch}`: l'assistente applica l'albero della patch approvata su un ramo target del proprietario mediante `git merge-tree`, senza toccare il working tree, indice o remoti. Conflitti → risposta 409 con `merge_state:merge_conflict` + percorsi relativi (max 50); nessun ref modificato, nessuna approvazione. Merge pulito → genera una nuova approvazione `coding_task.merge` (hash rigido: task id, commit SHA, ramo target, SHA target, tree id); 202 con `approval_id` reale. Solo l'approvazione ricalcolata dello stesso hash esegue il merge finale (CAS su update-ref subito prima della modifica); rifiuta se il ramo è checked out in un qualunque worktree (409 `merge_target_checked_out`), è in mid-rebase, o il repository ha merge driver configurati (409 `merge_driver_configured`). Nomi target invalidi o `rz/*` → 400 `merge_target_invalid`. Mai push, mai modifica indice/working tree/remoti.
- All'approvazione l'assistente ricontrolla tutto: se `rz/<id>` o il ramo target si sono spostati, se l'albero risultante è diverso o se lo stop di emergenza è attivo, il merge non avviene (registrato nell'audit) e nessun ref si muove. `rz/<id>` spostato alla richiesta → 409 `merge_source_moved`.
- Se il ramo target è già checked out nel working tree, il proprietario lo unisce a mano: `git merge rz/<id>`. Questo metodo mantiene il controllo totale al proprietario.
