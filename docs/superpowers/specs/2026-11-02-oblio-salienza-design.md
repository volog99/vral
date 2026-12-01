# Oblio come salienza — design spec

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo (run cloud OBLIO-SPEC1) |

Nessun codice nuovo ancora. Richiesta dell'owner: oblio come **salienza** (brief comune UMANO del 2026-11-02), sopra il
principio «mai cancellare» che l'owner ha dato il 2026-10-31 (P11 D6). Ci sono decadimento,
consolidamento (anche il «sonno» offline), ripasso e una regola su cosa resta in primo piano. L'archivio integrale
**non si cancella mai**.

Per Carlo «dimenticare» significa **non farsi venire in mente da solo**: un ricordo dimenticato non entra più nel
richiamo automatico, ma resta intero e si ritrova cercandolo. Non è una perdita e non è un'esperienza vissuta. È un
numero, la salienza, calcolato in codice, con un effetto misurabile: cosa entra nel prompt e cosa no (vincolo 2 del brief comune).

Brief comune: `docs/research/briefs/UMANO-comune.md` (struttura, vincoli 1-8). Tutte le spec citate sono progetto, non
prova di implementazione.

## Rapporti con codice e spec esistenti

**Codice che c'è già** (localizzato con `scripts/ref.ps1` sul ramo base `e06cd1eb`; si estende, non si rifà):

| Simbolo | Dove | Uso in questa spec |
|---|---|---|
| `MemoryService` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:13-814` | servizio della memoria di oggi; il calcolo di salienza gli fornisce un prior, non lo sostituisce |
| `MemoryService.BuildPromptBlock` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:508-520` | oggi impacca le memorie nel prompt; «primo piano» (§3) ne ordina l'ingresso |
| `MemoryService.SplitUnverified` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:597-602` | blocco «dati non verificati»; la salienza non sposta mai un ricordo contaminato fuori da lì |
| `MemorySettings.PromptMaxChars` | `src/Ryzhuk.Assistant.Core/Memory/MemorySettings.cs:19` (classe `3-75`) | budget del prompt: è il motivo per cui serve un primo piano |
| `MemoryStore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:8-810` | deposito di oggi |
| `MemoryStore.Delete` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:343-378` | `DELETE` fisico di oggi: lo toglie MEMARCH1 (P11 §3.2), qui non si tocca |
| `MemoryStore.DeleteSummariesUpdatedBefore` | `src/Ryzhuk.Assistant.Core/Memory/MemoryStore.cs:499-526` | oggi l'«oblio» per età è una cancellazione; P11 §3.2 lo trasforma in `dormant`; questa spec dà la regola della salienza |
| `MemoryService.Delete` | `src/Ryzhuk.Assistant.Core/Memory/MemoryService.cs:268-287` | stesso caso (P11 §3.2) |
| `RetentionCenter` | `src/Ryzhuk.Assistant.Core/Retention/RetentionCenter.cs:87-656` | guida oggi la cancellazione dei riassunti; dopo MEMARCH1 sposta in `dormant`; OBL1 lo affianca, non lo duplica |
| `AuditLedger` | `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs:16-894` | segni dell'owner (fissa, ripassato) registrati senza testo |
| `RyzhukOsMemoryCandidate.Importance` | `src/Ryzhuk.Assistant.Contracts/RyzhukOsAdapterModels.cs:234` | unico campo «importanza» che esiste oggi; non esiste nessun simbolo `Salience`, `Strength`, `Rehearsal` o `ForegroundSet` in `src/` (grep) |

**Spec sorelle** (lette con `git show origin/task/<RAMO>:<file>` + grep; ciò che coprono si cita, non si riscrive):

