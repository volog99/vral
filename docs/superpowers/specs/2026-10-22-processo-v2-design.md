> Superseded: status implemented (2026-10-26), body kept as history; current rules: docs/process/PROCESSO.md (sec. 15)
# Processo di sviluppo v2 — progetto

Data: 2026-10-22. Stato: **attuato** (nota 2026-10-26: `process_version: 2`, regole in `PROCESSO.md` §15; testo sotto storico) - era: bozza (vedi §1; l'avvio dell'attuazione lo decide il proprietario). Nasce da un'intervista con il proprietario.
Sostituisce, una volta attuato, `docs/process/PROCESSO.md` (che resta la fonte unica delle regole e va riscritto più corto).

## 1. Obiettivo
Meno tempo, meno token, meno complessità per task, **senza abbassare i controlli di sicurezza**. La qualità non è il problema da risolvere: il processo attuale è lento, costoso e complesso.

Vincoli noti: i minuti di GitHub Actions sono esauriti (13.000 usati su 3.000 inclusi) e per DEC-033 i workflow partono solo a mano del proprietario, quindi il gate gira in locale e poco spesso. RAM libera tipica 3 GB.

**Misura del successo**: nessun numero di accelerazione è promesso. Si misura con `rz metrics` (tempo di ciclo per task, costo per task, tasso di gate rossi, quota di cache) prima e dopo l'attivazione, partendo da una baseline raccolta nel Task 2.

**Stato del documento**: bozza. Il proprietario ha dichiarato che non è ancora sicuro che il piano sia completo; l'avvio dell'attuazione lo decide lui.

## 2. Decisioni del proprietario
1. Obiettivo: lentezza, costo token, complessità (non la qualità).
2. Sei sub agenti.
3. Brief: per le task ripetitive li genera uno script; devono essere ottimizzati (file e righe esatti, errori noti, tetto di letture e turni, condizione di stop).
4. Review a rischio (vedi §4). DEC-005 resta valida.
5. Task in cloud di default, fino a 6 in parallelo.
6. Gate locale, a blocchi per area, con bot RAM.
7. Trigger del batch: per area.
8. Le task si uniscono in `batch/<area>`; un solo merge in `main` a gate verde.
9. Il Coordinatore scrive al proprietario solo se serve lui; il bot Telegram manda task chiusa, batch chiuso, riepilogo serale, con messaggi strutturati ed emoji.
10. Blocco: un ritentativo con agente nuovo, poi "parcheggiata".
11. Fetta fino a 500 righe di diff con i test.
12. Un solo stato (`STATO.json`) e un solo diario (`CHANGELOG-DECISIONS.md`).
13. Sicurezza: anche le task di sicurezza vanno in batch, con un solo gate completo.
14. Leve di velocità: una review sul batch sicurezza, review in parallelo, task cloud in parallelo. Il gate non ha orari: parte appena il branch di area è completo e la macchina è libera (decisione del 2026-10-22, sostituisce "gate di notte").
15. Un solo bot (`rz`), in Python, controllabile da terminale; migrazione un modulo alla volta (§6a).
16. Batch di massimo 4 task di una sola area; si chiude a 4 task o a coda vuota, vale la prima.
17. Gate rosso: prima bisect automatico sulle task del batch, poi interviene un agente solo sulla task colpevole.
18. Revisione del 2026-10-22 dopo ricerca e inventario dei bot: brief con prefisso stabile, gate con memoria limitata, un solo canale Telegram.
19. Pannello di controllo in tempo reale, in italiano, a costo zero di token, servito da `rz` (§6c).
20. Nessun tetto di spesa: costi e cache si mostrano, non fermano nulla. Restano solo i limiti di turni e di tempo contro i cicli infiniti.
21. Il testo dei messaggi degli agenti si conserva in archivio ordinato, con segreti censurati.
22. Pulsanti a 4 livelli di rischio; i livelli 3 e 4 solo da terminale nella prima versione; pannello raggiungibile solo dal PC.
23. Regole di qualità e anti-test-deboli dalla ricerca (§5c): "fatto" solo con l'esito di `verify.ps1`, revisore in contesto fresco, guardia sui test indeboliti.
24. Hook, regole e skill esistenti si puliscono, si uniscono e si allineano al v2 (§6d); nessuna copia di testo tra regole.
25. Strumenti esterni (MCP, plugin, connettori) solo uno alla volta, con versione fissata, allowlist e misura del costo di contesto (§6e). Primi da provare: telemetria OpenTelemetry integrata e plugin LSP C# e Kotlin.
26. Ciò che può fare uno script o un bot al posto dell'AI va integrato in `rz` e aggiunto al pannello per il controllo del proprietario (§6f): registro delle automazioni, sezione «Automazioni», comandi `rz auto`, lint di coerenza.

## 3. Agenti
| Agente | Modello | Compito |
|---|---|---|
| implementatore-dotnet | Sonnet | C#, test, fix dei propri test |
| implementatore-pannello-script | Sonnet | pannello HTML/JS e script PowerShell |
| revisore-codice | Sonnet | review delle sole task a rischio |
| revisore-sicurezza | Opus | batch di sicurezza |
| esploratore | Haiku | solo se serve cercare |
| sincronizzatore-doc | Haiku | solo su richiesta |

Eliminati: `scrittore-test`, `riparatore-test`. Il Coordinatore (Sonnet) è uno solo e spende token solo per giudizio (triage, brief nuovi, diagnosi di anomalie).

