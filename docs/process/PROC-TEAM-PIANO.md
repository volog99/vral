> Superseded as rule source by PROCESSO.md sec. 13 (kept in place: cited by PROCESSO.md); current rules: docs/process/PROCESSO.md
# PROC-TEAM — Piano della squadra AI (approvato dall'owner il 2026-10-21)

Stato: **approvato, in attuazione**. Regole operative: `PROCESSO.md` §13. Guida owner: `SQUADRA.md`. Decisione: DEC-029.
Questo file è input di progetto: una voce qui non significa "implementato" finché il blocco non è unito a `main`.

> **Nota di riuso (2026-10-21, in attuazione):** lo stato dei task resta in `STATO.json` gestito da `stato.py` (§7 di PROCESSO, già con macchina a stati e ledger); `rt` lo usa e lo estende (motore, costo, codice causa) invece di creare `tasks/<id>.json`. Allo stesso modo `rt` richiama i bot esistenti (Sentinella, Postino, Cassiere, Pulitore, `make-brief`, `review-dispatch`, `close-flow`) e non li duplica.
Decisioni già prese dall'owner: budget di circa 150 $/mese; lavoro sia sul PC Windows sia in cloud; revisore = ChatGPT Plus (Codex).

## Contesto
Oggi solo Claude sviluppa il progetto: 9 subagenti in `.claude/agents/`, coordinatore Sonnet e circa 20 script PowerShell separati.
- DeepSeek non è collegato: il passaggio sarebbe manuale.
- La revisione avviene tra modelli Claude, quindi DEC-005 è rispettata solo formalmente.
- Il CI è diverso dal gate locale; lo stato dei task (`STATO.json`) vive fuori dal repo; gli script assumono Windows.

**Obiettivo.** L'owner scrive solo le idee. Un orchestratore unico pianifica e decide. Un **bot unico** fa tutto il lavoro meccanico. Gli esecutori AI ricevono task piccoli, completi e verificabili. Gli sprechi di token sono minimi, nessuna sessione resta bloccata, tutto è tracciato e facile da rivedere.

## 1. Principi (validi per ogni scelta)
- **P1 — Prima il bot, poi l'AI.** Tutto ciò che è deterministico lo fa il bot: git, worktree, brief da template, raccolta del contesto, selezione dei test, gate, stato, documenti di stato, costi, notifiche. L'AI fa solo quello che richiede giudizio: specifiche, codice, revisione.
- **P2 — Contesto minimo e preciso.** Nessun agente legge un file intero se non è indispensabile. Riceve intervalli `file:inizio-fine` già pronti.
- **P3 — Sessione corta e usa e getta.** Ogni task è eseguito in una sessione headless nuova con solo il suo brief. L'orchestratore conserva solo riepiloghi.
- **P4 — Contratti verificabili.** Brief, report, review e stato hanno uno schema che il bot valida. Un output non valido viene rifiutato, non interpretato.
- **P5 — Nessun tentativo alla cieca.** Ci sono limiti fissi a round, turni, tempo e costo; dopo il limite scatta l'escalation, non un altro tentativo.
- **P6 — Una fonte per ogni informazione.** I documenti di stato li genera il bot; la conoscenza scritta a mano ha un solo file di riferimento.

## 2. La squadra (3 account, circa 150 $/mese)
| Ruolo | Chi | Account |
|---|---|---|
| Orchestratore: idea → spec → piano a blocchi → routing → decisione di merge | Claude Opus 5.5 (Claude Code) | Claude Max 5x (100 $) |
| Implementatore per sicurezza, gate e hook | Sonnet 5.5 (agenti esistenti) | incluso |
| Implementatore per feature, test, panel, script | DeepSeek V4 Pro, eseguito dentro Claude Code tramite l'endpoint Anthropic ufficiale | API prepagata (15–30 $, con tetto) |
| Lavori meccanici residui | DeepSeek Flash / Haiku | — |
| Revisore indipendente (altra famiglia di modelli) | Codex (`codex exec`, plugin ufficiale `codex-plugin-cc`) | ChatGPT Plus (20 $) |
| Revisore di sicurezza | Opus (`revisore-sicurezza`) | incluso |
| **Bot** | `rt` (PowerShell 7, gira su Windows e Linux) | — |

