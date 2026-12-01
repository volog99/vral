# OPPUI1 cloud report
Base 63c39119 (origin/main) · head 2e03564 (+ this report) · branch task/OPPUI1
Files: OpportunitiesEndpoints.cs +4, OpportunitiesPanel.cs +40/-3, new OpportunityAnalysisSwitchGetEndpointTests.cs 177, new OpportunitiesPanelTests.Analysis.cs 223, OpportunitiesPanelTests.cs 1 line (harness ids list gets the 4 new element ids, no scenario/assert change). 443 lines total, over the 300 cap: the node runner is duplicated (~45 lines) so OpportunitiesPanelTests.cs stays untouched.
verify -Stage build: exit 0 "BUILD PASS: 0 errors, 0 warnings" · -Stage test -Filter OpportunitiesPanelTests|OpportunityAnalysisSwitchGetEndpointTests|OpportunitiesEndpointsTests: exit 0 "Passed 55, Failed 0" · -Stage fast -NoRestore: exit 0 "TEST PASS fast, Passed 7478, Skipped 34". smoke-panel.ps1: FAIL on Linux (Start-Process -WindowStyle is not supported), not run.
C1 Default_is_off_and_follows_the_switch, red "Expected: OK Actual: NotFound" · C2 Wrong_auth_is_401_without_a_token_in_the_body (green before the route: the middleware already returns 401), Wrong_origin_is_refused_and_audited_state_unchanged (red "Filter not matched"), Query_and_encoding_abuse_is_ignored and Replay_gives_the_same_answer_without_side_effect (red NotFound)
C3 Literal_segment_is_not_routed_as_an_id: without the route "Expected: OK Actual: NotFound" (the {id} route answered not_found); this run without the route is the mutation proof
C4 Analysis_switch_needs_the_ack_and_maps_errors, C5 Analysis_waits_for_approval_then_collects, C6 Analysis_text_is_inert_and_cut: red "node harness failed: TypeError: Cannot read properties of undefined (reading 'fire')"
C6 mutation (t.innerHTML=oppAnaCut(r.text), then reverted): "Assert.StartsWith() Failure" + Script_never_uses_markup_sinks "Sub-string found" · C7 the static tests stay green (55/55)
Review fix (security low): a 503 deny_failed or an unreadable state leaves «Ripeti spegnimento», which sends only {enabled:false}. Red "Expected: Ripeti spegnimento Actual: Accendi", now green.
revisore-codice: VERDICT: APPROVE (3 lows: an analysis box is lost on list re-render; one global analysis-busy flag; unknown state fixed by the change above)
revisore-sicurezza: VERDICT: APPROVE (low L1 fixed in 2e03564, focused re-review: APPROVE)
RECURRING-FINDINGS: [x] production defaults [x] no token in 401 bodies [x] deny audited, state unchanged [x] markup/NUL/long input [x] audit filtered by prefix [x] red first, quoted [x] model text textContent only
Open: the analysis line/«Raccogli» disappears when the list re-renders (the approval stays server-side; «Analizza» again). Slow classes ran here with -Filter.
Not verified: a real panel click on Windows, smoke-panel. gitleaks scan: no leaks found.