## 4. Ciclo di una task
1. **Selezione**: uno script sceglie la prossima task dell'area attiva in `STATO.json`.
2. **Brief**: generato per le task ripetitive; per le nuove compilato dal Coordinatore con gli stessi campi (obiettivo, file e righe esatti da `ref.ps1`, errori noti, tetto di letture e turni, condizione di stop, comando di verifica, tipo). Un solo controllo automatico (`BRIEF OK`).
3. **Esecuzione** in cloud su `task/<id>`, worktree isolato. Implementatore nuovo per fetta; test e codice insieme; solo `build` e `fast` mirati durante il lavoro. Fetta ≤ 500 righe; oltre, più fette in sequenza sullo stesso branch.
4. **Review a rischio**:
   - normali (doc, script non di gate, test, pannello senza token/XSS): niente agente, bastano test e controllo automatico del diff;
   - `src` non banale: `revisore-codice`, massimo 1 giro di fix;
   - sicurezza: nessuna review per task; una sola review del batch (§5).
   La review gira in parallelo con l'agente successivo.
5. **Unione** in `batch/<area>` (nessun gate completo).
6. **Chiusura della task**: il bot RAM libera quanto usato (§6g); il bot Telegram invia il messaggio di task chiusa.
7. **Blocco**: oltre il tetto lo script ferma l'agente; un agente nuovo riparte da brief + diff + nota dell'errore; se fallisce, task "parcheggiata" con nota e si passa alla successiva.

## 5. Batch e gate
- Aree: backend, pannello, script, doc, sicurezza. Ognuna ha `batch/<area>` temporaneo.
- Un batch ha massimo 4 task di una sola area e si chiude a 4 task o a coda vuota (vale la prima), o per decisione del Coordinatore.
- Prova di verde di una task cloud: `build` e `fast` della task girano in locale all'unione nel batch (non si fidano di un file prodotto altrove); il bot registra l'esito con lo sha dell'albero.
- Il gate (`verify.ps1 -Stage all`, completo) parte da solo a batch chiuso e macchina libera (RAM sopra baseline, nessun altro gate, nessuna task locale attiva), senza attese di orario.
- Verde: un merge in `main`, push, branch di area cancellato, riepilogo Telegram.
- Rosso: lo script cerca la task colpevole con `git bisect run` sui commit di unione del batch (riusa gli esiti già ottenuti). Lo script di bisect esce 0 (buono), 1 (cattivo) o 125 (il commit non compila: saltato). Il bisect vale solo se il test rosso è deterministico: se al rilancio sullo stesso albero cambia esito, è flaky e non si fa il bisect. I test da lanciare si scelgono con la mappa file→progetto (§5b.12). Poi un agente nuovo corregge solo quella task; si rifà il gate. Massimo 2 giri, poi le task del batch passano a "parcheggiate" con la nota.
- Batch sicurezza: un solo `revisore-sicurezza` sul diff unito, poi un solo gate completo.
- Flaky: un solo retry automatico per i test in `FLAKY.txt`; i test di sicurezza non si ritentano mai.

## 5b. Prevenzione dei gate rossi
1. **Porta di unione**: il comando che unisce una task in `batch/<area>` rifiuta se non trova `build` + `fast` + classi Slow toccate verdi sull'albero della task già rebasato sul batch corrente.
2. **Controllo a ogni unione**: dopo ogni unione nel branch di area gira `-Stage build` (poco costoso) sul batch; un rosso blocca l'unione successiva e punta alla task appena unita.
3. **Niente sovrapposizioni**: prima di lanciare task in parallelo lo script confronta i file dichiarati nei brief; se due task toccano lo stesso file, vanno in serie.
4. **Pre-gate rapido**: a batch chiuso, prima del gate completo gira `build` + `fast`; se rosso, si corregge senza consumare il gate completo.
5. **Gate a stadi con stop al primo stadio rosso**: tutti gli errori di quello stadio vengono raccolti in un'unica nota di correzione.
6. **Lezioni dai rossi**: ogni gate rosso aggiunge una riga (causa → regola) a un file di lezioni che lo script dei brief include nelle task successive, così lo stesso errore non si ripete.
7. **Tetto al batch**: massimo 4 task per batch; oltre, ne parte un altro con il proprio gate.
8. **Criteri di accettazione con test**: ogni brief elenca i criteri e la task non si chiude senza un test per ciascuno.
9. **Flaky separati**: un test instabile registrato in `FLAKY.txt` non conta come rosso al primo retry; i test di sicurezza non si ritentano.
10. **Brief con prefisso stabile**: la parte fissa (regole, `CLAUDE.md`) sta sempre all'inizio e identica; file, criteri e lezioni della task in fondo. Così la cache dei prompt riduce costo e latenza.
11. **Gate con memoria limitata** (fonte: documentazione Microsoft): build con `-m:1`, `-nodeReuse:false` (i nodi MSBuild non restano vivi), test dei progetti in sequenza con il parallelismo xUnit (`maxParallelThreads`) basso, `dotnet build-server shutdown` a fine gate. Non verificato su Learn: `UseSharedCompilation=false` (rallenterebbe la build, misura ignota): si adotta solo se dopo il gate restano processi del compilatore, e dopo una misura.
12. **Selezione dei test**: l'analisi dell'impatto dei test di Azure DevOps non supporta .NET Core e `dotnet-affected` ha problemi segnalati con i worktree (usati qui), quindi non si adottano. Si usa una mappa nostra: file modificato → progetto più vicino → progetti che lo referenziano. Se cambia un file globale (`Directory.Build.*`, `global.json`, `*.props`, `*.targets`, pacchetti), si fa il gate completo. Nel dubbio, gate completo.
13. **Build incrementale**: tra due passaggi sullo stesso albero si conservano `obj/` e `bin/` e si usano sempre lo stesso comando e la stessa Configuration (Release), altrimenti si ricompila tutto.

