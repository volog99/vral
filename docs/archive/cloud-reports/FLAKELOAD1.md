FLAKELOAD1 report. Base 63c3911 (origin/main), head = tip of task/FLAKELOAD1.
Files: 11 ported from origin/task/FLAKE-LOAD (applied cleanly with git apply -3) + 3 new tests; diff 358+/48- (over the 360 cap by the proof tests).
Verify: -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; filtered test (4 groups) "Passed 182, Failed 0, Skipped 7"; -Stage fast -NoRestore "Passed 7480, Failed 0, Skipped 34".
C1 A012: mutation (ScriptedChat runs the script for every call) -> A012_a_background_peer_request_before_the_run_never_runs_the_model_script red "Expected: 0 / Actual: 2"; reverted.
C2: new tests A_slow_probe_is_not_cut_when_the_fake_budget_timer_does_not_advance and A_slow_walk_is_not_cut_when_the_fake_time_provider_does_not_advance. Mutation real clock: HealthDoctor "Expected: Ok / Actual: Unknown"; RepositorySelfInspection "Expected: Ok / Actual: Timeout"; reverted.
C3: the test is named Input_of_200001_chars_scales_linearly_with_its_length (renamed by the old branch; keeps the 2 s thread-CPU limit plus a 4x growth check). Mutation: quadratic prefix loop in EgressSanitizer.Sanitize -> test FAIL (13 s); the failure message line was not captured; reverted. Unreadable CPU clock throws (fails, never skips).
C4: scripts/load-repro.ps1 does NOT run on Linux ("-WindowStyle not supported" in Start-Process, line 40; script not modified). Substitute: 8 busy-loop burners I started (killed after), 3 cycles of the filtered run, all "TEST PASS 182 passed". No LOAD-REPRO line.
Review: revisore-codice APPROVE (no findings; Windows branches of ThreadWork not run). revisore-sicurezza APPROVE WITH FIXES, no high: L1 no test of the production default timer -> fixed with Production_options_run_the_budgets_on_the_system_timer (ForCli).
RepositorySelfInspectionTests (Slow) ran through -Filter, not through fast. Slow-only Windows ThreadWork paths unverified. gitleaks scan before push.
Why not in the bot: no new script.
