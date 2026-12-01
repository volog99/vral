# Riuso — HEALTH2 (controlli del medico: registro, archivi SQLite, approvazioni ferme)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only: URLs, licences, short descriptions in our words and the decision.

- **Data:** 2026-11-27 · **Autore:** agente di ricerca · **Ambito:** task HEALTH2 (brief body.md)
- **Cosa la task costruisce:** tre controlli nel medico di salute: verifica della catena del registro azioni, `PRAGMA quick_check` in sola lettura con tempo limitato sui file SQLite della cartella dati, approvazioni in attesa da oltre 24 h (orologio iniettato).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `HealthProbes.cs` (riga ~101 apre SQLite con `SqliteOpenMode.ReadOnly`), `AuditLedger.Verify`, `ApprovalStore`, `MissionService` | pattern sola lettura già presente |
| Test del progetto | `tests/Ryzhuk.Assistant.Tests/HealthDoctorTests.cs`, `HealthTestSupport.cs`, `HealthEndpointTests.cs` (non esiste la cartella `Health/`) | fake options da seguire |
| Test del progetto | `BackupServiceTests.cs:55` usa `PRAGMA integrity_check`; `ManualTimeProvider`/`MutableClock` per l'orologio | niente corruzione di pagina già pronta |
| Librerie già nel progetto | `Directory.Packages.props`: Microsoft.Data.Sqlite 10.0.12; nessun pacchetto di test del tempo | basta così |
| Online | SQLite quick_check vs integrity_check; Mode=ReadOnly Microsoft.Data.Sqlite; Home Assistant Repairs; corrompere un file SQLite nei test | vedi candidati |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio stimato | Rischi |
|---|---|---|---|---|---|---|
| R1 | Apertura sola lettura e lettura pragma già scritte | `src/Ryzhuk.Assistant.Core/Health/HealthProbes.cs` | progetto | copia e adatta (stesso stile, stesso catch-all) | ~1 h | nessuno |
| R2 | quick_check costa O(N), integrity_check O(N log N); quick_check salta UNIQUE/NOT NULL e coerenza indici; su file grandi può durare minuti | https://sqlite.org/pragma.html e discussioni sul forum SQLite | public domain (solo idea) | solo idea: usare quick_check con timeout (CancellationToken + `CommandTimeout`) | evita scelta sbagliata | un file enorme sfora il tempo: esito Unknown, non Error |
| R3 | `Mode=ReadOnly` è valido nella stringa di connessione; non crea il file | https://learn.microsoft.com/dotnet/standard/data/sqlite/connection-strings | MIT (docs) | solo idea, già usato in R1 | ~0,5 h | file assente: controllare `File.Exists` prima, mai crearlo |
| R4 | Home Assistant Repairs: problema con id stabile, gravità e passo di correzione scritto per l'utente | https://developers.home-assistant.io/docs/core/platform/repairs | CC BY-NC-SA (docs) / Apache-2.0 (codice) | solo idea (testo azione accanto allo stato) | design | già coperto dalla forma `Action` del medico |
| R5 | Corruzione nei test: copia del DB buono, poi scrittura di byte casuali su una pagina interna (non solo header); SQLite stesso testa così | https://sqlite.org/howtocorrupt.html | public domain (solo idea) | scrivere un piccolo helper di test | ~1 h | sovrascrivere la sola pagina 1 può dare "not a database" invece di "malformed": va bene, resta diverso da "ok"; usare pagine > 1 per il caso quick_check |

## Decisione
- **Si riusa:** R1 (codice del progetto). R2-R5 solo come idea; nessun codice esterno copiato.
- **Dipendenze esterne nuove:** nessuna.
- **Cosa entra nel brief:** `src/Ryzhuk.Assistant.Core/Health/HealthProbes.cs`, `HealthDoctor.cs`, `HealthDoctorOptions.cs`, `HealthServiceCollectionExtensions.cs`, `src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs`, `src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs`, `src/Ryzhuk.Assistant.Core/Missions/MissionService.cs`, `tests/Ryzhuk.Assistant.Tests/HealthDoctorTests.cs`, `tests/Ryzhuk.Assistant.Tests/HealthTestSupport.cs`, `tests/Ryzhuk.Assistant.Tests/BackupServiceTests.cs` (solo per il pattern PRAGMA).
