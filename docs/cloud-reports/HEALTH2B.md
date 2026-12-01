HEALTH2B è finita e approvata dal revisore di sicurezza.
Il medico di salute ora avvisa quando il segnalibro esterno del registro delle azioni non si aggiorna.
Quando succede, il registro scrive una sola riga «audit.anchor.lagging», e non una a ogni scrittura.
La simulazione dei permessi ora avvisa anche per le azioni nate da contenuti non fidati, non solo per quelle che l'assistente fa da solo.
Un test che non c'entra con questa task è fallito una volta per lentezza; da solo è passato 4 su 4.

## Files
- src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs: `AnchorLaggingAction`; a pending flag set on the false-to-true transition in `AdvanceAnchor`; `RecordAnchorLagging` after the caller's record under `_lock`, with exceptions swallowed and reason code `anchor_store_write_failed`.
- src/Ryzhuk.Assistant.Core/Health/HealthDoctor.OwnerChecks.cs: `audit_chain` gives Warn «Il segnalibro esterno del registro non si aggiorna.» when the chain is Ok and the anchor lags; Fail still wins.
- src/Ryzhuk.Assistant.Core/Health/HealthDoctorOptions.cs: new `AuditAnchorLaggingProbe`.
- src/Ryzhuk.Assistant.Core/Health/HealthServiceCollectionExtensions.cs: wires the probe to `audit.AnchorLagging`.
- src/Ryzhuk.Assistant.Core/Runtime/PolicySimulation.cs: `UntrustedContentNote` and `OriginNoteFor`. Every origin except owner_command gets a note, including on deny.
- tests: HealthOwnerChecksTests.cs, HealthTestSupport.cs, Audit/AuditAnchorTests.cs, Policy/PolicySimulateTests.cs. The red "test:" commits are 4d47e41 and 462127d; 7bfc245 adds the tests for review findings L1-L3.
- docs/process/riuso/HEALTH2B.md (reuse research, the first commit).

## Gate
- FULL GATE #1 at 10e00e1: `BUILD PASS (146.6s): 0 errors, 0 warnings`; `Failed: 1, Passed: 14080, Skipped: 122`. The one failure was EventsSseHeadersTests (token: null), a 10 s timeout under load in an area this task did not touch. The class rerun on its own gave `TEST PASS (13.6s)`, Passed 4. Classified as a flaky failure under load.
- Final head 7bfc245: `TEST PASS fast (154.8s)`, Failed 0, Passed 10874, Skipped 34. The touched Slow classes, HealthOwnerChecksTests|AuditAnchorTests (27 passed) and PolicySimulateTests (39 passed), passed in the implementers' filtered runs.
- Mutation proof:
  - Removing `_anchorLaggingLinePending |= !_anchorLagging;` turns the audit-line tests red.
  - Removing the Warn branch in `CheckAuditChain` turns AuditChain_AnchorLagging_IsWarn red.
  - Mapping `UntrustedContent => null` gives Failed 7.
  - Removing the DI probe line gives L1 red.
  - Removing the try/catch gives L2 red.

## Review
- Verdict: APPROVE (revisore-sicurezza at 10e00e1, three low findings L1-L3, all missing tests)
- Verdict: APPROVE (focused re-review, Head: 7bfc245; L1-L3 closed, no new findings)

## Open findings
- None blocking.
- The test for L2, a failure while writing the extra lagging line, has only run on Linux; it is unverified on Windows.
- The lagging flag is kept in memory only, so after a restart the first new failure writes one line again. This is by design.

## Errors
ERRORE: my first wait for the full gate matched the "FULL GATE #1" header instead of the result line -> wait on `^TEST (PASS|FAIL)` only.
ERRORE: the hook blocked deleting the local slice branches task/HEALTH2B-A and task/HEALTH2B-B -> leave slice branches for the coordinator, or cherry-pick from worktrees without creating extra task/* branches.

## HEALTH2B2 (linear copy on task/BATCH1127D)
- Commits cherry-picked in order onto origin/task/BATCH1127D. One conflict, in the AuditLedger field block: STAB4's `_time` and HEALTH2B's `_anchorLaggingLinePending` are both kept. The lagging line goes through AppendCore, so it is stamped with the injected clock.
- Gate: `BUILD PASS (120.1s): 0 errors, 0 warnings`. The run with `-Filter Health|Audit|PolicySimulate` gave `TEST PASS (178s)`: Failed 0, Passed 1143, Skipped 3.
- Verdict: APPROVE (focused re-review of the resolution, Head: 20411e5, no findings)
