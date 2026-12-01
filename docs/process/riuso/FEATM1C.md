# Riuso — FEATM1C (contraddizioni, fetta c: archivio, ricordi bloccati, audit veritiero)

- **Data:** 2026-11-28 · **Autore:** sessione figlia BATCH1128C · **Ambito:** rilievi rimandati della fetta b (`docs/superpowers/specs/2026-11-28-contraddizioni-fetta-b-design.md`)

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryService.ResolveConflicts`/`MarkConflicts`/`Archive`/`ArchiveConfirmed`/`RestoreArchived`/`StartConflictCheck`, `MemoryStore.TryClearConflict`/`ContradictionPartners`/`CountByState`, `FailingAudit.FailingPrefix` (test) | trovato: tutto riusabile; la risoluzione per controparte diventa una riconciliazione unica |
| Online | ricerca di FEATM1A (`docs/process/riuso/FEATM1A.md`) | riusata; nessuna nuova ricerca: tema solo interno (stato e audit) |

## Decisione
- **Si riusa:** i metodi di stato della fetta b, l'audit esistente, il fake `FailingAudit` con `FailingPrefix`; schema «riconcilia a ogni occasione» al posto di un lavoro programmato (nessun timer nuovo).
- **Dipendenze esterne nuove:** nessuna.
