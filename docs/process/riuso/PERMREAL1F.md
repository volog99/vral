# Riuso — PERMREAL1F (permesso `git_commit` applicato davvero)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`: guardrail "ricontrollo subito prima dell'effetto", CWE-367 TOCTOU); qui solo le query della slice.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** PERMREAL1F, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §4.2 riga `git_commit`, §5 riga PERMREAL1F, §6 D5/D7
- **Cosa la task costruisce:** controllo `git_commit` (a) prima del commit delle coding task e di nuovo subito prima del movimento del ref, (b) nel merge in avanti, composto nella funzione passata a `CompleteAsync` dai chiamanti, (c) all'uscita fidata della missione (`MissionQuarantine.DeliverAsync`, dopo `bundle verify`, prima del fetch). Rollback (`CompleteRevertAsync`) non bloccato dal permesso (D5) ma fermato dall'emergency stop.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `IPermissionCheck`, `RepoReadGate`/`MemoryWriteGate` (forma), `CodingTaskService` (`_committer.CommitAsync`), `CodingTaskBranchCommitter` (movimento del ref), `CodingTaskBranchMerger.CompleteAsync/CompleteRevertAsync`, `CodingTaskService.Merge.cs`, `ExperimentService.Promotion.cs`, `ICodingTaskGate.ClosedReason`, `MissionQuarantine.DeliverAsync` | trovato: si riusa |
| Lettura dell'intestazione del bundle | `git bundle list-heads` via host git già usato dalla quarantena (`SafeProcessRunner`, argomenti in array) | nessuna libreria nuova |
| Test | `RepoReadSourceRuleTests`, `MemoryStoreIlRuleTests` (regola IL) | modello per "nessun chiamante nuovo del movimento del ref" |
| Librerie | `Directory.Packages.props` | nessuna necessaria |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Rischi |
|---|---|---|---|---|---|
| R1 | `MemoryWriteGate` / `RepoReadGate` | `src/Ryzhuk.Assistant.Core/Policy/` | progetto | `GitCommitGate` (G2, inScope true dichiarato D7) | — |
| R2 | funzione di chiusura passata a `CompleteAsync` | `CodingTaskBranchMerger.cs` | progetto | comporre `_gate.ClosedReason` con la precondizione nei chiamanti, non dentro `GateReason` condiviso | il revert deve restare fuori (D5) |
| R3 | `bundle verify` dell'host in `MissionQuarantine` | `src/Ryzhuk.Assistant.Core/Quarantine/MissionQuarantine.cs` | progetto | leggere le teste del bundle verificato dopo la verifica | parsing: esattamente un ref, id = `BaseSha` |
| R4 | regola IL dello store | `tests/.../Architecture/MemoryStoreIlRuleTests.cs` | progetto | regola sui chiamanti del committer/merger | — |

## Decisione
- **Si riusa:** R1-R4. **Dipendenze esterne nuove:** nessuna.
