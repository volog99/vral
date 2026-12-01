FEATM1C — rapporto (contraddizioni, fetta c: chiusura dei rilievi rimandati)
Se dimentichi (archivi) un ricordo in conflitto, l'altro torna attivo, come quando lo invalidi.
Nessun ricordo resta più bloccato «In conflitto»: se una risoluzione non riesce, si riprova alla prossima occasione.
Il registro di audit dice il vero: se un cambio di stato annunciato non avviene, c'è un secondo record che lo dice.
Nulla di nuovo da cliccare: la carta «Da decidere» resta per una fetta successiva.

Spec: `docs/superpowers/specs/2026-11-28-contraddizioni-fetta-c-design.md` (regole 1-3, «Percorsi e consumatori», SPEC OK).
Ramo impilato su `task/FEATM1B` (non ancora nel lotto BATCH1128C): integrare FEATM1B prima o insieme.
- Riconciliazione unica `ReconcileConflicts` (sostituisce la risoluzione per controparte): ogni ricordo `in_conflict` valido
  senza controparte ancora aperta torna allo stato precedente; audit prima; audit fallito = stop, si riprova dopo.
- Occasioni: dopo Invalidate, Archive (anche ArchiveConfirmed), RestoreArchived riusciti e all'inizio del controllo in
  sottofondo. Sotto `_stateChangeGate` (mai tra un cambio e il suo annullamento per audit fallito).
- Audit `memory.conflict_mark_skipped` / `memory.conflict_resolve_skipped` (solo id) quando il cambio non avviene o lo store lancia.
- Nessuna route nuova.

File: `MemoryService.cs`, `MemoryStore.cs` (`ListOpenConflictIds`), `MemoryConflictDetectorTests.cs` (+ hook `AfterWrite` di `FailingAudit`).
Commit: 5b61b8d spec/riuso, 1729bc3 test rossi, 53011e1 feat, 4a50b0b fix revisione. Diff 395/400 (base task/FEATM1B), PREPR OK.

Gate (Linux, 2026-11-28)
- `-Stage build`: BUILD PASS, 0 errors, 0 warnings (4a50b0b, implementatore).
- `-Filter Memory`: Passed 883, Failed 0 (53011e1); classi conflitti/servizio/archivio: Passed 125, Failed 0 (4a50b0b).
- `-Stage fast -NoRestore` (4a50b0b, coordinatore): TEST PASS fast (218.8s), Passed 11247, Failed 0, Skipped 34.

Revisione (revisore-sicurezza, 2 giri)
- Verdict: APPROVE (Head 4a50b0b16e7cc72fae08ec4fbeb4bf321c8053f5). Giro 1: riconciliazione fuori dal lock degli
  archivi/ripristini; test di concorrenza che non poteva fallire; *_skipped mancante se lo store lancia — corretti e provati rossi.

Rilievi aperti
- LOW (facoltativo, presente da FEATM1B, non regressione): `MarkConflicts` scrive fuori da `_stateChangeGate`; può marcare un
  ricordo appena ripristinato prima dell'annullamento per audit fallito. Correzione: prendere il lock attorno ad audit + `TryMarkConflict`.
- Dalla spec «Fuori fetta»: carta «Da decidere», un ricordo che ne contraddice due, ricordi in conflitto non confrontati coi nuovi.

ERRORE: gate lanciato con `timeout 115` e interrotto a metà -> verify.ps1 in background con file di log.
ERRORE: mutazione `if (false)` non compila con warnings=errors -> mutare con una condizione a runtime.
ERRORE: scrittore secondario aggiunto dopo una sezione «cambio -> audit -> annullamento» senza lo stesso lock (revisione) -> stesso gate.

FEATM1C2 (copia lineare su task/BATCH1128C, con FEATM1B e PERMREAL1D)
- Commit di C ripresi senza conflitti; nessuna correzione di compilazione necessaria.
- db4a27a: `MarkConflicts` scrive audit + `TryMarkConflict` sotto `_stateChangeGate` (rilievo LOW chiuso); test
  `Restore_AuditFails_BackgroundMarkWaitsForUndo`, rosso prima: Expected "archived", Actual "in_conflict".
- Gate: `-Filter Memory` TEST PASS, Passed 925, Failed 0; `-Stage fast -NoRestore` TEST PASS fast (203.9s), Passed 11309, Failed 0.
- Diff 468/400 con `Deroga:` (src+test 395, il resto i documenti di FEATM1C), accettata.
- Revisione revisore-sicurezza: Verdict: APPROVE (Head db4a27a29d4dbddccf67941ced8098255bc89bcd), nessun rilievo aperto.