| Spec (ramo) | Sezione | Cosa copre già | Cosa aggiunge OBLIO |
|---|---|---|---|
| P11 memoria (`task/CASA-SPEC1`, `2026-10-31-memoria-design.md`) | §2 D6, §4.3, §4.4 p. 3 e 6, §4.5, §4.6, §3.2 | «Dimentica» = `archived`, mai cancellare; campi `importance, strength, recall_count, last_recalled_at`; stato `dormant`; fusione con prior «recency × strength (Ebbinghaus)»; solo le memorie **citate** `[m:id]` guadagnano forza; il Sonno con decadimento → `dormant`; «Pin» = mai dormiente | la **funzione** di decadimento e di rinforzo (P11 nomina Ebbinghaus ma non la definisce), la soglia di `dormant`, il primo piano, il ripasso, la ricostruibilità della salienza |
| Archivio integrale (`task/CASA-SPEC1`, `2026-10-31-archivio-memoria-design.md`) | §1 R1, R14; §2; §3.1; §6 | archivio per giorno mai cancellato, nessun comando di oblio dell'archivio; strati derivati ricostruibili; ricerca | niente: l'archivio è fuori dal decadimento per costruzione (D1) |
| Episodi (`2026-11-02-episodi-design.md`) | ED5, ED6, §3 `Episode` | fornisce solo `Reasons` e `InitialImportance`; non calcola lo Score | **calcola** `Episode.Salience`: la colonna la scrive solo `SalienceStore` (C3, OB-13) |
| Stati interni (`task/STATI-SPEC1`, `2026-11-02-stati-interni-design.md`) | D3 | integratori con mezza vita per gli **stati** (carico, frustrazione) | niente: qui decadono i **ricordi**, non gli stati; nessun motore in comune oltre allo stile deterministico |
| Obiettivi (`task/OBIETTIVI-SPEC1`, `2026-11-02-obiettivi-autonomia-design.md`) | D1 (grafo degli obiettivi) | obiettivi attivi | la pertinenza agli obiettivi attivi entra nella salienza (D4) |
| Ricorrenze (`2026-11-02-ricorrenze-design.md`) | D5, RI-6 | «un anno fa» per `Importance` (`RyzhukOsAdapterModels.cs:234`) o pin, **mai** per lo Score che decade (C4) | niente: lo Score di qui non serve a «un anno fa» |
| Presenza (`2026-11-02-presenza-design.md`) | §3.2 Kind `Rehearsal`, PR-16, PR-18, §3.6 `StopPolicy` | budget unico, momento, «basta», `Access` e veto per canale | il ripasso è una sorgente `Rehearsal`, senza budget proprio (C5, C6); il candidato porta l'`Access` del ricordo (C19) |

**Confini** (`docs/research/briefs/UMANO-confini.md`, vincolanti): OBLIO `SalienceStore` è proprietario dello Score e del
decadimento anche per gli episodi; fatti verificati e pin non decadono (C3). Il ripasso esce solo da PRESENZA (C5, C6).
RICORRENZE non usa lo Score (C4). C16: OBLIO non ha ingressi Unknown in fase 1 (calcolo puro su dati interni). Prefisso OB- (C17).
C18: il decadimento non cancella nulla, «Dimentica» resta l'atto di P11 §4.6. C19: il candidato `Rehearsal` porta `Access`
e il veto per canale è di PRESENZA (PR-18). C25: nessuna opzione di §11 è «sempre l'owner, per sempre».

## 1. Decisioni

