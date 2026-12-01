STAB9: il test del riepilogo settimanale che a volte contava 8 invece di 7 ora è stabile.
La causa era nel test, non nel prodotto: l'orologio fisso del test timbrava anche le righe di audit scritte in sottofondo, che finivano dentro la settimana.
Prima della correzione il test falliva 8 volte su 30; dopo, 30 su 30 sono passate.
Nessun cambiamento per il proprietario: Carlo conta come prima, in produzione l'orologio è quello reale.
Verdict: APPROVE (revisore-sicurezza; Head 0d9eaef)

## Causa (con evidenza)
- `src/Ryzhuk.Assistant.Core/DependencyInjection.cs:85` `AddSingleton<AuditLedger>()`: il DI passa al ledger il `TimeProvider` registrato (parametro `time` di STAB4, `AuditLedger.cs:66`). In produzione è `TimeProvider.System`; il test registra `FixedClock(Now)`.
- `PermissionSyncService` (avviato con l'host, Ryzhuk OS assente) scrive `permission_sync` ogni 2 s con backoff: righe timbrate esattamente `Now`, dentro la finestra `(since, now]` di `MorningSummaryService.CountDone` come `other_actions`.
- Una riga scritta tra la GET e il calcolo di `expected` dà `Expected: 8 / Actual: 7` alla riga 64 (`other_actions`).
- Stress prima: 30 esecuzioni del solo test = 22 pass, 8 fail, tutti alla riga 64 con 8/7.

## Correzione
- Solo test: `WeeklySummaryEndpointsTests.StartAsync` registra `AuditLedger` con `TimeProvider.System` (redaction e anchor risolti come nel DI di produzione); commento su `Now` aggiornato. Nuovo test `HostAuditLine_AfterUntil_NotCounted` (rosso prima: `Expected: 7 / Actual: 8` su other_actions). Nessun retry, sleep o asserzione allargata.

## Evidenza
- Commit: 6ce34df (riuso), 502ad27 (test rosso), 0d9eaef (correzione). Diff 27/400, PREPR OK.
- `verify.ps1 -Stage build` BUILD PASS 0 errori 0 warning; filtro `WeeklySummaryEndpointsTests` TEST PASS 19/0; stress dopo: 30 su 30 pass; `-Stage fast -NoRestore` TEST PASS 11220/0 (skipped 34).
- Review revisore-sicurezza: APPROVE, nessun finding; nota: anche `TrustEndpointsTests` e `MissionLimitsRunnerTests` cambiano l'orologio di un host vivo ma non contano audit per finestra.
- Lezione aggiunta in `docs/process/LEZIONI.md` (area test).
