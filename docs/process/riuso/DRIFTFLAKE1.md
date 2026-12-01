# Riuso — DRIFTFLAKE1 (test instabile della sentinella di deriva)

Rule: PROCESSO.md §16 step 2 (DEC-049). Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della sessione figlia · **Ambito:** `ObjectDisposedException` su `SQLitePCL.sqlite3` in `DriftSentinelTests.Latency_threshold` sotto `-Stage fast`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `Storage/SqliteConnectionFactory.cs` | la produzione forza `Pooling=false`: da riusare negli aiuti dei test |
| Test del progetto | grep `ClearAllPools` (38 classi, nei `Dispose`) | svuotamento globale dei pool concorrente tra classi xUnit |
| Test del progetto | `Observability/DriftSentinelTests.cs:203,227,362` | `new SqliteConnection` con pool predefinito attivo |
| Libreria | Microsoft.Data.Sqlite 10.0.12 (`Directory.Packages.props`), documentazione del pooling: https://learn.microsoft.com/dotnet/standard/data/sqlite/connection-strings#pooling | solo documentazione |

## Decisione
- **Si riusa:** `SqliteConnectionFactory.Open` (o `Pooling=false`) negli aiuti dei test. Nessuna dipendenza nuova.