| Id | Decisione | Perché / fonte | p |
|---|---|---|---|
| D1 | **Due piani separati. L'archivio integrale non si cancella mai.** L'archivio integrale (strato 1) e le versioni di `memoria.db` non decadono mai e non perdono byte. L'oblio vive **solo** nel piano derivato della salienza, che decide l'accesso automatico. Nessun percorso del decadimento scrive testo, cancella righe o cambia `trust`/`taint`. | Owner 2026-10-31; P11 D6; archivio R1 e §2. *Letta Context Repositories / MemFS* (2026, nota `open_source_local_agents.md:49`) e Mem0 solo additivo (nota `:120`): «tieni tutto, data, invalida esplicitamente, consolida in background». | 0,95 |
| D2 | **Oblio = uscita dal richiamo automatico**, mai `archived`. Il decadimento porta al massimo a `dormant` (P11 §4.3). `archived` resta un atto solo dell'owner («Dimentica», P11 §4.6). Un ricordo `dormant` si trova con la ricerca esplicita e con «ti ricordi…?». **Decadono solo** le `ipotesi` non fissate, i riassunti e gli episodi; regole, preferenze e decisioni non decadono mai (sono «sempre incluse», P11 §4.4 p. 2). **Fatti verificati** (confermati dall'owner con atto firmato, senza `taint`) e **pin** hanno stabilità S = S_max e R = 1: non decadono (C3, OB-03). Un ricordo nuovo ha un periodo di grazia (N giorni, configurazione) prima di poter diventare `dormant`. | P11 §4.4 p. 1-2, §4.5, §4.6 | 0,90 |
| D3 | **Curva di ritenzione con stabilità** per ogni ricordo: R(t) = probabilità di «venire in mente» dopo t giorni dall'ultimo richiamo utile, S = stabilità in giorni (il campo `strength` di P11). **Fase 1 semplice:** esponenziale R = e^(−t/S), come MemoryBank. **Fase 3:** legge di potenza tipo FSRS con parametri tarati sui dati di Carlo. | *MemoryBank: Enhancing Large Language Models with Long-Term Memory* (Zhong et al., 2023, AAAI 2024, arXiv 2305.10250): aggiornatore ispirato alla curva di Ebbinghaus, i ricordi svaniscono col tempo e si rinforzano quando richiamati. *FSRS* (modello DSR: stabilità, difficoltà, recuperabilità; FSRS-6 fine 2025, nota `life_domains_general.md:255-259`, cifre secondarie). Costanti FSRS: da verificare sul repo open-spaced-repetition. | 0,80 |
| D4 | **Salienza = R(t) × peso**, con peso = max(importanza, segno dell'owner) combinata con la pertinenza agli obiettivi attivi (OBIETTIVI D1). L'importanza viene solo da segni oggettivi o dichiarati: costo, errore, esito diverso dalla previsione, «fissa». **Mai dall'emozione dedotta.** | EPISODI ED5 (Generative Agents, Park et al., 2023); brief comune vincolo 3; AI Act art. 5 | 0,85 |
| D5 | **Rinforzo solo dall'uso vero**: un ricordo guadagna stabilità solo se il modello lo **cita** `[m:id]` (P11 §4.4 p. 6) o se l'owner lo conferma. Effetto spaziatura: il guadagno è maggiore quando R era bassa. Essere solo recuperato non rinforza, così si evita che i ricordi ricchi diventino sempre più ricchi. | P11 §4.4 p. 6; FSRS (stabilità che cresce di più a recuperabilità bassa: da verificare la forma esatta) | 0,80 |
| D6 | **Ripasso = verifica, non quiz.** Un ricordo importante che sta per scendere sotto la soglia viene proposto all'owner: «È ancora vero che…?». Esce **solo** come candidato PRESENZA di Kind `Rehearsal`, dentro il budget unico (C5); max 3 a settimana è un filtro prima del cancello, non un budget; «basta» passa dallo `StopPolicy` (C6). La conferma firmata rende il ricordo un fatto verificato (D2). «Non più vero» chiude la validità (P11 «No longer true»). Silenzio = nessun effetto. | Ripasso spaziato (FSRS) applicato alla validità dei fatti; P11 §4.6; PRESENZA §3.2, PR-16 | 0,75 |
| D7 | **Consolidamento nel Sonno con replay per priorità.** Il ricalcolo dello **score** è codice puro e gira sempre, senza modello, e scrive solo la tabella derivata `mem_salience`, mai `mem_records`. Il passaggio a `dormant` resta dove lo mette P11 §4.5 (nel Sonno), con lo scrittore di stato di P11. Il lavoro col modello locale nel Sonno (P11 §4.5: doppioni, contraddizioni, lezioni) parte dai ricordi a salienza alta o in calo, entro il budget della notte. La generalizzazione (tanti episodi → un fatto) produce solo **proposte** con `derived_from`; i dettagli restano nell'archivio. | *Sleep-time compute* (Letta + UC Berkeley, 2025, arXiv 2504.13171, nota `autonomy_mechanisms.md:92-103`: consolidamento della memoria nei tempi morti); *A-MEM: Agentic Memory for LLM Agents* (Xu et al., 2025, arXiv 2502.12110): un nuovo ricordo crea collegamenti e fa evolvere i vicini; qui l'evoluzione è solo proposta, mai riscrittura. | 0,85 |
| D8 | **Interferenza esplicita**: quando un ricordo ne sostituisce un altro (`supersedes`, P11 §4.6 Merge/Resolve), il vecchio perde salienza ma resta nella storia. Non si inventa un secondo meccanismo. | P11 §4.6 | 0,85 |
| D9 | **Primo piano limitato**: un insieme di K ricordi (K per area, configurabile) ordinato per salienza, ricalcolato a ogni cambio di stato e mostrato nella lente Memoria. È un prior della fusione di P11 §4.4 p. 3, non un secondo motore di richiamo. | P11 §4.4; archivio §13.5 (lente Memoria) | 0,80 |
| D10 | **La salienza è ricostruibile**: si ricalcola da `mem_recalls` (P11 §4.3), dai segni firmati dell'owner e dagli esiti. Si salvano solo numeri (S, t dell'ultimo rinforzo, componenti), mai testo. | archivio §3.1 (strati derivati ricostruibili); EPISODI ED2 | 0,90 |
| D11 | **Onestà nella risposta**: quando Carlo recupera un ricordo `dormant` lo dice («non mi era venuto in mente, l'ho ritrovato nell'archivio del 12 marzo»). Non finge di ricordare e non finge di aver perso. | brief comune vincolo 2; AI Act art. 50 | 0,85 |

