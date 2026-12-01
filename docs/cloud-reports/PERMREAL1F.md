# PERMREAL1F — rapporto (consegnato come copia lineare PERMREAL1F2 su BATCH1128F)
Ora il permesso "Fare commit" funziona davvero: se lo spegni, l'assistente non registra più modifiche nei tuoi repository.
Vale per i lavori di programmazione approvati, per l'unione dei rami e per ciò che una missione consegna.
Una missione che ha creato modifiche nuove si vede rifiutare la consegna, qualunque strumento abbia usato per crearle.
L'"annulla" che hai approvato funziona sempre (decisione D5), salvo con l'arresto di emergenza.
La revisione di sicurezza ha chiesto due correzioni (un percorso del computer finiva nel registro), fatte e approvate.

- Branch `task/PERMREAL1F2` da `origin/task/BATCH1128F` (a91fd98, contiene E3 e N1): cherry-pick senza conflitti di `task/PERMREAL1F` (base E3).
- Commit: riuso, 6396c59→ `test:` (rossi), `feat:` codice, rapporto `PERMREAL1F-impl.md`, revisione 1, a572a36 correzioni.
- Siti: `Policy/GitCommitGate.cs` (G2, inScope true D7); `CodingTaskService` prima del commit e `CodingTaskBranchCommitter` ricontrollo subito prima di `update-ref`; merge in avanti composto nei chiamanti (`CodingTaskService.Merge.cs`, `ExperimentService.Promotion.cs`), non nel `GateReason` condiviso; `CompleteRevertAsync` senza `git_commit` (D5, audit `git_commit_not_required_d5`) ma fermato dall'emergency stop; `MissionQuarantine.DeliverAsync` dopo `bundle verify` e prima del fetch: con permesso spento accetta solo una riga `<BaseSha> refs/heads/<ramo>` di `git bundle list-heads`; `git_commit` tolto dal marcatore.
- Regola IL `GitCommitIlRuleTests` per metodo chiamante: ogni chiamante consentito dei metodi che muovono un ref deve raggiungere `GitCommitGate`.
- Prove rosse: righe per criterio in `PERMREAL1F-impl.md`; correzioni provate per mutazione (3/5 casi di consegna rossi col percorso rimesso; regola IL rossa con `MergeClosedReason` riportato al solo `_gate.ClosedReason()`).
- `revisore-sicurezza`: giro 1 REQUEST_CHANGES (medio: percorso del bundle nell'audit `quarantine.git_commit_refused`; basso: regola IL per tipo), giro 2 APPROVE Head a572a36 (`PERMREAL1F-review-2.md`); la base BATCH1128F non aggiunge spostamenti di ref.
- Rischi residui (bassi): la regola IL unisce gli overload con lo stesso nome e verifica che il metodo usi `GitCommitGate`, non che sia proprio quel controllo a essere passato (lo coprono i test di comportamento).
- Deroga dimensione: ~920 righe (produzione ~200, il resto test: commit, merge, rollback, consegna, regola IL).
- Gate completo sulla copia F2 (codice = a572a36): BUILD PASS 0/0; TEST PASS Passed 14913, Failed 0, Skipped 122; SBOM PASS (test browser reali inclusi).
