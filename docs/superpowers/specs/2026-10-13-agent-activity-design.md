# Attività agenti — specifica di design

**Data:** 2026-10-13 · **Stato:** bozza da approvare dal proprietario · **Task proposto:** TASK-006
**Decisioni del proprietario (2026-10-13):** osservare sia gli agenti di sviluppo Claude Code sia gli agenti
interni di Ryzhuk; mostrare token, costo stimato **e** quota dell'abbonamento Max; interfaccia come nuova
sezione di `/assistant`; approccio ibrido (A); sezioni 1–3 del design approvate in chat.

> **Revisione 2026-10-13 (decisione del proprietario):** la pagina diventa prima di tutto una **roadmap in
> italiano** (fatto / in corso / futuro, chi ha fatto cosa, imprevisti in breve); costi e token passano in
> fondo come sezione secondaria. Vedi **§13**, che prevale sul §7 e sull'ordine delle fasi del §11.

## 1. Obiettivo

Una pagina su localhost, dentro il pannello `/assistant`, dove il proprietario vede in modo ordinato:
**chi** ha lavorato (quale agente, avviato da chi), **cosa** ha fatto (file toccati, comandi, messaggi,
commit), **quando** e per quanto tempo, **quanto** ha consumato (token, costo stimato o ufficiale) e
quanta **quota Max** resta. Ogni numero dichiara la propria fonte; ciò che non è misurato resta
"sconosciuto", mai 0.

### Fuori ambito
- Testo dei prompt, risposte dei modelli, contenuto dei file, output dei comandi: **mai** salvati.
- Controllo degli agenti dalla pagina (avvio, arresto, approvazioni): solo osservazione.
- Accesso remoto: solo `127.0.0.1`, come l'host attuale.
- Altri progetti oltre a Ryzhuk Assistant (estendibile in seguito via configurazione).

## 2. Fonti dati e loro affidabilità

| Fonte | Cosa fornisce | Stabilità | Fase |
|---|---|---|---|
| Transcript Claude Code `~/.claude/projects/*Ryzhuk-Assistant*/` | sessioni, albero agenti (`subagents/agent-<id>.jsonl` + `.meta.json` con `agentType`, `toolUseId`), modello, `message.usage`, tool_use (`Edit`/`Write`/`MultiEdit`/`NotebookEdit` con `file_path`, `Bash`/`PowerShell` con `description`, `Agent`, `SendMessage`), stato `stoppedByUser` | **interno e instabile** per dichiarazione ufficiale (code.claude.com/docs/en/sessions) → best-effort | 1 |
| OpenTelemetry di Claude Code (OTLP http/json) | `claude_code.cost.usage` (USD), `claude_code.token.usage`, eventi `api_request`, attributi `session.id`, `model`, `query_source` (main/subagent/auxiliary), `agent.name`, `effort` | **ufficiale** (code.claude.com/docs/en/monitoring-usage) | 2 |
| Statusline JSON di Claude Code | `rate_limits.five_hour/seven_day.used_percentage` e `resets_at`, `cost.total_cost_usd` | **ufficiale** (code.claude.com/docs/en/statusline); presente solo per Pro/Max dopo la prima risposta API | 2 |
| Eventi interni Ryzhuk (`AssistantEventBus`, missioni, coding-agent adapter) | missioni, chiamate CLI, approvazioni, errori | sotto il nostro controllo | 3 |

Fatti verificati su un campione (1 sessione, Claude Code 2.1.287): le righe `assistant` sono una per blocco
di contenuto, quindi l'uso va contato **una volta per `message.id`** (76 righe → 29 messaggi); nessun
campo costo né rate-limit nei transcript; le sessioni avviate in un worktree vanno in una cartella di
progetto diversa (nome derivato dalla cwd), da cui la scansione di tutte le cartelle `*Ryzhuk-Assistant*`.

## 3. Architettura

Tutto nell'host esistente (`Ryzhuk.Assistant.Host`, Kestrel su `127.0.0.1`), nessun nuovo processo.

