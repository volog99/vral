# APPROVECLAIM1 — scadenza decisa al momento dell'approvazione (2026-11-28)

In parole semplici: prima, se una richiesta di approvazione scadeva proprio mentre l'assistente controllava la risorsa (un controllo che può essere lento), la si poteva ancora approvare.
Ora la scadenza viene controllata nello stesso istante in cui la richiesta viene segnata come approvata, nel database, in un solo passo: se è scaduta, l'azione non parte e il pannello dice "voce scaduta".
Abbiamo anche reso il confronto dei tempi preciso al decimo di microsecondo (prima arrotondava al millesimo di secondo).
Un caso raro (un'altra approvazione in corso che fallisce) ora risponde "voce già risolta" invece di "voce scaduta", come è giusto.
Resta da fare: far girare i test su Windows; nessun cambiamento visibile per il proprietario oltre al messaggio corretto.

## Cosa è cambiato (branch `task/APPROVECLAIM1`, base `task/BATCH1128A` `470aea5`, testa `157f52d`)
| File | Cambio |
|---|---|
| `src/Ryzhuk.Assistant.Core/Approvals/ApprovalsService.cs` | percorso legacy: ricontrollo `IsExpiredOrUnparsable` subito prima del claim e claim con `notExpiredAt = _time.GetUtcNow()` (stesso UPDATE del compare-and-swap sul payload); claim perso → `ContentChanged` / `Expired` solo se davvero scaduta / altrimenti `AlreadyResolved` (anche in `ClaimAndExecuteAsync`) |
| `src/Ryzhuk.Assistant.Core/Storage/ApprovalStore.cs` | `$now` legato con 7 cifre frazionarie (`fffffff`, InvariantCulture): confronto simmetrico con `expires_at` in formato "O" |
| `tests/.../Approvals/ApprovalsServiceLegacyClaimTests.cs` | 7 test nuovi (provider lento che avanza l'orologio finto, confine esatto, scadenza illeggibile, solo l'UPDATE può rifiutare, claim perso non scaduto, controllo positivo) |
| `tests/.../Approvals/ApprovalStoreCasTests.cs` | 2 test nuovi (`ApprovalStore_TryTransition_ExpiredAtCommit_Refuses`, `..._SubMillisecondExpiry_RefusesAfterExpiry`) |

## Prove
- Rosso prima (49626c0, 5d5621c): `Expected: Expired / Actual: Approved` (provider lento, confine); `Assert.False() Failure` (sub-ms); `Expected: AlreadyResolved / Actual: Expired` (2 test F3).
- Mutazione: tolta `AND julianday(expires_at) > julianday($now)` → `ApprovalStore_TryTransition_ExpiredAtCommit_Refuses` rosso (`Assert.False() Failure`) + 2 test strict esistenti; tolto `notExpiredAt` dal claim legacy → `Legacy_claim_UPDATE_alone_refuses_…` `Expected: Expired / Actual: Approved`. Ripristinate.
- Gate: filtro `Approvals` 124/124; `-Stage fast -NoRestore` Passed 10975, Failed 0, Skipped 34; gate completo (`scripts/verify.ps1`, 2026-11-28): BUILD PASS 0 warning, TEST FAIL `Failed: 1, Passed: 14224, Skipped: 122` — l'unico rosso è `PolicySimulateTests.PolicySimulate_NoSideEffects` (`Expected: 4 Actual: 5` sul conteggio audit, riga 205), non toccato da questa task; rieseguito da solo: `Passed: 39, Failed: 0`.
- Diff: `DIFF 241/400`, `PREPR OK`.

## Revisione
Revisore: revisore-sicurezza, 2 giri (CHANGES a 2e977bd: F1 test mancante sul solo UPDATE, F2 arrotondamento ms, F3 esito sbagliato su claim perso; tutti corretti).
Verdict: APPROVE
Head: 157f52d

## Note
- Follow-up: `PolicySimulate_NoSideEffects` conta righe audit grezze su un host condiviso (una scrittura audit di sfondo lo fa fallire sotto carico); area Policy, quindi non ammessa in `FLAKY.txt`: serve una task che filtri per azione invece di contare tutto (regola tests.md "never assert raw audit counts").
- Non coperto da test: l'intreccio reale "un'approvazione restituisce la voce a Pending mentre un'altra perde il claim"; il ramo di esito è fissato tramite una scadenza RFC1123 che C# legge e SQLite no (nessun produttore reale la scrive).
- Nuova voce in `RECURRING-FINDINGS.md` (guardie a strati che si nascondono nei test) e una lezione in `LEZIONI.md`.
