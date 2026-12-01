# Riuso — FEATP1B (riscontro per tipo sulle carte del mattino)

- **Data:** 2026-11-27 · **Autore:** sessione figlia di BATCH1127 · **Ambito:** ricerca `docs/research/2026-11-27-funzioni-avanzate.md` voce P1, fetta (b)
- **Cosa la task costruisce:** un riscontro «utile / non utile / nascondi» per tipo di carta, salvato senza testo, che ordina e filtra le carte; tre route del titolare.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `src/Ryzhuk.Assistant.Core/Summary/ActionCardSource.cs` (FEATP1A) | ordinamento `Priority` + tipo + id, massimo 7, resto in `altre`: si inserisce lì il riscontro |
| Codice del progetto | `src/Ryzhuk.Assistant.Core/Storage/SnapshotStore.cs` | schema del negozio piccolo su `paths.DatabasePath`: `CREATE TABLE IF NOT EXISTS` all'avvio, una connessione per operazione, SQL con parametri |
| Codice del progetto | `src/Ryzhuk.Assistant.Api/Endpoints/MorningSummaryEndpoints.cs` (`RequireOwner`) | stesso cancello del titolare per le tre route nuove |
| Codice del progetto | `src/Ryzhuk.Assistant.Api/Trust/TrustRouteTable.cs` | righe `JobsRead` / `JobsWrite` delle route sorelle `/summary/morning` |
| Online (ricerca generica 2026-11-27) | "notification feedback per category ranking", "thumbs up down per card type preference" | schema comune: preferenza per categoria (non per elemento), «nascondi» = filtro rigido, voto = spinta limitata; nessuna libreria utile per pochi tipi fissi |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Schema di `SnapshotStore` | progetto | interno | copiato per `CardFeedbackStore` (una riga per tipo, upsert) | circa 1 ora | nessuno |
| R2 | `RequireOwner` di `MorningSummaryEndpoints` | progetto | interno | riusato senza copia | test di autorizzazione già pronti come modello | nessuno |
| R3 | Spinta limitata per categoria (idea) | pratica comune dei sistemi di notifica | — | solo idea: ±1 di priorità, nei limiti 1..3 | — | nessuno |

## Decisione
- **Si riusa:** R1 e R2 nel codice, R3 come regola.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `Summary/ActionCardSource.cs`, `Storage/SnapshotStore.cs`, `Endpoints/MorningSummaryEndpoints.cs`, `Trust/TrustRouteTable.cs`, i test `tests/Ryzhuk.Assistant.Tests/Summary/`.
