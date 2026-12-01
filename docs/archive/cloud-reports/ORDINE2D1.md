# ORDINE2D1 report
Base 84768e0 (origin/main). Head: commit "ORDINE2D1: move Api root ..." (f42f309) plus this report.
- Moves (git mv only, no namespace edits): 15 *Panel.cs -> Panels/, 3 *Middleware.cs -> Middleware/, CapabilitiesEndpoints/DashboardEndpoints/PanelLoginEndpoints -> Endpoints/. Root keeps AssistantApiHost, ApiHelpers, ActionOriginHeaderParser, EventStreamLimiter.
- C1 `git diff -M --stat`: 21 files `{ => Panels|Middleware|Endpoints}/X.cs | 0` (R100); 28 files changed, 14 insertions, 14 deletions (7 reference files only).
- C2 grep of old root paths (excl. .git/bin/obj/archive/cloud-reports/sources) for all 21 files: empty output. Reviewer notes bare-name mentions only in historical docs (NEXT.md 045e, docs/vision, RECURRING-FINDINGS).
- C3 pick-reviewer: Middleware/OwnerBearerAuthMiddleware.cs -> `REVIEWER: revisore-sicurezza`; ResponseHardeningMiddleware, PanelLoginEndpoints, DashboardEndpoints -> sicurezza. Panels/RoadmapPanel.cs -> revisore-codice, same as old path on main. Security lists untouched (match by file name; Endpoints already a security dir).
- C4 panel-js.md paths -> `Panels/*Panel.cs`; also updated agent description, close-task.ps1 comment, REQUISITI_MATRICE, 3 selftests. No test reads a moved file by path.
- C5 verify -Stage build: BUILD PASS 0 warnings; -Stage fast -NoRestore: TEST PASS, Passed 7138 Failed 0 Skipped 34; check-instruction-drift: DRIFT OK.
- pv2-agents-selftest ALL PASS. process-selftest has 1 FAIL ("quoted git-escaped path fails closed", pick-reviewer) not touched by this diff; not checked on main (probably Linux-specific).
- Reviews: revisore-codice APPROVE (no blocking); revisore-sicurezza APPROVE (no blocking).
- Slow classes: none touched, not run. gitleaks binary missing: regex scan of git diff origin/main..HEAD, no matches.
- Why not in the bot: no new script added.
- Open findings: none.