## 5c. Qualità dei test e delle verifiche (da ricerca; le voci [OPINIONE] sono nostre, non di una fonte)
1. **Definizione di fatto**: una task è finita solo se `verify.ps1` dà esito verde sull'albero; l'affermazione dell'agente non conta. Il report ha uno stato tipizzato (`DONE`, `BLOCKED`, `TEST_DIFETTOSO`): un agente che trova un test sbagliato lo segnala, non lo aggira.
2. **Revisore in contesto fresco**: vede solo diff e criteri della task, non la conversazione dell'autore. Gli si chiedono solo errori di correttezza o requisiti dichiarati e può rispondere "nessun problema"; un revisore incaricato di "trovare lacune" ne riporta quasi sempre e spinge verso il sovradimensionamento.
3. **Guardia anti-test-deboli** [OPINIONE]: hook `PreToolUse` deterministico che blocca, senza flag esplicito nel brief, la modifica di test già esistenti, `Skip`, `#if false`, la cancellazione di test e il calo del numero di `[Fact]`/`[Theory]`/`Assert`. Aggiungere test nuovi è sempre permesso. Un campione di giudice LLM indipendente solo sui diff che toccano test è un'opzione da valutare (fonte: benchmark EvilGenie, solo estratto letto).
4. **Quarantena dei flaky con tetto**: `FLAKY.txt` ha un massimo di voci e una scadenza per voce, da fissare; una voce scaduta torna a contare come rosso. Mai `sleep` nudi nei test; i test di sicurezza non si mettono in quarantena.
5. **Mutation testing** (Stryker.NET) [OPINIONE]: facoltativo, sui file toccati dal codice non banale, con soglia; da provare prima di adottarlo, la fonte è solo un estratto.
6. **Scala dello sforzo**: nessuna review per task banali (già in §3); gli agenti in parallelo costano molti più token di una sessione singola (~15x nel post Anthropic), quindi si usano solo dove il valore lo giustifica.
7. **Cache**: oltre al prefisso stabile (§5b.10), cambiare modello, effort o strumenti a metà task invalida la cache; l'`effort` e il set di strumenti di un agente si fissano nella sua definizione.
8. **Metriche proprie** in `rz metrics`: tasso di gate rossi, costo per task, tempo di ciclo, quota di cache hit. Non si importano le metriche DORA come obiettivo, ma si riusa l'idea: batch piccoli migliorano tutte.
9. **Dopo 2 correzioni fallite sullo stesso punto** (già in §5): sessione nuova con brief migliorato, mai un terzo tentativo nello stesso contesto.

## 6a. Bot unico `rz`
Oggi l'automazione è circa 20 pezzi che si sovrappongono (tre pulitori, quattro pezzi per la RAM, tre meccanismi di liveness, invii Telegram che saltano il Postino). Diventa un solo demone Python.
- **Processo**: un solo `rz`, avviato da una sola attività pianificata, con lock di istanza. È l'**unico scrittore** di `STATO.json`.
- **CLI**: `rz` parla col demone su loopback `127.0.0.1` con un token in file; non modifica mai lo stato da solo. Comandi: `status`, `pause`, `resume` (idempotenti), `queue`, `batch merge|overlap|close`, `gate run|status`, `ram status|baseline|release`, `clean task|windows`, `cost status`, `park|unpark <task>`, `log tail`, `doctor`, `docs`, `metrics`, `auto list|status|run|mode` (§6f), `stop`; i comandi di livello 3-4 (§6c) sono `git push|force-push|branch-delete`, `kill`, `stato set`, `token rotate`.
- **Moduli**: stato, lancio, ram, pulizia, gate, costi, liveness, telegram, pannello, auto (registro delle automazioni, §6f). Configurazione in un solo `rz.toml` (nessun percorso scritto nel codice). Log strutturato a rotazione.
- **Sicurezza**: le azioni distruttive (chiudere processi) sono in DRY-RUN finché il proprietario non le arma; tre liste di PROCGUARD1.
- **Migrazione, un modulo alla volta** (il vecchio script si spegne solo dopo la prova del suo modulo): `stato.py`→stato; `lanciatore.ps1`→lancio; `guardiano_ram.py`, `ram_extra.py`, `ram-guard`→ram; `pulitore.py`, `pulitore_finestre.py`, `watch_cleanup.py`→pulizia; `gate_idle.py`→gate; `sentinella.py`, `ensure_running.py`, `watchdog-bot`, `chain-supervisor.py`, `antiblock.py`, `coordkeep.py`→liveness; `postino.py`, `lettore.py`, `tg-panel`→telegram; `cassiere.py`→costi. `bot-console.py` è il punto di partenza.

