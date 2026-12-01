# STAB6 — errori in sottofondo ora lasciano una traccia

Prima, se l'invio a Ryzhuk OS falliva o una scrittura nel registro attività non riusciva, l'errore spariva senza lasciare segni.
Ora ogni errore di questo tipo viene contato (solo quanti, quando e da quale punto; mai il testo dell'errore).
Nella sezione Salute c'è un nuovo controllo «Errori in sottofondo»: verde se non ci sono errori, giallo con i numeri se ce ne sono.
Se il numero cresce: apri la sezione Salute e riavvia l'assistente; se continua, chiedi aiuto.
Revisione di sicurezza indipendente: approvata. Controllo completo: verde tranne un test già rosso prima (ROADMAP, non di questa task).

## Cosa è cambiato (tecnico)
- Nuovo `src/Ryzhuk.Assistant.Core/Diagnostics/BackgroundErrorCounter.cs`: contatore thread-safe (conteggio, ultima ora, ultimo codice del punto `^[a-z0-9_.]{1,64}$`, altrimenti `invalid_site`), istanze di processo `BackgroundErrors.AuditGaps` e `BackgroundErrors.SendLoops`.
- `AuditReplicationService` e `PermissionSyncService`: il catch del ciclo di invio registra `SendFailures` e `LastSendError` (`send_loop: <Tipo>`), esposti in `AuditReplicaStatusDto` / `PermissionSyncStatusDto`. L'annullamento durante lo spegnimento non viene contato.
- Buchi d'audit contati in: `ApprovalsService.RecordBestEffort` (8 punti, ognuno con il suo codice), `MissionQueueWorker.RecordError`, `TrustEndpoints.Unavailable` e il catch dell'audit di `AuditReplicationService.RecordEnqueueFailure`.
- Dottore della salute: controllo `background_errors` in `HealthDoctor.BackgroundErrors.cs` (classe partial). `HealthDoctor.cs` ha solo tre modifiche: `partial`, una riga nell'elenco dei controlli e l'id aggiunto a `InformationalIds`. Da riga di comando (CLI) il controllo risponde Unknown, senza che questo faccia diventare un avviso il risultato complessivo.
- `ArchitectureTests`: i moduli Audit e Approvals possono dipendere da Diagnostics.

## Prove
- Commit: 22821b2 (riuso), a64a6a7 test rossi → 058ae6a codice → f4f9d7a; fa2f2e4 test rossi → f07c5b5 codice.
- Test rossi prima del codice: errore di compilazione CS0234/CS0117. Con `Record` disattivato apposta, 18 dei 20 test toccati fallivano.
- Revisione `revisore-sicurezza`: APPROVE su f07c5b5.
- Controllo completo (verify.ps1, 2026-11-27): `BUILD PASS 0 errors, 0 warnings`; `Failed: 1, Passed: 13547, Skipped: 122`. L'unico rosso è `RepositoryRoadmapFileTests.RepositoryRoadmap_ParsesWithoutWarnings` (`phases[13].tasks[*].issues[0]`). Era già rosso sul ramo base e la task non tocca docs/ROADMAP.json.

## Aperto
- Facoltativo (revisione, basso): manca un test che fallisca se l'annullamento allo spegnimento venisse contato come errore del ciclo di invio, uno per servizio.
- Problema precedente a questa task: `MissionQueueWorker.RecordError` scrive ancora `ex.Message` nel motivo dell'audit, che il registro oscura dei segreti.
- Il pannello `BattitoPanel.cs` (riga ~116) ha una sua lista `INFORMATIONAL` copiata dal dottore: va allineata solo se il servizio arrivasse mai a riportare Unknown per `background_errors`.
- Fusione con HEALTH2: in `HealthDoctor.cs` cambiano solo una riga nell'elenco dei controlli e `InformationalIds`.

## STAB6B — copia lineare sul lotto aggiornato (2026-11-27)
- Ramo `task/STAB6B` da `origin/task/BATCH1127B` (che contiene HEALTH2 e STAB3), commit ricopiati in ordine.
- Conflitti risolti tenendo entrambe le parti: costruttore `ApprovalsService(store, audit, events, TimeProvider? time, BackgroundErrorCounter? auditGaps)` (STAB3 intatto, test passa `auditGaps:` per nome); `using` in PermissionSyncService; nel dottore `background_errors` prima di `recovery` e i tre controlli di HEALTH2 dopo; elenco atteso in HealthDoctorTests unito.
- Un test adattato: `Detail_HasNoSiteOrText` cercava "approvals" in tutto il rapporto, ma HEALTH2 aggiunge l'id `approvals_waiting`; ora "approvals" è cercato nel solo controllo `background_errors` e "approvals.deny" in tutto il rapporto.
- Prove: `BUILD PASS 0 errors, 0 warnings`; test filtrati Health|Approvals|AuditReplication|PermissionSync `Passed: 248, Failed: 0`; dopo il rebase sulla nuova punta di BATCH1127B (1678b21, rebase pulito) `BUILD PASS` e `Passed: 251, Failed: 0`.
- Revisione mirata dei conflitti (`revisore-sicurezza`): APPROVE su bf6064f e sul test adattato (9b509ce, prima del rebase pulito).
