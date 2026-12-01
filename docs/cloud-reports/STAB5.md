# STAB5 — rapporto (cloud, 2026-11-27)

Ho tolto tre punti in cui più assistant nello stesso processo si intralciavano a vicenda.
La coda delle modifiche di sicurezza ora aspetta solo il proprio host, non tutti gli host del processo.
La protezione di git usa la cartella dati di ciascun host, non quella del primo che parte.
Annullare o approvare una missione non blocca più un thread mentre si libera la cartella di lavoro.
Revisione di sicurezza: approvata. Gate completo: un solo rosso, già presente prima e non causato da questa task (sotto).

## Cosa è cambiato
- **A1** `PendingChangeQueue`: il `SemaphoreSlim` statico `TickGate` diventa per istanza (`_tickGate`). La coda è singleton in DI (`TrustServiceCollectionExtensions.cs:41-42`), quindi un tick alla volta per host; fra processi decide ancora il compare-and-set del DB. Test `TwoQueues_TickIndependently` (rosso col campo statico: timeout), `SameQueue_ConcurrentTicks_AreSerialized` (rosso senza gate).
- **A2** `GitHardening`: rimossi `_configuredDataRoot`/`Configure` (primo-che-arriva) e la chiamata in `AssistantDataPaths`. Ogni metodo riceve `dataRoot` esplicito; null/vuoto → `ArgumentException`, nessun fallback su `%TEMP%`. Ogni chiamante passa `AssistantDataPaths.RootDirectory` del proprio host (`CommandBroker` ha un nuovo parametro). Produzione invariata: `<root>/git-hardening/...`. Test `TwoDataRoots_InOneProcess_EachUseTheirOwn`, `TwoHosts_GitEnvironment_UsesOwnDataRoot`, `EmptyDataRoot_IsRefused` (dopo la revisione confronta lo stato delle cartelle prima/dopo, così una cartella lasciata da build vecchie non lo fa fallire).
- **B** `MissionService.Cancel/Approve` → `CancelAsync/ApproveAsync` con `await ReleaseWorktreeIfTerminalAsync(id, CancellationToken.None)`; endpoint `MissionsEndpoints` e `RuntimeTasksEndpoints` async. Ordine invariato (stop d'emergenza, hash TRUST10B2, audit, rilascio). Test `MissionServiceAsyncTests` (architetturale: nessun sync-over-async in MissionService, ammesso solo `_stopGate.Wait()`).

## Verifica
- Revisione `revisore-sicurezza`: CHANGES (1 MINOR sul test, corretto in fa9a906) → APPROVE su fa9a906.
- Gate completo `scripts/verify.ps1` su fa9a906: BUILD PASS 0 warning; TEST Passed 13527, Failed 1, Skipped 122.
- L'unico rosso `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`missing_field: phases[13].tasks[*].issues[0]`) è in `docs/ROADMAP.json` della base `task/BATCH1127`, che STAB5 non tocca (`git diff 44b3589 HEAD -- docs/ROADMAP.json` vuoto): da sistemare dal coordinatore all'integrazione.

## Seguiti (non fatti, fuori tetto)
- Sync-over-async ancora presenti: `OwnerRequestService.cs:~200`, `MissionDeferredResultSink.cs:~70`, `ExperimentService.Promotion.cs:~588`, `ZoneRuleSetProvider.cs:~217/228`.
- `MissionService.Pause` e `PauseAllForEmergencyStop` usano ancora `_stopGate.Wait()` sincrono (richiede async in `OwnerRequestService`/`AssistantService`).
- Nuova classe di finding ricorrente: un test che afferma l'assenza di un percorso globale (`%TEMP%`, cartella corrente) che build precedenti possono aver creato.
- Da controllare su Windows: i test nuovi girano solo su Linux in questa sessione.
