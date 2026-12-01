# Riuso — TRUST11C (ricontrollo degli stream nel filtro di fiducia)

- **Data:** 2026-11-28 · **Autore:** coordinatore (sessione figlia) · **Ambito:** piano `docs/superpowers/plans/2026-11-01-verifica-owner-p1-motore.md` Task 11, paragrafo «Flussi» e righe di test `EventStream_ClosesOnGrantChange`, `StreamEpoch_ReadBeforeAuthorize`; costruita su TRUST11B (`OwnerRouteTrustFilter`).
- **Cosa la task costruisce:** per ogni route di `TrustRouteMap.Streams` che il filtro lascia passare, una `StreamGrant` fissata all'apertura e un solo ciclo `PeriodicTimer` per flusso che, finché `next` è in corso, chiude il flusso con `HttpContext.Abort()` quando la concessione non vale più (scadenza, epoca di sicurezza, epoca del duress, livello della sessione, modo passato a Enforce).

## Cercato
| Dove | Query o percorso | Esito |
|---|---|---|
| Codice del progetto | `ITrustEngine.SecurityEpoch`, `DuressEpoch`, `Peek` (`TrustEngineContracts.cs:98-124`) | esistono già: nessuna API nuova nel motore |
| Codice del progetto | `OwnerRouteTrustFilter` (TRUST11B), `TrustRouteMap.Streams`, `TrustAuditThrottle` | il ciclo si aggancia al ramo `Zone` del filtro; l'audit «una volta per motivo» riusa lo schema del throttle ma privato del ciclo |
| Codice del progetto | gestori degli stream che usano `RequestAborted` (`AssistantApiHost.cs` /events, `GraphEndpoints`, `ResearchEndpoints`, `VoiceEndpoints`) | `Abort()` annulla il token che già usano: nessuna modifica ai gestori |
| Codice del progetto | `MutableClock`, `TestDirectories.ReplaceFileWithDirectory`, host di `OwnerRouteTrustFilterTests` | test deterministici col tempo finto, nessuna infrastruttura nuova |
| Documentazione .NET (generica) | `PeriodicTimer.WaitForNextTickAsync` (i tick persi si saltano, nessuna sovrapposizione), `PeriodicTimer(TimeSpan, TimeProvider)` | il costruttore con `TimeProvider` permette ai test di muovere il tempo invece di dormire |

## Decisione
- **Si riusa:** motore e mappa esistenti, schema del filtro, host di test; `PeriodicTimer` con `TimeProvider`.
- **Dipendenze esterne nuove:** nessuna.
- **Fette:** C1 = `StreamGrant`, `TrustStreamOptions`, ciclo e chiusure in Enforce (scadenza, epoche, livello, `not_enforced`), `StreamEpoch_ReadBeforeAuthorize`; C2 = Shadow (una voce per motivo), giro lento senza sovrapposizioni, gestore che lancia, audit rotto, `check_failed`.
