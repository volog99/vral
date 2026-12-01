# PERMREAL1D — rapporto
Ora il permesso "Leggere la memoria" funziona davvero: se lo spegni, l'assistente non legge più la sua memoria.
Il pannello della memoria non mostra nulla e la chat risponde senza usare ciò che ricorda.
Anche il controllo "igiene della memoria" e la spiegazione di una risposta non mostrano testi ricordati.
Con il permesso acceso (com'è oggi) non cambia nulla.
La revisione di sicurezza ha approvato; un punto (le risposte di modifica mostrano ancora il testo) va sistemato nella prossima slice.

- Branch `task/PERMREAL1D` impilato su `task/PERMREAL1C` (accordo col coordinatore).
- Commit: riuso, d59c71d `test:` (rosso: Failed 24, Passed 7, per asserzione), cdf5e30 codice, 5efe5c9 test condensati (877 → 680 righe).
- Siti: 12 letture pubbliche di `MemoryService` (anche `List`, `Usage`) dopo il controllo "solo proprietario"; 3 blocchi del prompt vuoti se negato; GET `/memory/hygiene` 403; `ChatTurnExplainer`/`ExplanationService` senza parte di memoria; `memory_read` tolto dal marcatore. Nuovo `Policy/MemoryReadGate.cs` (testo "spento" fissato da test, `RepoReadGate.OffEngineReason` condiviso: chiude anche N1 di PERMREAL1C).
- Lettori diretti dello store in elenco chiuso: `MemoryRanker` (solo vettori), `RetentionCenter` (solo conteggi). Regola architetturale per tipo dichiarato, non per nome di variabile.
- Deroga dimensione: 680 righe src+test (tetto 400): 172 produzione, 41 test esistenti, 465 test nuovi; la spec vuole che il nome esca dal marcatore nello stesso commit di tutti i siti, quindi la slice non si divide senza lasciare un permesso a metà.
- `revisore-sicurezza`: giro 1 APPROVE Head 5efe5c9 (`PERMREAL1D-review-1.md`).
- Aperti: M1 (medio) le risposte di `Update`/`Invalidate`/`Archive`/`Promote`/`Restore*` restituiscono il testo anche con `memory_read` spento → in PERMREAL1E (stessi metodi); L1 (basso) la regola sorgente non vede `new MemoryStore`, `GetService<MemoryStore>()?.`, alias, file `partial` → rinforzo col test architetturale dello store di PERMREAL1E.
- Gate: `-Stage fast -NoRestore` Passed 10959, Failed 0, Skipped 34. Gate completo su a47d3f0: BUILD PASS 0/0, TEST FAIL solo 3 test browser `PanelShellBrowserTests.Riprendi_*` (deterministici): con l'arresto di emergenza attivo il pannello Memoria chiede `memories/status`, `memories/galaxy`, `working-memory` e riceve 403 (D4, atteso). Correzione solo nei test (86e917d): tollerati esattamente quei 3 403 su quelle rotte mentre lo stop è attivo; filtro `Panel` Passed 364, Failed 0 (browser reale, nessun test saltato).
- Aperto (UX, basso): durante l'arresto di emergenza il pannello Memoria dice "Memoria non raggiungibile" invece di spiegare che la lettura è sospesa dallo stop.
- Classi per RECURRING-FINDINGS: controllo di lettura aggirato da una risposta di scrittura che restituisce il record; regola sorgente per file aggirata da membri in altri file, `partial`, `new T()`, `?.` dopo una ricerca, alias o cast.

## Copia lineare PERMREAL1D2 (2026-11-28)
- Branch `task/PERMREAL1D2` = solo i commit di D sopra `origin/task/BATCH1128C` (C già integrato lì); conflitti risolti in `ChatTestSupport.cs` (costruttore `ChatRig`: tenuti `memoryClient` e `permissions`) e `MemoryService.cs` (`List` di D + seam FEATM1A).
- La nuova base aveva letture di memoria nuove, segnalate dai test di guardia di D: `MemoryConflictDetector` (manda testo di memoria al modello locale) ora parte solo con `memory_read` acceso; `RestProposal` dietro il controllo; `UsageSince`/`ListRestCandidates` classificate come letture dello store (abc29be, rosso per mutazione: Failed 3).
- `revisore-sicurezza` sulla risoluzione: APPROVE Head abc29be (`PERMREAL1D2-review.md`), nessun nuovo rilievo; M1/L1 restano per PERMREAL1E.
- Gate: BUILD PASS 0/0; filtro `MemoryRead|Memory|Chat` Passed 1321 Failed 0; `Panel` (browser reale) Passed 364 Failed 0; `-Stage fast` Passed 11251, Failed 1 = `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` ("truncated: phases[13].tasks"), problema della base: D2 non tocca `docs/ROADMAP.json`.
