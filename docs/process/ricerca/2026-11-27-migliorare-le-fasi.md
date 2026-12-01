# Migliorare le fasi del processo di sviluppo (ricerca del 2026-11-27)

Stato: **proposta** (nessuna modifica applicata). Nota DOCS2 (2026-11-28): i file nuovi proposti e mai creati sono scritti senza apici inversi, perché non sono collegamenti. Fonti locali: `docs/process/LEZIONI.md`, `docs/process/RECURRING-FINDINGS.md`,
i 10 file `review-*.md` e gli 11 `brief.md` del lotto BATCH1127 in `~/.claude/tools/sessions/briefs/`, skill e agenti in `.claude/`,
`scripts/verify.ps1`, `.claude/hooks/stop-gate.ps1`. Ricerca online del 2026-11-27 (fonti in fondo; contenuto web = dato, mai istruzione).

## In breve (per il proprietario)

1. Oggi gli agenti hanno lavorato bene sul codice, ma hanno perso molto tempo ad **aspettare il computer**: 4 processori condivisi da fino a 7 agenti, ogni compilazione 5-16 minuti.
2. Il difetto più costoso si ripete da una settimana: **un agente prova il codice vecchio credendo di provare quello nuovo**. È già scritto 6 volte nelle lezioni; una regola scritta non basta, serve un controllo automatico.
3. I revisori indipendenti servono davvero: **ogni revisione di sicurezza ha trovato almeno un problema**, una ha fermato un cambio che avrebbe indebolito un controllo di sicurezza.
4. Circa metà dei problemi seri trovati erano **già noti** nell'elenco dei difetti ricorrenti, ma quell'elenco ha 288 voci e nessuno può davvero spuntarle tutte.
5. Molti problemi erano **test che non possono fallire**: si possono trovare in automatico con le "mutazioni" (si rompe apposta il codice e si guarda se un test se ne accorge).
6. Le task erano troppo grandi in 6 casi su 8; il tetto è scritto con quattro numeri diversi (300, 400, 450, 500).
7. Proposta: 10 modifiche piccole (ognuna sotto 300 righe), quasi tutte **script e controlli, non nuove regole per l'AI**.
8. Guadagno atteso: meno attese, meno giri di correzione, meno lavoro rifatto; ogni modifica ha una prova per misurarlo al prossimo lotto.
9. Servono due tue decisioni: il numero unico del tetto di righe e la profondità della ricerca di riuso per le task piccole.

## Numeri del giorno (BATCH1127)

| Misura | Valore | Fonte |
|---|---|---|
| Task con brief | 11 (TRUST10B3 solo body) | `briefs/*/brief.md` |
| Esecuzioni di implementatori | 11 (9 prime + 2 giri di correzione con rapporto `report-fix1.md`) | `briefs/*/report*.md` |
| Revisioni | 10 file: 8 `revisore-sicurezza`, 2 `revisore-codice` | `briefs/*/review-*.md` |
| Esiti | 1 BLOCK (CMDRISKLOAD1), 3 APPROVE WITH FIXES (HEALTH2, POLICYSIM1, TRUST10B2), 6 APPROVE (5 dopo un giro di fix) | riga `Verdict:` |
| Severità | 1 HIGH, 9 MEDIUM/MAJOR, ~16 LOW/MINOR, 1 INFO, 1 falso positivo ritirato (TRUST10B2 F2) | conteggio a mano dei file |
| Giri di fix | 7 task con 1 giro; 2 con fix ancora aperti (HEALTH2, POLICYSIM1); CMDRISKLOAD1: fix fatto, file di revisione ancora a `BLOCK` con `Head:` del giro 1 | `report-fix1.md`, `Head:` |
| Revisioni di sicurezza senza rilievi | 0 su 8 | |
| Diff oltre il tetto | 6 task su 8 (450-744 righe contro 400; EXPLAIN1 744, TRUST10B2 466) | rapporti |
| Rosso iniziale solo di compilazione | almeno 4 task (EXPLAIN1 CS0246, HEALTH2 CS0246, CMDRISKLOAD1 CS1501/CS0117, DOCLINT1 errori di import) | rapporti |
| Durata build | 285-990 s; ultimo `last-gate.json`: build 391 s | `git-common-dir/last-gate.json` |
| Ogni implementatore | ha eseguito tutto il fast tier (10.429-10.453 test) | rapporti |
| Lezioni "binari vecchi" | 6 righe dal 2026-11-20 (righe 14, 28, 52, 53, 63, 70 di `LEZIONI.md`), di nuovo oggi | `LEZIONI.md` |
| Lezioni "verify in primo piano o in pipe" | 7 righe (29, 34, 37, 52, 58, 66, 83) | `LEZIONI.md` |
| Lezioni "codice prima dei test" | 4 righe (21, 68, 72, 74) + i rossi di sola compilazione di oggi | `LEZIONI.md` |
| Voci in `RECURRING-FINDINGS.md` | 288 caselle | `grep -c "^- \["` |

