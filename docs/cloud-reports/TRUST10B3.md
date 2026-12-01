# TRUST10B3 — rapporto

In breve: le ultime due approvazioni degli "esperimenti di opportunità" ora chiedono la stessa conferma del proprietario già chiesta per approvazioni e missioni.
Senza conferma valida (in modalità applicata) la richiesta viene rifiutata e non succede nulla.
Se l'esperimento o l'azione cambiano tra la conferma e l'approvazione, l'approvazione viene rifiutata (409).
Corretto anche un caso in cui un'intestazione strana dava un errore interno (500): ora è un 400 su tutte e quattro le route.
Revisione di sicurezza indipendente: APPROVATA. Gate completo: 3 test rossi, nessuno legato a questa task (dettagli sotto).

## Cosa è cambiato
- `src/Ryzhuk.Assistant.Core/OpportunityExperiments/ExperimentApprovalContent.cs` (nuovo): unica definizione del contenuto approvato (opzioni JSON statiche fisse) e `ExperimentContentChangedException`.
- `OpportunityExperimentService.cs`, `OpportunityExperimentStore.cs`: `expectedContentSha256` confrontato nella transazione + UPDATE condizionato su `updated_at` (CAS) per esperimento e azione.
- `Api/Endpoints/OpportunityExperimentsEndpoints.cs`: controllo di zona (jobs, Write) con `ApproveRouteGuard` riusato, testo `approve opportunity-experiment` / `approve opportunity-action`, 409 `content_changed`; ToJson/ActionJson delegano al Core (risposte invariate).
- `Api/Trust/ApproveRouteGuard.cs`: F3, `InvalidOperationException` (charset fasullo) -> 400.
- Test: `Security/Trust/TrustEndpointsExperimentApproveTests.cs`, `OpportunityExperiments/OpportunityExperimentStoreCasTests.cs`.
- Commit: f37f8d2 (riuso), 3127cad (test rossi, build rosso con 8 CS error), 83eddfb (codice), revisione `docs/cloud-reports/TRUST10B3-REV.md`.

## Criteri
1-2-4. `ExperimentApprove_WithoutProof_IsProofRequired`, `ExperimentActionApprove_WithoutProof_IsProofRequired`, `ExperimentApprove_ProofForOtherPayload_IsRejected`, `ExperimentApprove_ValidProof_RunsOnce_ReplayRefused`: rossi con la chiamata a Check neutralizzata.
3. `ExperimentApprove_ContentChangedAfterCheck_IsRejected`, `ExperimentActionApprove_ContentChangedAfterCheck_IsRejected` rossi senza il confronto hash; `ExperimentStore_Approve_StaleContent_Refuses` rosso togliendo la clausola SQL: "Assert.Throws() Failure: No exception was thrown".
5. `ExperimentApproveRoutes_Shadow_BehaveAsToday` verde (nessuna riga rossa: comportamento invariato per design).
6. `ApproveRoutes_BogusCharset_400` rosso sulle 4 route con il catch reso irraggiungibile.
7. Diff 432+/57- con i test: oltre il tetto di 400 (circa 270 righe di test, 67 del nuovo file Core); non ridotto.

## Verifica
- Filtro del brief: Passed 170, Failed 0 (implementatore); 168/0 (revisore).
- Gate completo: BUILD PASS 0 warning; TEST FAIL, Failed 3, Passed 13528, Skipped 122.
  - `RepositoryRoadmap_ParsesWithoutWarnings`: deterministico e preesistente su task/BATCH1127 (`missing_field: phases[13].tasks[*].issues[0]`, righe fase-13 di ae53b48); `docs/ROADMAP.json` non toccato (vietato a questa task). Da sistemare nel coordinatore.
  - `Events_stream_rejects_missing_or_invalid_bearer_with_401` (2 casi): timeout sotto carico (11-13 s); rieseguito da solo: verde.

## Revisione
APPROVE (Head 83eddfb). F1 basso, facoltativo: la lettura `content()` gira fuori da `OwnerRouteKit.Guard`, un DB rotto dà 500 vuoto invece di 503 (stessa lacuna in `MissionsEndpoints.cs:142`). Nota di design: il testo di conferma (max 500 caratteri) non mostra piano e condizioni di stop, l'hash li copre.
Nuova classe per RECURRING-FINDINGS: "lettura dello store spostata fuori dal mapper delle eccezioni della route (500 invece di 503)".

ERRORE: brief: il corpo del brief non era nel messaggio del coordinatore -> l'ho scritto io dal testo della task (BRIEF OK).
ERRORE: implementatore: test eseguiti dopo un build fallito (mutazione F3 non compilava) -> leggere la riga BUILD prima del risultato dei test.
