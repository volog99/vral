# PERMREAL1N1 — rapporto
Quando l'assistente trova due ricordi in contraddizione, ora ricontrolla il permesso subito prima di segnarli.
Prima bastava il controllo fatto all'inizio, anche se nel frattempo (durante il ragionamento del modello locale) avevi spento il permesso o premuto l'arresto di emergenza.
Ora, se nel frattempo il permesso è spento, la modalità lo vieta o l'arresto è attivo, i due ricordi restano come sono.
Con tutto acceso il comportamento è identico.
La revisione di sicurezza ha approvato senza rilievi.

- Branch `task/PERMREAL1N1` da `origin/task/BATCH1128E` (fb77fdd, contiene PERMREAL1E3); rilievo N1 (medio) di `PERMREAL1E2-review-2.md`.
- Commit: 6f4bf3c riuso, dc30eab `test:` (rosso: `Assert.All() Failure: 2 out of 2 items...` nei 6 casi di rifiuto), e79de71 correzione, revisione.
- Correzione: in `MemoryService.MarkConflicts`, dentro `lock (_stateChangeGate)` e subito prima dell'audit `memory.conflict_detected` e di `TryMarkConflict`, `MemoryWriteGate.Check(..., "memory.conflict_mark", ...)`; negato → la coppia resta invariata, audit `permission.denied` senza testo; eccezione del controllo = negato.
- Test `Policy/MemoryConflictRecheckTests.cs` (7 casi): spegnimento, locked/safe_mode/paused/emergency_stop, controllo che lancia, caso consentito; il cambio avviene fra verdetto e marcatura con un `TaskCompletionSource`, senza attese a tempo.
- `revisore-sicurezza`: APPROVE Head e79de71, nessun rilievo (`PERMREAL1N1-review-1.md`).
- Gate completo su e79de71 + revisione: BUILD PASS 0/0; TEST PASS Passed 14871, Failed 0, Skipped 122; SBOM PASS.
