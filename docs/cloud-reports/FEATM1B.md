FEATM1B — rapporto (fetta b di M1 «Contraddizioni in vista»)
Quando il modello locale dice che due tuoi ricordi si contraddicono, ora entrambi passano a «In conflitto».
Un ricordo in conflitto non entra più nelle risposte e si vede nella lista dei ricordi filtrata per stato.
Per risolvere, invalidi quello sbagliato: l'altro torna attivo da solo e il perdente resta nella storia.
Un testo esterno (contenuto non fidato) non può mai mettere in conflitto i tuoi ricordi; la carta «Da decidere» è la fetta c.

Spec: `docs/superpowers/specs/2026-11-28-contraddizioni-fetta-b-design.md` (regole 1-5, «Percorsi e consumatori», `lint-spec --percorsi-only` = SPEC OK).
- Solo `contraddice` cambia stato; entrambi devono essere attivi, validi e di origine fidata; audit `memory.conflict_detected`
  (solo id, verdetto, modello) prima del cambio; i due ricordi cambiano insieme o nessuno.
- `Invalidate` accetta anche un ricordo `in_conflict`; poi ogni controparte senza altri conflitti aperti torna allo stato
  precedente, con audit `memory.conflict_resolved` scritto prima (se fallisce, la controparte resta in conflitto e Invalidate è Ok).
- Rilievo LOW 5 di FEATM1A chiuso: «più vecchio» = `rowid` minore (ordine di inserimento).
- Nessuna route nuova, nessuna riga TrustRouteTable.

File: `MemoryConflictDetector.cs` (ordine per rowid), `MemoryStore.cs` (`TryMarkConflict`, `ContradictionPartners`,
`TryClearConflict`, `InsertedBefore`, filtro `ValidOrInConflict` solo per Invalidate), `MemoryService.cs` (`MarkConflicts`,
`ResolveConflicts`), test `MemoryConflictDetectorTests.cs` (+ `FailingAudit.FailingPrefix`).
Commit: aff0798 spec/riuso, 3348fe6 test rossi, e74f42a feat, 5d12751 test helper, 4f23d14 deroga, cf5293e fix revisione.
Diff: 477/400 con `Deroga:` (le righe in più sono test); accettata dal revisore.

Gate (Linux, 2026-11-28)
- `-Stage build`: BUILD PASS, 0 errors, 0 warnings (cf5293e, implementatore).
- `-Filter "FullyQualifiedName~Memory"`: Passed 871, Failed 0 (e74f42a); `MemoryConflictDetectorTests|MemoryService`: Passed 102, Failed 0 (cf5293e).
- `-Stage fast -NoRestore` (cf5293e, coordinatore): TEST PASS fast (191.1s), Passed 11234, Failed 0, Skipped 34.

Revisione (revisore-sicurezza, 2 giri)
- Verdict: APPROVE WITH FIXES (Head cf5293ed1e83c66970972443ad4e16e6e064d7e3); unica correzione richiesta: salvare la nota
  dei rilievi rimandati nella spec (fatto in questo commit). Giro 1: audit della risoluzione dopo il cambio e fuori da try/catch;
  test di fiducia solo sul ricordo più vecchio — entrambi corretti in cf5293e.

Rilievi aperti (rimandati alla fetta c, annotati nella spec)
- 3 MEDIUM: archiviare un ricordo in conflitto non risolve il conflitto.
- 4 LOW: `conflict_detected` «ok» anche senza marcatura; con due contraddizioni solo la prima coppia; i ricordi in conflitto non sono confrontati coi nuovi.
- L1 LOW: audit della risoluzione fallito = controparte bloccata in conflitto senza strada di ritorno.
- L2 LOW: `conflict_resolved` «ok» anche se il cambio non avviene.

ERRORE: id di test come `mem-conflict-l1` non passano `MemoryIdPattern` -> id solo esadecimali nei test che passano dal servizio.
ERRORE: 12 vecchi test spostati a mano prima di un helper -> valutare l'effetto di una regola d'ordine sui test esistenti prima di modificarli.
ERRORE: query `IN (...)` costruita -> CA2100; usare query parametrizzate.
ERRORE: audit di un cambio di stato secondario scritto dopo e fuori dalla gestione errori (revisione) -> audit prima, in try/catch.
