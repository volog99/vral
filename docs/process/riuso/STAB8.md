# Riuso — STAB8 (scadenza delle approvazioni dell'esecutore sul clock iniettato)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore STAB8 · **Ambito:** seguito LOW della revisione FEATS2 (`ExecutionService.cs:361`)
- **Cosa la task costruisce:** `ExecutionService.IsExpired` confronta `expires_at` con il `TimeProvider` iniettato (come STAB3 in `ApprovalsService`), non con `DateTimeOffset.UtcNow`.

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ApprovalsService.IsExpiredOrUnparsable(expiresAt, now)` (STAB3) | trovato: stesso schema, da copiare |
| Codice del progetto | costruttore `ExecutionService` (:88), DI `ExecutorServiceCollectionExtensions.cs:74` (`AddSingleton<ExecutionService>()`) | un parametro opzionale `TimeProvider? time = null` in coda viene iniettato dal DI (`TimeProvider.System` registrato in `DependencyInjection.cs:134`) |
| Test | `tests/.../Executors/ExecutorTestSupport.cs` (`FixedTimeProvider Time`) | trovato: clock di test già presente nel supporto |
| Codice del progetto | grep `UtcNow` vicino a `ExpiresAt` in `src/` | `ToolCallPreviewStore.cs:30`, `ToolCallsEndpoints.cs:56` (anteprime, non approvazioni): solo elencati |
| Online | nessuna ricerca: refactor interno di un pattern già nel progetto | — |

## Decisione
- **Si riusa:** il pattern STAB3 e `FixedTimeProvider` del supporto di test. **Dipendenze nuove:** nessuna.