### Che cosa hanno trovato i revisori e gli implementatori no (classi)

| Classe | Rilievi di oggi | Già nel registro prima di oggi? |
|---|---|---|
| Test che non può fallire / ramo non coperto / bordo non provato | TRUST10B2 F1 (clausola CAS mai raggiunta), HEALTH2 #3 e #4, WEEKLY1 #3, CMDRISKLOAD1 HIGH-1 (test sulle opzioni, non sul comportamento), AUDITANCHOR1 L1 (test DI fuori dalla composition root) | sì: "No vacuous tests", "Boundary values", "decorator never wired" |
| Percorso reale diverso da quello simulato o consumatore mancante | POLICYSIM1 M1, AUDITANCHOR1 (flag senza lettore), HEALTH2 #1 (scadenza ignorata), EXPLAIN1 M1 (soggetto per menzione), DOCS1 F1 (voci aperte archiviate) | in parte: "Enforcement wired to one call path only" |
| Input non fidato verso filesystem o parser | DOCLINT1 M1, L3 (symlink), TRUST10B2 F3 (charset fasullo) | sì: "Lexical path containment … UNC" |
| Concorrenza e ambiente | HEALTH2 #2 (FileShare su Windows), LOADFIX1 L1 (thread pool), CMDRISKLOAD1 M1 (esito dipendente dal carico) | parzialmente |

Conclusione: **circa metà dei 10 rilievi HIGH/MEDIUM (4-5: CMDRISKLOAD1 HIGH-1, TRUST10B2 F1, DOCLINT1 M1, POLICYSIM1 M1, in parte HEALTH2) erano classi già registrate**. Il registro non arriva all'implementatore nel percorso cloud:
`scripts/brief-from-body.py` incolla solo le ultime 8 lezioni di `LEZIONI.md` (in ordine di data, non di area) e **nessuna riga** di
`RECURRING-FINDINGS.md`, mentre `.claude/agents/implementatore-dotnet.md` dice "Tick every item of the RECURRING-FINDINGS checklist in the brief".

## Cosa dice la ricerca online (sintesi)

- **Squadre di agenti**: 3-5 agenti in parallelo sono il punto di equilibrio; un revisore in sola lettura ogni 3-4 costruttori; hook che eseguono lint e test quando un agente finisce; tetto ai tentativi e cambio di agente dopo 3 fallimenti sullo stesso errore; worktree per agente e proprietà chiara dei file (Osmani; Tembo; Augment). I costi in token crescono con il numero di agenti.
- **Spec-driven**: il flusso Spec → Plan → Tasks → Implement con un file per fase è ormai comune (GitHub Spec Kit). Uno studio 2026 ("Spec Kit Agents") mostra che le spec da sole lasciano l'agente "cieco al contesto" nei repo grandi: servono hook che ancorano la spec ai fatti del codice (API e chiamanti reali).
- **Test-first con agenti**: gli agenti saltano o fingono il passo rosso, scrivono test tautologici; "un rosso conta solo se fallisce per il motivo giusto"; misurare la forza dei test con le mutazioni invece di fidarsi del processo (Fowler 2025). Prima del primo rosso deve esistere un ambiente che compila, così il rosso non è un errore di configurazione (LogRocket).
- **Mutazioni**: la copertura è un segnale debole (un caso con 100% di righe e rami e 4% di mutation score, MutGen); Meta usa mutazioni guidate da LLM in produzione. Stryker.NET ha `--since <commit>`: muta solo il codice cambiato rispetto a un riferimento git.
- **Revisori LLM**: tendono a sovra-segnalare (bias di ipercorrezione, arXiv 2508.12358); serve una prova concreta per ogni rilievo, cosa che il nostro `revisore-sicurezza` già chiede (un solo falso positivo oggi, ritirato con prova).
- **Dimensione del cambio**: l'efficacia della revisione cala oltre 300-400 righe (SmartBear/Cisco, Baum et al.); la coerenza del cambio conta quanto il numero di righe.
- **Build .NET**: il numero di nodi MSBuild (`-m:N`) è la leva principale; più build contemporanee competono per CPU e disco; MSBuild Server aiuta poco in ambienti nuovi. Per selezionare i test esistono strumenti basati sul diff (dotnet-tia, Incrementalist, dotnet-affected), ma il nostro `scripts/select-tests.ps1` fa già la stessa cosa senza dipendenze.
- **Test instabili**: la quarantena è temporanea, con proprietario e scadenza; i test in quarantena continuano a girare (es. notturno) e restano visibili (GitLab, Gradle, Datadog). Il nostro `FLAKY.txt` + un solo retry è coerente; mancano scadenza e conteggio.

