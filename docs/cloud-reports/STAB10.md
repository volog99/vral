# STAB10 — test "Prova un permesso" instabile sotto carico (2026-11-28)

In parole semplici: un test controllava che "Prova un permesso" non lasci tracce nel registro, contando le righe prima e dopo.
All'avvio, però, l'assistente scrive da solo una riga di pulizia del registro; su un computer carico arrivava in ritardo, dentro la misura, e il test falliva senza un vero difetto.
Ora il test aspetta che quella prima pulizia sia finita e poi controlla riga per riga: qualunque riga nuova (tranne la sincronizzazione dei permessi) lo fa fallire e la nomina.
Il comportamento dell'assistente non cambia: abbiamo aggiunto solo un segnale interno, letto soltanto dai test.
Resta da fare: lo stesso difetto è ancora in `WeeklySummaryEndpointsTests.WeeklySummary_Get_NoAuditWrite` (task a parte); far girare i test su Windows.

## Cosa è cambiato (branch `task/STAB10`, base `task/BATCH1128B` `a3593ab`, testa `0961f8a`)
| File | Cambio |
|---|---|
| `src/Ryzhuk.Assistant.Core/Audit/AuditReplicationService.cs` | `internal Task FirstRoundCompleted` (TaskCompletionSource) completato dopo il primo `PurgeIfDue()` del ciclo di invio; nessun lettore in produzione |
| `tests/.../Policy/PolicySimulateTests.cs` | `PolicySimulate_NoSideEffects` attende il segnale (tetto nominato 60 s, scadenza non ordinamento), poi confronta i record per `seq` con la base: ogni record nuovo diverso da `permission_sync` fa fallire, con azione/attore/esito/seq nel messaggio; restano le asserzioni su config, audit `policy*` e approvazioni |

## Prove
- Causa: il record in più è `audit_replication.purge` (attore `ryzhuk-assistant`), scritto dal primo giro di `AuditReplicationService.SendLoopAsync`, avviato con `Task.Run` nel costruttore prima che l'host sia su. Riproduzione deterministica: `Task.Delay(1500)` temporaneo prima di `PurgeIfDue()` → vecchio test rosso, record nuovo `audit_replication.purge` ~1,3 s dopo la base; nuovo test sotto lo stesso ritardo `Passed: 1, Failed: 0`.
- Carico naturale: prima della correzione 0 rossi su 24 giri (8 CPU occupate o `-Stage fast` in parallelo; `scripts/load-repro.ps1` non gira su Linux); dopo 8/8 verdi sotto carico. Il rosso del gate completo di APPROVECLAIM1 resta l'unica osservazione naturale.
- Mutazione: scrittura audit temporanea nell'endpoint simulate → `the simulation wrote audit records: mutation.simulate_write (actor=assistant, outcome=ok, seq=7)…`. Ripristinata.
- Gate (`scripts/verify.ps1`, 2026-11-28): `BUILD PASS 0 warnings`; filtro `PolicySimulateTests|AuditReplication` `Passed: 47, Failed: 0`; `-Stage fast -NoRestore` `Passed: 11220, Failed: 0, Skipped: 34`. Gate completo: non eseguito in questa sessione (lo esegue il coordinatore all'integrazione).
- Diff: `DIFF 27/400`, `PREPR OK`.

## Revisione
Revisore: revisore-sicurezza, 1 giro, nessun rilievo bloccante (facoltativo: asserire che dopo l'attesa il registro contiene `AuditReplicationService.PurgeAction`).
Verdict: APPROVE
Head: 0961f8a

## Note
- Stessa corsa, non corretta qui: `WeeklySummaryEndpointsTests.cs:84-88`; `ResearchWebSwitchEndpointsTests.cs:91` la evita escludendo tutto il prefisso `audit_replication.` (più largo del necessario).
- Nuova voce in `RECURRING-FINDINGS.md` e una lezione in `LEZIONI.md` (`load-repro.ps1` non gira su Linux).