Restano esclusi Google, OpenRouter e Copilot: avrebbero ruoli duplicati e più account.
Max 20x si valuta solo se il registro mostra limiti raggiunti spesso.

## 2b. L'ufficio: organigramma (al massimo 2 livelli di AI)
```
                 OWNER (idee, approvazioni)
                        │
        DIRETTORE = Orchestratore (Opus) ── unico "capo" AI
                        │
   SEGRETERIA = bot `rt` (non AI): agenda, pratiche, contabilità, archivio,
                notifiche, controlli — "capo reparto" deterministico
                        │
 ┌──────────────┬───────┴───────┬───────────────┬──────────────┐
 PROGETTAZIONE  SVILUPPO         QUALITÀ         SICUREZZA      ARCHIVIO
 Direttore      dotnet/pannello/ scrittore-test, revisore-       sincronizzatore-
 (schede,       script           Codex           sicurezza       doc, esploratore
 blocchi)       (DeepSeek/Sonnet) revisore-codice (Opus)          (Haiku)
                                 riparatore-test
```
**Perché non ci sono "capi reparto" AI.**
- Ogni livello di AI in più rilegge il contesto: i token si moltiplicano.
- Ogni passaggio aggiunge latenza e un punto in cui l'informazione si deforma, come nel gioco del telefono senza fili.
- Gli errori di un livello si sommano a quelli del successivo.

Smistare il lavoro, coordinare, seguire i passaggi e fare i controlli sono compiti deterministici. Li fa la segreteria `rt`, con le regole R3 (routing) e R4 (review): costo zero ed esito sempre uguale.

**Reparti = agenti specializzati.** Gli agenti di `.claude/agents/` esistono già. Ognuno ha queste caratteristiche:
- un compito solo;
- un modello adatto al compito;
- strumenti minimi;
- perimetro dei file consentito;
- formato del report fisso.

Si riusano tutti; se ne aggiunge uno nuovo solo quando un tipo di task si ripete e non ha un agente adatto.

**Quando un capo reparto AI può servire.** Solo se un reparto ha più di 3 task paralleli in modo continuativo, per esempio nella Fase 11. Va deciso con i dati del registro e con una decisione approvata dall'owner.

## 3. Il bot unico `rt` (Ryzhuk Team)
È un solo punto d'ingresso, `scripts/rt.ps1 <comando>`.
- **All'inizio fa da facciata:** richiama gli script esistenti (`new-task`, `make-brief`, `context-pack`, `lint-brief`, `pick-reviewer`, `verify`, `close-task`, `status`, `check-docs`, `select-tests`, `cloud-notify.sh`).
- **In seguito li assorbe**, così il numero di script diminuisce invece di crescere.

| Comando | Fa |
|---|---|
| `rt new <id>` | crea branch e worktree, il fascicolo del task e lo stato iniziale in `STATO.json` (`in_coda`, via `stato.py`) |
| `rt brief <id>` | genera il brief dal template con il context pack (intervalli esatti) e lo valida con `lint-brief`. Rifiuta percorsi o simboli inesistenti |
| `rt run <id> -Engine x` | lancia l'esecutore headless con limiti, timeout e watchdog; valida il report JSON; aggiorna lo stato |
| `rt review <id>` | sceglie un revisore di famiglia diversa e ne valida il JSON; dopo 2 round negativi fa escalation |
| `rt gate <id>` | esegue `verify.ps1` con fast e le classi Slow toccate, oppure il gate completo; ne restituisce il riassunto compatto |
| `rt close <id>` | merge, gitleaks, push, aggiornamento automatico dei documenti di stato, pulizia |
| `rt ctx <query>` | recupera informazioni: simbolo, sezione di un documento o ID di decisione → `file:inizio-fine` |
| `rt status` / `rt budget` | coda, stato dei task, spesa per motore, limiti, approvazioni in attesa |
| `rt approve <id>` / `rt stop` / `rt resume` | approvazioni asincrone e interruttore di emergenza |
| `rt doctor` | trova e ripara lock scaduti, worktree orfani, processi propri rimasti appesi e stato incoerente |

