FEATM1A — rapporto (fetta a di M1 «Contraddizioni in vista»)
Quando salvi un ricordo, l'assistente ora lo confronta in sottofondo con i 5 ricordi più simili della stessa area.
Il giudizio lo dà solo il modello locale sul PC: il testo dei ricordi non esce mai.
Il salvataggio non aspetta mai il controllo e non fallisce mai per lui; ogni errore vale «scollegato».
Per ora non vedi nulla di nuovo: la carta «Da decidere» e lo stato «in conflitto» arrivano con le fette b e c.

Spec (fetta a di M1, nessuna novità visibile al titolare)
- Quando nasce un ricordo del titolare (Create, RecordConfirmedProposal, LearnFromOwnerMessage), dopo il salvataggio parte in
  sottofondo `MemoryConflictDetector.CheckAsync`: candidati = ricordi attivi trovati con la FTS (`MemoryStore.SearchText` +
  `MemoryFtsQuery`), stessa area e forma, escluso il nuovo e quelli creati dopo; ordinati con `MemoryRanker`; i primi 5.
- Un candidato va al modello solo se somiglianza >= `SimilarityThreshold` (0.80, costante documentata) oppure stesso soggetto
  con valore diverso secondo la regola `SplitSubject` di `MemoryHygiene` (pre-filtro deterministico di MEMHYGIENE1).
- Verdetto chiuso dal modello LOCALE (`ChatModelInvoker`, Ollama solo su loopback, `IsLocalEndpoint` controllato prima) con
  schema JSON: `stesso | contraddice | precisa | scollegato`. Errore, timeout (20 s), risposta illeggibile o modello assente =
  `scollegato`, modello `none`. I controlli girano uno alla volta (semaforo), mai sul percorso del salvataggio.
- Ogni verdetto va nella tabella `memory_conflict_verdicts` (migrazione v5, trigger anti-cancellazione): chiave di replay
  SHA-256 (id e testi dei due ricordi, modello, verdetto, con prefissi di lunghezza), id, verdetto, modello, ora. Nessun testo.
- Fuori fetta: stato `in_conflict`, carta «Da decidere», audit (fetta b); endpoint e pannello (fetta c).

File
- nuovo `src/Ryzhuk.Assistant.Core/Memory/MemoryConflictDetector.cs`; modificati `MemoryStore.cs` (v5, tabella, trigger),
  `MemoryService.cs` (avvio in sottofondo, `LastConflictCheck`), `MemoryHygiene.cs` (`SplitSubject` internal),
  `Chat/ChatModelInvoker.cs` (`IsLocalEndpoint`).
- test: nuovo `tests/Ryzhuk.Assistant.Tests/Memory/MemoryConflictDetectorTests.cs`; versione schema 4->5 e trigger 5->6 in
  `MemorySchemaV2Tests`, `MemoryUsageTests`, `MemoryDeleteTriggerTests`, `MemoryTemporalTests`; `ChatTestSupport` (client memoria iniettabile).
- Commit: 67c1891 riuso, 3c107a2 spec, fd7fad2 test rossi, 4957639 feat, 5afccf6 fix revisione.
- Diff: 807/400 con `Deroga:` nel brief (circa 300 righe di produzione, il resto test dei 9 criteri); giudicata giustificata dal revisore.

Gate (Linux, 2026-11-28)
- `verify.ps1 -Stage build`: BUILD PASS (2.3s): 0 errors, 0 warnings (head 5afccf6).
- `-Stage test -NoRestore -Filter "FullyQualifiedName~Memory"` (su 4957639): TEST PASS, Passed 826, Failed 0, Skipped 1.
- `-Stage fast -NoRestore` (su 5afccf6): TEST PASS fast (162.5s), Passed 11011, Failed 0, Skipped 34.
- Classi Slow: nessuna toccata.

Revisione (revisore-sicurezza, 2 giri)
- Verdict: APPROVE (Head 5afccf64aea48baf904f747974cb7babd18785b8). Giro 1 REQUEST_CHANGES (test «salvataggio mai bloccato» con fake
  che falliva subito; candidati creati dopo; chiamate al modello non serializzate; tabella senza trigger anti-cancellazione), tutti
  corretti in 5afccf6 e provati dal revisore rompendo ciascuna correzione su una copia.

Rilievi aperti
- 5 (LOW, per la fetta b): «più vecchio» deciso dall'ora stampata prima dell'insert, non dall'ordine di commit; due salvataggi
  concorrenti del titolare possono non confrontarsi mai. Correzione proposta: ordine di inserimento (rowid).

ERRORE: stub con parametri del costruttore primario non letti (CS9113) e xUnit2029 al primo build -> `-Stage build` subito dopo stub e test.
ERRORE: test di servizio in gara con il controllo in sottofondo -> attendere `LastConflictCheck` tra due creazioni.
ERRORE: asserzione versione schema 4 dimenticata in `MemoryTemporalTests` -> grep di ogni `Equal(4,` quando si alza la versione.
ERRORE: test «mai bloccato» con fake che fallisce subito non prova nulla -> fake sospeso con cancello (ora in RECURRING-FINDINGS).
ERRORE: ramo locale `task/BATCH1128A` già esistente e vecchio (setup: `git branch` fallito) -> `prepr` misurava 1089 righe; usare `git branch -f`.
