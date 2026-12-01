# Riuso — FEATM1B (contraddizioni in vista, fetta b: stato «in conflitto», audit e risoluzione)

- **Data:** 2026-11-28 · **Autore:** sessione figlia BATCH1128B · **Ambito:** `docs/research/2026-11-27-funzioni-avanzate.md` voce M1, fetta (b), più il rilievo LOW 5 di FEATM1A
- **Cosa la task costruisce:** con il verdetto `contraddice` i due ricordi passano a `in_conflict` (con audit); invalidare uno dei due (route esistente) riporta l'altro ad attivo. L'ordine «più vecchio» diventa l'ordine di inserimento.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryStates.InConflict` (già definito), `MemoryStore.CountByState` (lo conta già), `PageBase` (lista per stato già filtrabile), `MemoryPanel` (`memStateLabels` ha già «In conflitto»), `MemoryStore.TryArchive`/`prior_state` (schema di cambio stato), `MemoryService.Invalidate`, `memory_conflict_verdicts` (FEATM1A), `MemoryTrust.IsUntrusted` | trovato: stato, conteggio, filtro ed etichetta esistono; manca solo la transizione |
| Librerie già nel progetto | `Microsoft.Data.Sqlite` (transazione su due righe, `rowid`) | basta |
| Online | ricerca FEATM1A (`docs/process/riuso/FEATM1A.md`: PACMI, Verifiable Memory) | riusata: solo `contraddice` porta a un'azione; la storia si conserva con l'invalidazione |

## Decisione
- **Si riusa:** `prior_state` e lo schema di `TryArchive` per la transizione; `Invalidate` come strada di risoluzione (nessuna route nuova); la tabella dei verdetti di FEATM1A per trovare la controparte; `rowid` di `memory_items` per l'ordine (le cancellazioni sono vietate dai trigger, quindi cresce sempre).
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `MemoryConflictDetector.cs`, `MemoryStore.cs` (cambio stato, verdetti), `MemoryService.cs` (`StartConflictCheck`, `Invalidate`), i test `MemoryConflictDetectorTests.cs`.
