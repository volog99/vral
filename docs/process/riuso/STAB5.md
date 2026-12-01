# Riuso — STAB5 (stato statico condiviso fra host e attese bloccanti)

- **Data:** 2026-11-27 · **Autore:** coordinatore · **Ambito:** task STAB5 (audit di stabilità 2026-11-27), lotto BATCH1127
- **Cosa la task costruisce:** (A) il cancello dei tick di `PendingChangeQueue` diventa per istanza; la cartella dati di `GitHardening` passa per istanza invece del primo-che-arriva statico; (B) `MissionService.Cancel/Approve` diventano async fino agli endpoint.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `SemaphoreSlim` per istanza (es. `_gate` nei servizi Core), `AssistantDataPaths.RootDirectory` già iniettato nei chiamanti git | modello già presente: si riusa |
| Codice del progetto | `ReleaseWorktreeIfTerminalAsync` (già async), endpoint `MissionsEndpoints`/`RuntimeTasksEndpoints` (lambda già async-capaci) | basta propagare `Task` |
| Librerie già nel progetto | nessuna nuova | — |
| Online (conoscenza consolidata) | Microsoft "ASP.NET Core best practices: avoid blocking calls" ; Stephen Cleary "Don't block on async code" ; guida DI: singleton con stato per istanza, non `static` | solo idee |

## Candidati
| # | Cosa | Fonte | Licenza | Uso proposto | Risparmio | Rischi |
|---|---|---|---|---|---|---|
| R1 | Async end-to-end, niente `.GetAwaiter().GetResult()` nei percorsi di richiesta | https://learn.microsoft.com/aspnet/core/fundamentals/best-practices#avoid-blocking-calls | solo idea | Slice B | — | nessuno |
| R2 | Stato per istanza nel singleton DI invece di `static` | https://learn.microsoft.com/dotnet/core/extensions/dependency-injection-guidelines | solo idea | Slice A | — | due istanze nello stesso host: il DI garantisce il singleton (nota TRUST) |

## Decisione
- **Si riusa:** i modelli esistenti del progetto (gate per istanza, `AssistantDataPaths` iniettato). Nessun codice copiato, nessuna dipendenza nuova.
- **Cosa entra nel brief:** i file e le righe indicati dall'audit, le note TRUST sul singleton `PendingChangeQueue`.
