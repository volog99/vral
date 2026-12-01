# Riuso — STAB9 (test settimanale instabile: 8 invece di 7)

Rule: PROCESSO.md §16 step 2 (DEC-049); method and safety: skill `ricerca-riuso`. Data only.

- **Data:** 2026-11-28 · **Autore:** coordinatore della task · **Ambito:** `WeeklySummaryEndpointsTests.WeeklySummary_Endpoint_CountsAndBudget` (visto una volta Expected 8 / Actual 7 in FEATR3)
- **Cosa la task costruisce:** la causa con evidenza e la correzione della causa (nessun retry, sleep o assert più larga).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `AuditLedger` ctor (`time` di STAB4), `DependencyInjection.cs:85` `AddSingleton<AuditLedger>()` | trovato: il DI dà al ledger il `TimeProvider` registrato; nel test è `FixedClock(Now)` |
| Codice del progetto | `PermissionSyncService` (`permission_sync`, giro ogni 2 s con backoff) | trovato: scrittore di audit in sottofondo nell'host di test (Ryzhuk OS assente) |
| Codice del progetto | `MorningSummaryService.CountDone` (finestra `(since, now]` su `At`) | trovato: una riga con `At == Now` entra nella finestra come `other_actions` |
| Test del progetto | `WeeklySummaryEndpointsTests` commento su `Now` e `WeeklySummary_Get_NoAuditWrite` (filtra `permission_sync`) | trovato: l'invariante «le righe dell'host cadono dopo until» non vale più da STAB4 |
| Test del progetto | altri host con `AddSingleton<TimeProvider>` | solo `Recovery/RecoverySafeModeHostTests.cs` (non conta l'audit per finestra) |

## Decisione
- **Si riusa:** l'hook `configureServices` di `AssistantApiHost.Build` per dare al ledger di questa classe l'orologio di sistema (ripristina l'invariante documentato), nessun codice nuovo di prodotto.
- **Dipendenze esterne nuove:** nessuna.
