# Riuso — FEATM4 (risposte «prima / ora» nel blocco Memoria)

- **Data:** 2026-11-27 · **Autore:** sessione FEATM4 (lotto BATCH1127) · **Ambito:** voce M4 di `docs/research/2026-11-27-funzioni-avanzate.md`
- **Cosa la task costruisce:** nel blocco «Memoria» del prompt, per un ricordo con una versione precedente, una riga in più con la versione precedente e le date.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `MemoryService.Compose`, `MemoryService.Flatten`, `UnverifiedHeader`, `KeepFor` | riuso diretto: stesso budget greedy, stessa pulizia del testo (`Flatten`), stesso filtro di fiducia e di riservatezza |
| Codice del progetto | `MemoryStore.History(id)`, `MemoryHistoryEntry` (MEMTEMP1) | la storia esiste già, letta in ordine (più vecchia prima): si prende l'ultima voce |
| Codice del progetto | formattazione di date in italiano (`gennaio`, `ottobre` in `src/`) | nessuna tabella dei mesi: si usa la forma numerica invariante `d/M/yyyy` sull'istante UTC già salvato |
| Test esistenti | `tests/.../Memory/MemoryTemporalTests.cs` (`ChatRig`, `Memory.Create`/`Update`) | riuso del banco di prova per creare un ricordo con storia |
| Online (ricerca del 2026-11-27, già nel documento di ricerca) | memoria bi-temporale (TOKI, arXiv 2606.06240), appiattimento temporale | solo idea; il codice TOKI non ha licenza dichiarata: nessun riuso |

## Decisione
- **Si riusa:** `Compose` (resta il solo posto che scrive il blocco), `Flatten`, `MemoryTrust`, `KeepFor`/frammenti riservati, `MemoryStore.History`, `ChatRig` nei test. Nessun codice esterno copiato.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** gli intervalli di `MemoryService.cs` (Compose, KeepFor, BuildPromptBlock/Async), `MemoryModels.cs` (MemoryHistoryEntry), `MemoryTemporalTests.cs` come esempio.