**Macchina a stati del task.** Resta quella esistente di `STATO.json` via `stato.py` (PROCESSO §7 e §13 R8); `rt` la usa e rifiuta le transizioni non valide (per esempio merge senza gate verde).

**Registro**: il ledger esistente di `STATO.json`/`stato.py` (PROCESSO §7, §13 R8), esteso in append-only con: data e ora, task, fase, motore, sessione, durata, token in ingresso e uscita, token in cache, costo, esito, codice causa (§6b).

## 4. Strategie contro lo spreco di token
1. **Indice di recupero generato dal bot**, rigenerato a ogni merge e quindi mai obsoleto:
   - `symbols` (indice Roslyn già esistente in `ref.ps1`);
   - `docs` (titoli → `file:riga`);
   - `decisions` (DEC-ID → riga);
   - `tests` (classe di test → file).
   Gli agenti chiedono `rt ctx`, non esplorano.
2. **Guardia sulle letture.** L'hook esistente `guard-read` viene esteso: una `Read` senza `offset/limit` su file oltre ~200 righe viene negata, con il suggerimento di usare `rt ctx`, salvo una lista di eccezioni (per esempio NEXT a sezioni).
3. **Brief autosufficiente:** obiettivo, criteri, file con gli intervalli, firme da rispettare, comandi di verifica. L'esecutore non deve cercare nulla.
4. **Cache dei prompt:**
   - prefisso stabile (CLAUDE.md breve e immutabile, definizioni degli agenti fisse);
   - parte variabile in fondo al brief;
   - sfrutta la cache automatica di DeepSeek, che costa una frazione.
   - `CLAUDE.md` e `AGENTS.md` hanno un tetto di righe controllato dal bot.