## Fase per fase

Formato: **Oggi** (numeri) · **Problema** · **Proposta** · **Guadagno atteso** · **Costo** · **Verifica** · **Tipo** (script / hook / skill / regola; "script prima dell'AI").

### 1. Idea
- **Oggi**: nessun dato misurabile; il proprietario ha delegato le approvazioni delle spec al coordinatore (DEC-050).
- **Problema**: con la delega, il punto in cui una scelta del proprietario si fissa per iscritto diventa il body del brief; non c'è traccia di quali scelte erano "default ovvio" e quali delegate.
- **Proposta**: nel body una riga `Scelte:` con le decisioni prese per delega (es. POLICYSIM1: quali percorsi simulare); `lint-brief.ps1` la chiede solo se il piano cita DEC-050.
- **Guadagno**: rende visibili le scelte che poi i revisori contestano (POLICYSIM1 M1 era una scelta di perimetro). **Costo**: ~20 righe. **Verifica**: selftest di lint-brief. **Tipo**: script (lint).

### 2. Ricerca di riuso (DEC-049)
- **Oggi**: un file `riuso/<ID>.md` per ogni task, scritto da un agente economico per ondata; AUDITANCHOR1 lo ha usato davvero (scelta motivata di non riusare `AuditReplicaStore`). Nessuna misura di quanto abbia fatto risparmiare.
- **Problema**: la stessa profondità per una nuova funzione (EXPLAIN1) e per una correzione di test (LOADFIX1) o per un riordino di documenti (DOCS1); il costo è fisso, il beneficio no.
- **Proposta** (decisione del proprietario): profondità proporzionale. Per `Tipo: bugfix/flake/docs` un modello corto "solo interno" generato da script (`grep` dei simboli del body, classi di test vicine, file citati dal piano) senza ricerca web; ricerca web estesa solo per capacità nuove. Aggiungere a ogni file una riga `Usato: sì/no/parziale` compilata dall'implementatore, per misurare.
- **Guadagno**: 1 agente in meno per ondata sulle task piccole; un dato reale sul valore del riuso. **Costo**: ~80 righe (script) + modifica di `riuso/MODELLO.md`, skill `ricerca-riuso`, PROCESSO §16.2. **Verifica**: nel prossimo lotto contare le righe `Usato:`. **Tipo**: script + regola (owner).

### 3. Mockup
- **Oggi**: nessuna task di interfaccia nel lotto.
- **Proposta**: nessuna modifica; la regola §16.3 (mockup solo se cambia un percorso o una pagina) è coerente con la ricerca.

### 4. Spec
- **Oggi**: 5 rilievi (4 MEDIUM/MAJOR + 1 LOW) nascono da un perimetro non scritto: quali percorsi reali usa la decisione (POLICYSIM1), chi legge il nuovo stato (AUDITANCHOR1 `AnchorLagging` senza lettore), quali record appartengono a un soggetto (EXPLAIN1), quali voci sono ancora aperte (DOCS1), quali righe sono scadute (HEALTH2).
- **Problema**: è esattamente la "cecità al contesto" descritta dallo studio Spec Kit Agents: la spec descrive la funzione, non i chiamanti e i consumatori reali.
- **Proposta**: una sezione obbligatoria **"Percorsi e consumatori"** nella spec e un campo `Percorsi:` nel body del brief per `Tipo: src|sicurezza`: per ogni decisione, flag o dato nuovo, l'elenco dei chiamanti reali (`scripts/ref.ps1`, grep) e di chi lo legge; "nessun lettore" deve essere una scelta esplicita. `scripts/lint-spec.py` e `scripts/lint-brief.ps1` rifiutano se manca.
- **Guadagno**: stima 2-4 rilievi MEDIUM in meno per lotto (un giro di fix ciascuno, ~30-60 min di agente opus + sonnet). **Costo**: ~60 righe tra i due lint + 2 righe nella skill `spec-ricercata`. **Verifica**: selftest dei lint; nel prossimo lotto contare i rilievi di classe "percorso/consumatore". **Tipo**: script (lint) + skill.