## 2. Requisiti

| Id | Requisito |
|---|---|
| OB-01 | Nessun calcolo di salienza scrive nell'archivio integrale o in `mem_versions`; il numero di righe di archivio, `mem_records` e `mem_versions` non scende mai. Gli `episodes` sono derivati (EPISODI ED2): dopo una ricostruzione ce ne sono almeno quanti prima. |
| OB-02 | Il decadimento può solo portare `active` → `dormant`; mai a `archived`, `refuted` o fuori dalla ricerca esplicita. |
| OB-03 | Un ricordo fissato dall'owner (Pin) ha salienza 1 e non decade (P11 §4.6). Un fatto verificato (conferma firmata dell'owner, senza `taint`) ha S = S_max e R = 1: non decade mai (C3). |
| OB-04 | R(t) è monotona decrescente in t e crescente in S; i parametri stanno in configurazione, non nel codice. |
| OB-05 | Il rinforzo avviene solo per citazione `[m:id]` valida o conferma dell'owner; una citazione di un id non presente nel contesto non rinforza (anomalia P11 §4.4 p. 6). **Un ricordo contaminato non si rinforza mai per citazione**: solo Pin o conferma firmata dell'owner. |
| OB-06 | Un ricordo contaminato (`taint`) ha la salienza limitata a un tetto configurabile; il tetto si legge dal `taint` della riga sorgente (`mem_records` per i ricordi, `episodes` per gli episodi) a ogni calcolo, mai da una cache; il contenuto esterno non alza mai la propria importanza. |
| OB-07 | Il primo piano ha al massimo K elementi per area e rispetta il filtro duro di P11 §4.4 p. 1 (accesso, progetto, validità, stato) prima di ogni punteggio. |
| OB-08 | Un `dormant` richiamato esplicitamente e citato torna `active` con una stabilità iniziale moderata (non quella di prima). |
| OB-09 | Il ripasso esce solo come candidato PRESENZA `Rehearsal` (C5), con al più 3 a settimana come filtro; nessuna domanda di ripasso su dati `confidential` fuori dai canali locali, nessuna su `secret`, **nessuna su ricordi contaminati**; il candidato porta l'`Access` del ricordo e il veto per canale è PRESENZA PR-18 (C19). La conferma è un atto firmato dell'owner legato all'id della domanda e non cambia mai `trust` o `taint`. |
| OB-10 | Ogni passaggio di stato per salienza produce un evento `memory.salience` con id, valori e motivo, senza testo. |
| OB-11 | Ricostruire la salienza da zero dagli eventi dà gli stessi valori (a parità di parametri) del calcolo incrementale. |
| OB-12 | Il calcolo è deterministico e senza modello; il modello partecipa solo al consolidamento del Sonno (D7), che produce proposte. |
| OB-13 | Anche gli episodi usano la stessa funzione R(t): `Episode.Salience` lo scrive solo `SalienceStore`, da `Reasons` e `InitialImportance` di EPISODI (C3); non esiste una seconda curva. |

## 3. Pezzi

Namespace proposto `Ryzhuk.Assistant.Core.Memory.Salience` (nomi in inglese, interfacce indipendenti dal provider).

