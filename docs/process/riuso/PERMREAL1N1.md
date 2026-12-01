# Riuso — PERMREAL1N1 (ricontrollo prima della marcatura dei conflitti di memoria)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. La parte web è nella ricerca della spec (`docs/process/riuso/PERMREAL1S.md`: guardrail "ricontrollo subito prima dell'esecuzione", CWE-367 TOCTOU); qui solo le query della slice.

- **Data:** 2026-11-28 · **Autore:** coordinatore · **Ambito:** rilievo N1 di `docs/cloud-reports/PERMREAL1E2-review-2.md`, spec `docs/superpowers/specs/2026-11-27-permessi-reali-design.md` §7
- **Cosa la task costruisce:** in `MemoryService.MarkConflicts`, dopo la lunga chiamata al modello locale e subito prima di `TryMarkConflict`, un ricontrollo `memory_write` (che include modalità, paused ed emergency stop) dentro il lock della scrittura.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryWriteGate` (PERMREAL1E), ricontrollo prima della scrittura in `SummarizeAsync` (stesso schema), `StartConflictCheck`/`MarkConflicts`/`ReconcileConflicts` | trovato: si riusa lo schema di `SummarizeAsync` |
| Test | `MemoryWritePermissionTests.Summary_is_not_stored_when_the_permission_goes_off_during_the_model_call`, `TestPermissionChecks` | modello per il cambio fra verdetto e scrittura (gate con `TaskCompletionSource`) |
| Librerie | `Directory.Packages.props` | nessuna necessaria |

## Decisione
- **Si riusa:** `MemoryWriteGate`, schema del ricontrollo di `SummarizeAsync`, rig di test esistenti.
- **Dipendenze esterne nuove:** nessuna.