```
transcript (fs, read-only) ──► TranscriptActivityCollector ─┐
OTLP http/json (Fase 2) ─────► OtelIngestEndpoint ─────────┤
statusline script (Fase 2) ──► QuotaIngestEndpoint ────────┼──► IAgentActivityStore (SQLite) ──► API lettura ──► pagina /assistant
AssistantEventBus (Fase 3) ──► InternalActivityRecorder ───┘
```

- **Archivio:** file separato `agent-activity.db` nella cartella dati dell'host (`AssistantDataPaths`),
  non `assistant.db`: è un dato derivato e ricostruibile dai transcript, con ritenzione propria, e non deve
  mescolarsi con audit/missioni. Accesso tramite `IAgentActivityStore` (Microsoft.Data.Sqlite, come
  `SqliteAssistantStore`), schema versionato con migrazione leggera.
- **Unità isolate**, ognuna testabile da sola: parser transcript (puro, input righe → record), collector
  (filesystem + limiti), ingest OTel, ingest quota, recorder interno, store, endpoint di lettura, pagina.
- **Nessun lavoro all'avvio** oltre all'apertura dell'archivio; la raccolta transcript parte su richiesta
  (pulsante "Aggiorna") e, se abilitata, ogni N minuti (`RYZHUK_ASSISTANT_ACTIVITY_SCAN_MINUTES`, default
  spento in Fase 1).

## 4. Modello dati

Chiavi naturali per idempotenza: rileggere lo stesso transcript non crea duplicati.

**`sessions`** — `id` (sessionId Claude Code o id missione), `origin` (`claude-code` | `ryzhuk-mission`),
`project_label` (nome cartella progetto/worktree sanitizzato), `git_branch`, `started_at`, `ended_at`,
`duration_ms`, `client_version`, `status`, `source` (`transcript` | `otel` | `internal`).

**`agent_runs`** — `id` (agentId o `main:<sessionId>`), `session_id`, `parent_run_id`, `parent_tool_use_id`,
`agent_type` (es. `dotnet-implementer`, `main`), `description` (≤ 200 caratteri, sanitizzata),
`model`, `effort`, `started_at`, `ended_at`, `duration_ms`,
`outcome` (`completed` | `stopped_by_user` | `error` | `running` | `unknown`),
`input_tokens`, `output_tokens`, `cache_write_tokens`, `cache_read_tokens`, `thinking_tokens`
(NULL = sconosciuto), `cost_usd`, `cost_source` (`estimated-price-list` | `otel-official` | `unknown`),
`price_list_version`.

**Esito (`outcome`):** il parser non emette mai `completed`: lo deduce la scansione dall'inattività (file non
scritto da oltre la soglia di "in corso"). Per questo `completed` può essere sostituito da `running` se una
osservazione più recente è `running` (R18: una sessione ancora viva che riprende a scrivere torna "in corso").
`stopped_by_user` resta definitivo; `error` non viene sostituito da `running` né da `unknown` (un esito finale più recente, come `completed`, lo sostituisce, R11); `unknown` non sostituisce mai un esito noto.

**`api_calls`** — `message_id` (PK), `run_id`, `model`, token per tipo, `at`. Serve alla deduplica e al
ricalcolo dei costi quando cambia il listino.

**`actions`** — `id` (tool_use id), `run_id`, `at`, `kind` (`file_edit` | `file_create` | `command` |
`agent_spawn` | `message` | `commit` | `other_tool`), `tool_name`, `target` (percorso relativo al repo,
oppure `(fuori dal repo)`; per `command` la sola `description` dello strumento, ≤ 200 caratteri;
per `agent_spawn` il tipo di agente), `lines_added`, `lines_removed` (NULL se non noti).

**`quota_samples`** (Fase 2) — `at`, `five_hour_pct`, `five_hour_resets_at`, `seven_day_pct`,
`seven_day_resets_at`, `session_cost_usd`, `source` (`statusline`).

**`ingest_issues`** — `at`, `source`, `client_version`, `kind` (`unparsed_line` | `unknown_version` |
`file_too_large` | `link_skipped` | `skipped_file` | `rejected_payload`), `count`. Mai il contenuto della riga.