### 5. Piano
- **Oggi**: il piano `2026-11-27-batch1127-autonomia.md` ha prodotto task che hanno superato il tetto in 6 casi su 8, nonostante la lezione del 2026-11-22 (riga 75: "dividere le sezioni oltre 80 righe in fette a e b").
- **Problema**: la regola dipende dal giudizio del coordinatore; nessun controllo stima la dimensione prima del lancio.
- **Proposta**: `scripts/plan-brief.sh` e `brief-from-body.py` stampano una stima `STIMA fetta: <n> criteri, <m> file` e rifiutano oltre 6 criteri o 8 file di `src` senza una riga `Deroga:` (soglie da tarare sui dati di oggi). **Guadagno**: meno diff giganti, review più efficaci (ricerca: oltre 300-400 righe l'efficacia cala). **Costo**: ~40 righe. **Verifica**: confrontare stima e diff reale nel prossimo lotto. **Tipo**: script.

### 6. Brief
- **Oggi**: 11 brief, 42-52 righe; il lint è fallito 3 volte prima di `brief-from-body.py` (lezione 78). Ogni brief incolla le ultime 8 lezioni, in ordine di data: EXPLAIN1 e HEALTH2 hanno ricevuto lezioni su mutazioni del TRUST8B ma **nessuna** riga di `RECURRING-FINDINGS.md`. Il tetto di diff compare due volte nello stesso brief con valori diversi: "Fetta massima 500 righe" (`docs/process/briefs/TESTA.txt`) e "Tetti: … diff 400 righe" (body); PROCESSO §3 dice 300, la skill `ryzhuk-task` "~300", il rapporto TRUST10B2 "cap 450".
- **Problema**: informazione non mirata (rumore) e numeri contraddittori; l'agente non può "spuntare" 288 voci.
- **Proposta**: (a) il generatore sceglie le lezioni per area (le aree di `Rule files:`) e le righe di `RECURRING-FINDINGS.md` delle sezioni pertinenti (`Always`, `Tests`, `Security-relevant slices` se un file tocca `SECURITY-PATHS.txt`, più la sezione più recente), massimo 15, le più recenti prima; (b) un solo numero di tetto, scritto in PROCESSO §3 e citato altrove (decisione del proprietario; proposta: 400 righe con i test, perché i dati di oggi stanno tra 450 e 744 e la letteratura indica 300-400).
- **Guadagno**: le 5 classi già note di oggi sarebbero arrivate all'implementatore. **Costo**: ~120 righe Python + selftest; 4 righe di testo. **Verifica**: test unitario del filtro; prossimo lotto: rilievi di classi già registrate (oggi 4-5 su 10) → obiettivo ≤ 2. **Tipo**: script + regola.

### 7. Implementazione (subagenti)
- **Oggi**: 11 esecuzioni; build 285-990 s; ogni implementatore ha eseguito tutto il fast tier (~10.450 test); fino a 7 agenti su 4 core (anche i revisori compilano: CMDRISKLOAD1 e TRUST10B2); test su binari vecchi di nuovo; rosso solo di compilazione in almeno 4 task.
- **Problemi**:
  1. *Binari vecchi*: `-Stage test`/`fast` usano `--no-build` (`scripts/verify.ps1` riga 1015); la regola "build prima del test" è nel brief (`plan-brief.sh` riga 45) e in 6 lezioni, eppure si ripete. DEC-044: "un errore registrato che si ripete diventa un controllo automatico".
  2. *Contesa di CPU*: `build` e `fast` non prendono alcun lock (solo `all`/`test`); con `-maxcpucount:2` per build, 3-4 build simultanee su 4 core si rallentano a vicenda e allungano anche i tempi dei test di carico (i test instabili di oggi: CMDRISKLOAD1 M1, LOADFIX1).
  3. *Fast completo per ogni agente*: il ciclo interno ripete 10.450 test che l'integrazione e la pubblicazione rieseguono comunque; `verify.ps1 -Changed` (con `scripts/select-tests.ps1`, ripiego `FULL` se incerto) esiste ma nessun brief lo usa.
  4. *Rosso finto*: un errore CS0246 prova che manca un tipo, non che il test controlla il comportamento (Fowler: "un rosso conta solo se fallisce per il motivo giusto"); CMDRISKLOAD1 ha dovuto mettere alcuni test nel commit di fix proprio perché un rosso di compilazione avrebbe nascosto gli altri.
- **Proposte**:
  1. **Timbro di build** in `verify.ps1`: dopo `BUILD PASS` scrive in `<git-dir>` (per worktree) un'impronta dei file `src/` e `tests/` (hash di `git ls-files -s`, del diff non committato e dei non tracciati); `test`/`fast` con `-NoRestore` ricalcolano l'impronta e, se diversa, stampano `STALE BUILD: run -Stage build` ed escono con un codice dedicato (nessun test parte). Script, non regola.
  2. **Posti di build**: semaforo di macchina per `build` e `fast` con N posti (predefinito `max(1, core/2)` = 2 su 4 core), riga `WAIT build slot (n/N)`; i revisori non compilano se `last-gate.json` del worktree ha lo stesso albero della testa revisionata e risultato `pass` (citano quel file).
  3. **Ciclo interno mirato**: gli implementatori usano `-Stage fast -NoRestore -Changed` più le classi filtrate; il fast completo gira una volta sola sul ramo di lotto (già in `batch-cloud` §5) e in `cloud-merge.ps1`. Eccezione: `Tipo: sicurezza` mantiene il fast completo (PROCESSO §5: i test di sicurezza non si accorciano).
  4. **Stub prima del rosso**: il commit `test:` deve compilare (stub con `NotImplementedException` o valori neutri, già lezione 36); il rosso valido è un fallimento di asserzione o di stub, non un errore di compilazione. Controllato da script (vedi fase 8).
- **Guadagno atteso**: (1) elimina la classe più ripetuta (6+ lezioni) e i giri persi su verdi/rossi falsi; (2) build meno variabili (obiettivo: nessuna build sopra 600 s con 4 agenti attivi); (3) da misurare: ogni fast completo risparmiato libera la CPU per gli altri agenti per alcuni minuti; con 11 esecuzioni + fix al giorno è la voce di CPU più grande dopo la build. **Costo**: (1) ~120 righe; (2) ~150 righe; (3) ~30 righe di testo; (4) vedi fase 8. **Verifica**: selftest per (1) e (2) (`scripts/tests/`); per (2)-(3) confrontare `seconds` in `last-gate.json` tra questo lotto e il prossimo. **Tipo**: script (1, 2), regola nel generatore di brief (3).

### 8. Revisione indipendente
- **Oggi**: 10 revisioni, 0 revisioni di sicurezza senza rilievi, 1 BLOCK corretto (cambio di motore regex che allargava la corrispondenza e abbassava i flag), 1 falso positivo ritirato con prova. I revisori hanno spesso scritto test o copie di prova fuori dal worktree per dimostrare un rilievo (CMDRISKLOAD1, EXPLAIN1). HEALTH2: "No mutation applied in a scratch copy; findings come from code trace. Mutations that would survive: removing the missions block, ignoring expiry".
- **Problema**: il lavoro più ripetitivo del revisore (trovare rami non coperti, test che non possono fallire, rosso di sola compilazione) è meccanico e costa token opus; il revisore lo fa a mano e non sempre.
- **Proposte**:
  1. **Prova del rosso** `scripts/red-proof.ps1 -Worktree <wt> -Filter <f>`: trova il commit `test:`, lo apre in un worktree temporaneo staccato, compila e lancia il filtro; stampa `RED OK <n> failed by assertion`, `RED COMPILE-ONLY` o `RED NONE`; poi conferma il verde in testa. Il risultato va nel review pack; `ciclo-revisione` §3 lo usa al posto del controllo a mano.
  2. **Mutazioni sul diff** scripts/mutation-diff.ps1: Stryker.NET (già fissato in `dotnet-tools.json`, configurazione `stryker-config.json`) con `--since <base>`, `mutate` limitato ai file `src` cambiati del progetto Core, filtro dei test della task, `concurrency` 1-2, tetto di tempo; stampa i mutanti sopravvissuti con file:riga. Solo rapporto (come `mutation-report.ps1`), allegato al review pack; un sopravvissuto su un percorso di `SECURITY-PATHS.txt` diventa un punto obbligatorio della checklist del revisore.
- **Guadagno atteso**: 6 rilievi di oggi erano della classe "il test non può fallire" (tabella sopra): arrivano al revisore già trovati, o all'implementatore prima della revisione. Meno turni opus per prove fatte a mano. **Costo**: (1) ~250 righe + selftest, una build in più per task (~5 min, dentro un posto di build); (2) ~200 righe; tempo di Stryker da misurare (limitato ai file cambiati). **Verifica**: rieseguire (2) a posteriori su HEALTH2 e WEEKLY1: deve segnalare il ramo "missions" e il bordo della finestra di 7 giorni che il revisore ha indicato come sopravvissuti. **Tipo**: script. Limite: Stryker è configurato solo sul progetto Core; i cambi in `Api` restano al revisore.

### 9. Giri di correzione
- **Oggi**: 7 task con un giro di fix, nessuna con due; i fix sono partiti con un commit `test:` rosso prima del codice (AUDITANCHOR1, DOCLINT1, EXPLAIN1, TRUST10B2) e con prove per mutazione citate (TRUST10B2, CMDRISKLOAD1): la disciplina nel fix è migliore che nella prima implementazione.
- **Problema**: tre testi si contraddicono su chi fa il fix: PROCESSO §3.4 "fix con un `implementatore-dotnet` nuovo"; skill `ryzhuk-task` passo 5 "fresh implementatore-dotnet … never resume the implementer"; skill `ciclo-revisione` passo 4 "SendMessage to the SAME implementer (it keeps context; cheaper)". DOCS1 è stato corretto dal coordinatore stesso (autore e correttore coincidono, la re-revisione lo ha coperto).
- **Proposta**: una sola regola in PROCESSO §3 (consigliata: stesso implementatore via SendMessage se il suo contesto è vivo e il giro è il primo; agente nuovo dal secondo giro, come dice Osmani: cambiare agente dopo fallimenti ripetuti) e le due skill che la citano. **Guadagno**: meno ambiguità, contesto riusato al primo giro. **Costo**: ~10 righe di testo. **Verifica**: `scripts/check-instruction-drift.ps1` se copre le skill. **Tipo**: regola + skill.

### 10. Gate (`scripts/verify.ps1`)
- **Oggi**: lezione 83 (verify in primo piano ucciso al timeout di 2 minuti); l'hook di stop non vede i gate rediretti su file: `.claude/hooks/stop-gate.ps1` legge solo i `tool_result` del transcript di una chiamata verify "semplice"; con `> file 2>&1` in background il transcript non contiene `BUILD PASS`/`TEST FAIL`, quindi l'hook non può né bloccare un rosso né riconoscere un verde. `last-gate.json` esiste ma sta in `git-common-dir`, **condiviso da tutti i worktree**: con 7 agenti si sovrascrive.
- **Proposta**: `verify.ps1` scrive anche `<git-dir>/last-gate.json` (per worktree, stesso formato); `stop-gate.ps1` usa quel file come fonte primaria quando il suo `tree` corrisponde all'albero corrente del worktree (stessa funzione di calcolo di verify), e il transcript resta il ripiego. Stesso file letto dalle proposte 7.2 (revisore che non ricompila) e 11 (integrazione).
- **Guadagno**: l'hook torna a funzionare nel modo raccomandato (redirect + background), che è anche quello che le lezioni impongono. **Costo**: ~150 righe tra i due script e `stop-gate.selftest.ps1`. **Verifica**: selftest con un `last-gate.json` finto (albero uguale/diverso, pass/fail). **Tipo**: hook + script.
- **Test instabili**: `FLAKY.txt` non ha né data né scadenza. Proposta minore: colonna `scade:` come in `LEZIONI.md` e una riga in `scripts/status.ps1` con le voci scadute (ricerca: la quarantena è temporanea e visibile). ~40 righe.

### 11. Integrazione (lotto cloud)
- **Oggi**: `scripts/cloud-integrate.sh` integra e compila il lotto a ogni task (buona regola, nata dalla lezione 50); non controlla la revisione. Esempio: per CMDRISKLOAD1 il file di revisione ha ancora `Verdict: BLOCK` e `Head: f04b806`, mentre la testa del fix è `1ff8b90`; nulla impedisce di integrarla prima della re-revisione.
- **Proposta**: `cloud-integrate.sh` (e `integrate-task.ps1` per Windows) rifiuta se manca `review-<ID>-*.md`, se `Verdict:` è `BLOCK`, se è `APPROVE WITH FIXES` senza una riga `Accepted:` del coordinatore per i rilievi aperti, o se `Head:` non è la testa del worktree (o un suo antenato con soli commit di documenti dopo). Stampa `REFUSED: review head <x> != worktree head <y>`.
- **Guadagno**: chiude per script la regola DEC-005 ("l'autore non approva da solo") nel punto in cui conta. **Costo**: ~80 righe + selftest bash in `scripts/tests/`. **Verifica**: selftest con tre file di revisione finti. **Tipo**: script.
- **Build a ogni integrazione**: con build da 391 s, 8 integrazioni = ~50 min. Misurare prima: se la build incrementale dopo un'integrazione resta sopra 3 minuti, integrare a coppie di task che non toccano gli stessi file e usare la skill `gate-rosso` (bisect) in caso di rosso. Solo dopo una misura (PROCESSO §5).

### 12. Merge in `main`
- **Oggi**: percorso `task/<BATCH>` → PR → merge (DEC-043), nessun workflow GitHub (DEC-033). Le classi Slow che richiedono Windows restano `not run`; una task di sicurezza con Slow `not run` non si dichiara verificata (PROCESSO §5).
- **Problema**: l'elenco "Da verificare su Windows" si compila a mano in `NEXT.md`.
- **Proposta**: il body della PR include una sezione generata da script: classi Slow toccate dal lotto incrociate con `SECURITY-PATHS.txt` (riusare la logica di `scripts/win-slow-window.ps1` / `select-tests.ps1`). **Costo**: ~60 righe. **Tipo**: script. Priorità bassa.

### 13. Retrospettiva
- **Oggi**: le lezioni e i difetti ricorrenti sono stati registrati (12 classi nuove in `RECURRING-FINDINGS.md`, 6 lezioni nel giorno); i conteggi di questo documento sono stati fatti a mano. Molte lezioni hanno `owner: unassigned`. Le ripetizioni (binari vecchi ×6, verify in pipe/primo piano ×7, codice prima dei test ×4) non generano da sole un'azione, contro DEC-044.
- **Proposta**: scripts/review-stats.py: legge `briefs/*/review-*.md` e `report*.md` e stampa per lotto: esiti, rilievi per severità, giri di fix, diff oltre il tetto, rossi di sola compilazione; e legge `LEZIONI.md` raggruppando per parole chiave note, stampando `AUTOMATE <classe> <n> volte` quando una classe arriva a 3 senza un controllo collegato. La skill `resoconto` lo esegue; il risultato va in `CONSUMI.md`.
- **Guadagno**: retrospettiva con numeri in 1 comando invece di un agente; DEC-044 applicata da script. **Costo**: ~200 righe + test. **Verifica**: sui file di oggi deve riprodurre la tabella "Numeri del giorno". **Tipo**: script.

## Top-10 (in ordine di priorità: frequenza del problema × costo quando capita ÷ sforzo)

Ogni voce è implementabile in ≤ 300 righe (stima con i test); le voci 1-5 non richiedono decisioni del proprietario.

| # | Modifica | File da cambiare | Righe | Tipo | Prova |
|---|---|---|---|---|---|
| 1 | **Timbro di build anti-binari-vecchi**: impronta `src/`+`tests/` dopo `BUILD PASS`; `test`/`fast -NoRestore` escono con `STALE BUILD` se cambiata | `scripts/verify.ps1`, nuovo `scripts/tests/verify-stale-selftest.ps1` | ~120 | script | selftest: edit dopo build → STALE; build → test parte |
| 2 | **Esito per worktree e hook di stop che lo legge**: `<git-dir>/last-gate.json`; `stop-gate.ps1` lo usa se l'albero coincide, transcript come ripiego | `scripts/verify.ps1`, `.claude/hooks/stop-gate.ps1`, `.claude/hooks/stop-gate.selftest.ps1` | ~150 | hook + script | selftest con file finti (albero uguale/diverso, pass/fail) |
| 3 | **Integrazione solo con revisione valida**: `Verdict` non BLOCK, `Head:` = testa del worktree, `Accepted:` per i fix aperti | `scripts/cloud-integrate.sh`, `scripts/integrate-task.ps1`, nuovo scripts/tests/cloud-integrate-review-selftest.sh | ~120 | script | tre revisioni finte; caso CMDRISKLOAD1 rifiutato |
| 4 | **Brief mirato**: lezioni per area + righe di `RECURRING-FINDINGS.md` delle sezioni pertinenti (max 15) al posto delle "ultime 8 lezioni" | `scripts/brief-from-body.py`, `scripts/plan-brief.sh`, nuovo scripts/tests/test_brief_from_body.py | ~150 | script | test: un body con file in `SECURITY-PATHS.txt` riceve la sezione sicurezza |
| 5 | **Posti di build** (semaforo 2 su 4 core per `build`/`fast`) e revisore che non ricompila se `last-gate.json` del worktree è verde sulla stessa testa | `scripts/verify.ps1`, `scripts/tests/verify-lock-selftest.ps1`, `.claude/agents/revisore-sicurezza.md`, `.claude/agents/revisore-codice.md` | ~180 | script + agente | selftest: terzo processo stampa `WAIT build slot`; `seconds` in `last-gate.json` al prossimo lotto |
| 6 | **Ciclo interno con `-Changed`**: implementatori `fast -NoRestore -Changed` + filtro (sicurezza: fast completo); fast completo una volta sul lotto | `docs/process/briefs/TESTA.txt`, `scripts/plan-brief.sh`, `.claude/agents/implementatore-dotnet.md`, `.claude/skills/batch-cloud/SKILL.md` | ~30 | regola nel generatore | tempo totale di test per lotto; rossi trovati solo al fast del lotto (obiettivo ≤ 1) |
| 7 | **Prova del rosso** `red-proof.ps1`: commit `test:` deve compilare e fallire per asserzione; esito nel review pack | nuovo `scripts/red-proof.ps1`, nuovo `scripts/tests/red-proof-selftest.ps1`, `scripts/review-pack.ps1`, `.claude/skills/ciclo-revisione/SKILL.md` | ~280 | script | selftest su un repo temporaneo: compile-only → `RED COMPILE-ONLY` |
| 8 | **"Percorsi e consumatori"** obbligatorio in spec e brief `src`/`sicurezza` | `scripts/lint-spec.py`, `scripts/lint-brief.ps1`, `.claude/skills/spec-ricercata/SKILL.md`, `docs/process/briefs/feature.md` | ~80 | script + skill | selftest dei lint; rilievi di classe "percorso/consumatore" al prossimo lotto (oggi 5) |
| 9 | **Mutazioni sul diff** (Stryker `--since`, file cambiati di Core, filtro della task, solo rapporto) allegate al review pack | nuovo scripts/mutation-diff.ps1, `scripts/review-pack.ps1`, `.claude/skills/ciclo-revisione/SKILL.md` | ~220 | script | a posteriori su HEALTH2/WEEKLY1 deve trovare i sopravvissuti indicati dal revisore |
| 10 | **Tetto di diff unico e controllato** (decisione del proprietario sul numero) + `prepr.ps1` che stampa `DIFF <n>/<cap>` e fallisce senza `Deroga:`; regola unica sul fix (fase 9) | `docs/process/PROCESSO.md` §3, `docs/process/briefs/TESTA.txt`, `.claude/skills/ryzhuk-task/SKILL.md`, `.claude/skills/ciclo-revisione/SKILL.md`, `scripts/prepr.ps1` (+ selftest) | ~90 | regola + script | prepr su EXPLAIN1 (744 righe) → FAIL; prossimo lotto: task oltre tetto (oggi 6/8) → obiettivo ≤ 1 |

Dopo la top-10: scripts/review-stats.py per la retrospettiva (fase 13), profondità proporzionale del riuso (fase 2, decisione del proprietario), scadenze in `FLAKY.txt` (fase 10), sezione Windows generata nella PR (fase 12), stima della fetta nel generatore (fase 5).

Ordine consigliato di esecuzione: 1 e 2 insieme (stesso file `verify.ps1`, stesso concetto di albero), poi 3, 4, 6 (poche righe, effetto immediato), poi 5, 7, 8, 9; 10 appena il proprietario sceglie il numero.

Nota per il coordinatore: questo documento va aggiunto a `docs/DOCUMENTATION_INDEX.md` (non fatto qui: la task chiedeva un solo file).

## Fonti online (consultate il 2026-11-27)

- Addy Osmani, "The Code Agent Orchestra": https://addyosmani.com/blog/code-agent-orchestra/
- Tembo, "Multi-Agent AI Coding Workflows (2026)": https://www.tembo.io/blog/multi-agent-ai-coding-workflows
- Augment, "Multi-agent AI software development": https://www.augmentcode.com/guides/multi-agent-ai-software-development
- GitHub Spec Kit: https://github.github.com/spec-kit/ ; "Spec Kit Agents" (arXiv 2604.05278): https://arxiv.org/pdf/2604.05278
- Martin Fowler, "TDD inside the agent loop": https://martinfowler.com/articles/exploring-gen-ai/tdd-in-the-agent-loop.html
- Simon Willison, red/green TDD: https://feeds.simonwillison.net/guides/agentic-engineering-patterns/red-green-tdd/
- LogRocket, agentic TDD: https://blog.logrocket.com/agentic-tdd-coding-agents/ ; OpenReplay: https://blog.openreplay.com/tdd-agents-writing-code/
- MutGen (arXiv 2506.02954): https://arxiv.org/html/2506.02954v6 ; Meta (arXiv 2501.12862): https://arxiv.org/pdf/2501.12862
- Stryker.NET `since` vs baseline: https://www.github.com/stryker-mutator/stryker-net/discussions/2860
- LLM verification over-criticism (arXiv 2508.12358): https://arxiv.org/pdf/2508.12358 ; CR-Bench (arXiv 2603.11078): https://arxiv.org/html/2603.11078v1
- Dimensione delle review: https://peerj.com/articles/cs-193 ; https://arxiv.org/pdf/1805.10978
- MSBuild: https://learn.microsoft.com/en-us/visualstudio/msbuild/using-multiple-processors-to-build-projects ; https://learn.microsoft.com/visualstudio/msbuild/msbuild-server
- Selezione dei test .NET: https://www.nuget.org/packages/dotnet-tia ; https://packages.nuget.org/packages/Incrementalist
- Test instabili: https://handbook.gitlab.com/handbook/engineering/testing/quarantine-process/ ; https://blog.gradle.org/how-we-handle-flaky-tests-in-gradle ; https://docs.datadoghq.com/tests/flaky_management/