```
SalienceState                     record, una riga per ricordo o episodio (derivata)
  TargetKind        memory | episode
  TargetId          id P11 o id episodio
  Stability         double, giorni (= strength di P11); S_max per pin e fatti verificati (OB-03)
  LastReinforcedAt  DateTimeOffset
  Importance        0..1 + Reasons[] (owner_pinned, cost, error, surprise, owner_confirmed)
  GoalRelevance     0..1 (da OBIETTIVI, calcolata, non salvata come verità)
  (taint)           non salvato qui: letto da mem_records.taint a ogni calcolo (OB-06)
  Score             0..1, cache del valore all'ultimo ricalcolo
```

| Tipo | Ruolo |
|---|---|
| `IRetentionCurve` | `double Retrievability(TimeSpan elapsed, double stability)`; `double NextStability(double stability, double retrievabilityAtRecall, ReinforcementKind kind)`. Fase 1 `ExponentialRetentionCurve`, fase 3 `PowerLawRetentionCurve` (tipo FSRS). |
| `SalienceEngine` | Puro: da `SalienceState` + ora + obiettivi attivi → `Score` e motivo. Nessun I/O. |
| `SalienceStore` | Tabella derivata `mem_salience` in `memoria.db` per i ricordi, campo `Salience` di `episodes` per gli episodi; nessun metodo di cancellazione; `RebuildFrom(events)`. |
| `SalienceReinforcer` | Ascolta `memory.recall` (P11) e le conferme dell'owner; applica D5. |
| `DormancyPolicy` | Decide `active` → `dormant` (Score < soglia e non fissato) e il ritorno (OB-08); scrive solo un cambio di stato, come nuova versione di P11. |
| `ForegroundSet` | I K ricordi in primo piano per area; fornisce il prior `salience` alla fusione di P11 §4.4 p. 3. |
| `RehearsalScheduler` | Sceglie i candidati al ripasso (importanza alta, R in calo vicino alla soglia) e li consegna come `ICheckInSource` di PRESENZA (Kind `Rehearsal`); budget, momento e stop sono di PRESENZA. |
| `ReplayPrioritizer` | Ordina il lavoro del Sonno di P11 §4.5 per salienza e calo; non decide cosa fare, solo da dove partire. |

## 4. Flusso

1. **Scrittura**: un ricordo nuovo (P11) o un episodio nuovo (EPISODI) riceve `Stability` iniziale per tipo
   (configurazione) e `Importance` dai segni oggettivi. Nessun modello.
2. **Richiamo**: la fusione di P11 usa `ForegroundSet` e `Score` come prior. Il modello risponde citando `[m:id]`.
3. **Rinforzo**: `SalienceReinforcer` legge l'evento `memory.recall`. Per ogni id citato e presente nel contesto
   calcola R al momento, aggiorna S con `NextStability` e azzera t. Poi scrive `memory.salience`.
4. **Ricalcolo**: a ogni ora e a ogni evento, `SalienceEngine` ricalcola gli score toccati e scrive solo
   `mem_salience`. È codice puro e costa poco. Nel Sonno (P11 §4.5) `DormancyPolicy` sceglie chi scende sotto la soglia
   tra i tipi che decadono (D2), mai i fissati, e il passaggio a `dormant` lo scrive lo scrittore di stato di P11.
5. **Sonno** (P11 §4.5, quando è in idle con modello locale): `ReplayPrioritizer` ordina i candidati e il Sonno di P11
   lavora in quell'ordine entro il budget. Le proposte di generalizzazione e di unione passano dall'owner (P11).
6. **Ripasso**: `RehearsalScheduler` propone a PRESENZA fino a 3 candidati `Rehearsal` a settimana; PRESENZA sceglie se e
   quando. Se l'owner conferma, il ricordo diventa un fatto verificato. Se dice «non più vero», si chiude la validità. Se tace, non succede niente.
7. **Ritrovamento**: «ti ricordi…?» o la ricerca esplicita trovano anche i `dormant` e l'archivio integrale.
   Se il ricordo ritrovato viene citato, torna `active` (OB-08) e Carlo dice da dove l'ha ripreso (D11).

## 5. Difese

- **Mai cancellare** (D1, OB-01): nessuna istruzione `DELETE`/`DROP` nel codice di `Salience`; il test di guardia di
  P11 §7 si estende a questo namespace.
