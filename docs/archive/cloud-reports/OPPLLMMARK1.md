# OPPLLMMARK1 report
base 84768e0 (origin/main), head: see `git log task/OPPLLMMARK1` (code at 91a8bf0 + this report).
Choice: structured match, no schema change. The sweep deserializes ExecutorApprovalRequest and `OpportunityAnalysisService.IsAnalysisPackage` requires capability Planning, goal "Titolo: "..GoalSuffix (ends with marker), fixed SuccessCriteria, MaxTurns/MaxDuration, MaxEur <= 0.25 (fallback hops lower it), empty ResultSchema, Idempotent. A bound field would change the BindingHash of existing approvals.
Commands: verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage fast -NoRestore exit 0 "Passed 7141, Failed 0, Skipped 34"; Slow OpportunitiesEndpointsTests exit 0 "Passed 36, Failed 0".
Criterion 1: Orphan_sweep_does_not_deny_a_foreign_approval_that_merely_quotes_the_marker (marker in goal, memory, criteria). Red on old code: "Assert.Equal() Failure: Collections differ".
Criterion 2: Orphan_sweep_finds_the_approval_parked_by_the_real_package... stays green; mutation `false && ...` in IsAnalysisPackage: "Failed: 3, Passed: 4" (reverted).
Criterion 3: Orphan_sweep_skips_malformed_and_foreign_shaped_payloads... (bad JSON, [], null, wrong types, missing fields) does not throw and still denies the own one. Red before the null-safe/guard fix: "Failed: 2".
Extra: Orphan_sweep_still_denies_its_own_approval_parked_with_a_reduced_fallback_budget (review finding, red before fix).
Files: ExecutionService.cs (DenyPendingMatching, guarded predicate), OpportunityAnalysisService.cs, ExecutionRuleOfTwoTests.cs (renamed call), OpportunityAnalysisRealExecutorTests.cs: 4 files, +105/-9.
Reviews: revisore-codice APPROVE WITH FIXES (reduced-MaxEur miss: fixed); revisore-sicurezza APPROVE WITH FIXES (NRE on missing fields: fixed). Both fixes re-verified green; no re-review round run.
Recurring class (security review): checks after JSON deserialization must be null-safe and guarded; not added to RECURRING-FINDINGS.md.
gitleaks: binary missing; regex scan of `git diff origin/main..HEAD` found nothing.
Slow classes not run besides OpportunitiesEndpointsTests. Why not in the bot: no new script.
