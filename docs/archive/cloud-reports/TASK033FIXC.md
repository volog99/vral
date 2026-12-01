# TASK033FIXC — update blocked while the assistant is paused
Base origin/task/TASK033FIXB 2027d1ff; head eff8b76 + this report commit. ESITO: ✅ criteri 1-5 verdi.
Files: UpdateCheckWorker.cs (`HaltReason()` reads `Func<AssistantStatusDto>` like CodingTaskGate; Paused -> `CodingTaskErrors.AssistantPaused`; status read throws -> autonomy-halted), DependencyInjection.cs (wiring `GetStatus()`), UpdateCheckWorkerTests.cs, UpdateCheckEndpointTests.cs; 4 files, 134+/17-.
Verify: -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage test -Filter Update exit 0 "Passed 150, Failed 0"; -Stage fast exit 0 "Passed 7524, Failed 0, Skipped 34".
C1 While_paused_a_round_downloads_and_applies_nothing_and_is_recorded_as_blocked: red "Expected (False, assistant_paused) Actual (True, applied)".
C2 A_pause_between_steps_stops_the_round_before_the_apply(2,3) red "Actual: applied"; A_pause_right_after_stage_stops_the_round_before_verify red "Actual: verify-failed" with the after-Stage check mutated out.
C3 UpdateCheckEndpointTests.While_paused_the_check_route_answers_assistant_paused_and_applies_nothing (Slow, Kestrel, ran here): red under mutation "Actual: True". No separate apply entry exists: tray calls POST /install/update/check, Velopack applier is only called by the worker, UpdateService has no apply/route.
C4 In_sandbox_mode_while_running_the_round_applies_as_today: regression guard, green before and after.
C5 Mutation (paused condition -> return null): 4 tests red incl. C1 "Actual: Tuple (True, applied)"; reverted.
Fail closed: An_unreadable_status_fails_closed_and_applies_nothing asserts autonomy-halted.
revisore-codice: VERDICT: APPROVE (low: unreadable-status reason not asserted -> fixed).
revisore-sicurezza: VERDICT: APPROVE (low: after-Stage check untested alone -> fixed; endpoint test fakes pause via status override, not real POST /pause).
Open (owner decision): Offline/Error state does not block updates (CodingTaskGate does); blocking Offline would stop updates on a fresh install until /start. Accepted tiny TOCTOU between last check and Apply.
Note: tray maps assistant_paused to the generic "non applicato" sentence (Tray.Core out of scope). One early file edit used a shell heredoc (python) against rule 1; later edits used Edit.
