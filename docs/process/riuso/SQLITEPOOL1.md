# Riuso — SQLITEPOOL1 (connessioni SQLite dei test senza pool, con controllo automatico)

Rule: PROCESSO.md §16 step 2 (DEC-049). Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** seguito di DRIFTFLAKE1 (`docs/cloud-reports/DRIFTFLAKE1.md`, elenco dei 35 punti in 17 file).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `src/Ryzhuk.Assistant.Core/Storage/SqliteConnectionFactory.cs` | `Open` forza `Pooling=false` e i pragma di produzione: da usare nei test |
| Test del progetto | grep `new SqliteConnection(` in `tests/` | 35 punti con pool attivo (elenco in DRIFTFLAKE1) |
| Script del progetto | `scripts/lint-tests.ps1`, `scripts/lint-tests.allow`, `scripts/tests/lint-tests-selftest.ps1`; chiamato da `scripts/verify.ps1` (`LINT PASS`) | lint dei test esistente con allow-list e self-test: si aggiunge una regola |
| Correzione precedente | DRIFTFLAKE1 (commit 10105a78) | stesso schema già applicato a 3 file |

## Decisione
- **Si riusa:** `SqliteConnectionFactory.Open` e la struttura di `lint-tests.ps1` (regola + allow-list + self-test). Nessuna dipendenza nuova.
- **Base:** `task/BATCH1128E` più il merge di `task/DRIFTFLAKE1` (la nuova regola altrimenti segnalerebbe i 3 file già corretti lì).