5. **Modello giusto per ogni compito:** Opus solo per decidere, DeepSeek per scrivere, Haiku/Flash per il lavoro meccanico. Livello di effort basso per gli esecutori.
6. **Output brevi e strutturati:** report JSON di al massimo 15 righe (l'hook `report-contract` esiste già). Log e output di test non entrano mai nel contesto: il bot riassume e indica `file:riga` del primo errore.
7. **Sessioni nuove per ogni task** (`claude -p` con `--max-turns` e un tetto di costo). L'orchestratore fa `/clear` tra un'idea e l'altra e mantiene solo `rt status`.
8. **Il bot evita lavoro all'AI:** test da eseguire (`select-tests`), formattazione (hook `format-cs`), documenti di stato, voci di changelog da template, operazioni git, testo delle PR.
9. **Diff piccoli,** al massimo 300 righe per slice, con test rossi prima: meno rilettura e review più economica.

## 5. Sessioni: niente blocchi né attese
- **Gli esecutori non chiedono mai nulla durante il lavoro.** Girano headless con permessi predefiniti (allowlist del worktree); un'operazione non permessa fallisce subito invece di restare in attesa. Se il brief è ambiguo rispondono `BLOCKED` con la domanda nel report. L'orchestratore risponde o porta la domanda all'owner.
- **Nessuna plan mode e nessun `AskUserQuestion` negli esecutori.** Le uniche domande all'owner le fa l'orchestratore, solo nei punti di approvazione.
- **Le approvazioni sono asincrone:** finiscono in coda (`rt approve`) con notifica Telegram. Nel frattempo l'orchestratore porta avanti altri task indipendenti e non resta mai fermo ad aspettare.
- **Watchdog in `rt run`:**
  - timeout per fase;
  - battito (heartbeat) controllato sul report o sui file;
  - alla scadenza termina solo il processo che ha avviato lui (file PID).
- **Lock con rilevamento dei lock scaduti:** il lock di verify esiste già. `rt doctor` gira all'avvio di ogni sessione tramite l'hook SessionStart.
- **Limiti di uso o errori del fornitore:** il bot riconosce il rate limit e rimette in coda il task con un'attesa; dopo N errori passa al motore di riserva previsto dalla tabella di routing e lo registra.
- **Ripresa idempotente:** ogni comando `rt` è ripetibile e riparte dallo stato del task, quindi una sessione caduta non perde lavoro.
- **Parallelismo controllato:** al massimo 2–3 task insieme e solo se i loro `allowed_paths` non si sovrappongono (lo controlla il bot). Vale anche la regola della RAM già esistente.

## 6. Le fasi dello sviluppo (chi fa cosa e come si controlla)
| # | Fase | Chi | Prodotto | Controllo automatico |
|---|---|---|---|---|
| 1 | Idea | owner | messaggio `Idea: …` | — |
| 2 | Scheda | Opus | spec breve: obiettivo, criteri osservabili, fuori perimetro, rischi | schema validato da `rt`; **approvazione owner** |
| 3 | Blocchi | Opus | task in ROADMAP con criteri, `allowed_paths`, motore, stima | `rt` controlla ID, dipendenze, percorsi esistenti, sovrapposizioni |
| 4 | Brief | **bot** | brief e context pack | `lint-brief` = BRIEF OK, riferimenti esistenti |
| 5 | Test rossi | DeepSeek o Sonnet | test che falliscono per i motivi attesi | `rt gate`: build verde, test nuovi rossi |
| 6 | Codice | DeepSeek o Sonnet | diff dentro `allowed_paths` e ≤ 300 righe | bot: perimetro, dimensione, formattazione, gate fast |
| 7 | Review | Codex, Sonnet o Opus (famiglia diversa) | review JSON: bloccanti / facoltativi con posizione | schema; al massimo 2 round, poi escalation |
| 8 | Gate | **bot** | riassunto compatto del gate | verde obbligatorio |
| 9 | Merge | owner `rt approve`, poi **bot** `rt close` | merge, push, documenti di stato aggiornati | gitleaks, fast-forward, `check-docs` |

## 6b. Miglioramento continuo di ogni fase (retrospettiva)
**1. Dati raccolti dal bot, a costo zero.**
- Ogni fase scrive nel registro durata, token, costo, round, esito e un **codice causa** in caso di fallimento.
- I codici causa sono fissi: `REF_MISSING`, `SCOPE`, `BUILD`, `TEST_LOGIC`, `FLAKY`, `REVIEW_BLOCKER`, `TIMEOUT`, `RATE_LIMIT`, `BRIEF_AMBIGUO`, `BLOCKED_QUESTION`, `COST_CAP`.
- Il formato del report degli agenti obbliga a indicarlo.

**2. Quando scatta l'analisi.**
- Ogni 5 task chiusi, oppure quando una fase supera una soglia: costo o durata oltre 1,5 volte la mediana, oppure lo stesso codice causa per 2 volte.
- Il bot esegue `rt retro` e genera un riepilogo di al massimo 30 righe per ogni fase: mediane, tendenza, prime 3 cause, task anomali con il link al fascicolo.

**3. Analisi dell'AI, solo sul riepilogo.**
- L'orchestratore legge solo il riepilogo, non i log.
- Propone **al massimo 3 miglioramenti**. Ognuno indica causa, modifica (a regola, template, brief, routing, agente, bot o test), effetto atteso misurabile e costo.

**4. Decisione e verifica.**
- L'owner approva o scarta ogni proposta.
- Ogni miglioramento approvato diventa un blocco con brief, review e gate, e viene registrato come DEC-xxx.
- Alla retrospettiva successiva il bot confronta prima e dopo:
  - se la metrica non migliora, la modifica viene **annullata**;
  - se migliora, viene consolidata.

**5. Archivio.**
- `/resoconto` e `docs/process/CONSUMI.md` (il file `RETRO.md` non esiste) contengono una riga per ogni retrospettiva: data, metriche chiave, decisioni, esito.
- È append-only e viene ruotato quando cresce.

**Cosa può cambiare con una retrospettiva:**
- template dei brief e lista dei riferimenti obbligatori;
- tabella di routing e livello di effort;
- definizioni degli agenti;
- soglie e limiti;
- test mancanti ricorrenti;
- comandi `rt`.

**Cosa non può cambiare senza owner:** le regole R1, R5 e R7 (comando, gate, budget); R6 (approvazioni) è stata rimossa dall'owner il 2026-10-29 (DEC-038).

## 7. Cause di errore previste e prevenzione
| Rischio | Prevenzione |
|---|---|
| Percorsi, funzioni o API inventati | Il brief contiene solo riferimenti verificati dal bot; build e test rossi prima; il revisore controlla sul codice reale |
| Modifiche fuori perimetro | `allowed_paths` controllati dal bot; diff fuori perimetro rifiutato |
| Diff troppo grande o review superficiale | Tetto di 300 righe; review strutturata con posizione obbligatoria |
| Cicli di tentativi | Al massimo 2 round di review e 2 fallimenti di gate, poi diagnosi (`riparatore-test`) o escalation |
| Test instabili | Una sola riesecuzione automatica; mai quarantena; diagnosi obbligatoria |
| Costi fuori controllo | Tetto per task, per giorno e per mese; credito prepagato; blocco al 100% |
| Sessione bloccata | Esecutori headless senza domande, watchdog, approvazioni asincrone, `rt doctor` |
| Conflitti tra task paralleli | Nessuna sovrapposizione di `allowed_paths`; merge solo tramite il bot |
| Documentazione disallineata | Documenti di stato generati; `check-docs` nel gate di chiusura |
| Fuga di segreti | Chiavi solo in env o secrets; gitleaks prima del push; hook di guardia |
| Danni ai dati reali | `rt` imposta sempre le variabili `RYZHUK_ASSISTANT_*` temporanee |
| Differenze tra PC e cloud o CI | Il CI esegue lo stesso `verify.ps1`; script compatibili con pwsh multipiattaforma |
| Output dell'AI non conforme | Schema JSON validato; un output non conforme viene rifiutato e rimandato una sola volta |
| Fornitore non disponibile | Motore di riserva da tabella; evento registrato |
| Istruzioni malevole dentro contenuti esterni | Esecutori senza web per default; i contenuti esterni restano dati |

## 8. Ordine della documentazione
- **Mappa unica** `docs/DOCUMENTATION_INDEX.md`. Ogni tipo di informazione ha **un solo** file:
  - regole → `PROCESSO.md`;
  - stato → `ROADMAP.json` (progetto) e `STATO.json` via `stato.py` (task, PROCESSO §7);
  - decisioni → `CHANGELOG-DECISIONS.md`;
  - guida owner → `SQUADRA.md`.
- **Generati (mai a mano):** `NEXT.md`, le righe di stato del README e il riepilogo di stato, prodotti da `rt close`.
- **Scritti a mano:** spec, decisioni, regole, ognuno con un'intestazione di 3 righe (scopo, proprietario, aggiornato al).
- **Rotazione:** `AI-HANDOFF.md` e il registro si archiviano oltre una certa dimensione. `check-docs` verifica link, ID, indice e limiti di dimensione.
- **Fascicolo del task**: brief, report, review ed esito del gate raccolti in un unico posto per task (posizione decisa in SETUP-1, coerente con `STATO.json`).

## 9. Guida per l'owner
Testo unico: `docs/process/SQUADRA.md` (qui non si ripete).

## 10. Regolamento
Testo unico: `docs/process/PROCESSO.md` §13, regole R1–R13 (qui non si ripetono).

## 11. Priorità: sviluppare l'assistente locale (questo repository)
Lo scopo della squadra è **sviluppare Ryzhuk Assistant**, non costruire strumenti. Il processo esistente funziona già (worktree, brief, `ref.ps1`, `context-pack`, gate, `close-task`). Quindi:
- solo **2 blocchi di setup** brevi prima di tornare al prodotto;
- tutto il resto del bot (sezioni 3–8) si costruisce **solo quando il registro mostra un bisogno reale**, al massimo **1 blocco di processo ogni 4 task di prodotto**.

### Fase A — Setup minimo (circa 2 blocchi, poi subito il prodotto)
1. **SETUP-1 — Regole e motori collegati.**
   - Documenti: `SQUADRA.md` (guida), §13 con R1–R13 in `PROCESSO.md`, riferimenti in `AGENTS.md`/`CLAUDE.md`/indice.
   - Bot: `rt run` (claude o deepseek headless, `--max-turns`, timeout, watchdog, tetto di costo, report JSON), `rt review` (Codex con `codex exec` e schema), registro con codici causa, `rt status`, `rt stop`, `rt retro` (riepilogo deterministico per fase).
   - Il resto resta sugli script esistenti.
   - Implementatore Sonnet; revisione `revisore-sicurezza`, perché tocca processi e segreti.
2. **SETUP-2 — Verifica dei motori.** Un ping a ogni motore e un task fittizio fatto girare da DeepSeek con review Codex. Controlli: diff nel perimetro, report valido, riga di registro, `stop` e watchdog funzionanti.

### Fase B — Sviluppo dell'assistente (ordine di `docs/ROADMAP.json`)
Task ancora aperti in `docs/ROADMAP.json` al 2026-10-21: TASK-025 (percezione), TASK-026 (ricerca profonda), TASK-027 (fonti con protezione SSRF), TASK-033 (installer), TASK-045 (in corso), TASK-046, TASK-047, TASK-048; TASK-023 è dell'owner. L'intestazione di `NEXT.md` che citava 029/031/024 era superata (sono `done`).

Il routing si decide **per fetta**, al momento del brief, con R3/R4:
- fetta che tocca un'area della lista di `revisore-sicurezza` (capability, policy, SSRF, segreti, sandbox…) → Sonnet, revisione Codex + `revisore-sicurezza`;
- fetta ordinaria (contratti e DTO, pannello, test, documentazione, logica senza permessi) → DeepSeek Pro, revisione `revisore-codice`.

**Pilota DeepSeek:** la prima fetta ordinaria del prossimo task aperto in ROADMAP, scelta in SETUP-2 e annotata nel registro. Si confronta con una fetta Sonnet recente (costo, round, tempo).

### Fase C — Miglioramenti del processo, solo "just in time"
Nell'ordine, **solo se il registro lo giustifica:**
- **`rt ctx` con indice e guardia sulle letture,** se i token in ingresso per task superano la soglia;
- **schede delle idee e approvazioni asincrone via Telegram;**
- **parità tra CI e gate e documenti di stato generati,** se il CI diverge;
- **`rt doctor`,** se si presentano blocchi di sessione.

Ogni miglioramento è un blocco con brief, review e gate, e richiede l'approvazione dell'owner.

## 12. Verifica
- Ogni blocco passa dal gate secondo la politica di PROCESSO §5 (GATEPOL: fast con le Slow toccate; gate completo solo per sicurezza, script di gate o diff oltre 1000 righe). Ogni script ha un self-test in una cartella temporanea.
- **SETUP-1/2:**
  - un task fittizio con DeepSeek produce un diff nel perimetro, un report valido e una riga di registro;
  - un timeout simulato viene terminato dal watchdog;
  - il tetto di costo e `stop` bloccano `run`;
  - un bug inserito apposta viene segnalato da Codex in JSON valido.
- **Prodotto:** ogni TASK chiuso su `main` con gate verde, criteri del brief dimostrati dai test e riga di registro con costo e round. Dopo il pilota si confrontano costo e qualità con una fetta Sonnet recente.

## 12b. Livelli ed esperienza degli agenti (idea dell'owner, 2026-10-21)
**Premessa.** Un modello AI non si "motiva": ogni sessione parte da zero, non ricorda i punti e non ci tiene.
I punti però sono molto utili come **reputazione misurata**, che il bot usa per decidere a chi affidare il lavoro, con quanta fiducia e con quanti controlli. È lo stesso effetto della motivazione, ottenuto per selezione: chi lavora bene riceve più lavoro e più fiducia, chi sbaglia riceve compiti più piccoli e più controlli, oppure viene corretto.

**Chi ha un livello.** La coppia *ruolo × motore*, per esempio `implementatore-dotnet@deepseek` o `revisore@codex`. Lo stesso ruolo su motori diversi ha un rendimento diverso.
- Si parte tutti dal **livello 1, con 0 XP**.
- I dati stanno in `STATO.json` / ledger, nella sezione `agents`, e sono calcolati **solo dal bot `rt`** dai fatti registrati. Non contano mai le dichiarazioni dell'agente.

**XP di un task = base × moltiplicatori** (deterministico):
- Base dalla **grandezza**: righe di diff, numero di criteri, file toccati. Da 10 a 50 XP.
- Moltiplicatore di **importanza**: ×1 ordinario, ×1,5 fase in corso di ROADMAP, ×2 area sensibile.

| Evento (dal registro) | XP |
|---|---|
| Task chiuso: gate verde e review senza bloccanti al primo giro | +100% della base |
| Chiuso al secondo giro | +50% |
| Sotto la stima di costo e tempo | +10% |
| Revisore: un bloccante confermato da un fix | +15 per ciascuno |
| Gate rosso per colpa propria (BUILD, TEST_LOGIC) | −25% |
| Modifica fuori perimetro (SCOPE) o dati inventati (REF_MISSING generato dall'agente) | −50% |
| Task fallito dopo i limiti (R11) | −100% della base |
| **Regressione scoperta dopo il merge** (commit annullato o fix con trailer `Task:` che punta al task) | −150% all'autore, −50% al revisore che non l'ha vista |
| Revisore: bloccante falso (respinto con prova) | −10 |

**Errori che non sono dell'agente.**
- `BRIEF_AMBIGUO`, `RATE_LIMIT`, `FLAKY` registrato, `COST_CAP` del sistema: penalità a **nessuno** oppure al brief, cioè all'orchestratore, che ha un proprio punteggio.
- I punti non si guadagnano mai "facendo di più": un diff più grande del necessario non aumenta la base oltre la stima del brief.

**Livelli e conseguenze reali:**
| Livello | XP | Effetto |
|---|---|---|
| 1 Apprendista | 0 | fette ≤ 150 righe, review sempre doppia, effort alto |
| 2 Junior | 300 | fette ≤ 300 righe, review normale (R4) |
| 3 Senior | 900 | può ricevere più fette in sequenza dello stesso task |
| 4 Esperto | 2000 | preferito nel routing per il suo tipo di task, a parità di costo |
| 5 Maestro | 4000 | candidato a "capo reparto", sempre con decisione dell'owner (§2b) |

**Regole fisse:**
- Nessun livello toglie il gate o la review di sicurezza (R5; R6 rimossa, DEC-038). Il livello cambia solo la dimensione, la priorità e i controlli aggiuntivi.
- **Retrocessione:** sotto la soglia si scende di livello; con 3 fallimenti consecutivi si torna al livello 1 e scatta un'analisi R13 sulla definizione dell'agente (prompt, modello, strumenti).
- **Anti-trucco:** gli eventi vengono solo dal registro, dal gate e da git, mai da quello che dichiara l'agente. Gli XP sono visibili all'agente (§12c), ma non si possono falsificare.

**Dove si vede:**
- `rt status` mostra la classifica (livello, XP, % di successo, costo medio per coppia ruolo × motore).
- La retrospettiva R13 propone promozioni e retrocessioni del routing usando questi dati.

### 12c. Il sistema come videogioco: motivare davvero gli agenti (owner, 2026-10-21)
**Come si "motiva" un modello.** Il comportamento di un modello dipende solo da ciò che ha nel contesto mentre lavora. Quindi la motivazione va costruita **dentro il prompt** di ogni missione:
- regole del punteggio chiare e visibili prima di iniziare;
- la propria storia (livello, record, errori passati);
- una verifica prima della consegna.

Si sostituisce la regola "XP nascosti" di §12b: ora **gli XP si vedono**, ma restano calcolati **solo** dal bot sui fatti. Barare è inutile, perché i punti arrivano solo da prove: test rossi prima, gate, controllo del perimetro, regressioni scoperte dopo.

**Niente sessioni sempre aperte.** Una sessione lunga accumula contesto: costa sempre di più, peggiora la qualità e si blocca più spesso. La continuità la dà la **scheda personaggio**:
- un file per ogni coppia ruolo × motore, iniettato all'inizio di ogni missione (circa 300 token);
- contiene livello, XP, serie positiva in corso, record personale e le **5 lezioni principali** tratte dai suoi errori passati;
- l'agente "ricorda" chi è e cosa ha sbagliato, ma lavora sempre in una sessione nuova e pulita;
- le lezioni le aggiorna il bot dai codici causa; l'orchestratore ne riscrive il testo solo durante la retrospettiva R13.

**Meccaniche di gioco** (tutte calcolate dal bot):
| Meccanica | Come funziona |
|---|---|
| **Missione con taglia** | il brief mostra gli XP in palio, i criteri di vittoria e il tempo di riferimento (mediana dei task simili) |
| **Bonus velocità** | +20% se finisce sotto il tempo di riferimento, **solo** se il gate è verde e la review è pulita al primo giro: la velocità non vale mai più della qualità |
| **Efficienza** | bonus se i turni e i token sono sotto la mediana del tipo di task |
| **Serie positiva** | ogni missione consecutiva superata al primo giro dà +10% cumulabile (massimo +50%); un fallimento azzera la serie |
| **Obiettivi sbloccabili** | es. "10 missioni senza regressioni", "primo task di sicurezza pulito", "revisore infallibile"; ciascuno dà XP una tantum e compare nella scheda |
| **Sblocchi di livello** | i livelli aprono missioni più grandi e aree più delicate: le "missioni boss" (sicurezza, gate) richiedono livello ≥ 3 |
| **Duello** | 1 missione ogni 10, solo se ordinaria: due motori fanno la stessa fetta, vince chi passa gate e review con il punteggio migliore. Il vincitore prende XP doppi, il perdente zero. Serve a misurare quale motore conviene; costa una fetta in più, quindi resta raro |
| **Classifica e stagioni** | classifica mensile (stagione) in `rt status`; i livelli restano, la classifica riparte ogni mese |
| **Autovalutazione** | prima di consegnare, l'agente compila la checklist dei criteri e stima il proprio punteggio. Se la stima è molto più alta del reale, perde XP: impara a controllarsi |

**Il prompt di ogni missione** (generato dal bot, parte fissa per sfruttare la cache):
1. scheda personaggio;
2. regole del punteggio;
3. missione con taglia e tempo di riferimento;
4. brief;
5. checklist di autovalutazione.

**Verifica che funzioni davvero.** Per le prime 20 missioni metà parte con la cornice di gioco e metà senza, assegnate a caso dal bot. La retrospettiva R13 confronta il primo giro superato, i round, il costo e il tempo. La cornice resta solo se migliora i numeri, altrimenti si tengono solo i livelli di §12b.

**Attuazione:** fa parte del bot di SETUP-1, tramite registro e codici causa, che sono già previsti.
- Il calcolo XP e i livelli sono una funzione pura con test a tabella.
- Le soglie e i pesi stanno in un solo file di configurazione, modificabile solo con decisione dell'owner, cioè una regola R14 da aggiungere in PROCESSO §13.
