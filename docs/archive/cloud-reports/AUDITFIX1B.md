## ESITO: COMPLETATO
✅ 4  🟡 1  🔴 0 · base 8b069145 (main) · head e0039cb6 (+ questo rapporto) · ramo task/AUDITFIX1B
## SERVE DA TE
Niente da decidere (merge con cloud-merge.ps1; tocca la classe Slow PermissionSyncIntegrationTests, gia' verde qui)
## DETTAGLI
- ✅ C1: PermissionSyncStatusDto espone Applied, Reduced (After != Requested), Blocked, Unmapped, LevelsAt; test PermissionSyncLevelsFakeServerTests (rosso prima: NullReferenceException su status.Applied)
- ✅ C2: dopo sync fallita restano gli ultimi livelli con LevelsStale=true, senza sync OK nessun livello (rosso prima: "levels from an earlier sync must be marked not up to date")
- ✅ C3: corpo vuoto/malformato/campi mancanti ([JsonRequired]) o null = sync fallita, nessun livello, audit permission_sync error (11 casi; mutazione !ok -> !result.IsOk: 2 rossi, ripristinata)
- ✅ C4: verify -Stage build PASS 0 warning; -Stage test -Filter PermissionSync 24/24 (Slow incluse); -Stage fast 8113 pass 0 fail
- File: RyzhukOsAdapterModels.cs +4, PermissionSyncService.cs +74, PermissionSyncLevelsTests.cs +197 (nuovo), PermissionSyncRaceTests.cs (corpo finto = contratto completo); 272+/5-
- Revisori: revisore-codice VERDICT: APPROVE; revisore-sicurezza VERDICT: APPROVE (dopo fix di 1 medium + 2 low)
- 🟡 Aperto (low): una 2xx con tutti i campi presenti ma vuoti resta valida (livelli vuoti); GetStatus non e' ancora esposto da nessun endpoint
- gitleaks: nessun leak. Nessuno script nuovo.
