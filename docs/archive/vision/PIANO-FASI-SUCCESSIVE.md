> Superseded: plan of 2026-10-14, phase status now in docs/ROADMAP.json; current rules: docs/ROADMAP.json
# Piano delle fasi dopo la Fase 1 — Ryzhuk Assistant (2026-10-14)

Base: `main` b373582. Evidenza = codice + test + note verificate di `NEXT.md`. Spec, RFC e `00_PROJECT_STATUS.md`
di ryzhukai.net sono input di progetto: dove dicono "verificato" ma il codice qui non lo mostra, la riga dice "da verificare".
Precondizione: chiudere la Fase 1 (TASK-005 passo 3 catalogo osservazioni, passo 5 provider RAM/GPU/driver;
allineare in `ROADMAP.json` TASK-003c e TASK-002, oggi `in_progress`/`todo` ma chiusi secondo `NEXT.md`).
Numerazione proposta: da TASK-007 (l'ultimo ID usato è TASK-006).

## 1. Tabella dei gap (spec 07 §11 ↔ codice)

| Blocco | Spec (sintesi) | Cosa esiste nel codice | Gap | Stato |
|---|---|---|---|---|
| AS-1 (T-013) | Servizio, regole a 4 esiti, audit, `safe_mode`/`emergency_stop` | `Runtime/AssistantService.cs`, `Policy/PolicyEngine.cs`, `Audit/AuditLedger.cs`, `Contracts/Enums.cs` (SafeMode), `/start /stop /pause /resume /emergency-stop /policy/evaluate`; `PolicyEngineTests`, `AuditLedgerTests` | Follow-up LOW: 202 `require_approval` con `approval_id` non legato (`AssistantApiHost.cs:349`) | done |
| AS-2 (T-014) | Voce e pannello in Ryzhuk OS + client API | Pannello lato OS: altro repo. Qui: pannello proprio `/assistant` (`DashboardEndpoints.cs`, `RoadmapPanel.cs`, `CodingTasksPanel.cs`), `DashboardEndpointsTests`, `smoke-panel.ps1` | 7 schede OS in attesa di rotte Assistant (Step 467/468, design): elenco da ricavare | partial |
| AS-3 (T-015) | Grafo Neural Core da registri reali | `Graph/GraphService.cs`, `GET /graph`, `GET /graph/events`; `GraphSchemaConformanceTests`, `GraphSseTests`, `RyzhukOsGraphIntegrationTests` | Nessuna vista grafo nel pannello `/assistant`; Cytoscape vive nella SPA di Ryzhuk OS | partial |
| AS-4 (T-016) | Registri modelli/tool/MCP, permessi, approvazioni, snapshot/rollback | `Registries/*`, `Mcp/McpServerRegistry.cs`, `Policy/PermissionCatalog.cs`, `Approvals/ApprovalsService.cs`, `Snapshots/SnapshotService.cs`; endpoint `models tools mcp permissions approvals snapshots rollback`; `RegistryIntegrationTests` | Legame con Owner Inbox di Ryzhuk OS: da verificare | done |
| AS-5 (T-017) | Adapter Ryzhuk OS, peer 1.1, replica audit, sync permessi | `RyzhukOs/RyzhukOsAdapterClient.cs`, `PermissionSyncService.cs`, `RyzhukOsPeerTokenStore.cs`, `Audit/AuditReplicationService.cs`; `PermissionSyncIntegrationTests`, `FakeRyzhukOsAdapterServer` | `ContractVersion.ProtocolVersion = "1.0"`: versione peer 1.1 da verificare; prova con OS reale non registrata in questo repo | done (da riverificare) |
| AS-6 (T-018) | Moduli P0: memoria, Curator, Context Builder, Router, Quality, Observability, Failure Memory | `MemoryEndpoints` (via Adapter), `ContextBuilderEndpoints`, `ModelRoutingEndpoints`, `Benchmarks/SelfAssessment.cs`, `EventLogStore.cs`; `ModelRoutingAndContextBuildIntegrationTests`, `MemoryEndpointsIntegrationTests` | Lato Assistant mancano Failure Memory (`FailureMemory`/`structured_failure`: 0 occorrenze) e collegamento Quality/Observability di OS (T-018c è lato OS) | partial |
| AS-7 (T-019) | Missioni e sub-agenti su Microsoft Agent Framework | `Missions/*` (MissionRunner su `Microsoft.Agents.AI`, `SqliteMissionQueue`, worker), `missions` + `runtime/tasks`; `MissionIntegrationTests`, `MissionWorktreeIntegrationTests`, `SqliteMissionQueueTests` | — | done |
| AS-8 (T-020) | Self-Improvement Lab: worktree, gate build+test, `sandbox→measured→promoted→rolled_back`, promozione solo owner | Base riusabile: coding task in quarantena con doppia approvazione hash-bound (`CodingAgents/Tasks/*`, stati `quarantined→promotion_pending→adopted/discarded`) | Nessuno stato `measured`/`rolled_back`, nessun gate build/test nel clone, nessuna misura prima/dopo, `adopted` non applica la patch | partial |
| AS-9 (T-060…062) | WorkOrder, repo autorizzati, worktree, Command Broker, evidenze, `awaiting_approval`, vertical slice | `IsolatedCloneManager.cs`, `Broker/CommandBroker.cs`, `DockerSandbox.cs`, `CodingTaskTripwire*.cs`, `CodingTaskPatchReader.cs`, `/coding-tasks` (+`/patch /promote /discard /cancel`); re-prova PC 14/10 → `quarantined` | Mancano: percorsi consentiti/vietati per task, controlli richiesti (test) nel clone, `development.result` 1.1 con evidenze, `structured_failure`, commit su branch `rz/<task>` dopo approvazione | partial |
| AS-10 (T-063) | AutoSet: `rz.data.hardware_profile`, modelli per ruolo | `Benchmarks/HardwareProbe.cs`, `EnvironmentInventory.cs` (TASK-004), `LocalModelProfilesEndpoints` via Adapter | Nessun `hardware_profile`/impronta; RAM/GPU/driver `UNKNOWN`; nessuna proposta modelli per ruolo | partial |
| AS-11 (T-064) | Tray, avvio con Windows, modalità presenza | nulla (`Tray`/`NotifyIcon`: 0) | Tutto | missing |
| AS-12 (T-065) | Servizio + Privileged Broker LocalSystem, IPC firmato, recovery | nulla (`NamedPipe`: 0) | Tutto; sospeso (ADR-142) | frozen |
| AS-13 (T-066) | Installer per utente, update firmato (Velopack+Cosign+TUF), safe mode, backup cifrato | nulla (`Velopack`: 0) | Tutto | missing |
| Voce/percezione (T-067…069) | Voce offline con barge-in (Kokoro), processi/finestre/UIA, Screenpipe dopo consenso | Solo dichiarazione nel pannello "microfono/webcam/schermo non attivi" | Tutto; T-069 `blocked_need_decision` | missing / T-069 frozen |
| Fabric (T-070) | Peer 1.2: Ed25519 (DPAPI), envelope firmato, nonce, scadenza, fingerprint, compat 1.1 | Solo token peer bearer (`RyzhukOsPeerTokenStore`); `Ed25519`: 0 | Tutto | missing |
| Ricerca Profonda (T-090…095) | Ricerca con imbuto L0–L3, schede evidenza, Local Setter, vista «Ricerca» | Solo ruolo `research` in `ModelRoleAliasMap.cs` | Tutto; dipende da T-096 (OS) e T-098 (servizio protezione) non presenti | missing |
| P1 (RFC-009 §2) | Prompt & Policy Versioning, Knowledge Graph, Skill Marketplace, Dataset & Benchmark Builder | Snapshot/rollback di config e policy (`SnapshotService`), `self-assessment` con 4 benchmark (TASK-002b) | Versioni/diff per policy; dataset dai coding task; il resto vive in Ryzhuk OS | partial (lato Assistant) |
| P2 (RFC-009 §2) | Cost/Performance Optimizer, Privacy & Retention Center | `AgentActivity/AgentPriceList.cs` (costi stimati), retention eventi 30 gg (`EventLogStore`) | Vista costi/latenze per modello; centro retention unico e configurabile | partial (semi) |
| Mobile (T-071) | Companion R1 | `android/` | Congelato (ADR-065) | frozen |

## 2. Fasi e task

Legenda: dimensione S/M/L; revisore: `code-reviewer` (CR) o `security-reviewer` (SR). Ordine motivato: il criterio di
accettazione dell'Assistant (`01` §5) è AS-9, e AS-8 riusa lo stesso clone isolato: si chiude prima il ciclo sviluppatore.

### Fase 2 — Ciclo sviluppatore completo (AS-9)
- **TASK-007 Contratti del ciclo di sviluppo** (T-060). Obiettivo: tipi C# additivi per WorkOrder di sviluppo, `development.result` 1.1, `evidence_reference` 1.1, `structured_failure` 1.0. Criteri: (1) WorkOrder con `repository`, `allowed_paths`, `forbidden_paths`, `required_checks` serializza in snake_case; (2) JSON 1.0 esistenti si leggono invariati; (3) test di schema con esempi validi/non validi in `tests/.../contracts`; (4) `ContractVersion` espone le nuove versioni. File: `Contracts/ContractVersion.cs`, nuovo `Contracts/DevelopmentModels.cs`, `ContractSchemaTests`. Dip.: —. S. CR. Sicurezza: no.
- **TASK-008 Percorsi consentiti/vietati applicati alla patch.** Obiettivo: il coding task rifiuta la promozione se la patch tocca file fuori `allowed_paths` o in `forbidden_paths`. Criteri: (1) patch fuori elenco → `promotion_blocked` con codice; (2) traversal `..`, link, maiuscole/minuscole Windows coperti; (3) default se elenco assente = comportamento attuale; (4) audit con elenco file rifiutati (solo percorsi relativi). File: `CodingTaskTripwirePolicy.cs`, `SensitivePathClassifier.cs`, `CodingTaskService.cs`, test in `tests/.../CodingTasks`. Dip.: 007. M. SR.
- **TASK-009 Controlli richiesti nel clone.** Obiettivo: dopo l'agente, eseguire nel clone i comandi `required_checks` in allowlist (build/test) tramite `CommandBroker`/sandbox, con timeout e output redatto. Criteri: (1) comando fuori allowlist rifiutato; (2) timeout → `structured_failure` `check_timeout`; (3) output troncato e redatto (`SecretRedactor`); (4) risultato per check (exit, durata, riassunto) salvato nel task; (5) test con processo finto. File: `CodingTaskRunner.cs`, `Broker/CommandAllowlistConfig.cs`, `CodingTaskModels.cs`. Dip.: 007. M. SR.
- **TASK-010 Risultato con evidenze e `awaiting_approval`.** Obiettivo: ogni coding task chiude con un `development.result` 1.1 (diff hash, check, evidenze, eventuale `structured_failure`) visibile in API e pannello. Criteri: (1) `GET /coding-tasks/{id}` include `result`; (2) ogni evidenza ha hash verificabile; (3) stato esposto come `awaiting_approval` (alias di `quarantined` per il contratto); (4) pannello mostra check e motivi in italiano. File: `CodingTaskDtos.cs`, `CodingTasksPanel.cs`, `CodingTaskService.cs`. Dip.: 008, 009. M. CR.
- **TASK-011a Commit su branch dopo approvazione.** Obiettivo: alla promozione approvata, applicare i byte approvati su un worktree del repo target, branch `rz/<task>`, commit con file esplicitati (mai `git add .`), nessun merge/push. Criteri: (1) hash dei byte applicati = hash approvato; (2) base SHA cambiato → rifiuto; (3) branch esistente → rifiuto; (4) fallimento → worktree rimosso, repo target pulito; (5) test su repo git temporaneo. File: `CodingTaskService.cs`, `Worktree/*`, `CodingTaskTrustedGit.cs`. Dip.: 010. M. SR.
- **TASK-011b Merge locale con seconda approvazione.** Obiettivo: merge `rz/<task>` → branch scelto solo con approvazione hash-bound separata; mai push. Criteri: (1) senza approvazione 403/409; (2) conflitto → stato `merge_conflict`, nessuna modifica; (3) audit della decisione. Dip.: 011a. M. SR.
- **TASK-012 Vertical slice con agente finto.** Obiettivo: test end-to-end WorkOrder → clone → agente `mock` → check → evidenze → `awaiting_approval` → commit su branch. Criteri: un test d'integrazione verde su dati temporanei; nessun accesso alla cartella dati reale. Dip.: 011a. S. CR.

### Fase 3 — Osservabilità e chiusura follow-up (AS-3, AS-6 lato Assistant)
- **TASK-013a Redazione: chiavi JSON e blocchi a cavallo dei chunk.** Criteri: segreto usato come chiave redatto; blocco PRIVATE KEY oltre il confine del chunk redatto; `max_tokens`/`tokens_used` non più cancellati; test di regressione su `secret-patterns.json`. File: `EventLogStore.cs`, `SecretRedactor.cs`. S. SR.
- **TASK-013b Contatori degradati e header API.** Criteri: contatori I/O persi/degradati esposti in `/status` e pannello; `nosniff`+`no-store` su tutte le risposte JSON; eventi `Restricted` esclusi anche dalla cronologia in memoria. File: `EventLogStore.cs`, `AssistantApiHost.cs`, `EventQuery.cs`. S. CR.
- **TASK-013c `approval_id` legato all'approvazione reale** (`AssistantApiHost.cs:349`). Criteri: 202 restituisce l'ID di un'approvazione esistente; approvarla sblocca solo quella richiesta; test. S. SR.
- **TASK-014 Traffico degli agenti esterni nel log eventi.** Obiettivo: eventi `coding_agent.*` (avvio, strumento usato, esito, token) dal flusso della CLI, senza testo dei prompt. Criteri: eventi con mittente/destinatario/task/correlation; nessun contenuto di file/prompt nel log (test); filtrabili da `/events/history`. File: `ClaudeCodeResultParser.cs`, `CodingTaskNotifier.cs`. M. SR.
- **TASK-015 Vista grafo nel pannello `/assistant`** (AS-3 lato Assistant). Obiettivo: grafo da `GET /graph` reso in SVG nativo (nessuna libreria esterna, CSP invariata), aggiornato da `/graph/events`. Criteri: nodi/archi = registri reali, `mock` marcato; smoke-panel esteso; mobile 390px senza scroll orizzontale. File: `DashboardEndpoints.cs`, `scripts/smoke-panel.ps1`. M. CR.
- **TASK-016 Failure Memory lato Assistant.** Obiettivo: archivio dei `structured_failure` di coding task e missioni con ricerca prima di riprovare. Criteri: `GET /failures?q=`; un nuovo task simile mostra i fallimenti precedenti nel contesto; retention dichiarata. Dip.: 009. M. CR.

### Fase 4 — Self-Improvement Lab (AS-8)
- **TASK-017 Stati esperimento e misure prima/dopo.** Obiettivo: coding task sul proprio repo con stati `sandbox→measured→promoted→rolled_back`; misura = gate build+test + `self-assessment` prima/dopo. Criteri: (1) transizioni non ammesse rifiutate; (2) misura salvata con delta; (3) regressione su benchmark di sicurezza → promozione bloccata (non compensabile con la media, AGENTS.md). File: `CodingTaskModels.cs`, `Benchmarks/SelfAssessment.cs`, nuovo `SelfImprovement/*`. Dip.: 012. M. SR.
- **TASK-018 Promozione e ritorno indietro.** Criteri: promozione solo con approvazione owner (riusa 011a/b); `rolled_back` = commit di revert su branch, mai riscrittura storia; test su repo temporaneo. Dip.: 017. M. SR.

### Fase 5 — Fabric peer 1.2 (T-070, lato Assistant)
- **TASK-019a Identità Ed25519 protetta con DPAPI.** Criteri: chiave generata una volta, privata solo cifrata (`LocalSecretBox`), fingerprint esposto; test di rotazione su dati temporanei. S. SR.
- **TASK-019b Envelope firmato e anti-replay.** Criteri: firma su corpo+nonce+scadenza; nonce ripetuto, scaduto, fingerprint errato → rifiuto; cache nonce limitata; test con `FakeRyzhukOsAdapterServer`. M. SR.
- **TASK-019c Client Adapter 1.2 con ripiego 1.1 solo su loopback.** Criteri: negoziazione versione; ripiego 1.1 solo verso `127.0.0.1`; test. Dip.: 019b. S. SR. (Lato Ryzhuk OS e contratti ryzhukai.net: altra sessione.)

### Fase 6 — AutoSet e presenza (AS-10, AS-11)
- **TASK-020 `hardware_profile` 1.0 con impronta.** Obiettivo: profilo da `HardwareProbe` (+ provider RAM/GPU/driver di TASK-005 passo 5), rigenerato solo se cambia l'impronta. Criteri: valori non osservati = `UNKNOWN`; stessa macchina → stessa impronta; test con probe finti. M. CR.
- **TASK-021 Proposta modelli per ruolo (solo proposta).** Criteri: proposta `num_ctx`/quantizzazione/thread per ruolo dal profilo; nessuna applicazione automatica; applicazione via Adapter come azione con approvazione e snapshot. Dip.: 020. M. CR.
- **TASK-022a Modalità di presenza in config.** Criteri: `presence_mode` in `/config` con default conservativo; evento di cambio; test. S. CR.
- **TASK-022b App tray (nuovo progetto).** Criteri: stato, Stop = `emergency_stop`, modello attivo, notifiche; avvio con Windows spento di default e attivabile solo dall'owner. M. SR (chiama emergency stop e usa il token).

### Fase 7 — Voce e percezione (T-067…T-069)
- **TASK-023 Spike misure voce** (ASR/TTS/wake word, Kokoro-82M via sherpa-onnx). L. Richiede owner.
- **TASK-024 Macchina a stati vocale con barge-in** su motori finti; microfono spento di default. M. SR.
- **TASK-025 Percezione processi/finestre** (strutturata, capacità spente, titoli redatti, eventi `perception.*`) con provider finti. M. SR.
- T-069 Screenpipe: resta congelato fino a decisione owner (consenso, redazione, retention).

### Fase 8 — Ricerca Profonda (T-091…T-095; T-090 a parte)
- **TASK-026 Contratti, archivio, `POST /research`, missione `kind: research`, capacità spenta di default** (T-091). Criteri: missione `running` + SSE `research.phase_changed`; capacità spenta → RFC 9457. M. CR.
- **TASK-027 Fonti e scaricamento con protezione SSRF** (T-092) con HTTP finto. Criteri: `localhost`, `169.254.169.254`, redirect e rebinding rifiutati; limiti dimensione/tipo; quarantena contenuto. M. SR.
- T-093…T-095: bloccati su T-090 (misure), T-096 (llama-server in OS), T-098 (servizio protezione). Non pianificati qui.

### Fase 9 — P1/P2 lato Assistant
- **TASK-028 Versioni e diff delle policy** (P1). Criteri: ogni `PATCH /policies` crea versione con diff e rollback; test. S. SR.
  - Implementato (branch `task/028-policy-versions`): tabella `policy_versions` in `assistant.db` (ultime 1000), scritta nella STESSA transazione della riga `config` nell'unico punto che persiste la config (`AssistantService.CommitConfig`): se la scrittura fallisce il cambio e' rifiutato (500 `policy_version_write_failed`), mai config cambiata senza versione. Unica eccezione documentata: l'INGRESSO in `emergency_stop` non fallisce mai aperto; se la scrittura della versione (o la persistenza) fallisce il fermo viene comunque applicato in memoria, persistito best effort, auditato `policy.version_write_failed` con esito `stop_applied_unversioned`, i processi vengono terminati e la risposta e' di successo. Resume e ogni altro percorso restano fail-closed. Una versione nasce solo quando cambiano i valori effettivi dei 3 campi (PATCH /policies, PATCH /config, approvazione, ripristino snapshot, emergency_stop, resume, rollback); una richiesta solo accodata non ne crea.
  - API (bearer owner): `GET /v1/assistant/policies/versions?limit=(50, max 200)&before=<versione>` (piu' recenti prima, array), `GET /policies/versions/{version}` (404 `policy_version_not_found`), `POST /policies/versions/{version}/rollback` (header origine come PATCH /policies; passa da `PatchConfig`: stessa decisione/approvazione, 202 con `approval_id`; 409 `policy_rollback_emergency` se la modalita' corrente o quella del target e' `emergency_stop`; 200 `{no_change:true}` se identico). Versione: `version`, `created_at`, `source` (policy_patch|config_patch|approval|snapshot_restore|resume|emergency_stop|rollback), `origin`, `correlation_id`, `approval_id`, `rolled_back_from`, `previous`, `current`, `diff` [{id, from, to}], `sha256`. Audit `policy.version_created` / `policy.rollback_requested` ed evento `rz.assistant.policy_version_created` portano solo id, mai valori.
- **TASK-029 Dataset dai coding task** (P1). Criteri: export JSONL di task approvati/rifiutati senza segreti né prompt grezzi non approvati (ADR-072). M. SR. Implementato: `GET /v1/assistant/coding-tasks/dataset/export` (JSONL in streaming, solo esiti decisi dal proprietario; prompt solo se la run e' stata approvata; redazione fail-closed; audit `dataset.exported` senza contenuti). Dettagli in `docs/architecture/AI-CODING-AGENT-INTEGRATION.md`.
- **TASK-030 Costi e latenze per modello** (P2). Criteri: vista da `AgentActivity` + eventi; nessun dato inventato. S. CR. Implementato: `GET /v1/assistant/agent-activity/models` + tabella "Per modello"; latenza per chiamata non registrata (solo durata run).
- **TASK-031 Centro retention** (P2). Criteri: retention di eventi/attività/coding task in un'unica config con spiegazione italiana; cancellazione esplicita. M. SR. Implementato: `GET/PUT /v1/assistant/retention` (config in `retention.json`, bounds validati, capability `config_change`, `retention_invalid` con campo) e `POST /v1/assistant/retention/{category}/purge` (dry run di default; purge reale Destructive; coding task: solo terminali, nessun link seguito); audit/ledger, versioni policy, approvals e decisioni non gestiti e mai cancellati; `RetentionService` ogni 6 h (saltato in emergency); nessuna UI pannello. Fail-safe: `retention.json` illeggibile = valori piu' conservativi (limiti massimi, audit `retention.file_invalid`) finche' l'owner non salva; approvazione del PUT legata all'hash della config (scaduta se cambia); task adottati con merge non concluso (pending/conflict/failed) mai cancellati; un rifiuto dentro l'azione dopo un "allow" del gate lascia `retention.refused` nel ledger (un PUT approvato durante l'emergency risulta Approved ma non applicato; il purge approvato resta Pending e va riapprovato).

### Fase 10 — Distribuzione (AS-13; AS-12 sospesa)
- **TASK-032 Safe mode all'avvio e backup cifrato su cartella scelta** (codice + test su temp). M. SR.
- **TASK-033 Installer per utente e aggiornamento firmato (Velopack/Cosign/TUF).** L. Richiede owner.
- AS-12 Privileged Broker LocalSystem: congelato (ADR-142); riapre solo per decisione owner.

## 3. Classificazione di sicurezza

Autonomo (worktree, dati temporanei, test, review indipendente): TASK-007…018, 019a/b/c (lato Assistant),
020, 021 (solo proposta), 022a, 022b (codice; avvio automatico spento), 024, 025 (provider finti), 026, 027, 028…032.

Richiede owner:
- Prova reale AS-9 sul PC (task vero fino ad approvazione, cartella dati reale o repo reale) — dopo TASK-012.
- Merge su repo reali e ogni push (incluso validare la CI Android; blocco billing GitHub).
- TASK-019: lato Ryzhuk OS e contratti in ryzhukai.net; prova con OS reale (AS-5).
- TASK-021: applicazione reale di parametri Ollama/modelli; download modelli.
- TASK-022b: attivazione avvio con Windows (impostazione di sistema).
- TASK-023: download motori/modelli voce, uso microfono; attivazione reale di TASK-024/025 (microfono, finestre, UIA).
- T-069 Screenpipe (cattura schermo): decisione owner.
- T-090 misure Ricerca (SearXNG, modelli, PageIndex: installazioni); chiavi Tavily/API reali in TASK-027.
- TASK-033 installer, firma, certificati; AS-12 servizio LocalSystem/broker.
- Provider RAM/GPU/driver: valori reali solo sul PC dell'owner.

## 4. Ordine consigliato dei task autonomi (una sessione implementatore ciascuno)

0. Chiusura Fase 1: TASK-005 passo 3 (attuale `NEXT.md`).
1. TASK-007 → 2. TASK-008 → 3. TASK-009 → 4. TASK-010 → 5. TASK-011a → 6. TASK-012
7. TASK-013a → 8. TASK-013c → 9. TASK-013b (follow-up piccoli, alternabili ai task M)
10. TASK-011b → 11. TASK-014 → 12. TASK-016 → 13. TASK-015
14. TASK-017 → 15. TASK-018
16. TASK-019a → 17. TASK-019b → 18. TASK-019c
19. TASK-020 → 20. TASK-022a → 21. TASK-021 → 22. TASK-022b
23. TASK-028 → 24. TASK-030 → 25. TASK-031 → 26. TASK-029
27. TASK-026 → 28. TASK-027 → 29. TASK-032 → 30. TASK-024 → 31. TASK-025
Ogni task: branch+worktree proprio, gate `scripts/verify.ps1`, revisore indicato, docs-sync, merge su main locale.

## 5. Traguardi di verifica dell'owner

| Traguardo | Quando | Cosa prova l'owner |
|---|---|---|
| AS-3 | dopo TASK-015 | Nel suo Chrome: `/assistant` con grafo da registri reali, aggiornamento live, nessun nodo inventato |
| AS-5 | dopo TASK-019c + lato OS | Adapter collegato al Ryzhuk OS reale, permessi sincronizzati mai più permissivi, audit replicato, peer 1.2 |
| AS-9 | dopo TASK-012 (+011b) | Primo task reale: WorkOrder → clone → test → diff+evidenze → `awaiting_approval` → commit su `rz/<task>` approvato |
| AS-8 | dopo TASK-018 | Primo esperimento sul codice dell'Assistant misurato, promosso dall'owner e poi annullato con successo |
| AS-12 | sospeso (ADR-142) | Broker attivo: solo dopo riapertura decisa dall'owner |
