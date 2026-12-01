# OPPLLM1 report (on-request LLM opportunity analysis)
Base 50e418b (origin/main). Head: see `git log task/OPPLLM1` (commit "OPPLLM1: ...", plus follow-up "OPPLLM1: emergency stop guards").
Commands: verify -Stage build exit 0 (0 warnings); -Stage test -Filter OpportunityAnalysisServiceTests+OpportunitiesEndpointsTests (Slow class ran here) Passed 41/41; -Stage fast -NoRestore Passed 7100, Failed 0, Skipped 34.
Red evidence: mutation (capability gate disabled + full URL path in package) made 3 tests fail; reverted.
Files: OpportunityAnalysisService.cs (new), OpportunityStore.cs (table opportunity_analyses), OpportunitiesEndpoints.cs (POST /{id}/analysis, GET /{id}/analyses, PUT /analysis-switch), DependencyInjection.cs, 2 test files.
Criteria 1-6 each have a test; 4 = Analysis_with_the_capability_off_is_403_and_audited + NonOwner AllRoutes test; 3 = No_request_means_no_call (reflection: no worker/hosted service references the service).
Reviews: revisore-codice APPROVE (minors only); revisore-sicurezza APPROVE WITH FIXES: F3 (switch on during emergency stop) and F4 (re-check before store) FIXED with tests.
OPEN F1 (medium): outside sandbox the Rule of Two (untrusted title + private data + external effect) returns ApprovalRequired; the service reports 409 and does not collect the approved run. Needs 202 + approval_id + PollApproval collection (like CommercialDrafter), or owner decision.
OPEN F2 (medium): no integration test of ExecutionServiceAnalysisModel on real ExecutionService/PolicyEngine (origin, emergency-stop policy denial).
OPEN F5 (low): hostile-pass named cases for the 3 new routes (malformed/oversize/double POST).
Gitleaks binary missing: regex scan of the diff found nothing. Slow classes touched: OpportunitiesEndpointsTests (run, green).
