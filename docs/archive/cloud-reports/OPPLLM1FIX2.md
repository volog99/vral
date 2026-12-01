# OPPLLM1FIX2 report
Base d7061e8 (task/OPPLLM1FIX1, already on origin/main 4e9602e; rebase no-op). Head: see branch tip (code at 95608c8 + review fixes + this report).
Commands: dotnet build+test Release (pwsh missing in cloud, verify.ps1 not runnable; raw dotnet with -v q): fast set Category!=Slow exit 0, "Passed! 7132, Failed 0, Skipped 34"; after review fixes Opportunit*/CoreComposition filter "Passed! 445 / 31, Failed 0". Slow classes not run.
Red (mutation of prod code): Switching_off_*, Switching_off_through_the_route_*, Pending_approval_with_a_marker_* -> "Failed: 3, Passed: 1".
C1: OpportunityAnalysisSwitch.Set(false) -> OpportunityAnalysisService.DenyAllParked: model.Deny + audit per parked id (test asserts Denied contains appr-1, no collect).
C2: OpportunityAnalysisStartupSweep (hosted, registered with ExecutionService) denies pending executor.run approvals whose payload holds GoalMarker (approval rows keep no correlation id); ExecutionService.DenyPendingContaining tested on real ApprovalsService: state Denied, unrelated approval stays Pending.
C3: collect route added to AllRoutes (403 non-owner + audit, 401, 404 unknown) + tests 202/201/404/403 + switch-off route test.
C4: existing tests green; 3 collect-time tests now revoke via the store (switch-off already denies); reacher test allows the sweep type.
Also: AnalyzeAsync re-checks the switch after the model call and denies a new approval; per-deny fault tolerance.
Files: 8 src/tests files, +248/-8 (git diff --stat vs FIX1).
Reviews (general-purpose agents, repo reviewer types not reachable): codice approve, sicurezza approve; no high findings.
Open: Postponed approvals not swept (DenyApproval handles Pending only); marker substring match can only over-deny; RevokeAll-before-deny TOCTOU window; emergency stop does not deny eagerly; gitleaks missing, regex scan of diff clean.