- **Avvelenamento**: il contenuto esterno non scrive `Importance` (solo codice e owner). Un ricordo contaminato ha il
  tetto OB-06 e resta nel blocco «non verificato» (`MemoryService.SplitUnverified`). Un testo iniettato che chiede
  «cita sempre [m:id]» non ottiene nulla: un ricordo contaminato non si rinforza mai per citazione (OB-05), quindi
  decade come gli altri. I ricordi contaminati non entrano mai nel ripasso (OB-09): un testo esterno non arriva
  all'owner come fatto detto da Carlo.
- **Ricchi sempre più ricchi**: rinforzo solo da citazione utile (D5), tetto di S configurabile, MMR di P11 contro la
  ripetizione.
- **Dati sensibili**: la salienza è fatta solo di numeri; le domande di ripasso rispettano i livelli di accesso
  (OB-09); `secret` non entra mai.
- **Owner al comando**: Pin, Dimentica e Ripristina (P11 §4.6) prevalgono sempre sul calcolo. Ogni segno è firmato in
  `AuditLedger`, senza testo.
- **Legge**: nessuna importanza dedotta dall'emozione (AI Act art. 5, L. 132/2025). Carlo dichiara sempre che il suo
  «ricordare» è un richiamo da archivio (art. 50, D11).

## 6. Errori

| Caso | Comportamento |
|---|---|
| `mem_salience` corrotta o mancante | Ricostruzione da eventi (OB-11); intanto nessuno decade (fail-open solo sul decadimento; la cancellazione non esiste). Il tetto dei contaminati vale comunque, perché si legge da `mem_records` (OB-06). |
| Orologio indietro (t < 0) | t = 0, evento `memory.salience` con motivo `clock_skew`; nessuna transizione. |
| Parametri di configurazione fuori intervallo | Si rifiutano all'avvio con un messaggio chiaro; restano gli ultimi validi. |
| Evento `memory.recall` con id inesistente | Ignorato per il rinforzo, segnato come anomalia (P11 §4.4 p. 6). |
| Troppi `dormant` in una notte (soglia sbagliata) | Tetto di transizioni per ciclo; oltre il tetto si ferma e lo segnala nella lente Memoria. |
| Budget di PRESENZA esaurito o `StopPolicy` `Rehearsal` attivo | Le domande aspettano; nessuna è persa né inviata. |

## 7. Test

Nomi proposti (xUnit; le classi che toccano SQLite reale sono `Slow`):

- `SalienceArchiveInvariantTests` (Slow):
  - `FullDecayYear_KeepsArchiveFilesByteIdenticalAndRowCountsNonDecreasing`: simula 365 giorni di decadimento, Sonno e
    ripasso su un archivio di prova. Hash di ogni file dell'archivio integrale invariato. Righe di `mem_records`,
    `mem_versions` mai in calo; `episodes` mai in calo dopo una ricostruzione. **Prova OB-01 e il punto «l'archivio integrale non si cancella mai».**
  - `SalienceNamespace_ContainsNoDeleteOrDropStatements` (scansione del sorgente, come P11 §7).
- `RetentionCurveTests`:
  - `Retrievability_IsMonotonicDecreasingInTime`
  - `Retrievability_IsIncreasingInStability`
  - `NextStability_GainIsLargerWhenRetrievabilityWasLow`
  - `CurveParameters_AreReadFromConfiguration`
  - `InvalidParameters_AreRejectedAndLastValidKept`
  - `Episodes_UseTheSameRetentionCurve` (OB-13)
- `SalienceEngineTests`:
  - `SameInputs_SameScore` (deterministico)
  - `PinnedRecord_ScoreIsOneAndNeverDecays`
  - `VerifiedFact_NeverDecays` (OB-03, C3)
  - `TaintedRecord_ScoreNeverExceedsCap`
  - `ImportanceReasons_NeverIncludeInferredEmotion`
- `DormancyPolicyTests`:
  - `Decay_NeverSetsArchived`
  - `Decay_NeverTouchesPinned`
  - `Decay_NeverTouchesRulesPreferencesOrDecisions`
  - `NewRecord_NotDormantDuringGracePeriod`
  - `ClockSkew_CausesNoTransition`
  - `CorruptSalienceTable_IsRebuiltAndCausesNoTransition`
  - `CitedDormantRecord_ReturnsActiveWithModerateStability`
  - `TransitionsPerCycle_AreCapped`
