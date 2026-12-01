# MEMTEMP1B: base task/MEMTEMP1 d8d1b42, code head f833642 (this report commit follows)
ESITO ✅ storico e "non più vero" esposti (service History, GET /working-memory/{id}/history, POST /working-memory/{id}/invalidate, bottoni Storico / Non più vero); Promote scrive una riga di storico nella stessa transazione. SERVE DA TE: merge dopo task/MEMTEMP1.
Files (9, +342/-10): WorkingMemoryEndpoints.cs, MemoryPanel.cs, MemoryModels.cs, MemoryService.cs, MemoryStore.cs, tests Memory/{MemoryTemporalTests,MemoryUntrustedTests,WorkingMemoryEndpointsTests}.cs, Panel/MemoryPanelTemporalTests.cs (new).
Verify (pwsh, Linux): -Stage build exit 0 "BUILD PASS: 0 errors, 0 warnings"; -Stage test -Filter Memory|MemoryPanelTemporalTests|SecretsNeverLeakTests exit 0 "Passed: 247" (includes Slow WorkingMemoryEndpointsTests, ran here on Kestrel); -Stage fast -NoRestore exit 0 "Passed: 7497, Skipped: 34".
C1 History_Endpoint_ReturnsPreviousValuesOldestFirst + 401 theory/403 test rows -> red (route mutated): "Expected: OK Actual: NotFound" / "Expected: Forbidden Actual: NotFound".
C2 Invalidate_Endpoint_HidesTheItemAndKeepsItsHistory -> red (route mutated): "Expected: Forbidden Actual: NotFound".
C3 Promote_WritesAHistoryRow_OnlyWhenTheClassChanges + Promote_WhenTheHistoryInsertFails_LeavesTheClassAndSourceUnchanged (trigger RAISE(ABORT)) -> red: "CS1061 'MemoryService' does not contain a definition for 'History'".
C4 MemoryPanel_Temporal_UsesSafeDomAndTheNewRoutes -> red (panel reverted): "Assert.Contains() Failure: Sub-string not found".
C5 Hostile_HistoryJson_RoundTripsOddText_AndNeverCarriesTheBearer (non-ASCII, CRLF, 4000 chars; no bearer in history/invalidate responses or audit) -> red with the C1/C2 route mutation.
Changed expectation: Promote_audit_failure_is_atomic now also asserts an empty history (stricter; the revert now removes the promote history row and restores valid_from).
Review: revisore-codice "VERDICT: APPROVE" (after f833642: explicit BEGIN IMMEDIATE); revisore-sicurezza "VERDICT: APPROVE" (after f833642: refused history read now audited as memory.history_read deny).
Open LOW: RevertTrustChange restores class/source/times, not text (a PATCH between promote and revert keeps its own row); no test for audit failure on a same-class promote.
RECURRING: [x] production defaults (ChatRig/real host) [x] failure path undoes (fault trigger, audit revert) [x] odd input [x] red per criterion [x] no token in output/audit [x] transactional multi-step [x] 401/403 rows for both routes.
Non verificato: Windows run; browser rendering of the panel (no browser infra on this base); scripts/smoke-panel.ps1 not run.
Perché non nel bot: no new script or repetitive model step.
