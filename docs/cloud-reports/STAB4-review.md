# STAB4 security review (revisore-sicurezza)

Verdict: APPROVE
Head: 1366c4372f74ca45df9e36be44560dd8b1936b83

Range: origin/task/BATCH1127C...task/STAB4 (base 1968d5c), 6 files. Only src change: src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs.

## Findings
Blocking: none.
Optional: none with a concrete attack path.

## Checklist
- (a) Chain/MAC/Verify/anchor: unchanged. The diff touches only the ctor (new last param TimeProvider? time = null, _time = time ?? TimeProvider.System, AuditLedger.cs:64-66) and the stamp (AuditLedger.cs:136 At = _time.GetUtcNow().ToString("O")). At still enters Canonical (MAC, :987) and ReceiptMessageV2 (:605) as before; no other time source in the file (no DateTime/GetUtcNow elsewhere); checkpoint/anchor/AnchorLagging code is not in the diff.
- (b) Clock influence: the ledger never parses At (Verify chains by seq/prev MAC, not time). Consumers of audit At with window logic: MorningSummaryService.cs:258/314 (window and LastSent, compared to its DI TimeProvider), TrustEngine.Alarms.cs:268 (display only), AutonomyHistoryService.cs:260-309 and ExplanationService.cs:148 (pass-through). In production the only TimeProvider registrations are TryAddSingleton(TimeProvider.System) (DependencyInjection.cs:140, TrustServiceCollectionExtensions.cs:17); no API/config route sets a clock. The stamp source is the same system clock as before; nothing new is reachable by an attacker. Ledger and summary now share one clock (removes a cross-clock skew, adds none).
- (c) Production default: DI resolves TimeProvider.System; direct new at Tray/Program.cs:28 and Evals/EvalSecurity.cs:218 omit time -> System (both files untouched).
- (d) DI activation: single public ctor; MS DI resolves registered params and uses defaults for unregistered ones. IAuditAnchorStore still resolved (AddTrust at DependencyInjection.cs:251 -> TrustServiceCollectionExtensions.cs:23); StoredSecretRedaction is not registered -> StoredSecretRedaction.Default as before. No cycle (TimeProvider is an instance registration). Covered by CoreCompositionTests with ValidateOnBuild.
- (e) Tests are mutation-sensitive by trace: reverting AuditLedger.cs:136 to DateTimeOffset.UtcNow fails At_comes_from_the_injected_clock_and_follows_it (2030 instant vs real now) and Audit_ledger_resolved_from_the_container_stamps_At_from_the_registered_TimeProvider (2031 instant); not injecting the DI clock fails the latter too. Summary tests keep their original assertions: Send_EntryWrittenWhileBuilding_AppearsInTheNextWindow still fails if LastSent used the entry At instead of until (chat and sent entries share t0+25ms, at <= since excludes it, 0 != 1); Since_WithPriorSummary_IsTheLastSentEntry still separates the two sent entries by 20 ms. No assertion weakened.

## Not run
A gate run of the touched classes on a scratch copy was not obtained: the machine-wide verify lock was held for more than 30 min by another full-suite gate (pid 30838, not started by me, not touched). The verdict rests on the file:line traces above.