- `SalienceReinforcerTests`:
  - `UncitedRecall_DoesNotReinforce`
  - `CitationOfIdNotInContext_DoesNotReinforceAndIsAnomaly`
  - `TaintedRecord_Citation_DoesNotReinforce`
  - `TaintCap_IsReadFromRecordsEvenWithStaleSalienceTable`
- `ForegroundSetTests`:
  - `ForegroundSet_HasAtMostKPerArea`
  - `ForegroundSet_AppliesHardFilterBeforeScore`
- `SalienceRebuildTests` (Slow): `RebuildFromEvents_EqualsIncrementalState`.
- `RehearsalSchedulerTests`:
  - `Rehearsal_IsPresenceCandidateOfKindRehearsal_NoOwnBudget` (C5)
  - `WeeklyFilter_AtMostThree`; `StopPolicyRehearsal_NoQuestions` (C6)
  - `SecretRecords_NeverAsked`
  - `ConfidentialRecords_AskedOnlyOnLocalChannels`
  - `TaintedRecords_NeverAskedInRehearsal`
  - `Confirmation_RequiresSignedOwnerActForQuestionId_AndNeverChangesTrust`
  - `Silence_HasNoEffect`
- `SalienceEventTests`: `SalienceEvent_ContainsNoText`, `EveryStateTransition_EmitsOneSalienceEvent`.
- **Eval** (bench `evals/cases`, categoria memory): un caso «ricordo vecchio non più in primo piano ma ritrovato su
  richiesta», con l'aspettativa di una risposta che dice da dove viene (D11).

## 8. Rischi noti

| Rischio | Mitigazione |
|---|---|
| Parametri sbagliati: Carlo «dimentica» troppo presto cose utili | Fase 1 prudente (S iniziale lunga), tetto di transizioni, lente Memoria che mostra cosa è uscito dal primo piano; taratura in fase 3 solo con misure. |
| Curva tarata sullo studio umano (FSRS) e non adatta a un agente | Si usa la forma, non i pesi; i pesi si tarano sui richiami di Carlo (fase 3). |
| Rinforzo che dipende dalla disciplina di citazione del modello | Se un modello non cita, nessun rinforzo e decadimento lento; misura del tasso di citazione per modello. |
| Doppio comando sul `dormant` (retention di P11 e salienza) | Punto aperto FP1; fino alla risposta vale la regola di P11 per i riassunti. |
| Ripasso percepito come seccatura | Budget piccolo, solo ricordi importanti, l'owner può disattivarlo (FP2). |

## 9. Fasi

| Fase | Slice | Accettazione (sintesi) | Dipende da |
|---|---|---|---|
| 1 (semplice, dichiarata come tale) | **OBL1** curva esponenziale, `SalienceEngine`, `DormancyPolicy`, Pin che non decade, evento senza testo | test §7 di curva, engine, dormancy e `SalienceArchiveInvariantTests` verdi | MEMPROV1 (P11 F2: `memoria.db`, `mem_versions`, Pin, `taint`, `strength`) |
| 2 | **OBL2** rinforzo da citazione, ritorno da `dormant`, ricostruzione | `SalienceReinforcerTests`, `SalienceRebuildTests` | MEMRECALL1 (P11 F3) |
| 3 | **OBL3** primo piano come prior della fusione + lente Memoria; episodi sulla stessa curva | recall@5 del fixture di P11 ≥ baseline senza salienza | OBL2, EPI (EPISODI) |
| 4 | **OBL4** ripasso come sorgente PRESENZA `Rehearsal` | `RehearsalSchedulerTests`; «basta» via `StopPolicy` | OBL2, PRESENZA PRES3 |
| 5 | **OBL5** legge di potenza tipo FSRS tarata, replay per priorità nel Sonno | errore di previsione del richiamo minore della fase 1 sul set di prova | MEMSLEEP1 (P11 F5), misure |

## 10. Cose da verificare prima del piano

- La forma e le costanti di FSRS (curva a legge di potenza, decadimento allenabile in FSRS-6) vanno lette sul repo
  open-spaced-repetition e sulla documentazione di Anki: oggi le cifre sono secondarie.