**Listino prezzi:** file `agent-pricing.json` nella cartella dati (con default incluso nel codice),
`{ "version": "2026-10-13", "valid_from": "...", "models": { "<model-id>": { "input": x, "output": y,
"cache_write_5m": z, "cache_write_1h": w, "cache_read": v } } }` in USD per milione di token. Modello non
in listino → `cost_usd` NULL e `cost_source = unknown`. La pagina mostra versione e data del listino.

**Ritenzione:** default 180 giorni (`RYZHUK_ASSISTANT_ACTIVITY_RETENTION_DAYS`), pulizia a ogni scansione.

## 5. Raccoglitori

### 5.1 Transcript (Fase 1)
- Radice: `%USERPROFILE%\.claude\projects` (override `RYZHUK_ASSISTANT_CLAUDE_PROJECTS_DIR`, validato con lo
  stesso helper di percorso locale di TASK-003b: solo `X:\`, niente UNC/device). Cartelle incluse: nome che
  contiene `Ryzhuk-Assistant` (pattern configurabile).
- Non segue link/junction/reparse point (file e antenati); limiti: file ≤ 64 MiB, riga ≤ 1 MiB (lettura
  con buffer limitato, riga più lunga → saltata e contata), ≤ 5.000 file per scansione, timeout 30 s.
- Hard link e corse con un altro scrittore dello stesso utente sotto la radice dei progetti sono fuori ambito:
  qualunque cosa venga letta, se ne estraggono solo metadati ammessi (mai testo di messaggi, comandi o file).
- Il database conserva il nome della cartella progetto così com'è su disco, codificato con trattini
  (`project_label`, `scanned_files.relative_path`); non è mai esposto dalle API.
- Un conteggio di token per chiamata oltre 10 miliardi non è un conteggio reale: la riga è trattata come
  malformata e contata in `unparsed_line`, così nessun totale può andare in overflow.
- Incrementale: per ogni file salva `(path relativo, dimensione, mtime, offset letto)`; se il file è
  cresciuto riprende dall'offset, se è più corto o cambiato rilegge da capo (idempotente per chiavi).
- Mappatura: riga `assistant` → `api_calls` (dedupe per `message.id`) e `actions` dai blocchi `tool_use`;
  `.meta.json` → `agent_runs.agent_type`, `description`, `parent_tool_use_id`, `stoppedByUser`;
  `toolUseResult` di `Edit`/`Write` → `lines_added/removed` da `structuredPatch` se presente.
- Versioni note: elenco di versioni/forme verificate; versione sconosciuta → si tenta il parsing per
  campi noti, ciò che non combacia va in `ingest_issues` e la pagina lo segnala.
- Tutte le stringhe passano da `SecretRedactor`; percorsi assoluti fuori dalla radice del repo →
  `(fuori dal repo)`; percorsi dentro → relativi con `/`.

### 5.2 OpenTelemetry (Fase 2)
- Endpoint `POST /v1/otel/v1/metrics` e `POST /v1/otel/v1/logs`, solo `application/json` (OTLP http/json),
  corpo ≤ 1 MiB, autenticati dal middleware bearer esistente (`OTEL_EXPORTER_OTLP_HEADERS=Authorization=Bearer …`).
- Conserva solo una lista chiusa di metriche/attributi (sezione 2); il resto viene scartato. Costo
  ufficiale → `agent_runs.cost_usd` con `cost_source = otel-official`, collegato per `session.id` e
  `agent.name`/`query_source`.
- Configurazione lato Claude Code nel `.claude/settings.json` del progetto (`env`):
  `CLAUDE_CODE_ENABLE_TELEMETRY=1`, `OTEL_METRICS_EXPORTER=otlp`, `OTEL_LOGS_EXPORTER=otlp`,
  `OTEL_EXPORTER_OTLP_PROTOCOL=http/json`, `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:<porta>/v1/otel`.
  Il token **non** va nel file versionato: si usa `otelHeadersHelper` o una variabile utente; da verificare
  in Fase 2 quale meccanismo ufficiale lo consente senza scriverlo su disco in chiaro.
- **Da verificare in Fase 2:** se `agent.name` dei subagent personalizzati può essere non oscurato
  ("custom" di default); in caso contrario il nome viene dal transcript.

### 5.3 Quota (Fase 2)
- Script `scripts/statusline-ryzhuk.ps1` impostato come `statusLine` del progetto: riceve il JSON su stdin,
  mostra la riga di stato abituale e invia in background a `POST /v1/assistant/agent-activity/quota` solo
  `rate_limits` e `cost.total_cost_usd`. Token letto da file nella cartella dati, mai da argomento; timeout
  ≤ 1 s; errori silenziosi, nessun blocco di Claude Code. Al massimo un invio ogni 30 s.

### 5.4 Eventi interni (Fase 3)
- `InternalActivityRecorder` sottoscrive `AssistantEventBus` e registra in modo persistente missioni,
  chiamate coding-agent, approvazioni ed errori come `sessions`/`agent_runs`/`actions` con
  `origin = ryzhuk-mission`. Chiude il punto 4 di TASK-005 (registro persistente).

## 6. API di lettura (tutte dietro `OwnerBearerAuthMiddleware`)

- `GET /v1/assistant/agent-activity/summary?range=1d|7d|30d` — totali per periodo, per tipo di agente,
  per modello; ultima quota; stato delle fonti (ultima scansione, problemi di ingest, versione listino).
- `GET /v1/assistant/agent-activity/sessions?from&to&agentType&model&outcome&limit&cursor` — elenco paginato.
- `GET /v1/assistant/agent-activity/sessions/{id}` — albero dei run con token/costi per ramo.
- `GET /v1/assistant/agent-activity/runs/{id}/actions?limit&cursor` — sequenza temporale delle azioni.
- `POST /v1/assistant/agent-activity/scan` — avvia una scansione transcript (una alla volta; se già in
  corso restituisce lo stato).
- Enum serializzati come stringhe; nessun percorso assoluto nelle risposte; limiti di paginazione ≤ 200.

## 7. Pagina "Attività agenti"

> **Superato dal §13 (2026-10-13).** Il proprietario ha giudicato questa pagina troppo tecnica; il testo
> sotto resta come riferimento per la sola sezione secondaria "Costi e consumi".

Nuova scheda di `/assistant`, in italiano, con breve spiegazione accanto a ogni campo, stesso stile e
stesso token in memoria della pagina esistente. Tutti i valori sono resi come testo (`textContent`).
1. **Riepilogo:** oggi / 7 giorni / 30 giorni — costo, token, agenti, file modificati; barre quota Max
   (5 ore, settimanale) con orario di reset e momento dell'ultima lettura (Fase 2).
2. **Sessioni:** tabella filtrabile (data, agente, modello, esito); apertura ad albero coordinatore →
   subagent con durata, token e costo per ramo; etichetta della fonte di ogni costo.
3. **Dettaglio agente:** timeline delle azioni; link al commit quando presente.
4. **Per tipo di agente:** costo medio, durata media, numero di run, quante volte fermato.
5. **Stato fonti:** ultima scansione, righe non interpretate per versione, listino in uso, fonti non attive.
Layout senza scroll orizzontale a 1366px e 390px.

## 8. Sicurezza

- Solo `127.0.0.1`; tutte le API dietro token proprietario; solo l'HTML statico è pubblico (come oggi).
- Lettura filesystem confinata, senza link, con limiti (5.1); nessuna scrittura fuori dalla cartella dati.
- Nessun prompt, risposta, contenuto file, output comandi, variabile d'ambiente o token salvato;
  `SecretRedactor` su ogni stringa; descrizioni troncate a 200 caratteri e ripulite da caratteri di
  controllo/formato (stesso sanitizer di TASK-003b).
- Ingest (OTel, quota): corpo limitato, solo JSON, lista chiusa di campi, frequenza limitata; payload
  rifiutati contati in `ingest_issues`.
- Dati provenienti da agenti e repository trattati come non fidati: mai interpretati come istruzioni, mai
  inseriti come HTML.
- Ogni fase richiede revisione `security-reviewer` prima del merge (DEC-005).

## 9. Errori e onestà dei dati

- Fonte dichiarata per ogni numero; NULL → "sconosciuto".
- Formato transcript inatteso → record saltato, contato, segnalato; il resto continua.
- Host spento → la statusline non fa nulla; OTel di Claude Code scarta i dati (accettato: i transcript
  coprono comunque token e azioni).
- Scansione oltre il tempo limite → stato `partial` con ciò che è stato salvato in modo atomico per file.

## 10. Test

- **Parser transcript** (righe finte scritte nei test): deduplica per `message.id`; collegamento padre →
  subagent via `.meta.json`; `stoppedByUser`; `Edit`/`Write`/`MultiEdit` con `structuredPatch`; percorso fuori
  dal repo; stringa con segreto oscurata; descrizione con U+202E; versione sconosciuta → `ingest_issues`.
- **Collector:** file troppo grande, riga troppo lunga, link/junction (file e antenati), lettura
  incrementale e rilettura dopo troncamento, idempotenza (due scansioni = stessi conteggi), timeout.
- **Store:** migrazione schema, ritenzione, ricalcolo costi da listino, modello non in listino.
- **API:** 401 senza token su tutte le rotte; paginazione e limiti; nessun percorso assoluto nella risposta.
- **Ingest (Fase 2):** payload OTLP json di esempio → costo ufficiale; corpo troppo grande, content-type
  errato, senza token → rifiutati; quota fuori range rifiutata.
- **Pagina:** `scripts/smoke-panel.ps1` esteso alla nuova scheda (desktop e mobile, nessun errore console).
- Gate: `scripts/verify.ps1`; mai sui dati reali in `%LOCALAPPDATA%\RyzhukAssistant`.

## 11. Fasi e criteri di accettazione

**Fase 1 — registro + transcript + pagina.** Accettata quando: una scansione su una copia dei transcript
reali (in cartella temporanea) produce sessioni, albero agenti, token deduplicati, costi stimati con
versione del listino e azioni sui file; la pagina li mostra; nessun prompt/contenuto nel database
(verificato con un test che cerca stringhe note del fixture); gate verde; revisione di sicurezza approvata.

**Fase 2 — OTel + quota.** Accettata quando: una sessione Claude Code reale con telemetria attiva fa
comparire costo `otel-official` e le barre quota con reset; il token non è scritto in chiaro in file
versionati; gate verde; revisione di sicurezza approvata.

**Fase 3 — eventi interni persistenti.** Accettata quando: missioni e chiamate coding-agent
sopravvivono al riavvio dell'host e compaiono nella stessa pagina con `origin = ryzhuk-mission`.

## 12. Punti aperti (da chiudere nel piano o in Fase 2)

1. Meccanismo ufficiale per passare il bearer agli export OTel senza scriverlo in chiaro.
2. Possibilità di non oscurare `agent.name` dei subagent personalizzati.
3. Valori del listino prezzi iniziale: da compilare con i prezzi pubblicati alla data, con fonte citata.
4. Collocazione nel piano Fase 1 rispetto a TASK-003c/004/005/002 (proposta: TASK-006 dopo TASK-003c).

## 13. Revisione 2026-10-13 — roadmap prima di tutto

**Decisione del proprietario** (dopo l'anteprima v1, giudicata "piena di dati e tecnicismi"): vuole vedere
la **roadmap completa** del progetto, cosa è stato fatto e **da chi**, in **italiano semplice**; il task in
esecuzione con una spiegazione breve e comprensibile; i task futuri; cosa hanno fatto gli agenti e, se ci
sono state **variazioni non previste**, una nota breve su cosa è successo. Anteprima approvata:
artifact "Ryzhuk Assistant · a che punto siamo" (v2). Prevale su §7 e sull'ordine di §11.

### 13.1 Il file roadmap
- `docs/ROADMAP.json` nel repository, in italiano, **scritto e aggiornato dagli agenti** (`docs-sync`) a
  ogni passo chiuso: cosa è stato fatto, da chi, eventuali imprevisti. È la fonte della parte principale
  della pagina; il codice non inventa contenuti.
- Schema (snake_case): `{version: 1, updated_at, project, phases: [{id, title, status, completed_on?,
  tasks: [{id, title, status, summary, now?, steps: [{title, status, note?}], work: [{role, agent_type?,
  what}], issues: [{title, text}], result?}]}]}`.
- Stati: fase `done | in_progress | todo`; task `done | in_progress | paused | blocked | next | todo`;
  passo `done | in_progress | todo`. Stato sconosciuto → `unknown` (mostrato come "sconosciuto"), mai errore.
- Il file è dato non fidato: limite 256 KiB, nessun link/junction, ogni stringa passa da `SecretRedactor`,
  `UntrustedText.StripInvisible` e `UntrustedText.Bound`; reso solo con `textContent`.
- Trovato sotto la radice del repository individuata come in TASK-003b (`RYZHUK_ASSISTANT_SOURCE_ROOT` o
  risalita dalla cartella dei binari).

### 13.2 Pagina
Sezione principale di `/assistant` ("A che punto siamo"), una colonna, stile esistente:
1. riga di conteggio (fasi/task per stato);
2. **Adesso**: il task in corso con la spiegazione breve e la barra dei passi;
3. **Roadmap** per fase: ogni task apribile con passi, "Chi ci ha lavorato", "Imprevisti", "Risultato";
4. **Agenti al lavoro** (automatico, dai transcript): per ogni task gli agenti che ci hanno lavorato
   (tipo, descrizione breve, quando, durata, esito), collegati al task tramite il branch git
   (`task/006-…` → `TASK-006`, `task/003b-…` → `TASK-003b`); sessioni senza branch di task → "non collegato".
   Ogni run segue l'ULTIMO branch visto nelle proprie righe (senza branch: quello della sessione, a sua volta l'ultimo
   visto); un subagente il cui padre sta in un altro gruppo compare al primo livello del proprio gruppo.
   Limite noto: una sessione principale che attraversa più task è attribuita per intero all'ultimo;
   l'interruttore dei file "avvelenati" (3 scarti non transitori) limita gli scarti per scansione, non in totale;
   dopo la migrazione dello schema v2 i run i cui transcript sono oltre `MaxFiles` o la ritenzione mantengono
   l'attribuzione precedente (quella della sessione); se lo stesso `message.id` compare in due transcript,
   il costo resta al primo ingerito;
5. **Costi e consumi** (secondario, in fondo): token e costo stimato per task e per tipo di agente, con
   versione del listino; ignoto = "sconosciuto".

### 13.3 Cosa cambia nel resto della specifica
- Transcript (§5.1) ridotto a: sessioni, run degli agenti, chiamate API deduplicate (token → costo con il
  listino di §4). La tabella `actions` non serve in questa revisione; resta solo il numero di file
  modificati per run. Limiti, redazione e sicurezza di §5.1/§8 invariati.
- API (§6) ridotte a: `GET /v1/assistant/roadmap`, `GET /v1/assistant/agent-activity/tasks`
  (agenti e consumi raggruppati per task), `POST`/`GET /v1/assistant/agent-activity/scan`.
- Nessuna scansione periodica in questa revisione: la scansione parte dal pulsante "Aggiorna".
- Fasi 2–3 (OTel, quota, eventi interni) invariate, dopo questa.

### 13.4 Accettazione
La pagina mostra la roadmap reale dal file, il task in corso, i futuri e gli imprevisti in italiano; un
file roadmap mancante, troppo grande o malformato produce un messaggio chiaro e non rompe la pagina;
l'elenco agenti per task compare dopo "Aggiorna" su una copia temporanea dei transcript; il processo
(`docs-sync`, skill `ryzhuk-task`, `AGENTS.md`) impone l'aggiornamento della roadmap a ogni passo chiuso;
gate verde; smoke del pannello verde; revisione di sicurezza approvata.