### 6b. Robustezza e sicurezza di `rz` (da ricerca; le voci [GEN] vanno provate su questo PC prima di fissarle)
- **Loopback**: controllo dell'header `Host` su OGNI route (solo `127.0.0.1:<porta>` e `localhost:<porta>`, difesa contro DNS rebinding; il solo `Origin` non basta); token per processo nell'header `X-RZ-Token`, confronto con `hmac.compare_digest`; i POST accettano solo `Content-Type: application/json`; nessun CORS; token mai nei log né in URL.
- **File del token**: ACL ristretta all'utente con `icacls <file> /inheritance:r /grant:r "%USERNAME%:F"` (`os.chmod` su Windows non basta). Da provare.
- **Istanza unica**: bind della porta fissa come lock primario (errore chiaro se occupata) più mutex nominale (`CreateMutexW`, `GetLastError()==183`); mai il solo file PID.
- **Scrittura di `STATO.json`**: file temporaneo, `fsync`, `os.replace` con 5 tentativi e attesa 20-50 ms su Windows (fallisce se un lettore ha il file aperto); backup; validazione dello schema; ricostruzione dal log. I lettori passano dal demone e non leggono il file.
- **Figli orfani**: un job object per task (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`), figlio creato sospeso → assegnato al job → ripreso; all'avvio il demone riconcilia le task "running" senza processo.
- **Agenti non presidiati**: `--max-turns` più timeout a muro (nessun `--max-budget-usd`: decisione 20); il criterio di "fatto" lo verifica il demone (commit, test), non il testo dell'agente; un solo ritentativo con contesto nuovo. Il revisore non vede le conclusioni dell'autore. Esiti passati tra agenti in forma tipizzata.
- **Comandi distruttivi** (kill, pulizia, merge): conferma in due fasi (richiesta → codice monouso a scadenza breve), dry-run, liste di protezione.
- **Avvio**: attività pianificata "all'accesso" con riavvio su errore nell'XML (`RestartOnFailure`, minimo `PT1M`), `MultipleInstancesPolicy=IgnoreNew`, `ExecutionTimeLimit=PT0S` (nomi da verificare). Un servizio Windows (NSSM/WinSW) si scarta: gira in sessione 0 e i task Claude vogliono la sessione utente.
- **Log**: `RotatingFileHandler` con un solo processo scrittore; segreti censurati.
- **Cache dei prompt**: modello e tool non cambiano a metà sessione; prefisso del brief stabile (ordine tool → sistema → messaggi: una modifica invalida i livelli successivi); `/clear` tra task. Riuso: `claude agents --json`, `claude logs/stop` per leggere lo stato delle sessioni invece di reimplementarlo.
- **Costi**: contatore nel modulo `costi`, senza tetti né blocchi (decisione 20); la stima di Claude Code non è la fattura.
- **Utilizzo, finestre e contesto** (richiesta del proprietario, 2026-10-23; ricerca nei documenti ufficiali di Claude Code, senza spendere token del modello). Il modulo `costi` sa quanto resta della finestra di 5 ore e del rinnovo settimanale, dove e come si consumano i token, quante chiamate fanno gli agenti e quanto è pieno il contesto di ogni sessione, e registra tutto.
  - *Finestre 5 ore e settimana*: fonte primaria il JSON che Claude Code passa al comando `statusLine` (campi `rate_limits.five_hour` e `rate_limits.seven_day`, ciascuno con `used_percentage` e `resets_at` in epoch). Documentato, ma solo per gli abbonamenti, assente prima della prima risposta, e ogni finestra può mancare; con `refreshInterval` si aggiorna anche nei tempi morti. Il comando `statusLine` è un piccolo script che scrive quel JSON in un file per sessione. L'endpoint OAuth `/api/oauth/usage` non è documentato, instabile e richiede la credenziale: escluso, salvo opt-in esplicito del proprietario. Il limite non si stima dai token: le soglie del piano non sono pubbliche.
  - *Contesto per sessione*: dallo stesso JSON, `context_window.used_percentage`, `context_window_size` (200000 o 1000000) e `current_usage`, con chiave `session_id`; dopo `/compact` il valore è nullo fino alla chiamata successiva. Ripiego: ultimo blocco `usage` nel transcript.
  - *Dove vanno i token, come e quante volte*: fonte primaria la telemetria OpenTelemetry locale (`claude_code.token.usage` per tipo, modello, `query_source`, `agent.name`, `mcp_tool.name`; eventi `api_request` e `tool_result` per i conteggi), con esportatore verso un ricevitore locale di `rz`. Ripiego: hook PostToolUse (nome tool, id, durata) e, per ultimo, il transcript (formato interno e instabile).
  - *Registro*: `usage.jsonl` accodato e ruotato, solo numeri e nomi (mai testo di prompt, comandi o risposte). Ogni riga: istante, sessione, task, percentuali e `resets_at`, riempimento del contesto, token per tipo, modello, origine della chiamata, agente, tool.
  - *Proposta di ricerca*: quando i dati bastano (soglie in `rz.toml`, ad esempio almeno 14 giorni e due rinnovi settimanali), il modulo prepara un testo di ricerca per migliorare i valori (soglie di allarme, dimensione dei batch, ordine dei task) e lo propone nel pannello e su Telegram. Non parte mai da solo: serve la conferma del proprietario (pulsante di livello L3), poi crea la task di ricerca come una task normale.
  - *Da verificare su una versione reale*: nome esatto dei campi `usage` nel transcript, versione minima di Claude Code per `rate_limits`, campi di PreCompact. Fino ad allora i valori mancanti si mostrano `—`, mai inventati.
- **Code**: nessun broker (Celery/Huey scartati: troppo per 4 task e un solo scrittore); SQLite resterebbe l'unica alternativa a `STATO.json` ma contraddice "un solo scrittore JSON" già deciso.

## 6c. Pannello di controllo e pulsanti
Modulo `pannello` di `rz`: una sola pagina HTML senza dipendenze esterne, tutta in italiano, servita da `rz` su `127.0.0.1` (solo dal PC, nessun accesso da rete o telefono). Costo in token zero: nessun modello interviene.

**Fonti dei dati (tutte script)**
- Hook di Claude Code (inizio/fine strumento, inizio/fine subagent, stop) che inviano l'evento a `rz` su loopback; per le task locali dà il tempo reale.
- Lettura delle trascrizioni delle sessioni, dove ogni risposta registra `input_tokens`, `cache_creation_input_tokens`, `cache_read_input_tokens`, `output_tokens` e il TTL della cache (`ephemeral_5m` / `ephemeral_1h`) (verificato su una trascrizione reale).
- Git, esiti di gate e batch, baseline RAM dal modulo `ram`.
- Task cloud: gli hook locali non le raggiungono; i dati arrivano da git/PR e dalle trascrizioni con ritardo e sono etichettati "stima / ritardata".

**Aggiornamento**: Server-Sent Events, con ripiego sul polling ogni pochi secondi.

**Sezioni**
1. Barra in alto: stato del demone e uptime, dry-run/armato, pausa, RAM libera contro baseline, gate libero/in corso, slot task (locali e cloud), spesa oggi e nel mese (solo informativa).
2. Sessioni attive, una scheda ciascuna: id sessione, task, branch e worktree, modello, durata, agente e scopo (albero dei subagent), ultimo comando con esito, ultimo messaggio, turni usati su massimi, costo e €/minuto, cache (percentuale di riuso = letti ÷ tutti i token in ingresso; letti/scritti/nuovi; TTL in uso e tempo alla scadenza).
3. Costi: per sessione, task, agente, modello, area, giorno; per tipo (ingresso nuovo, scrittura cache, lettura cache, uscita, ragionamento); risparmio dovuto alla cache; media per task normale e di sicurezza; stima del costo di un batch. Sono stime calcolate da una tabella prezzi nella configurazione (da compilare da fonte ufficiale), non la fattura.
4. Cache: riuso per sessione e medio con andamento; task a basso riuso con la causa probabile (prefisso del brief non stabile, cambio di modello a metà sessione, pausa oltre il TTL); eventi di invalidazione.
5. Batch e gate: per area task dentro, tetto 4 e stato; gate in corso con stadio, durata e memoria; storico dei gate con esito, giri e task colpevole; task parcheggiate con nota ed età.
6. Cronologia: elenco filtrabile (area, esito, agente, data, costo, durata, ricerca nel testo); la task aperta mostra la sequenza completa di eventi (comandi, messaggi tra agenti, review con verdetto, gate, merge), costo e cache di ogni passo, link al commit.
7. Salute: RAM contro baseline e processi lasciati dalla task; processi chiusi dal bot (anche quelli simulati); avvisi (heartbeat vecchio, lock bloccato, test instabili ricorrenti, lezioni aggiunte); metriche di processo.
8. Automazioni (§6f): registro con stato, ultima esecuzione, interruttore spenta/prova/armata ed «Esegui ora» secondo il livello.

**Archivio degli eventi**: un registro a righe per task (SQLite o JSONL, scelta nel piano) in ordine di tempo, con comando, esito, testo dei messaggi, token e cache per passo. Prima di salvare il demone censura segreti e token (chiavi, password, token Telegram, token di `rz`). Conservazione: dettagli per un periodo da fissare (proposta 90 giorni), riepiloghi per task per sempre.

**Pulsanti, per livello di rischio** (ogni pulsante ha il comando equivalente nel terminale, che resta la fonte; ogni esecuzione va nel registro con orario e motivo)
- **Livello 1, senza conferma, non distruttivi** (pannello): Pausa/Riprendi il lancio di nuove task; Aggiorna ora; Esporta lo storico di una task; Sposta in coda; Segna come letto un avviso.
- **Livello 2, un clic di conferma, reversibili** (pannello): Parcheggia/Riattiva task; Chiudi batch ora; Lancia gate ora (macchina libera); Ritenta una task o un gate fallito.
- **Livello 3, conferma in due fasi** (codice monouso a scadenza breve, con anteprima di cosa succede) (**solo terminale** nella prima versione): Ferma task; Chiudi processi di una task finita; Annulla unione di una task nel batch; Unisci in `main` a mano un batch dopo il gate verde; Arma/Disarma un modulo distruttivo; Ferma il demone.
- **Livello 4, azioni ad alto rischio** (**solo terminale**): oltre alla conferma in due fasi si scrive il nome esatto dell'oggetto, il demone salva prima una copia di ciò che sta per cambiare quando possibile, e il registro annota il motivo.
  - Push di un branch indicato, mai dentro il flusso di `main`, con gitleaks prima; se non è un avanzamento semplice viene rifiutato.
  - Force-push solo con `--force-with-lease`; su `main` si scrive `main` per esteso e il comando mostra le task attive che partono dal commit che verrebbe sostituito. Disponibile solo al proprietario, mai agli agenti (la regola "mai force-push" di `CLAUDE.md` e `PROCESSO.md` va riscritta di conseguenza).
  - Cancella branch (locale e su origin): mostra i commit che andrebbero persi e se è già in `main`; un riferimento al vecchio commit resta recuperabile per 30 giorni.
  - Chiudi un processo protetto o non avviato dalla task: mostra nome, utente, memoria ed età; si scrive il nome del processo. I processi di sistema e quelli di `rz` restano bloccati e nessun pulsante li può chiudere.
  - Correzione di un campo di `STATO.json` come comando `rz stato set <campo> <valore>` che passa dal demone (convalida lo schema, salva il backup, registra il cambio); il file non si modifica a mano.
  - Ruota il token: il nuovo token compare una sola volta nel terminale, il file viene riscritto con la sua ACL; pannello e CLI aperti perdono l'accesso finché non rileggono il token (il pannello lo rilegge al primo 401).
- Il pannello non ha accesso diretto a nulla: i comandi passano dal demone con gli stessi controlli del terminale (Host, token, solo JSON).

**Relazione con il lavoro esistente**: la spec del 2026-10-13 "agent-activity" descrive già una pagina di attività degli agenti nell'host C# (`/assistant`), che legge le trascrizioni. Il piano deve decidere se il pannello di `rz` la affianca o la sostituisce, per non avere due fonti di verità sui costi.

## 6d. Hook, regole e skill esistenti (audit del 2026-10-22)
**Hook**
- `guard-read.ps1` e `guard-dotnet.ps1` ripetono la stessa soglia di 24 KB (`Read` e `cat`/`Get-Content`): una sola costante condivisa.
- `guard-dotnet.ps1` legge stdin con `[Console]::In` (rovina i percorsi non ASCII): si passa alla lettura UTF-8 per byte già usata da `format-cs.ps1`. La regola "host solo con dati temporanei" protegge i dati reali: se l'input è ambiguo blocca (come `guard-sources.ps1`), invece di lasciar passare.
- Libreria comune `.claude/hooks/lib/common.ps1` (lettura del payload, tetto, log TSV, errore d'uso, controllo `stop_hook_active`): oggi ogni hook la riscrive.
- `stop-gate.ps1` si attiva solo sui branch `^task/` e riconosce solo `verify.ps1`/`close-task.ps1`: va esteso a `batch/<area>` e al comando di gate del batch.
- Nuovi: `guard-tests.ps1` (§5c.3) e `guard-git.ps1` (blocca per gli agenti il force-push e il push su `main`; il force-push L4 del proprietario avviene dal terminale, fuori da Claude Code).
- Un hook di blocco esce sempre con 2: l'uscita 1 non blocca (documentazione ufficiale). Il blocco `Stop` viene scavalcato da Claude Code dopo 8 blocchi di fila, quindi si controlla sempre `stop_hook_active`.
- Restano come sono: `format-cs.ps1`, `cloud-session-start.sh`, `guard-sources.ps1`, `report-contract.ps1`.

**Regole**
- Il "passaggio ostile" e le voci su bearer/401 sono ripetuti in `security.md`, `endpoint.md` e `tests.md`: restano in `security.md`, le altre lo citano (come chiede `docs.md`).
- Nuova regola `python-rz.md` (`paths: scripts/rz/**`): solo libreria standard, scrittura atomica, loopback con token, hook che non bloccano mai Claude Code.
- La sezione "Verify" di `CLAUDE.md` ripete `PROCESSO.md` §5 e `ryzhuk-task`: si riduce a un rimando.

**Skill**
- `ryzhuk-task` va riscritta per il v2 (batch, gate di area, review a rischio, bisect); la tabella di routing letta da `pick-reviewer.ps1` esce dalla skill e va in `docs/process/reviewer-routing.json`.
- `integra-task` e il punto "Close" di `ryzhuk-task` sono due strade di integrazione: ne resta una, quella del batch.
- `ci-triage` presuppone la CI su GitHub, che gira solo a mano (DEC-033): diventa `gate-rosso` (verifica determinismo, bisect, tetto di 2 giri, parcheggio, riga in `LEZIONI.md`).
- `ciclo-revisione` si adatta alla review a rischio sul batch e alla regola §5c.2. `status` può leggere da `rz`; `resoconto` confronta con la configurazione precedente a DEC-031 ed è in parte superata; `skill-intake` resta il filtro per tutto ciò che viene da fuori.
- Le descrizioni delle skill: terza persona, caso d'uso all'inizio, entro 1.536 caratteri; `SKILL.md` sotto 500 righe, dettagli in file collegati.

## 6e. Strumenti esterni: MCP, plugin, connettori (ricerca del 2026-10-22)
**Regole d'ingaggio** (da documentazione ufficiale)
1. Uno strumento alla volta, in scope locale o utente, versione fissata (commit o numero), mai in un `.mcp.json` committato se non serve; passa da `skill-intake` e, se tocca posti globali, rete a runtime o credenziali, dal consenso del proprietario.
2. Allowlist esplicita dei tool (`mcp__server__tool`), sola lettura dove esiste, token con privilegi minimi.
3. Nessun MCP o plugin nelle sessioni non interattive (`-p`), cloud o nel demone senza allowlist: lì si caricano senza chiedere approvazione. Le sessioni cloud non caricano i plugin installati in locale.
4. Il contenuto che uno strumento preleva dall'esterno è dato non fidato (prompt injection), mai istruzione.
5. Prima e dopo ogni adozione si misura il costo di contesto con `claude plugin details` e `/context`. La ricerca differita dei tool è attiva di default: si tiene così, `alwaysLoad` al massimo per uno o due server usati a ogni turno.

**Da provare, in quest'ordine**
1. Telemetria OpenTelemetry integrata (`CLAUDE_CODE_ENABLE_TELEMETRY=1`): costi, token e cache per sessione, in locale. Confronto con i numeri del modulo `costi` che legge i transcript; non si esportano prompt né dettagli dei comandi.
2. Plugin `csharp-lsp` (serve `csharp-ls`): errori di compilazione dopo ogni modifica, meno cicli di build. Solo da terminale; da verificare la compatibilità con .NET 10 e la RAM.
3. Plugin `kotlin-lsp` per `android/`: stesse condizioni.

**Da valutare solo con un problema concreto**: Playwright (solo `localhost`, isolato, senza capacità extra; meglio la sua riga di comando; il pannello si può già provare con `scripts/smoke-panel.ps1`), Context7 (librerie di terzi; per .NET basta Microsoft Learn, già presente), `github-mcp-server` solo con `--read-only` (oggi `gh` basta), plugin Telegram ufficiale (non verificato; `rz` fa già lo stesso), `ccusage` (ridondante con la telemetria).
**Da evitare**: server di riferimento Filesystem, Git, Fetch, Memory, Sequential Thinking (duplicano strumenti nativi e allargano i permessi); server MCP archiviati (compreso quello Semgrep: eventualmente il comando `semgrep` da script, con supporto C# da verificare); marketplace di terzi non fissati a un commit; `--dangerously-skip-permissions`.
**Non esiste come MCP** (restano script e hook): monitor di RAM e processi Windows, budget dei costi, gitleaks, mutation testing.

## 6f. Regola: ciò che può fare uno script non lo fa l'AI (decisione 26)
**Regola**: un'operazione deterministica (stesso ingresso → stesso risultato, nessun giudizio) la esegue uno script dentro `rz`, mai un modello. Il modello serve solo dove serve giudizio: progetto, review, diagnosi di un errore nuovo. Ogni automazione è integrata in `rz` **e** visibile e controllabile dal proprietario nel pannello.

- **Come si decide**: se l'ingresso e l'uscita sono definibili e l'operazione si ripete, diventa un comando/modulo di `rz`. Chi propone uno script fuori da `rz` (o un passo fatto dall'AI che è ripetitivo) scrive nel brief una riga "perché non nel bot"; il revisore la controlla.
- **Registro delle automazioni**: `scripts/rz/automazioni.toml`, una voce per automazione con `id`, descrizione in italiano, modulo, comando CLI, livello del pulsante (§6c), modalità (`spenta` / `prova` (dry-run) / `armata`), frequenza, e se è un involucro di uno script esistente. Gli script che restano in PowerShell (`verify.ps1`, `check-docs.ps1`, `lint-*`) non si riscrivono: `rz` li invoca e compaiono nel registro come involucri.
- **Pannello, sezione 8 «Automazioni»**: per ogni voce stato (spenta/prova/armata), ultima esecuzione con esito e durata, prossima prevista, numero di esecuzioni e di errori, ultimo messaggio; interruttore spenta/prova/armata e «Esegui ora» secondo il livello di rischio di §6c (livello 1-2 dal pannello, 3-4 solo da terminale). Il passaggio ad `armata` di un'automazione distruttiva è livello 3 (solo terminale, conferma in due fasi), come «Arma/Disarma un modulo distruttivo»; spenta e prova sono livello 2. Ogni cambio di modalità o esecuzione manuale va nel registro con orario e motivo.
- **Terminale (fonte)**: `rz auto list|status <id>|run <id>|mode <id> spenta|prova|armata`; il pannello usa gli stessi comandi e gli stessi controlli (Host, token, solo JSON).
- **Controllo automatico**: `scripts/lint-automazioni.ps1` (o test pytest) verifica che ogni comando di `rz` e ogni script invocato dal demone abbia una voce nel registro, che ogni voce abbia comando CLI e riga nel pannello, e che un'automazione distruttiva non sia `armata` senza il consenso registrato.
- **[OPINIONE] Candidati a nuova automazione**: `rz metrics` elenca nella sezione Salute le sequenze di comandi identiche ripetute da sessioni AI in più task (stesso comando, stesso esito) come candidate a diventare automazioni; la decisione di crearle resta del proprietario.
- **Costo in token**: zero per tutto ciò che sta nel registro; i token del modello restano riservati al giudizio.

## 6g. Modulo RAM
Modulo `ram` di `rz`. A inizio task registra la baseline (RAM libera, elenco processi) e un controllo prima e dopo ogni gate. Durante la task chiude i processi inutili secondo le tre liste di PROCGUARD1 (chiudibili, da non toccare, avviati dalla task). A fine task chiude tutto ciò che la task ha avviato e confronta la RAM con la baseline; se non è tornata, scrive nel registro cosa manca. Non chiude mai un processo che non ha avviato la task e che non è nella lista chiudibili.

## 7. Stato, documenti, messaggi
- `STATO.json`: unica fonte (task, aree, batch, gate, baseline RAM, costi).
- `NEXT.md`, `PROJECT_STATUS.md` e la sezione di `AI-HANDOFF.md` sono generati da script.
- Un solo diario: `CHANGELOG-DECISIONS.md`.
- Telegram, schema fisso: ✅ esito, 📦 task, ⏱ durata, 🧠 token e costo, 💾 RAM prima/dopo, ⚠️ parcheggiate o anomalie. Un solo canale: tutti i messaggi passano dal modulo `telegram` di `rz`. Un messaggio fisso viene modificato (con ritardo minimo tra due modifiche e solo se il testo cambia); i messaggi nuovi sono solo per eventi che richiedono azione. Formato HTML, rispetto dei limiti di Telegram (429 con `retry_after`).

## 8. Cosa cambia o sparisce
Agenti `scrittore-test` e `riparatore-test` e le regole collegate; `gate-tier.ps1` e `gate_idle.py` (sostituiti dal gate di batch); tetto 300 righe e doppio giro di review. `close-task.ps1` unisce una task nel branch di area; un nuovo comando chiude il batch, esegue il gate e unisce in `main`.

Skill e hook toccati: vedi §6d (`ci-triage` ritirata, `gate-rosso` nuova, `ryzhuk-task`, `ciclo-revisione`, `integra-task` riscritte).

## 9. Attuazione per tappe (una task ciascuna, unite in ordine)
0. Riallineare `main` e `origin/main` con il proprietario (oggi `main` locale è avanti di 20 e indietro di 43 commit rispetto a `origin/main`), senza force-push e prima di qualunque altra tappa.
1. Agenti e regole (sei agenti, review a rischio, brief generati).
2. Nucleo di `rz`: demone, stato unico, CLI, lock, log, documenti generati, metriche.
3. Moduli batch e gate (assorbe `gate_idle.py`).
4. Modulo ram con baseline (assorbe i pezzi RAM).
5. Moduli pulizia e liveness (assorbono pulitori, sentinella, ensure_running, watchdog, supervisor).
5b. Modulo lancio (assorbe `lanciatore.ps1`: controlli, selezione della task, pid con ora di inizio), dopo le tappe 3 e 4.
6. Moduli telegram (assorbe Postino, lettore, pannello Telegram) con messaggi strutturati e costi (assorbe `cassiere.py`).
7. Modulo pannello: archivio eventi, hook, pagina e pulsanti di livello 1-2 (i livelli 3-4 nel CLI).
7b. Pulizia di hook, regole e skill (§6d) e guardie nuove (§5c.3, force-push).
7c. Registro degli strumenti esterni e prova guidata di telemetria e LSP (§6e).
7d. Registro delle automazioni, comandi `rz auto`, sezione «Automazioni» del pannello e lint (§6f); la regola «script prima dell'AI» entra nei documenti alla tappa 8.
8. Riscrittura di `PROCESSO.md`, `CLAUDE.md`, `AGENTS.md`, skill `ryzhuk-task`, e switch.
9. Ripartenza: triage della coda esistente (area, tipo, file dichiarati, brief, task già assorbite), controllo `rz doctor --restart`, un batch pilota di una sola area con gate completo e proprietario presente, poi regime solo con il suo consenso; piano di ritorno per modulo.

## 10. Rischi e punti aperti
- Un gate rosso su un batch grande è più costoso da diagnosticare; mitigato da `build` e `fast` mirati per task e dal limite di 2 giri.
- La baseline RAM può non tornare esatta (cache del sistema): si confronta con una tolleranza, da tarare in tappa 4.
- Il batch sicurezza ritarda la verifica delle singole task di sicurezza; accettato per ridurre i tempi.
- Nomi esatti dei comandi, soglie e tetti (turni, letture) si fissano nel piano di ogni tappa.
- Gli intervalli e i nomi delle attività pianificate attuali non sono verificati (da docstring); vanno controllati sul computer prima di spegnere qualunque vecchio script.
- Nessuna fonte trovata per l'analisi degli impatti dei test .NET: si usa la mappa file→progetto con ripiego sul gate completo (§5b.12).
- Non esiste una misura di quanto un brief strutturato riduca gli errori: non va affermato come fatto; si misura con le metriche di `rz`.
- Da provare su questo PC prima di fissarle: ACL con `icacls`, mutex vs porta, nomi delle impostazioni di Task Scheduler, effetto di `-m:1` e `-nodeReuse:false` sul tempo del gate.
- Aree dei batch: `android/` (Kotlin) non ha un'area né un gate; da decidere se aggiungere un'area o lasciarla fuori dal flusso a batch.
- Task cloud e tempo reale: il pannello vede le sessioni cloud solo con ritardo e costo parziale.
- Numeri da fissare per tipo di task: turni massimi, timeout a muro, soglie RAM, durata del dry-run prima di armare le azioni distruttive.
- Annullamento dopo un merge verde che poi rompe `main`: revert automatico o con consenso; priorità e dipendenze tra task in coda; piano di ritorno per ogni modulo `rz`; conservazione e dimensione dell'archivio eventi.
- Tabella prezzi per modello da compilare da fonte ufficiale.
- I limiti numerici dei subagent (profondità, concorrenza) vengono da blog e non sono confermati dalla documentazione ufficiale.
- Il demone unico è un punto di guasto unico: `rz doctor` e un watchdog minimo esterno (una sola attività pianificata) lo riavviano.
- Hook di blocco: l'uscita deve essere 2; la guardia anti-test-deboli può dare falsi positivi in refactoring legittimi: serve il flag nel brief e una riga nel diario quando viene usato.
- `csharp-ls` e il plugin LSP non sono verificati con .NET 10; i plugin LSP e il tool `LSP` non funzionano nelle sessioni cloud.
- Fonti non lette per intero: pagina degli hook (circa 100 mila di 273 mila caratteri), `updatedInput`, `SubagentStop`, sintassi di `managed-mcp.json`, numero di tool di `github-mcp-server`; da controllare prima di scrivere codice che ne dipende.
- Nessuna fonte seria trovata su: review a rischio per agenti, rollback automatico di `main`, lezioni reiniettate nei brief; sono scelte nostre da misurare con `rz metrics`.
- Non c'è conferma ufficiale che `CLAUDE.md` finisca in cache; la regola del prefisso stabile (§5b.10) resta valida in ogni caso.