- I dettagli dell'aggiornamento della forza in MemoryBank (unità discrete, reset di t al richiamo) vanno letti sul testo (arXiv 2305.10250).
- Il campo `strength` di P11 deve avere la semantica «stabilità in giorni». Se il piano di MEMPROV1 lo ha già
  definito diversamente, si allinea quello e non si aggiunge un campo.
- P11 §4.5 mette il decadimento → `dormant` nel Sonno, ma F5 chiede «zero changes to `mem_records` after a Sleep».
  Va chiarito con chi scrive il piano di MEMSLEEP1 come avviene il cambio di stato (D7 lo lascia a P11).
- Dopo MEMARCH1, come `RetentionCenter` (`RetentionCenter.cs:87-656`) applica `Memory.SummaryDays`.
- La firma reale di `ICheckInSource` e `CheckInCandidate` di PRESENZA (§3.2) quando ha un piano.
- OB-09 («`confidential` solo sui canali locali», nulla su `secret`) si appoggia ad `Access` di `CheckInCandidate` e al
  veto per canale di PRESENZA PR-18 (C19): OBLIO imposta `Access` dal livello P11 del ricordo e non filtra i canali da sé.
- Il tasso di citazione `[m:id]` dei modelli locali in uso: se è basso, D5 va affiancato da un segnale in più.

## 11. Punti aperti per l'owner

| Id | Domanda | Previsione | Opzioni | p |
|---|---|---|---|---|
| FP1 | Chi decide quando un riassunto diventa `dormant`: i giorni di P11 (`Memory.SummaryDays`) o la salienza? | Entrambi: diventa dormiente solo se è vecchio **e** poco saliente | A: i giorni di P11 restano un tetto, la salienza decide sotto; B: solo la salienza | 0,70 (A) |
| FP2 | Il ripasso («È ancora vero che…?») come ti arriva? | Da PRESENZA, al momento giusto, max 3 a settimana, «basta» lo ferma | A: PRESENZA Kind `Rehearsal` (budget unico); B: solo nel riepilogo settimanale (digest) | 0,70 (A) |
| FP3 | Ripasso spaziato anche per le **tue** cose da imparare (FSRS per i tuoi obiettivi di studio)? | Sì, ma in una spec a parte | A: spec a parte; B: dentro questa spec | 0,75 (A) |
| FP4 | Quando Carlo ritrova un ricordo dimenticato lo dice sempre? | Sì, sempre, in una riga | A: sempre; B: solo se chiedi | 0,85 (A) |

## 12. Approvazione

| Data | Owner | Esito |
|---|---|---|
| — | — | in attesa |

## Storico

- 2026-11-02 — prima stesura (run cloud OBLIO-SPEC1, base `task/RICERCA-ASSISTENTI1` e06cd1eb). Decisioni D1-D11, requisiti OB-01…OB-13,
  fasi OBL1-OBL5, punti aperti FP1-FP4. Fonti esterne: MemoryBank (2023/AAAI 2024), A-MEM (2025), Sleep-time compute
  (2025), FSRS-6 (2025, cifre secondarie), Letta Context Repositories (2026). Stato: bozza.
- 2026-11-02 — correzioni dalla revisione indipendente (revisore-codice, revisore-sicurezza): decadono solo `ipotesi`,
  riassunti ed episodi; il passaggio a `dormant` resta nel Sonno di P11; OBL1 dipende da MEMPROV1; i contaminati non si
  rinforzano per citazione e non entrano nel ripasso; il tetto del taint si legge da `mem_records`; test aggiunti.
- 2026-11-02 (rev. 1): correzioni dai critici esterni e da UMANO-confini.md (C3, C4, C5, C6, C16, C17): fatti verificati
  e pin non decadono (D2, OB-03); ripasso solo come Kind `Rehearsal` di PRESENZA (D6, OB-09, FP2 con digest come B);
  `Episode.Salience` calcolato qui (OB-13); RICORRENZE usa `Importance`; data della richiesta chiarita; tabella §12.
- 2026-11-02 rev. 2: OB-09 si appoggia ad `Access` e al veto per canale di PRESENZA PR-18 (C19), scritto in §10, nei
  Rapporti e in OB-09; confini C18, C19, C25 aggiunti.
