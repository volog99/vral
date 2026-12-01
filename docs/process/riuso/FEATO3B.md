# Riuso — FEATO3B (costo della scansione della sentinella di deriva)

Rule: PROCESSO.md §16 step 2 (DEC-049). Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** punto facoltativo della revisione di FEATO3 (stima non misurata 100-150 MB e 0,3-0,5 s al tetto di 100000 righe).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Observability/SpanStore.cs` `ListSince`, `MaxDriftRows` | legge `attrs_json` e lo deserializza in un dizionario per riga |
| Codice del progetto | `Observability/DriftSentinel.cs` | usa solo kind, started_at, duration_ms, outcome, gen_ai.system, output tokens |
| Test del progetto | `tests/.../Observability/DriftSentinelTests.cs` (inserimento in blocco in una transazione) | aiuto per creare 100000 righe in fretta |
| SQLite | `json_extract` (JSON1, incluso in Microsoft.Data.Sqlite) | https://sqlite.org/json1.html |

## Decisione
- **Si riusa:** l'aiuto di inserimento in blocco dei test e `json_extract` di SQLite. Nessuna dipendenza nuova.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Observability/SpanStore.cs`, `src/Ryzhuk.Assistant.Core/Observability/DriftSentinel.cs`, `tests/Ryzhuk.Assistant.Tests/Observability/DriftSentinelTests.cs`.
