# STAB12 — stessa instabilità di STAB10 negli altri test del registro (2026-11-28)

In parole semplici: altri due test avevano lo stesso difetto di STAB10: contavano le righe del registro dopo l'avvio e una riga di pulizia scritta in ritardo dall'assistente poteva farli fallire senza motivo.
Ora tutti e tre i test (riepilogo settimanale, "Prova un permesso", interruttore della ricerca web) usano un solo aiuto comune che aspetta la fine della prima pulizia e poi guarda solo le righe nuove.
Il test dell'interruttore della ricerca ora è più severo: prima ignorava tutte le righe di replica del registro, ora nessuna.
Gli altri test che leggono il registro sono stati controllati uno per uno: guardano azioni precise e non sono esposti.
Il comportamento dell'assistente non cambia (solo test). Resta da fare: far girare i test su Windows.

## Cosa è cambiato (branch `task/STAB12`, base `task/BATCH1128C` `2f55d97`, con i commit di STAB10 riapplicati sotto (storia lineare per la scansione), testa codice `3d604c4` (rivista come `3115a1d`, stesso contenuto))
Il branch contiene anche STAB10 (segnale `AuditReplicationService.FirstRoundCompleted`): integrare STAB10 prima, oppure questo branch al suo posto.

| File | Cambio |
|---|---|
| `tests/Ryzhuk.Assistant.Tests/AuditBaseline.cs` (nuovo) | `TakeAsync` attende `FirstRoundCompleted` (tetto 60 s) e fissa il `seq` massimo; `NewRecords()`/`Describe()` restituiscono solo i record successivi (escluso `permission_sync`), con azione/attore/esito/seq |
| `Summary/WeeklySummaryEndpointsTests.cs` | `WeeklySummary_Get_NoAuditWrite` usa l'helper invece di conta grezza + `Skip` |
| `Policy/PolicySimulateTests.cs` | schema STAB10 spostato sull'helper |
| `Research/ResearchWebSwitchEndpointsTests.cs` | `NonOwnerChangesNothing` usa l'helper e non esclude più il prefisso `audit_replication.` |

Classificati non esposti (filtri per azione o prefisso che non possono contare `audit_replication.purge`): MorningSummary, Goals, Budget, IdentityWrite, Executors, OpportunityAnalysisSwitchGet, Memories, WorkingMemory, Voice, McpAllowlist, MemoryEndpointsIntegration, PanelSession, MemoryArchive (conta `Outcome == "ok"`, la purge non lo è mai).

## Prove
- Rosso deterministico: `Task.Delay(1500)` temporaneo prima di `PurgeIfDue()` → vecchio `WeeklySummary_Get_NoAuditWrite` `TEST FAIL` (`audit actions written by the GET: audit_replication.purge`); nuovi test sotto lo stesso ritardo `Passed: 82, Failed: 0`. I vecchi `PolicySimulate`/`ResearchWebSwitch` non sono stati rieseguiti sotto ritardo.
- Resta stretto: scrittura temporanea `summary.week_probe` nel GET settimanale → `audit records written by the GET: summary.week_probe (actor=assistant, outcome=allow, seq=8)`. Mutazioni ripristinate.
- Gate (`scripts/verify.ps1`, 2026-11-28): `BUILD PASS 0 warnings`; classi toccate `Passed: 82, Failed: 0`; `-Stage fast -NoRestore` `Passed: 11295, Failed: 0, Skipped: 34`. Gate completo non eseguito (lo esegue il coordinatore all'integrazione).
- Diff: `DIFF 123/400` (STAB10 incluso), `PREPR OK`.

## Revisione
Revisore: revisore-sicurezza, 1 giro, nessun rilievo; ha cercato nei 100 file di test con host reale senza trovare altri test esposti.
Verdict: APPROVE
Head: 3115a1d
